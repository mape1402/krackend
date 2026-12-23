namespace Krackend.Sagas.Orchestrations.Tests.Storage;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

public sealed class TeamCatalogTests
{
    [Fact]
    public async Task MemberSearchFiltersAndPagesWithinTheSelectedTeam()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var teams = new TeamRepository(context);
        var members = new TeamMemberRepository(context);
        var teamId = Id.New();
        var otherTeamId = Id.New();
        await teams.Upsert(new Team { Id = teamId, Key = "selected", DisplayName = "Selected", IsActive = true });
        await teams.Upsert(new Team { Id = otherTeamId, Key = "other", DisplayName = "Other", IsActive = true });
        for (var i = 0; i < 5; i++)
            await members.Add(new TeamMember { Id = Id.New(), TeamId = teamId, ExternalUserId = $"user-{i}", DisplayName = $"Member {i}" });
        await members.Add(new TeamMember { Id = Id.New(), TeamId = otherTeamId, ExternalUserId = "user-other", DisplayName = "Member other" });

        var result = await new SearchTeamMembersQueryHandler(members).Handle(new SearchTeamMembersQuery(teamId.ToString(), 2, 2, " Member "), default);
        Assert.Equal(5, result.TotalRows);
        Assert.Equal(new[] { "user-2", "user-3" }, result.Rows.Select(x => x.ExternalUserId));
        Assert.All(result.Rows, member => Assert.Equal("ExternalUnverified", member.IdentityStatus));
        Assert.All(result.Rows, member => Assert.Equal("External / unverified", member.IdentityStatusLabel));
        Assert.Equal("user-4", Assert.Single((await members.Search(teamId, 1, 25, "user-4")).Rows).ExternalUserId);
        Assert.Empty((await members.Search(teamId, 1, 25, "absent")).Rows);
    }

    [Fact]
    public async Task ActiveSuggestionsUsePagedSearchAndBatchedMemberCounts()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var teams = new TeamRepository(context);
        var members = new TeamMemberRepository(context);
        var activeId = Id.New();
        await teams.Upsert(new Team { Id = Id.New(), Key = "a", DisplayName = "Sale inactive", IsActive = false });
        await teams.Upsert(new Team { Id = activeId, Key = "b", DisplayName = "Sale active", IsActive = true });
        await members.Add(new TeamMember { Id = Id.New(), TeamId = activeId, ExternalUserId = "user" });

        var handler = new GetTeamsQueryHandler(teams, members);
        var result = await handler.Handle(new GetTeamsQuery(new ApplicationPagedSettings { PageNumber = 1, PageSize = 1 }, "Sale", ActiveOnly: true), default);
        Assert.Equal(1, result.TotalRows);
        Assert.Equal(1, Assert.Single(result.Rows).MemberCount);
        Assert.Equal("b", result.Rows.Single().Key);
    }

    [Theory]
    [InlineData("key", false)]
    [InlineData("key", true)]
    [InlineData("status", false)]
    [InlineData("status", true)]
    [InlineData("displayName", false)]
    [InlineData("displayName", true)]
    public async Task CatalogQueriesAndCountsInRelationalStorage(string sort, bool descending)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var teams = new TeamRepository(context);
        var members = new TeamMemberRepository(context);
        for (var i = 0; i < 3; i++)
        {
            var id = Id.New();
            await teams.Upsert(new Team { Id = id, Key = $"team.{i}", DisplayName = $"Sales {i}", Description = "Sample", IsActive = i != 1 });
            await members.Add(new TeamMember { Id = Id.New(), TeamId = id, ExternalUserId = $"user.{i}" });
        }

        var handler = new GetTeamsQueryHandler(teams, members);
        var result = await handler.Handle(new GetTeamsQuery(new ApplicationPagedSettings { PageNumber = 2, PageSize = 2 }, "Sales", true, sort, descending), default);

        Assert.Equal(3, result.TotalRows);
        Assert.Equal(1, Assert.Single(result.Rows).MemberCount);
        Assert.Empty((await teams.Search(1, 25, "absent", sort, descending)).Rows);
        Assert.Equal(3, (await teams.Search(1, 25, "Sample", sort, descending)).TotalRows);
        Assert.Empty(await members.CountByTeams([]));
    }
}
