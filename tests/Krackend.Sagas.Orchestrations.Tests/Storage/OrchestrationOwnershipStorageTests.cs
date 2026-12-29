using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Tests.Storage;

/// <summary>Checks owner filtering before relational count and pagination.</summary>
public sealed class OrchestrationOwnershipStorageTests
{
    [Fact]
    public async Task SearchCountsOnlyOwnedTeamsBeforePaging()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        var members = scope.ServiceProvider.GetRequiredService<ITeamMemberRepository>();
        var definitions = scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>();
        var ownedA = Id.New();
        var ownedB = Id.New();
        var other = Id.New();
        foreach (var (id, key) in new[] { (ownedA, "a"), (ownedB, "b"), (other, "other") })
            await teams.Upsert(new Team { Id = id, Key = key, DisplayName = key, IsActive = true });
        await members.Add(new TeamMember { Id = Id.New(), TeamId = ownedA, ExternalUserId = "owner" });
        await members.Add(new TeamMember { Id = Id.New(), TeamId = ownedB, ExternalUserId = "owner" });
        await members.Add(new TeamMember { Id = Id.New(), TeamId = other, ExternalUserId = "nonowner" });
        foreach (var (id, key) in new[] { (ownedA, "shared-a"), (other, "shared-hidden"), (ownedB, "shared-b") })
            await definitions.Create(new OrchestrationDefinition
            {
                Id = Id.New(), Key = key, Name = key, CreatedBy = "creator", OwnerTeamId = id
            });

        var ownerTeams = await members.GetTeamIdsByExternalUserId("owner");
        var settings = new PagedSettings(1, 1, [], [new QuerySort("key", false)]);
        var first = await definitions.SearchVisible(settings, "shared", ownerTeams);
        var second = await definitions.SearchVisible(settings with { PageNumber = 2 }, "shared", ownerTeams);

        Assert.Equal(2, first.TotalRows);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal("shared-a", Assert.Single(first.Rows).Key);
        Assert.Equal("shared-b", Assert.Single(second.Rows).Key);
        Assert.Empty((await definitions.SearchVisible(settings, "hidden", ownerTeams)).Rows);
    }
}
