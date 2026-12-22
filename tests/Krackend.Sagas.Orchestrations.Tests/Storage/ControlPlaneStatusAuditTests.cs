using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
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

/// <summary>Verifies durable status attribution and protection from stale ordinary edits.</summary>
public sealed class ControlPlaneStatusAuditTests
{
    private static readonly DateTime FirstChange = new(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StatusAndEachActorsAttributionRoundTripAcrossScopes(bool team)
    {
        await using var fixture = await Fixture.Create();
        await fixture.Set(team, false, new StatusChangeAudit("first-operator", FirstChange));
        var first = await fixture.Read(team);
        Assert.False(first.Active);
        Assert.Equal("first-operator", first.Actor);
        Assert.Equal(FirstChange, first.Time);
        Assert.Equal(DateTimeKind.Utc, first.Time!.Value.Kind);

        await fixture.Set(team, true, new StatusChangeAudit("second-operator", FirstChange.AddMinutes(1)));
        var second = await fixture.Read(team);
        Assert.True(second.Active);
        Assert.Equal("second-operator", second.Actor);
        Assert.Equal(FirstChange.AddMinutes(1), second.Time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SameStatusDoesNotReplaceTheOriginalTransitionActor(bool team)
    {
        await using var fixture = await Fixture.Create();
        await fixture.Set(team, false, new StatusChangeAudit("first-operator", FirstChange));
        await fixture.Set(team, false, new StatusChangeAudit("second-operator", FirstChange.AddMinutes(1)));
        var actual = await fixture.Read(team);
        Assert.Equal("first-operator", actual.Actor);
        Assert.Equal(FirstChange, actual.Time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleDtoAndTrackedEntityCannotRevertAConcurrentStatusTransition(bool team)
    {
        await using var fixture = await Fixture.Create();
        using var editor = fixture.Provider.CreateScope();
        var db = editor.ServiceProvider.GetRequiredService<ControlPlaneDbContext>();
        if (team)
        {
            var repository = editor.ServiceProvider.GetRequiredService<ITeamRepository>();
            var stale = await repository.GetById(fixture.TeamId);
            await db.Teams.SingleAsync(row => row.Id == fixture.TeamId);
            await fixture.Set(true, false, new StatusChangeAudit("status-operator", FirstChange));
            stale.DisplayName = "Edited name";
            await repository.Upsert(stale);
        }
        else
        {
            var repository = editor.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>();
            var stale = await repository.GetById(fixture.DefinitionId);
            await db.OrchestrationDefinitions.SingleAsync(row => row.Id == fixture.DefinitionId);
            await fixture.Set(false, false, new StatusChangeAudit("status-operator", FirstChange));
            stale.Name = "Edited name";
            stale.UpdatedBy = "editor";
            await repository.Update(stale);
        }
        var actual = await fixture.Read(team);
        Assert.Equal("Edited name", actual.Name);
        Assert.False(actual.Active);
        Assert.Equal("status-operator", actual.Actor);
        Assert.Equal(FirstChange, actual.Time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyStatusTransitionDoesNotMisattributeThePreviousOperator(bool team)
    {
        await using var fixture = await Fixture.Create();
        await fixture.Set(team, false, new StatusChangeAudit("first-operator", FirstChange));
        await fixture.Set(team, true, null);
        var actual = await fixture.Read(team);
        Assert.True(actual.Active);
        Assert.Null(actual.Actor);
        Assert.NotNull(actual.Time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NonrelationalProviderIsDeniedBeforeChangingStatus(bool team)
    {
        await using var fixture = await Fixture.Create(relational: false);
        await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Set(team, false, new StatusChangeAudit("operator", FirstChange)));
        var actual = await fixture.Read(team);
        Assert.True(actual.Active);
        Assert.Null(actual.Actor);
        Assert.Null(actual.Time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SequentialAuditedAndLegacyWritesUseCurrentDatabaseStateDespiteTrackedRows(bool team)
    {
        await using var fixture = await Fixture.Create();
        using var scope = fixture.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>();
        if (team)
        {
            await db.Teams.SingleAsync(row => row.Id == fixture.TeamId);
            var repository = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
            await repository.SetIsActive(fixture.TeamId, false, new StatusChangeAudit("operator", FirstChange));
            await repository.SetIsActive(fixture.TeamId, true);
        }
        else
        {
            await db.OrchestrationDefinitions.SingleAsync(row => row.Id == fixture.DefinitionId);
            var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>();
            await repository.SetIsActive(fixture.DefinitionId, false, new StatusChangeAudit("operator", FirstChange));
            await repository.SetIsActive(fixture.DefinitionId, true);
        }
        var actual = await fixture.Read(team);
        Assert.True(actual.Active);
        Assert.Null(actual.Actor);
    }

    private sealed record Snapshot(bool Active, string? Actor, DateTime? Time, string Name);

    [Fact]
    public async Task DefaultTeamProviderContractDoesNotFallBackToAnUnauditedWrite()
    {
        var legacy = new LegacyTeamRepository();
        ITeamRepository repository = legacy;
        await Assert.ThrowsAsync<NotSupportedException>(() => repository.SetIsActive(Id.New(), false, new StatusChangeAudit("operator", FirstChange)));
        Assert.Equal(0, legacy.Writes);
    }

    [Fact]
    public async Task DefaultDefinitionProviderContractDoesNotFallBackToAnUnauditedWrite()
    {
        var legacy = new LegacyDefinitionRepository();
        IOrchestrationDefinitionRepository repository = legacy;
        await Assert.ThrowsAsync<NotSupportedException>(() => repository.SetIsActive(Id.New(), false, new StatusChangeAudit("operator", FirstChange)));
        Assert.Equal(0, legacy.Writes);
    }

    private sealed class LegacyTeamRepository : ITeamRepository
    {
        public int Writes { get; private set; }
        public Task SetIsActive(Id id, bool active, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task Upsert(Team team, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Team> GetById(Id id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Team> GetByKey(string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage.PagedResult<Team>> GetAll(int pageNumber, int pageSize, string searchText = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class LegacyDefinitionRepository : IOrchestrationDefinitionRepository
    {
        public int Writes { get; private set; }
        public Task SetIsActive(Id id, bool active, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task Create(OrchestrationDefinition definition, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task Update(OrchestrationDefinition definition, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OrchestrationDefinition> GetById(Id id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage.PagedResult<OrchestrationDefinition>> GetAll(PagedSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Fixture(ServiceProvider provider, SqliteConnection? connection) : IAsyncDisposable
    {
        public ServiceProvider Provider { get; } = provider;
        public Id TeamId { get; } = Id.New();
        public Id DefinitionId { get; } = Id.New();

        public static async Task<Fixture> Create(bool relational = true)
        {
            var connection = relational ? new SqliteConnection("Data Source=:memory:") : null;
            if (connection is not null) await connection.OpenAsync();
            var services = new ServiceCollection();
            services.AddOptions();
            services.Configure<Sieve.Models.SieveOptions>(_ => { });
            var inMemoryDatabase = $"status-audit-{Guid.NewGuid():N}";
            services.AddOrchestratorControlPlaneStorageEntityFramework(options =>
            {
                if (connection is not null) options.UseSqlite(connection);
                else options.UseInMemoryDatabase(inMemoryDatabase);
            });
            var fixture = new Fixture(services.BuildServiceProvider(), connection);
            using var scope = fixture.Provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().Upsert(new Team
            { Id = fixture.TeamId, Key = "team", DisplayName = "Initial name", IsActive = true });
            await scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>().Create(new OrchestrationDefinition
            { Id = fixture.DefinitionId, Key = "definition", Name = "Initial name", CreatedBy = "creator", IsActive = true });
            return fixture;
        }

        public async Task Set(bool team, bool active, StatusChangeAudit? audit)
        {
            using var scope = Provider.CreateScope();
            if (team)
            {
                var repository = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
                if (audit is null) await repository.SetIsActive(TeamId, active);
                else await repository.SetIsActive(TeamId, active, audit);
            }
            else
            {
                var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>();
                if (audit is null) await repository.SetIsActive(DefinitionId, active);
                else await repository.SetIsActive(DefinitionId, active, audit);
            }
        }

        public async Task<Snapshot> Read(bool team)
        {
            using var scope = Provider.CreateScope();
            if (team)
            {
                var value = await scope.ServiceProvider.GetRequiredService<ITeamRepository>().GetById(TeamId);
                return new(value.IsActive, value.StatusChangedBy, value.StatusChangedOnUtc, value.DisplayName);
            }
            var definition = await scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>().GetById(DefinitionId);
            return new(definition.IsActive, definition.StatusChangedBy, definition.StatusChangedOnUtc, definition.Name);
        }

        public async ValueTask DisposeAsync()
        {
            await Provider.DisposeAsync();
            if (connection is not null) await connection.DisposeAsync();
        }
    }
}
