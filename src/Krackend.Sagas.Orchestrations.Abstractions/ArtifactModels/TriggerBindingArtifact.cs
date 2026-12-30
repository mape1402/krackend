namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Represents an immutable trigger-binding contract.
/// </summary>
public sealed record TriggerBindingArtifact(
    Id Id,
    TriggerType TriggerType,
    ITriggerChannelArtifact TriggerChannel,
    bool IsEnabled,
    string Description = "",
    CompensationArtifact Compensation = null)
{
    /// <summary>Design key of the trigger, absent on older artifacts.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Key { get; init; }
}
