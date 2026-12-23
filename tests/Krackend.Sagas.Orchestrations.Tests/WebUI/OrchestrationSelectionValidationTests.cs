using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Sieve.Services;
using CreatePage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.CreateModel;
using IndexPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks selected domain and team input failures while preserving eligibility and unrelated failures.</summary>
public sealed class OrchestrationSelectionValidationTests
{
    /// <summary>Actual repository absence on either selected field becomes typed validation before create or update.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task MissingSelectionWithRealRepositoryProducesTypedError(bool updating, bool missingTeam)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new ControlPlaneDbContext(new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var domain = new Domain { Id = Id.New(), Key = "domain", DisplayName = "Domain", IsActive = true };
        var team = new Team { Id = Id.New(), Key = "team", DisplayName = "Team", IsActive = true };
        var domains = new DomainRepository(context, Substitute.For<ISieveProcessor>());
        var teams = new TeamRepository(context);
        var definitions = new OrchestrationDefinitionRepository(context, Substitute.For<ISieveProcessor>());
        await domains.Upsert(domain); await teams.Upsert(team);
        var current = new OrchestrationDefinition { Id = Id.New(), Key = "Orders.Current", Name = "Original", CreatedBy = "original", DomainId = domain.Id, OwnerTeamId = team.Id, IsActive = true };
        await definitions.Create(current);
        var domainId = missingTeam ? domain.Id.ToString() : Id.New().ToString();
        var teamId = missingTeam ? Id.New().ToString() : team.Id.ToString();
        Task Submit() => updating
            ? new UpdateOrchestrationDefinitionCommandHandler(definitions, domains, teams).Handle(new(current.Id.ToString(), "Captured", domainId, "Retained", teamId, ["tag"], "actor"), default)
            : new CreateOrchestrationDefinitionCommandHandler(definitions, domains, teams).Handle(new("Orders.New", "Captured", domainId, "Retained", teamId, ["tag"], "actor"), default);

        var error = await Assert.ThrowsAsync<ValidationException>(Submit);

