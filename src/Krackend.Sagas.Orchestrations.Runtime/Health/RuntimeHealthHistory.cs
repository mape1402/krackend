#nullable enable

using System.Threading.Channels;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>One compact minute-level operational health projection.</summary>
public sealed record RuntimeHealthHistoryPoint(
    DateTime ObservedOnUtc,
    RuntimeHealthStatus Status,
    IReadOnlyCollection<RuntimeHealthHeartbeatSignal> Signals,
    long TriggerMessages,
    long BackchannelMessages,
    long EventsPublished,
    long TasksDispatched,
    long TaskRetries,
    long TasksProcessed,
    long TasksFailed,
    RuntimeHealthResourceSample? Resources = null);

/// <summary>One low-frequency process-resource observation captured outside orchestration work.</summary>
public sealed record RuntimeHealthResourceSample(
    DateTime ObservedOnUtc,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    long ManagedHeapBytes,
    long MemoryCeilingBytes,
    int AvailableWorkers,
    int MaximumWorkers,
    int AvailableIo,
    int MaximumIo,
    long PendingWorkItems);

/// <summary>The latest resource observation for one runtime replica.</summary>
public sealed record RuntimeReplicaResourceSample(
    string ReplicaId,
    RuntimeHealthResourceSample Resources);

/// <summary>Reads the low-frequency resource projection across runtime replicas.</summary>
public interface IRuntimeReplicaResourceStore
{
    /// <summary>Returns the latest observation per replica that is newer than the cutoff.</summary>
    Task<IReadOnlyCollection<RuntimeReplicaResourceSample>> ReadLatestAsync(
        DateTime notBeforeUtc,
        CancellationToken cancellationToken = default);
}

/// <summary>Persists and reads the low-frequency operational health projection.</summary>
public interface IRuntimeHealthHistoryStore
{
    /// <summary>Writes one compacted minute without participating in orchestration transactions.</summary>
    Task WriteAsync(RuntimeHealthHistoryPoint point, CancellationToken cancellationToken = default);

    /// <summary>Reads raw minute projections for the local replica.</summary>
    Task<IReadOnlyCollection<RuntimeHealthHistoryPoint>> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default);

    /// <summary>Removes projections older than the configured retention window.</summary>
    Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default);
}

internal sealed class NoopRuntimeHealthHistoryStore : IRuntimeHealthHistoryStore
{
    public Task WriteAsync(RuntimeHealthHistoryPoint point, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<IReadOnlyCollection<RuntimeHealthHistoryPoint>> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<RuntimeHealthHistoryPoint>>([]);

    public Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class NoopRuntimeReplicaResourceStore : IRuntimeReplicaResourceStore
{
    public Task<IReadOnlyCollection<RuntimeReplicaResourceSample>> ReadLatestAsync(
        DateTime notBeforeUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<RuntimeReplicaResourceSample>>([]);
}

internal sealed record RuntimeHealthProjectionPulse(
    RuntimeHealthHeartbeatSample Heartbeat,
    RuntimeHealthTrafficSample? Traffic,
    RuntimeHealthResourceSample? Resources);

internal sealed class RuntimeHealthHistoryBuffer
{
    private readonly Channel<RuntimeHealthProjectionPulse> _channel = Channel.CreateBounded<RuntimeHealthProjectionPulse>(
        new BoundedChannelOptions(32)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });

    public ChannelReader<RuntimeHealthProjectionPulse> Reader => _channel.Reader;

    public void Publish(
        RuntimeHealthHeartbeatSample heartbeat,
        RuntimeHealthTrafficSample? traffic,
        RuntimeHealthResourceSample? resources) =>
        _channel.Writer.TryWrite(new RuntimeHealthProjectionPulse(heartbeat, traffic, resources));
}
