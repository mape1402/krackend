#nullable enable

using System.Text.Json.Serialization;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Represents the functional health of a runtime component.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeHealthStatus
{
    Unknown,
    Starting,
    Healthy,
    Degraded,
    Recovering,
    Unhealthy,
    Closed
}

/// <summary>Describes how a component affects the aggregate runtime status.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeHealthCriticality
{
    Informational,
    Optional,
    Critical
}

/// <summary>One numeric or textual value attached to a health component.</summary>
public sealed record RuntimeHealthMetric(
    string Key,
    string Label,
    double? Value = null,
    string? Unit = null,
    string? DisplayValue = null);

/// <summary>A bounded functional component observation.</summary>
public sealed record RuntimeHealthComponentSnapshot(
    string Key,
    string Name,
    string Category,
    RuntimeHealthStatus Status,
    RuntimeHealthCriticality Criticality,
    string? Summary = null,
    DateTime? LastSuccessOnUtc = null,
    DateTime? LastFailureOnUtc = null,
    [property: JsonIgnore] IReadOnlyCollection<RuntimeHealthMetric>? Metrics = null)
{
    /// <summary>Gets the metrics without exposing a nullable collection to consumers.</summary>
    public IReadOnlyCollection<RuntimeHealthMetric> Values { get; } =
        Metrics ?? Array.Empty<RuntimeHealthMetric>();
}

/// <summary>One recent operational event visible on the health dashboard.</summary>
public sealed record RuntimeHealthIncidentSnapshot(
    string Key,
    RuntimeHealthStatus Status,
    string Message,
    DateTime OccurredOnUtc,
    string? ComponentKey = null);

/// <summary>One lightweight in-memory point used by the operational activity chart.</summary>
public sealed record RuntimeHealthActivitySample(
    DateTime ObservedOnUtc,
    double ActiveInstances,
    double BacklogItems,
    double StalledInstances,
    double? CompletionP95Seconds = null);

/// <summary>One component state captured at a health heartbeat.</summary>
public sealed record RuntimeHealthHeartbeatSignal(
    string Key,
    string Name,
    string Category,
    RuntimeHealthStatus Status);

/// <summary>One bounded in-memory health heartbeat across runtime checks.</summary>
public sealed record RuntimeHealthHeartbeatSample(
    DateTime ObservedOnUtc,
    RuntimeHealthStatus Status,
    IReadOnlyCollection<RuntimeHealthHeartbeatSignal> Signals);

/// <summary>One cumulative traffic observation sampled independently from runtime execution.</summary>
public sealed record RuntimeHealthTrafficSample(
    DateTime ObservedOnUtc,
    double TriggerMessagesReceived,
    double TriggerMessagesProcessed,
    double BackchannelMessagesReceived,
    double BackchannelMessagesProcessed,
    double EventsPublished,
    double TasksDispatched,
    double TaskRetries,
    double TasksProcessed,
    double TasksFailed);

/// <summary>The immutable health snapshot served to diagnostics and UI callers.</summary>
public sealed record RuntimeHealthSnapshot(
    DateTime ObservedOnUtc,
    RuntimeHealthStatus Status,
    string? Reason,
    IReadOnlyCollection<RuntimeHealthComponentSnapshot> Components,
    IReadOnlyCollection<RuntimeHealthIncidentSnapshot> Incidents,
    [property: JsonIgnore] IReadOnlyCollection<RuntimeHealthActivitySample>? Activity = null,
    [property: JsonIgnore] IReadOnlyCollection<RuntimeHealthHeartbeatSample>? Heartbeats = null,
    [property: JsonIgnore] IReadOnlyCollection<RuntimeHealthTrafficSample>? Traffic = null)
{
    /// <summary>Gets the bounded activity timeline without exposing a nullable collection.</summary>
    public IReadOnlyCollection<RuntimeHealthActivitySample> ActivitySamples { get; } =
        Activity ?? Array.Empty<RuntimeHealthActivitySample>();

    /// <summary>Gets the bounded health heartbeat history for this runtime session.</summary>
    public IReadOnlyCollection<RuntimeHealthHeartbeatSample> HeartbeatSamples { get; } =
        Heartbeats ?? Array.Empty<RuntimeHealthHeartbeatSample>();

    /// <summary>Gets the bounded cumulative message, event and task samples.</summary>
    public IReadOnlyCollection<RuntimeHealthTrafficSample> TrafficSamples { get; } =
        Traffic ?? Array.Empty<RuntimeHealthTrafficSample>();

    /// <summary>Creates the initial snapshot before the first collection cycle.</summary>
    public static RuntimeHealthSnapshot Starting(DateTime utcNow) => new(
        utcNow,
        RuntimeHealthStatus.Starting,
        "Runtime health has not completed its first collection cycle.",
        Array.Empty<RuntimeHealthComponentSnapshot>(),
        Array.Empty<RuntimeHealthIncidentSnapshot>(),
        Array.Empty<RuntimeHealthActivitySample>(),
        Array.Empty<RuntimeHealthHeartbeatSample>(),
        Array.Empty<RuntimeHealthTrafficSample>());
}

/// <summary>Contribution returned by one isolated health collector.</summary>
public sealed record RuntimeHealthContribution(
    IReadOnlyCollection<RuntimeHealthComponentSnapshot> Components,
    IReadOnlyCollection<RuntimeHealthIncidentSnapshot>? Incidents = null)
{
    /// <summary>Returns an empty contribution.</summary>
    public static RuntimeHealthContribution Empty { get; } = new(
        Array.Empty<RuntimeHealthComponentSnapshot>(),
        Array.Empty<RuntimeHealthIncidentSnapshot>());
}

/// <summary>Context shared with one bounded health collection cycle.</summary>
public sealed record RuntimeHealthCollectionContext(
    DateTime ObservedOnUtc,
    RuntimeHealthOptions Options);