        var field = Assert.Single(error.Errors);
        Assert.Equal(missingTeam ? "OwnerTeamId" : "DomainId", field.PropertyName);
        Assert.Equal("InvalidSelection", field.ErrorCode);
        Assert.Single(await context.OrchestrationDefinitions.AsNoTracking().ToListAsync());
        Assert.Equal("Original", (await definitions.GetById(current.Id)).Name);
    }

    /// <summary>Missing, null or disabled choices preserve the active-only rule and leave the definition untouched.</summary>
    [Theory]
    [InlineData(false, false, "missing")] [InlineData(false, false, "null")] [InlineData(false, false, "disabled")]
    [InlineData(false, true, "missing")] [InlineData(false, true, "null")] [InlineData(false, true, "disabled")]
    [InlineData(true, false, "missing")] [InlineData(true, false, "null")] [InlineData(true, false, "disabled")]
    [InlineData(true, true, "missing")] [InlineData(true, true, "null")] [InlineData(true, true, "disabled")]
    public async Task InvalidSelectionCannotWriteOrMutateDefinition(bool updating, bool team, string mode)
    {
        var fixture = new Fixture();
        fixture.Invalid(team, mode);

        var error = await Assert.ThrowsAsync<ValidationException>(() => fixture.Submit(updating));

        Assert.Equal(team ? "OwnerTeamId" : "DomainId", Assert.Single(error.Errors).PropertyName);
        Assert.Equal("Original", fixture.Current.Name);
        await fixture.Definitions.DidNotReceiveWithAnyArgs().Create(default!, default);
        await fixture.Definitions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Malformed selected identifiers fail on their own field without calling that lookup.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task MalformedIdentifierIsAFieldFailure(bool updating, bool team)
    {
        var fixture = new Fixture();
        if (team) fixture.TeamId = "not-an-id"; else fixture.DomainId = "not-an-id";

        var error = await Assert.ThrowsAsync<ValidationException>(() => fixture.Submit(updating));

        Assert.Equal(team ? "OwnerTeamId" : "DomainId", Assert.Single(error.Errors).PropertyName);
        if (team) await fixture.Teams.DidNotReceiveWithAnyArgs().GetById(default, default);
        else await fixture.Domains.DidNotReceiveWithAnyArgs().GetById(default, default);
    }

    /// <summary>Generic technical failures and cancellation are never classified from their selection-like text.</summary>
    [Theory]
    [InlineData(false, false, false)] [InlineData(false, true, false)]
    [InlineData(true, false, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(false, true, true)]
    [InlineData(true, false, true)] [InlineData(true, true, true)]
    public async Task UnrelatedLookupFailureKeepsItsIdentity(bool updating, bool team, bool cancelled)
    {
        var fixture = new Fixture();
        Exception error = cancelled ? new OperationCanceledException("Select an active domain.") : new InvalidOperationException("Select an active domain.");
        if (team) fixture.Teams.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<Team>(error));
        else fixture.Domains.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<Domain>(error));

        Assert.Same(error, await Record.ExceptionAsync(() => fixture.Submit(updating)));
    }

    /// <summary>A missing definition outside the selected repositories retains its original failure.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task DefinitionFailureIsOutsideTheSelectionCatch(bool updating, bool reading)
    {
        var fixture = new Fixture();
        var error = new KeyNotFoundException("Definition was removed.");
        if (reading) fixture.Definitions.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<OrchestrationDefinition>(error));
        else if (updating) fixture.Definitions.Update(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(error));
        else fixture.Definitions.Create(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(error));

        Assert.Same(error, await Record.ExceptionAsync(() => fixture.Submit(updating)));
    }

    /// <summary>Both create forms and modal edit keep selected display text and IDs, then permit a fresh valid retry.</summary>
    [Theory]
    [InlineData("modal-create", false)] [InlineData("modal-create", true)]
    [InlineData("dedicated", false)] [InlineData("dedicated", true)]
    [InlineData("modal-edit", false)] [InlineData("modal-edit", true)]
    public async Task FormRetainsSelectionCaptureAndRetries(string mode, bool team)
    {
        var fixture = new Fixture();
        fixture.Invalid(team, "disabled");
        var service = Substitute.For<IOrchestrationApplicationService>();
        service.Create(Arg.Any<CreateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => new CreateOrchestrationDefinitionCommandHandler(fixture.Definitions, fixture.Domains, fixture.Teams).Handle(call.Arg<CreateOrchestrationDefinitionCommand>(), call.Arg<CancellationToken>()));
        service.Update(Arg.Any<UpdateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => new UpdateOrchestrationDefinitionCommandHandler(fixture.Definitions, fixture.Domains, fixture.Teams).Handle(call.Arg<UpdateOrchestrationDefinitionCommand>(), call.Arg<CancellationToken>()));
        var (page, submit) = fixture.Form(mode, service);
        var key = (mode == "dedicated" ? "Input." : "NewOrchestration.") + (team ? "OwnerTeamId" : "DomainId");

        Assert.IsType<PageResult>(await submit());

        Assert.Single(page.ModelState[key]!.Errors);
        if (page is CreatePage dedicated)
        {
            Assert.Equal("Selected domain", dedicated.Input.DomainText); Assert.Equal(fixture.DomainId, dedicated.Input.DomainId);
            Assert.Equal("Selected team", dedicated.Input.OwnerTeamText); Assert.Equal(fixture.TeamId, dedicated.Input.OwnerTeamId);
            Assert.Equal("Captured", dedicated.Input.Name); Assert.Equal("retained,tags", dedicated.Input.Tags);
        }
        else
        {
            var input = Assert.IsType<IndexPage>(page).NewOrchestration;
            Assert.Equal("Selected domain", input.DomainText); Assert.Equal(fixture.DomainId, input.DomainId);
            Assert.Equal("Selected team", input.OwnerTeamText); Assert.Equal(fixture.TeamId, input.OwnerTeamId);
            Assert.Equal("Captured", input.Name); Assert.Equal("retained,tags", input.Tags);
            Assert.Equal(mode == "modal-edit" ? fixture.Current.Id.ToString() : "", input.OrchestrationId);
        }
        Assert.Equal("Original", fixture.Current.Name);
        await fixture.Definitions.DidNotReceiveWithAnyArgs().Create(default!, default);
        await fixture.Definitions.DidNotReceiveWithAnyArgs().Update(default!, default);
        fixture.Domain.IsActive = fixture.Team.IsActive = true;
        var (_, retry) = fixture.Form(mode, service);

        Assert.IsType<RedirectToPageResult>(await retry());

        if (mode == "modal-edit") await fixture.Definitions.Received(1).Update(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>());
        else await fixture.Definitions.Received(1).Create(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>());
    }

    private sealed class Fixture
    {
        internal readonly IOrchestrationDefinitionRepository Definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        internal readonly IDomainRepository Domains = Substitute.For<IDomainRepository>();
        internal readonly ITeamRepository Teams = Substitute.For<ITeamRepository>();
        internal readonly Domain Domain = new() { Id = Id.New(), Key = "domain", DisplayName = "Domain", IsActive = true };
        internal readonly Team Team = new() { Id = Id.New(), Key = "team", DisplayName = "Team", IsActive = true };
        internal readonly OrchestrationDefinition Current = new() { Id = Id.New(), Key = "Orders.Current", Name = "Original", CreatedBy = "original", IsActive = true };
        internal string DomainId;
        internal string TeamId;
        internal Fixture()
        {
            DomainId = Domain.Id.ToString(); TeamId = Team.Id.ToString();
            Domains.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Domain);
            Teams.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Team);
            Definitions.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Current);
        }
        internal void Invalid(bool team, string mode)
        {
            if (team)
            {
                if (mode == "missing") Teams.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<Team>(new KeyNotFoundException("Team missing.")));
                else if (mode == "null") Teams.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns((Team)null!);
                else Team.IsActive = false;
            }
            else
            {
                if (mode == "missing") Domains.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<Domain>(new KeyNotFoundException("Domain missing.")));
                else if (mode == "null") Domains.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns((Domain)null!);
                else Domain.IsActive = false;
            }
        }
        internal Task Submit(bool updating)
        {
            if (updating) return new UpdateOrchestrationDefinitionCommandHandler(Definitions, Domains, Teams).Handle(new(Current.Id.ToString(), "Captured", DomainId, "Retained", TeamId, ["tag"], "actor"), default);
            return new CreateOrchestrationDefinitionCommandHandler(Definitions, Domains, Teams).Handle(new("Orders.New", "Captured", DomainId, "Retained", TeamId, ["tag"], "actor"), default);
        }
        internal (PageModel Page, Func<Task<IActionResult>> Submit) Form(string mode, IOrchestrationApplicationService service)
        {
            if (mode == "dedicated")
            {
                var page = new CreatePage(service, Substitute.For<IDomainApplicationService>(), Substitute.For<ITeamApplicationService>())
                { Input = new() { Key = "Orders.New", Name = "Captured", DomainId = DomainId, DomainText = "Selected domain", OwnerTeamId = TeamId, OwnerTeamText = "Selected team", Description = "Retained", Tags = "retained,tags", CreatedBy = "actor" } };
                return (page, () => page.OnPostAsync());
            }
            var modal = new IndexPage(service, Substitute.For<IDomainApplicationService>(), Substitute.For<ITeamApplicationService>())
            { NewOrchestration = new() { OrchestrationId = mode == "modal-edit" ? Current.Id.ToString() : "", Key = "Orders.New", Name = "Captured", DomainId = DomainId, DomainText = "Selected domain", OwnerTeamId = TeamId, OwnerTeamText = "Selected team", Description = "Retained", Tags = "retained,tags", CreatedBy = "actor", UpdatedBy = "actor" } };
            return (modal, () => modal.OnPostUpsertAsync());
        }
    }
}
