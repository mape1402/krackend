namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Reports basic availability without internal diagnostic content.</summary>
public sealed record RuntimeHealthSummary(DateTime ObservedOnUtc, RuntimeHealthStatus Status);
