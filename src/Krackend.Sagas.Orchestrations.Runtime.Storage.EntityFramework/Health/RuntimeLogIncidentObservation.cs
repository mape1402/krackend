#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Health;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Health;

internal sealed class RuntimeLogIncidentObservation
{
    public string ReplicaBootId { get; set; } = string.Empty;
    public DateTime BucketOnUtc { get; set; }
    public string Fingerprint { get; set; } = string.Empty;
    public string ReplicaId { get; set; } = string.Empty;
    public RuntimeLogIncidentSeverity Severity { get; set; }
    public string Category { get; set; } = string.Empty;
    public int EventId { get; set; }
    public string? EventName { get; set; }
    public string MessageTemplate { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? ExceptionType { get; set; }
    public DateTime FirstSeenOnUtc { get; set; }
    public DateTime LastSeenOnUtc { get; set; }
    public long Occurrences { get; set; }
}
