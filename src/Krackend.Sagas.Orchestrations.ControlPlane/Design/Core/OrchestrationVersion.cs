namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

/// <summary>
/// Represents a versioned and deployable snapshot of an orchestration definition.
/// </summary>
public sealed class OrchestrationVersion
{
    /// <summary>
    /// Gets or sets id.
    /// </summary>
    public Id Id { get; set; }

    /// <summary>
    /// Gets or sets orchestration definition id.
    /// </summary>
    public Id OrchestrationDefinitionId { get; set; }

    /// <summary>
    /// Gets or sets version.
    /// </summary>
    public SemanticVersion? Version { get; set; }

    /// <summary>
    /// Gets or sets status.
    /// </summary>
    public OrchestrationVersionStatus Status { get; set; }

    /// <summary>
    /// Gets or sets version label.
    /// </summary>
    public string VersionLabel { get; set; }

    /// <summary>Maximum instance lifetime in seconds; null inherits the runtime default and zero disables expiration.</summary>
    public int? MaxInstanceDurationSeconds { get; set; }

    /// <summary>Idle window in seconds; null inherits the runtime default.</summary>
    public int? IdleDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets description.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// Gets or sets checksum.
    /// </summary>
    public required Checksum Checksum { get; set; }

    /// <summary>
    /// Gets or sets the durable draft exclusivity slot. Open drafts for the same orchestration share a slot;
    /// every closed version receives its own slot so a portable unique index can enforce the invariant.
    /// </summary>
    public string DraftSlot { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets trigger bindings.
    /// </summary>
    public List<TriggerBinding> TriggerBindings { get; set; } = new();

    /// <summary>
    /// Gets or sets stage definitions.
    /// </summary>
    public List<StageDefinition> StageDefinitions { get; set; } = new();

    /// <summary>
    /// Gets or sets the optional independent compensation graph.
    /// </summary>
    public CompensationPlanDefinition CompensationPlan { get; set; }

    /// <summary>Gets or sets optional trigger-specific stage and task paths.</summary>
    public TriggerPathGraphArtifact TriggerPathGraph { get; set; }

    /// <summary>Gets or sets normalization gates for the version's graph.</summary>
    public IReadOnlyList<NormalizationGateArtifact> NormalizationGates { get; set; }

    /// <summary>Gets or sets switch gates for the version's graph.</summary>
    public IReadOnlyList<SwitchGateArtifact> SwitchGates { get; set; }

    /// <summary>
    /// Gets or sets variable definitions.
    /// </summary>
    public List<VariableDefinition> VariableDefinitions { get; set; } = new();

    /// <summary>
    /// Gets or sets transversal metadata descriptors captured for artifact generation.
    /// </summary>
    public List<MetadataDescriptor> MetadataDescriptors { get; set; } = new();

    /// <summary>
    /// Gets or sets notes.
    /// </summary>
    public string Notes { get; set; }

    /// <summary>
    /// Gets or sets created on utc.
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets created by.
    /// </summary>
    public required string CreatedBy { get; set; }

    /// <summary>
    /// Gets or sets approved on utc.
    /// </summary>
    [Obsolete("Approval audit belongs to OrchestrationVersionReview.")]
    public DateTime? ApprovedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets approved by.
    /// </summary>
    [Obsolete("Approval audit belongs to OrchestrationVersionReview.")]
    public string ApprovedBy { get; set; }

    /// <summary>
    /// Gets or sets updated on utc.
    /// </summary>
    public DateTime? UpdatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets updated by.
    /// </summary>
    public string UpdatedBy { get; set; }
}
