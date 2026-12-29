namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Execution;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json.Serialization;

/// <summary>
/// Defines orchestration artifact schema versions.
/// </summary>
public static class OrchestrationArtifactSchemaVersions
{
    /// <summary>
    /// Legacy/current linear stage artifact format without explicit extension metadata.
    /// </summary>
    public const int LinearV1 = 1;

    /// <summary>
    /// Extension-ready artifact format with explicit capabilities and execution policy metadata.
    /// </summary>
    public const int ExtensionReadyV2 = 2;

    /// <summary>
    /// Artifact format with an explicit, independently executable compensation graph.
    /// </summary>
    public const int CompensationGraphV3 = 3;

    /// <summary>
    /// Current artifact schema version.
    /// </summary>
    public const int Current = CompensationGraphV3;
}

/// <summary>
/// Represents an immutable deployable orchestration artifact shared by Design and Runtime.
/// </summary>
public sealed record OrchestrationArtifact(
    Id OrchestrationDefinitionId,
    Id OrchestrationVersionId,
    string Key,
    string Name,
    string Domain,
    SemanticVersion Version,
    Checksum Checksum,
    IReadOnlyList<TriggerBindingArtifact> TriggerBindings,
    IReadOnlyList<VariableDefinitionArtifact> VariableDefinitions,
    IReadOnlyList<StageArtifact> StageDefinitions,
    string Description = "",
    string VersionLabel = "",
    string Notes = "")
{
    /// <summary>
    /// Gets the artifact schema version. Version 1 represents the current linear stage artifact format.
    /// </summary>
    public int ArtifactSchemaVersion { get; init; } = OrchestrationArtifactSchemaVersions.Current;

    /// <summary>Maximum instance lifetime in seconds; null inherits the runtime default and zero disables expiration.</summary>
    public int? MaxInstanceDurationSeconds { get; init; }

    /// <summary>Idle window in seconds; null inherits the runtime default.</summary>
    public int? IdleDurationSeconds { get; init; }

    /// <summary>
    /// Gets transversal metadata descriptor snapshots available to orchestration mappings and execution conditions.
    /// </summary>
    public IReadOnlyList<MetadataDescriptorArtifact> MetadataDescriptors { get; init; } = Array.Empty<MetadataDescriptorArtifact>();

    /// <summary>
    /// Gets orchestration-level execution policy defaults and constraints.
    /// </summary>
    public ExecutionPolicyArtifact ExecutionPolicy { get; init; } = ExecutionPolicyArtifact.Empty;

    /// <summary>
    /// Gets extension capabilities required by this orchestration artifact.
    /// </summary>
    public IReadOnlyList<RequiredCapabilityArtifact> RequiredCapabilities { get; init; } =
        Array.Empty<RequiredCapabilityArtifact>();

    /// <summary>
    /// Gets extension bundles required by this orchestration artifact.
    /// </summary>
    public IReadOnlyList<RequiredExtensionBundleArtifact> RequiredBundles { get; init; } =
        Array.Empty<RequiredExtensionBundleArtifact>();

    /// <summary>
    /// Gets the optional first-class compensation plan. Null preserves the legacy attached-compensation behavior.
    /// </summary>
    public CompensationPlanArtifact CompensationPlan { get; init; }

    /// <summary>Optional trigger-specific graph; absent for existing linear artifacts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TriggerPathGraphArtifact TriggerPathGraph { get; init; }

    /// <summary>Frozen lifecycle plans for supported trigger paths; absent from legacy artifacts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TriggerEventPlanArtifact> TriggerEventPlans { get; init; }

    /// <summary>Optional normalization gates; absent for existing linear artifacts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NormalizationGateArtifact> NormalizationGates { get; init; }

    /// <summary>Optional conditional switch gates; absent for existing linear artifacts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SwitchGateArtifact> SwitchGates { get; init; }
}
