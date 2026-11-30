#nullable enable

using System.Text.Json;
using System.Text.Json.Serialization;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Health;

internal sealed class EntityFrameworkRuntimeHealthHistoryStore(
    RuntimeDbContext dbContext,
    IRuntimeReplicaIdentity replicaIdentity) : IRuntimeHealthHistoryStore, IRuntimeReplicaResourceStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task WriteAsync(
        RuntimeHealthHistoryPoint point,
        CancellationToken cancellationToken = default)
    {
        dbContext.RuntimeHealthHistory.Add(new RuntimeHealthHistoryObservation
        {
            ReplicaId = replicaIdentity.ReplicaId,
            ReplicaBootId = replicaIdentity.ReplicaBootId,
            ObservedOnUtc = point.ObservedOnUtc,
            Status = point.Status,
            SignalsJson = JsonSerializer.Serialize(point.Signals, SerializerOptions),
            TriggerMessages = point.TriggerMessages,
            BackchannelMessages = point.BackchannelMessages,
            EventsPublished = point.EventsPublished,
            TasksDispatched = point.TasksDispatched,
            TaskRetries = point.TaskRetries,
            TasksProcessed = point.TasksProcessed,
            TasksFailed = point.TasksFailed,
            CpuPercent = point.Resources?.CpuPercent,
            WorkingSetBytes = point.Resources?.WorkingSetBytes,
            PrivateMemoryBytes = point.Resources?.PrivateMemoryBytes,
            ManagedHeapBytes = point.Resources?.ManagedHeapBytes,
            MemoryCeilingBytes = point.Resources?.MemoryCeilingBytes,
            AvailableWorkers = point.Resources?.AvailableWorkers,
            MaximumWorkers = point.Resources?.MaximumWorkers,
            AvailableIo = point.Resources?.AvailableIo,
            MaximumIo = point.Resources?.MaximumIo,
            PendingWorkItems = point.Resources?.PendingWorkItems
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<RuntimeHealthHistoryPoint>> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default)
    {
        var observations = await dbContext.RuntimeHealthHistory
            .AsNoTracking()
            .Where(item => item.ObservedOnUtc >= fromUtc && item.ObservedOnUtc <= toUtc)
            .OrderBy(item => item.ObservedOnUtc)
            .ToListAsync(cancellationToken);

        return observations
            .GroupBy(item => item.ObservedOnUtc)
            .Select(group => Aggregate(group.Key, group))
            .OrderBy(point => point.ObservedOnUtc)
            .ToArray();
    }

    public Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default) =>
        dbContext.RuntimeHealthHistory
            .Where(item => item.ObservedOnUtc < beforeUtc)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyCollection<RuntimeReplicaResourceSample>> ReadLatestAsync(
        DateTime notBeforeUtc,
        CancellationToken cancellationToken = default)
    {
        var observations = await dbContext.RuntimeHealthHistory
            .AsNoTracking()
            .Where(item => item.ObservedOnUtc >= notBeforeUtc && item.CpuPercent != null)
            .OrderByDescending(item => item.ObservedOnUtc)
            .ToListAsync(cancellationToken);

        return observations
            .GroupBy(item => item.ReplicaId, StringComparer.Ordinal)
            .Select(group => group.First())
            .Select(item => new RuntimeReplicaResourceSample(item.ReplicaId, ToResourceSample(item)))
            .ToArray();
    }

    private static RuntimeHealthHistoryPoint Aggregate(
        DateTime observedOnUtc,
        IEnumerable<RuntimeHealthHistoryObservation> observations)
    {
        var rows = observations.ToArray();
        var signals = rows
            .SelectMany(row => DeserializeSignals(row.SignalsJson))
            .GroupBy(signal => signal.Key, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(signal => Severity(signal.Status)).First())
            .OrderBy(signal => signal.Key, StringComparer.Ordinal)
            .ToArray();

        return new RuntimeHealthHistoryPoint(
            DateTime.SpecifyKind(observedOnUtc, DateTimeKind.Utc),
            rows.Select(row => row.Status).OrderByDescending(Severity).FirstOrDefault(),
            signals,
            rows.Sum(row => row.TriggerMessages),
            rows.Sum(row => row.BackchannelMessages),
            rows.Sum(row => row.EventsPublished),
            rows.Sum(row => row.TasksDispatched),
            rows.Sum(row => row.TaskRetries),
            rows.Sum(row => row.TasksProcessed),
            rows.Sum(row => row.TasksFailed),
            AggregateResources(observedOnUtc, rows));
    }

    private static RuntimeHealthResourceSample? AggregateResources(
        DateTime observedOnUtc,
        IReadOnlyCollection<RuntimeHealthHistoryObservation> rows)
    {
        var samples = rows.Where(row => row.CpuPercent.HasValue).ToArray();
        if (samples.Length == 0) return null;

        return new RuntimeHealthResourceSample(
            DateTime.SpecifyKind(observedOnUtc, DateTimeKind.Utc),
            samples.Sum(row => row.CpuPercent ?? 0),
            samples.Sum(row => row.WorkingSetBytes ?? 0),
            samples.Sum(row => row.PrivateMemoryBytes ?? 0),
            samples.Sum(row => row.ManagedHeapBytes ?? 0),
            samples.Sum(row => row.MemoryCeilingBytes ?? 0),
            samples.Sum(row => row.AvailableWorkers ?? 0),
            samples.Sum(row => row.MaximumWorkers ?? 0),
            samples.Sum(row => row.AvailableIo ?? 0),
            samples.Sum(row => row.MaximumIo ?? 0),
            samples.Sum(row => row.PendingWorkItems ?? 0));
    }

    private static RuntimeHealthResourceSample ToResourceSample(RuntimeHealthHistoryObservation row) => new(
        DateTime.SpecifyKind(row.ObservedOnUtc, DateTimeKind.Utc),
        row.CpuPercent ?? 0,
        row.WorkingSetBytes ?? 0,
        row.PrivateMemoryBytes ?? 0,
        row.ManagedHeapBytes ?? 0,
        row.MemoryCeilingBytes ?? 0,
        row.AvailableWorkers ?? 0,
        row.MaximumWorkers ?? 0,
        row.AvailableIo ?? 0,
        row.MaximumIo ?? 0,
        row.PendingWorkItems ?? 0);

    private static IReadOnlyCollection<RuntimeHealthHeartbeatSignal> DeserializeSignals(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<RuntimeHealthHeartbeatSignal[]>(json, SerializerOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static int Severity(RuntimeHealthStatus status) => status switch
    {
        RuntimeHealthStatus.Closed => 7,
        RuntimeHealthStatus.Unhealthy => 6,
        RuntimeHealthStatus.Degraded => 5,
        RuntimeHealthStatus.Recovering => 4,
        RuntimeHealthStatus.Starting => 3,
        RuntimeHealthStatus.Unknown => 2,
        RuntimeHealthStatus.Healthy => 1,
        _ => 0
    };
}
