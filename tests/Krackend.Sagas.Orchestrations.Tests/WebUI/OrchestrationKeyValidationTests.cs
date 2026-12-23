using FluentValidation;
using FluentValidation.Results;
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

/// <summary>Checks exact relational orchestration key conflicts and recoverable field errors on both creation forms.</summary>
public sealed class OrchestrationKeyValidationTests
{
    /// <summary>A global key collision in another domain preserves capture, makes no new row and permits a corrected retry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepositoryDuplicateReturnsFieldErrorAndAllowsRetry(bool modal)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new ControlPlaneDbContext(new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var domain = Domain("submitted");
        var otherDomain = Domain("occupied");
        var team = Team();
        var domains = new DomainRepository(context, Substitute.For<ISieveProcessor>());
        await domains.Upsert(domain);
        await domains.Upsert(otherDomain);
        await new TeamRepository(context).Upsert(team);
        var repository = new OrchestrationDefinitionRepository(context, Substitute.For<ISieveProcessor>());
        await repository.Create(Definition("Orders.Order", otherDomain, team));
        var service = Service(repository, domain, team);
        var (page, submit) = Form(modal, service, "Orders.Order", domain, team);
        var prefix = modal ? "NewOrchestration" : "Input";
        page.ModelState.SetModelValue(prefix + ".Key", "Orders.Order", "Orders.Order");
        page.ModelState.MarkFieldValid(prefix + ".Key");

        Assert.IsType<PageResult>(await submit(CancellationToken.None));

        Assert.Contains("already exists", Assert.Single(page.ModelState[prefix + ".Key"]!.Errors).ErrorMessage);
        Assert.Equal("Orders.Order", page.ModelState[prefix + ".Key"]!.AttemptedValue);
        if (modal)
        {
            var input = Assert.IsType<IndexPage>(page).NewOrchestration;
            Assert.Equal(domain.Id.ToString(), input.DomainId);
            Assert.Equal("Selected domain", input.DomainText);
            Assert.Equal(team.Id.ToString(), input.OwnerTeamId);
            Assert.Equal("Selected team", input.OwnerTeamText);
            Assert.Equal("Captured name", input.Name);
            Assert.Equal("Retained description", input.Description);
            Assert.Equal("retained,tags", input.Tags);
            Assert.Equal("web-ui", input.CreatedBy);
        }
        else
        {
            var input = Assert.IsType<CreatePage>(page).Input;
            Assert.Equal(domain.Id.ToString(), input.DomainId);
            Assert.Equal("Selected domain", input.DomainText);
            Assert.Equal(team.Id.ToString(), input.OwnerTeamId);
            Assert.Equal("Selected team", input.OwnerTeamText);
            Assert.Equal("Captured name", input.Name);
            Assert.Equal("Retained description", input.Description);
            Assert.Equal("retained,tags", input.Tags);
            Assert.Equal("web-ui", input.CreatedBy);
        }
        Assert.Single(await context.OrchestrationDefinitions.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(context.ChangeTracker.Entries(), entry => entry.State == EntityState.Added);
        var (_, retry) = Form(modal, service, "Orders.New", domain, team);

        Assert.IsType<RedirectToPageResult>(await retry(CancellationToken.None));

        var rows = await context.OrchestrationDefinitions.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(domain.Id, Assert.Single(rows, row => row.Key == "Orders.New").DomainId);
        Assert.Equal(otherDomain.Id, Assert.Single(rows, row => row.Key == "Orders.Order").DomainId);
    }

    /// <summary>Technical exceptions with duplicate-like text retain their exact identity through the real handler and either form.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnclassifiedWriteFailureRemainsTechnical(bool modal, bool databaseFailure)
    {
        var repository = Substitute.For<IOrchestrationDefinitionRepository>();
        Exception error = databaseFailure ? new DbUpdateException("Orchestration key 'Orders.Order' already exists.")
            : new InvalidOperationException("Orchestration key 'Orders.Order' already exists.");
        repository.Create(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(error));
        var domain = Domain("submitted");
        var team = Team();
        var (page, submit) = Form(modal, Service(repository, domain, team), "Orders.Order", domain, team);

        Assert.Same(error, await Record.ExceptionAsync(() => submit(CancellationToken.None)));
        Assert.True(page.ModelState.IsValid);
    }

