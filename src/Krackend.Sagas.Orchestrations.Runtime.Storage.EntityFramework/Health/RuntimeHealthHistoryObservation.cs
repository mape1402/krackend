#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Health;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Health;

internal sealed class RuntimeHealthHistoryObservation
{
    public string ReplicaId { get; set; } = string.Empty;
    public string ReplicaBootId { get; set; } = string.Empty;
    public DateTime ObservedOnUtc { get; set; }
    public RuntimeHealthStatus Status { get; set; }
    public string SignalsJson { get; set; } = "[]";
    public long TriggerMessages { get; set; }
    public long BackchannelMessages { get; set; }
    public long EventsPublished { get; set; }
    public long TasksDispatched { get; set; }
    public long TaskRetries { get; set; }
    public long TasksProcessed { get; set; }
    public long TasksFailed { get; set; }
    public double? CpuPercent { get; set; }
    public long? WorkingSetBytes { get; set; }
    public long? PrivateMemoryBytes { get; set; }
    public long? ManagedHeapBytes { get; set; }
    public long? MemoryCeilingBytes { get; set; }
    public int? AvailableWorkers { get; set; }
    public int? MaximumWorkers { get; set; }
    public int? AvailableIo { get; set; }
    public int? MaximumIo { get; set; }
    public long? PendingWorkItems { get; set; }
}
