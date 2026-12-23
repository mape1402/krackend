using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using CPDesign = Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using CPSecurity = Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Sieve.Services;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies actual status command persistence and public read projections.</summary>
public sealed class ControlPlaneStatusCommandTests
{
    [Theory]
    [InlineData("activate")]
    [InlineData("deactivate")]
    [InlineData("team-on")]
    [InlineData("team-off")]
    public async Task StatusCommandStoresActorAndUtcTimeAndProjectsThemAfterReload(string operation)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ControlPlaneDbContext(new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var id = Id.New();
        var desired = operation is "activate" or "team-on";
        var teams = new TeamRepository(db);
        var definitions = new OrchestrationDefinitionRepository(db, Substitute.For<ISieveProcessor>());
        if (operation.StartsWith("team", StringComparison.Ordinal))
            await teams.Upsert(new Team { Id = id, Key = "team", DisplayName = "Team", IsActive = !desired });
        else
            await definitions.Create(new OrchestrationDefinition { Id = id, Key = "definition", Name = "Definition", CreatedBy = "creator", IsActive = !desired });

        var before = DateTime.UtcNow;
        await Execute(operation, id, "signed-in-operator", teams, definitions);
        var after = DateTime.UtcNow;
        db.ChangeTracker.Clear();

        if (operation.StartsWith("team", StringComparison.Ordinal))
        {
            var result = await new CPSecurity.GetTeamsQueryHandler(teams, new TeamMemberRepository(db)).Handle(
                new CPSecurity.GetTeamsQuery(new CPSecurity.ApplicationPagedSettings { PageNumber = 1, PageSize = 25 }), default);
            var model = Assert.Single(result.Rows);
            Assert.Equal(desired, model.IsActive);
            Assert.Equal("signed-in-operator", model.StatusChangedBy);
            Assert.InRange(model.StatusChangedOnUtc!.Value, before, after);
            Assert.Equal(DateTimeKind.Utc, model.StatusChangedOnUtc.Value.Kind);
        }
        else
        {
            var model = await new CPDesign.GetOrchestrationDefinitionByIdQueryHandler(definitions,
                new CPDesign.OrchestrationDefinitionApplicationMapper()).Handle(new CPDesign.GetOrchestrationDefinitionByIdQuery(id.ToString()), default);
            Assert.Equal(desired, model.IsActive);
            Assert.Equal("signed-in-operator", model.StatusChangedBy);
            Assert.InRange(model.StatusChangedOnUtc!.Value, before, after);
            Assert.Equal(DateTimeKind.Utc, model.StatusChangedOnUtc.Value.Kind);
        }
    }

    /// <summary>Supplies invalid audit actors for each state-changing command.</summary>
    public static IEnumerable<object?[]> InvalidActors()
    {
        foreach (var operation in new[] { "activate", "deactivate", "team-off" })
        foreach (var actor in new[] { null, " ", "operator\nforged", new string('a', 129) })
            yield return [operation, actor];
    }

    [Theory]
    [MemberData(nameof(InvalidActors))]
    public async Task InvalidActorIsRejectedByValidatorAndDirectHandlerBeforeRepositoryEffects(string operation, string? actor)
    {
        var id = Id.New();
        var teams = Substitute.For<ITeamRepository>();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var valid = operation switch
        {
            "activate" => new CPDesign.ActivateOrchestrationDefinitionCommandValidator().Validate(new CPDesign.ActivateOrchestrationDefinitionCommand(id.ToString(), actor!)).IsValid,
            "deactivate" => new CPDesign.DeactivateOrchestrationDefinitionCommandValidator().Validate(new CPDesign.DeactivateOrchestrationDefinitionCommand(id.ToString(), actor!)).IsValid,
            _ => new CPSecurity.SetTeamIsActiveCommandValidator().Validate(new CPSecurity.SetTeamIsActiveCommand(id.ToString(), false, actor!)).IsValid
        };
        Assert.False(valid);
        await Assert.ThrowsAsync<ArgumentException>(() => Execute(operation, id, actor!, teams, definitions));
        Assert.Empty(teams.ReceivedCalls());
        Assert.Empty(definitions.ReceivedCalls());
    }

    [Theory]
    [InlineData("activate")]
    [InlineData("deactivate")]
    [InlineData("team-off")]
    public async Task AuditedProviderFailureIsNotRetriedAsALegacyWrite(string operation)
    {
        var id = Id.New();
        var teams = Substitute.For<ITeamRepository>();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        teams.SetIsActive(id, Arg.Any<bool>(), Arg.Any<StatusChangeAudit>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotSupportedException("Unsupported audited provider")));
        definitions.SetIsActive(id, Arg.Any<bool>(), Arg.Any<StatusChangeAudit>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotSupportedException("Unsupported audited provider")));
        await Assert.ThrowsAsync<NotSupportedException>(() => Execute(operation, id, "operator", teams, definitions));
        await teams.DidNotReceive().SetIsActive(Arg.Any<Id>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await definitions.DidNotReceive().SetIsActive(Arg.Any<Id>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    private static async Task Execute(string operation, Id id, string actor, ITeamRepository teams, IOrchestrationDefinitionRepository definitions)
    {
        if (operation == "activate")
            await new CPDesign.ActivateOrchestrationDefinitionCommandHandler(definitions).Handle(new(id.ToString(), actor), default);
        else if (operation == "deactivate")
            await new CPDesign.DeactivateOrchestrationDefinitionCommandHandler(definitions).Handle(new(id.ToString(), actor), default);
        else
            await new CPSecurity.SetTeamIsActiveCommandHandler(teams).Handle(new(id.ToString(), operation == "team-on", actor), default);
    }
}