    /// <summary>Cancellation is never replaced with a page containing exception text.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationKeepsItsIdentity(bool modal)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = new OperationCanceledException(cancellation.Token);
        var repository = Substitute.For<IOrchestrationDefinitionRepository>();
        repository.Create(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(error));
        var domain = Domain("submitted");
        var team = Team();
        var (page, submit) = Form(modal, Service(repository, domain, team), "Orders.Order", domain, team);

        Assert.Same(error, await Record.ExceptionAsync(() => submit(cancellation.Token)));
        Assert.True(page.ModelState.IsValid);
    }

    /// <summary>Unmapped typed field errors remain available to the complete form summary.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnmappedValidationRemainsInSummary(bool modal)
    {
        var service = Substitute.For<IOrchestrationApplicationService>();
        service.Create(Arg.Any<CreateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new ValidationException([new ValidationFailure("Configuration", "Review configuration.")])));
        var (page, submit) = Form(modal, service, "Orders.Order", Domain("submitted"), Team());

        Assert.IsType<PageResult>(await submit(CancellationToken.None));

        var prefix = modal ? "NewOrchestration" : "Input";
        Assert.Equal("Review configuration.", Assert.Single(page.ModelState[prefix + ".Configuration"]!.Errors).ErrorMessage);
    }

    /// <summary>The precheck uses provider equality and preserves the existing SQLite binary unique-index semantics.</summary>
    [Fact]
    public async Task RepositoryKeyComparisonUsesTheExistingProviderCollation()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new ControlPlaneDbContext(new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var domain = Domain("submitted");
        var team = Team();
        await new DomainRepository(context, Substitute.For<ISieveProcessor>()).Upsert(domain);
        await new TeamRepository(context).Upsert(team);
        var repository = new OrchestrationDefinitionRepository(context, Substitute.For<ISieveProcessor>());

        await repository.Create(Definition("Orders.Order", domain, team));
        await repository.Create(Definition("orders.order", domain, team));

        Assert.Equal(2, await context.OrchestrationDefinitions.CountAsync());
    }

    private static IOrchestrationApplicationService Service(IOrchestrationDefinitionRepository repository, Domain domain, Team team)
    {
        var domains = Substitute.For<IDomainRepository>();
        var teams = Substitute.For<ITeamRepository>();
        domains.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(domain);
        teams.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(team);
        var handler = new CreateOrchestrationDefinitionCommandHandler(repository, domains, teams);
        var service = Substitute.For<IOrchestrationApplicationService>();
        service.Create(Arg.Any<CreateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => handler.Handle(call.Arg<CreateOrchestrationDefinitionCommand>(), call.Arg<CancellationToken>()));
        return service;
    }

    private static (PageModel Page, Func<CancellationToken, Task<IActionResult>> Submit) Form(
        bool modal, IOrchestrationApplicationService service, string key, Domain domain, Team team)
    {
        if (modal)
        {
            var page = new IndexPage(service, Substitute.For<IDomainApplicationService>(), Substitute.For<ITeamApplicationService>())
            {
                NewOrchestration = new() { Key = key, Name = "Captured name", Description = "Retained description",
                    DomainId = domain.Id.ToString(), DomainText = "Selected domain", OwnerTeamId = team.Id.ToString(),
                    OwnerTeamText = "Selected team", Tags = "retained,tags", CreatedBy = "web-ui" }
            };
            return (page, page.OnPostUpsertAsync);
        }
        else
        {
            var page = new CreatePage(service, Substitute.For<IDomainApplicationService>(), Substitute.For<ITeamApplicationService>())
            {
                Input = new() { Key = key, Name = "Captured name", Description = "Retained description",
                    DomainId = domain.Id.ToString(), DomainText = "Selected domain", OwnerTeamId = team.Id.ToString(),
                    OwnerTeamText = "Selected team", Tags = "retained,tags", CreatedBy = "web-ui" }
            };
            return (page, page.OnPostAsync);
        }
    }

    private static Domain Domain(string key) => new() { Id = Id.New(), Key = key, DisplayName = key, IsActive = true };
    private static Team Team() => new() { Id = Id.New(), Key = "team", DisplayName = "Team", IsActive = true };
    private static OrchestrationDefinition Definition(string key, Domain domain, Team team)
        => new() { Id = Id.New(), Key = key, Name = key, Description = "Original", DomainId = domain.Id,
            Domain = domain.DisplayName, DomainDisplayName = domain.DisplayName, OwnerTeamId = team.Id,
            OwnerTeam = team.DisplayName, OwnerTeamDisplayName = team.DisplayName, CreatedBy = "fixture", IsActive = true };
}
