using System.Data.Common;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Enums;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using Sieve.Services;

namespace Krackend.Sagas.Orchestrations.Tests.Storage;

/// <summary>Verifies relational atomicity of explicit pull availability and initiating actor attempts.</summary>
public sealed class PullAvailabilityAuditTests
{
    private static readonly DateTime Started = new(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RepeatedOperatorsCommitTogetherAndPreserveFirstAvailabilityAndProvenance()
    {
        await using var fixture = await Fixture.Create();
        await using var db = fixture.Open();
        var repository = new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>());
        var first = await repository.MakeAvailableForPull(fixture.TargetId, fixture.Attempt("first"));
        var secondAttempt = fixture.Attempt("second");
        secondAttempt.StartedAtUtc = Started.AddMinutes(1);
        secondAttempt.FinishedAtUtc = Started.AddMinutes(2);
        var second = await repository.MakeAvailableForPull(fixture.TargetId, secondAttempt);
        Assert.Equal(first.AvailableAtUtc, second.AvailableAtUtc);
        Assert.Equal(ReleaseTargetStatus.AvailableForPull, second.Status);
        Assert.Equal(fixture.ArtifactId, second.ArtifactId);
        Assert.Equal(fixture.ReleaseId, second.ReleaseId);
        Assert.Equal(["first", "second"], (await repository.GetAttempts(fixture.TargetId)).OrderBy(row => row.StartedAtUtc).Select(row => row.InitiatedBy));
        Assert.Equal("creator", (await db.Releases.AsNoTracking().SingleAsync()).RequestedBy);
        var artifact = await db.Artifacts.AsNoTracking().SingleAsync();
        Assert.False(artifact.IsPublished);
        Assert.Equal("{\"original\":true}", artifact.Payload);
        Assert.Equal("original-checksum", artifact.Checksum);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FailedAttemptInsertRollsBackTargetEvenWhenCallerCommitsOuterTransaction(bool previouslyAvailable, bool outerTransaction)
    {
        await using var fixture = await Fixture.Create(previouslyAvailable);
        await using var db = fixture.Open();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_attempt BEFORE INSERT ON ReleaseAttempts BEGIN SELECT RAISE(ABORT, 'injected attempt insert failure'); END;");
        await using var outer = outerTransaction ? await db.Database.BeginTransactionAsync() : null;
        var repository = new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>());
        await Assert.ThrowsAsync<DbUpdateException>(() => repository.MakeAvailableForPull(fixture.TargetId, fixture.Attempt("operator")));
        Assert.DoesNotContain(db.ChangeTracker.Entries<ReleaseAttemptEntity>(), entry => entry.State == EntityState.Added);
        await db.SaveChangesAsync();
        if (outer is not null) await outer.CommitAsync();
        await fixture.AssertUnchanged(previouslyAvailable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterExecutedTargetUpdateRollsBackWithoutAnOrphanAttempt(bool outerTransaction)
    {
        await using var fixture = await Fixture.Create();
        using var cancellation = new CancellationTokenSource();
        var interruption = new CancelAfterTargetUpdate(cancellation);
        await using var db = fixture.Open(interruption);
        await using var outer = outerTransaction ? await db.Database.BeginTransactionAsync() : null;
        var repository = new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.MakeAvailableForPull(fixture.TargetId, fixture.Attempt("operator"), cancellation.Token));
        Assert.True(interruption.Updated);
        await db.SaveChangesAsync();
        if (outer is not null) await outer.CommitAsync();
        await fixture.AssertUnchanged(false);
    }

    [Fact]
    public async Task AlreadyActivatedTargetCannotBeMadeAvailableAgain()
    {
        await using var fixture = await Fixture.Create();
        await using var db = fixture.Open();
        await db.ReleaseTargets.ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, ReleaseTargetStatus.Activated));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>())
            .MakeAvailableForPull(fixture.TargetId, fixture.Attempt("operator")));
        Assert.Equal(ReleaseTargetStatus.Activated, (await db.ReleaseTargets.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(await db.ReleaseAttempts.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task NonrelationalProviderRejectsBeforeAddingOrChangingAnyRows()
    {
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new ControlPlaneDbContext(options);
        var targetId = Id.New();
        var attempt = new ReleaseAttempt { Id = Id.New(), ReleaseTargetId = targetId, Action = "MakeAvailableForPull", InitiatedBy = "operator", StartedAtUtc = Started, FinishedAtUtc = Started, Succeeded = true };
        await Assert.ThrowsAsync<NotSupportedException>(() => new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>())
            .MakeAvailableForPull(targetId, attempt));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Empty(await db.ReleaseTargets.ToArrayAsync());
        Assert.Empty(await db.ReleaseAttempts.ToArrayAsync());
    }

    [Fact]
    public async Task PendingTrackedChangesAreRejectedBeforeTheAtomicOperation()
    {
        await using var fixture = await Fixture.Create();
        await using var db = fixture.Open();
        var tracked = await db.ReleaseTargets.SingleAsync();
        tracked.CorrelationId = "pending-other-operation";
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReleaseTargetRepository(db, Substitute.For<ISieveProcessor>())
            .MakeAvailableForPull(fixture.TargetId, fixture.Attempt("operator")));
        await fixture.AssertUnchanged(false);
    }

    private sealed class CancelAfterTargetUpdate(CancellationTokenSource cancellation) : DbCommandInterceptor
    {
        public bool Updated { get; private set; }
        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"ReleaseTargets\"", StringComparison.Ordinal))
            {
                Updated = true;
                cancellation.Cancel();
            }
            return new ValueTask<int>(result);
        }
    }

    [Fact]
    public async Task DefaultCustomProviderContractDoesNotInvokeLegacyWrites()
    {
        var legacy = new LegacyRepository();
        IReleaseTargetRepository repository = legacy;
        var targetId = Id.New();
        await Assert.ThrowsAsync<NotSupportedException>(() => repository.MakeAvailableForPull(targetId, new ReleaseAttempt
        {
            Id = Id.New(), ReleaseTargetId = targetId, Action = "MakeAvailableForPull", InitiatedBy = "operator",
            StartedAtUtc = Started, FinishedAtUtc = Started, Succeeded = true
        }));
        Assert.Equal(0, legacy.Writes);
    }

    private sealed class LegacyRepository : IReleaseTargetRepository
    {
        public int Writes { get; private set; }
        public Task Create(ReleaseTarget target, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task Update(ReleaseTarget target, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task AddAttempt(ReleaseAttempt attempt, CancellationToken cancellationToken = default) { Writes++; return Task.CompletedTask; }
        public Task<ReleaseTarget> GetById(Id id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReleaseTarget> GetByArtifactAndRuntimeNode(Id artifactId, Id nodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<ReleaseAttempt>> GetAttempts(Id id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<ReleaseTarget>> GetPendingForRuntimeNode(Id id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ReleaseTarget>> GetAll(PagedSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Fixture(SqliteConnection connection) : IAsyncDisposable
    {
        public Id TargetId { get; } = Id.New();
        public Id ArtifactId { get; } = Id.New();
        public Id ReleaseId { get; } = Id.New();
        public ControlPlaneDbContext Open(IInterceptor? interceptor = null)
        {
            var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection);
            if (interceptor is not null) options.AddInterceptors(interceptor);
            return new ControlPlaneDbContext(options.Options);
        }
        public ReleaseAttempt Attempt(string actor) => new()
        {
            Id = Id.New(), ReleaseTargetId = TargetId, Action = "MakeAvailableForPull", InitiatedBy = actor,
            StartedAtUtc = Started, FinishedAtUtc = Started.AddSeconds(1), Succeeded = true
        };
        public static async Task<Fixture> Create(bool previouslyAvailable = false)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var fixture = new Fixture(connection);
            await using var db = fixture.Open();
            await db.Database.EnsureCreatedAsync();
            var artifact = new ArtifactEntity
            {
                Id = fixture.ArtifactId, OrchestrationDefinitionId = "definition", OrchestrationVersionId = "version",
                OrchestrationDisplayName = "Definition", VersionNumber = "1.0", ArtifactType = "snapshot", SchemaVersion = "1",
                Payload = "{\"original\":true}", Checksum = "original-checksum", SourceEvent = "created", SourceVersion = "1", CreatedAtUtc = Started.AddDays(-1)
            };
            db.ReleaseTargets.Add(new ReleaseTargetEntity
            {
                Id = fixture.TargetId, Artifact = artifact, Release = new ReleaseEntity
                {
                    Id = fixture.ReleaseId, Artifact = artifact, OrchestrationDefinitionId = "definition", RequestedBy = "creator",
                    Strategy = "pull", Status = ReleaseStatus.Draft, CreatedAtUtc = Started.AddDays(-1)
                },
                RuntimeNode = new RuntimeNodeEntity
                {
                    Id = Id.New(), Name = "Runtime", Code = "runtime", DistributionMode = DistributionMode.RuntimeFetchesFromDesign,
                    Environment = new DistributionEnvironmentEntity { Id = Id.New(), Name = "Dev", Code = "dev", CreatedAtUtc = Started }
                },
                Status = ReleaseTargetStatus.Pending, AssignedAtUtc = Started.AddDays(-1),
                AvailableAtUtc = previouslyAvailable ? Started.AddHours(-1) : null, CorrelationId = "original"
            });
            await db.SaveChangesAsync();
            return fixture;
        }
        public async Task AssertUnchanged(bool previouslyAvailable)
        {
            await using var fresh = Open();
            var target = await fresh.ReleaseTargets.AsNoTracking().SingleAsync();
            Assert.Equal(ReleaseTargetStatus.Pending, target.Status);
            Assert.Equal(previouslyAvailable ? Started.AddHours(-1) : (DateTime?)null, target.AvailableAtUtc);
            Assert.Equal("original", target.CorrelationId);
            Assert.Equal(ReleaseId, target.ReleaseId);
            Assert.Equal(ArtifactId, target.ArtifactId);
            Assert.Empty(await fresh.ReleaseAttempts.AsNoTracking().ToArrayAsync());
        }
        public ValueTask DisposeAsync() => connection.DisposeAsync();
    }
}
