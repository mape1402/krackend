namespace Krackend.Sagas.Orchestrations.Tests.Storage;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

public sealed class OrchestrationVersionReviewCatalogTests
{
    [Fact]
    public async Task VisibleOwnerTeamsFilterReviewsBeforeSearchCountAndPaging()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var teamA = Id.New();
        var teamB = Id.New();
        var versionA = Id.New();
        var versionB = Id.New();
        var definitionA = Id.New();
        var definitionB = Id.New();
        context.Set<TeamEntity>().AddRange(
            new TeamEntity { Id = teamA, Key = "team-a", DisplayName = "Team A", Description = "A", IsActive = true },
            new TeamEntity { Id = teamB, Key = "team-b", DisplayName = "Team B", Description = "B", IsActive = true });
        await context.SaveChangesAsync();
        context.Set<OrchestrationDefinitionEntity>().AddRange(
            new OrchestrationDefinitionEntity { Id = definitionA, Key = "sales", Name = "Sales",
                Domain = "sales", OwnerTeam = "team-a", OwnerTeamId = teamA, CreatedBy = "test" },
            new OrchestrationDefinitionEntity { Id = definitionB, Key = "finance", Name = "Finance",
                Domain = "finance", OwnerTeam = "team-b", OwnerTeamId = teamB, CreatedBy = "test" });
        context.Set<OrchestrationVersionEntity>().AddRange(
            new OrchestrationVersionEntity { Id = versionA, OrchestrationDefinitionId = definitionA,
                Version = "1.0.0", DraftSlot = "closed:a", Checksum = "a", CreatedBy = "test" },
            new OrchestrationVersionEntity { Id = versionB, OrchestrationDefinitionId = definitionB,
                Version = "1.0.0", DraftSlot = "closed:b", Checksum = "b", CreatedBy = "test" });
        await context.SaveChangesAsync();
        var repository = new OrchestrationVersionReviewRepository(context);
        foreach (var version in new[] { versionA, versionA, versionA, versionB, versionB })
        {
            await repository.Create(new OrchestrationVersionReview
            {
                Id = Id.New(), OrchestrationVersionId = version,
                Operation = OrchestrationVersionReviewOperation.Deploy,
                ExpectedChecksum = "checksum", RequestedBy = "tester", RequestedOnUtc = DateTime.UtcNow,
                ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Applied
            });
        }

        var first = await repository.SearchVisible(new PagedSettings(1, 2, [], []), "", "requested", true, [teamA]);
        var second = await repository.SearchVisible(new PagedSettings(2, 2, [], []), "", "requested", true, [teamA]);
        var empty = await repository.SearchVisible(new PagedSettings(1, 2, [], []), "", "requested", true, []);
        var hiddenSearch = await repository.SearchVisible(new PagedSettings(1, 2, [], []), "Finance", "requested", true, [teamA]);
        var bypass = await repository.Search(new PagedSettings(1, 10, [], []), "", "requested", true);

        Assert.Equal(3, first.TotalRows);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(2, first.Rows.Count());
        Assert.Single(second.Rows);
        Assert.Equal(0, empty.TotalRows);
        Assert.Empty(empty.Rows);
        Assert.Equal(0, hiddenSearch.TotalRows);
        Assert.Equal(5, bypass.TotalRows);
    }

    [Theory]
    [InlineData("operation", false)]
    [InlineData("operation", true)]
    [InlineData("orchestration", false)]
    [InlineData("orchestration", true)]
    [InlineData("version", false)]
    [InlineData("version", true)]
    [InlineData("approval", false)]
    [InlineData("approval", true)]
    [InlineData("application", false)]
    [InlineData("application", true)]
    [InlineData("requested", false)]
    [InlineData("requested", true)]
    public async Task SearchUsesRelationalFilteringAndPaging(string sort, bool descending)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var definitionId = Id.New();
        var versionId = Id.New();
        context.Set<OrchestrationDefinitionEntity>().Add(new OrchestrationDefinitionEntity
        {
            Id = definitionId, Key = "sales_order", Name = "Sales order", Domain = "sales", OwnerTeam = "team", CreatedBy = "test"
        });
        context.Set<OrchestrationVersionEntity>().Add(new OrchestrationVersionEntity
        {
            Id = versionId, OrchestrationDefinitionId = definitionId, Version = "1.2.3", DraftSlot = "closed:test",
            Checksum = "checksum", CreatedBy = "test"
        });
        var repository = new OrchestrationVersionReviewRepository(context);
        for (var i = 0; i < 3; i++)
            await repository.Create(new OrchestrationVersionReview
            {
                Id = Id.New(), OrchestrationVersionId = versionId, Operation = OrchestrationVersionReviewOperation.Deploy,
                ExpectedChecksum = "checksum", RequestedBy = "tester", RequestedOnUtc = DateTime.UtcNow.AddMinutes(-i),
                ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Applied
            });

        var result = await repository.Search(new PagedSettings(2, 2, [], []), "Sales", sort, descending);

        Assert.Equal(3, result.TotalRows);
        Assert.Single(result.Rows);
        Assert.Equal(2, result.PageNumber);
        Assert.Empty((await repository.Search(null, "not-present", sort, descending)).Rows);
        Assert.Equal(3, (await repository.Search(null, "Pending", sort, descending)).TotalRows);
    }
}
