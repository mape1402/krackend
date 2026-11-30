using CrowCast.Diagnostics;
using CrowCast.Events;
using CrowCast.Membership;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Reactive;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

/// <summary>
/// Coalesces local transition bursts into lightweight cross-replica invalidations.
/// Durable state remains the source of truth and remote replicas reconcile on demand.
/// </summary>
internal sealed class CrowCastRuntimeFanout(
    global::CrowCast.ICrowCast crowCast,
    ICrowCastDiagnostics diagnostics,
    IOptions<CrowCastRuntimeGossipOptions> options,
    TimeProvider clock,
    ILogger<CrowCastRuntimeFanout> logger) : BackgroundService,
    IRuntimeReactiveFanout,
    IRuntimeStatisticsFanout,
    IRuntimeReactiveFanoutHealth,
    IRuntimeReplicaDiagnostics,
    ICrowCastEventHandler<CrowCastMemberChanged>,
    ICrowCastEventHandler<CrowCastCoordinatorChanged>
{
    private readonly SemaphoreSlim _signal = new(0);
    private int _viewPending;
    private int _statisticsPending;
    private int _resyncPending;
    private int _lastSynchronized;
    private long _coalescedViewEvents;
    private long _coalescedStatisticsEvents;
    private long _receivedInvalidations;
    private long _publicationFailures;

    public event Action<RuntimeReactiveEvent>? Received;
    public event Action? ResyncRequired;
    public event Action? Updated;
    public event Action<bool>? SynchronizationChanged;

    public bool IsSynchronized => crowCast.Members.Any(member =>
        member.Identity == crowCast.LocalNode && member.Status == CrowCastMemberStatus.Alive);

    public RuntimeReplicaProviderSnapshot Current
    {
        get
        {
            var snapshot = diagnostics.GetSnapshot();
            var members = crowCast.Members.Select(member => new RuntimeReplicaMemberSnapshot(
                member.Identity.ToString(),
                Value(member.Metadata, "krackend.replica.id"),
                Value(member.Metadata, "krackend.replica.boot-id"),
                Map(member.Status),
                member.FirstSeenAtUtc.UtcDateTime,
                member.LastChangedAtUtc.UtcDateTime,
                member.Endpoint,
                member.Metadata)).ToArray();
            return new RuntimeReplicaProviderSnapshot(
                "CrowCast",
                true,
                IsSynchronized,
                RuntimeReplicaProviderCapabilities.Fanout |
                RuntimeReplicaProviderCapabilities.Resynchronization |
                RuntimeReplicaProviderCapabilities.Membership |
                RuntimeReplicaProviderCapabilities.Topology |
                RuntimeReplicaProviderCapabilities.Coordinator,
                crowCast.LocalNode.ToString(),
                crowCast.Coordinator?.ToString(),
                clock.GetUtcNow().UtcDateTime,
                members,
                new Dictionary<string, long>(StringComparer.Ordinal)
                {
                    ["published"] = snapshot.MessagesPublished,
                    ["received"] = snapshot.MessagesReceived,
                    ["duplicates"] = snapshot.DuplicateMessages,
                    ["expired"] = snapshot.ExpiredMessages,
                    ["rejected"] = snapshot.RejectedMessages,
                    ["membershipChanges"] = snapshot.MembershipChanges,
                    ["coalescedViewEvents"] = Interlocked.Read(ref _coalescedViewEvents),
                    ["coalescedStatisticsEvents"] = Interlocked.Read(ref _coalescedStatisticsEvents),
                    ["receivedInvalidations"] = Interlocked.Read(ref _receivedInvalidations),
                    ["publicationFailures"] = Interlocked.Read(ref _publicationFailures)
                },
                IsSynchronized
                    ? "CrowCast membership and coalesced invalidation fanout are active."
                    : "The local CrowCast member is not alive yet.");
        }
    }

    public Task PublishAsync(RuntimeReactiveEvent eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        cancellationToken.ThrowIfCancellationRequested();
        Queue(ref _viewPending, ref _coalescedViewEvents);
        return Task.CompletedTask;
    }

    public Task PublishStatisticsUpdatedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Queue(ref _statisticsPending, ref _coalescedStatisticsEvents);
        return Task.CompletedTask;
    }

    public Task PublishResyncAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Queue(ref _resyncPending);
        return Task.CompletedTask;
    }

    public ValueTask HandleAsync(CrowCastMemberChanged @event, CancellationToken cancellationToken)
    {
        UpdateSynchronization();
        if (@event.Current.Identity != crowCast.LocalNode)
            RaiseResync();
        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(CrowCastCoordinatorChanged @event, CancellationToken cancellationToken)
    {
        RaiseResync();
        return ValueTask.CompletedTask;
    }

    internal void ReceiveViewInvalidation()
    {
        Interlocked.Increment(ref _receivedInvalidations);
        RaiseResync();
    }

    internal void ReceiveStatisticsInvalidation()
    {
        Interlocked.Increment(ref _receivedInvalidations);
        try { Updated?.Invoke(); }
        catch (Exception exception) { logger.LogWarning(exception, "CrowCast statistics invalidation handler failed."); }
    }

    internal void ReceiveResyncRequest()
    {
        Interlocked.Increment(ref _receivedInvalidations);
        RaiseResync();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        UpdateSynchronization();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(stoppingToken);
                await Task.Delay(
                    TimeSpan.FromMilliseconds(Math.Clamp(options.Value.InvalidationCoalesceMilliseconds, 5, 5_000)),
                    clock,
                    stoppingToken);
                var view = Interlocked.Exchange(ref _viewPending, 0) == 1;
                var statistics = Interlocked.Exchange(ref _statisticsPending, 0) == 1;
                var resync = Interlocked.Exchange(ref _resyncPending, 0) == 1;
                var now = clock.GetUtcNow().UtcDateTime;
                if (view)
                    await crowCast.PublishToAllAsync(new RuntimeViewInvalidated(now), stoppingToken);
                if (statistics)
                    await crowCast.PublishToAllAsync(new RuntimeStatisticsInvalidated(now), stoppingToken);
                if (resync)
                    await crowCast.PublishToAllAsync(new RuntimeResyncRequested(now), stoppingToken);
                UpdateSynchronization();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref _publicationFailures);
                logger.LogWarning(exception, "CrowCast runtime invalidation could not be published; durable state remains authoritative.");
                await Task.Delay(TimeSpan.FromSeconds(1), clock, stoppingToken);
            }
        }
    }

    private void Queue(ref int pending, ref long coalesced)
    {
        if (Interlocked.Exchange(ref pending, 1) == 1)
        {
            Interlocked.Increment(ref coalesced);
            return;
        }
        _signal.Release();
    }

    private void Queue(ref int pending)
    {
        if (Interlocked.Exchange(ref pending, 1) == 0) _signal.Release();
    }

    private void RaiseResync()
    {
        try { ResyncRequired?.Invoke(); }
        catch (Exception exception) { logger.LogWarning(exception, "CrowCast runtime resynchronization handler failed."); }
    }

    private void UpdateSynchronization()
    {
        var current = IsSynchronized ? 1 : 0;
        if (Interlocked.Exchange(ref _lastSynchronized, current) == current) return;
        try { SynchronizationChanged?.Invoke(current == 1); }
        catch (Exception exception) { logger.LogWarning(exception, "CrowCast synchronization notification failed."); }
    }

    private static string? Value(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : null;

    private static RuntimeReplicaMemberStatus Map(CrowCastMemberStatus status) => status switch
    {
        CrowCastMemberStatus.Alive => RuntimeReplicaMemberStatus.Alive,
        CrowCastMemberStatus.Suspect => RuntimeReplicaMemberStatus.Suspect,
        CrowCastMemberStatus.Dead => RuntimeReplicaMemberStatus.Dead,
        CrowCastMemberStatus.Left => RuntimeReplicaMemberStatus.Left,
        _ => RuntimeReplicaMemberStatus.Unknown
    };
}
