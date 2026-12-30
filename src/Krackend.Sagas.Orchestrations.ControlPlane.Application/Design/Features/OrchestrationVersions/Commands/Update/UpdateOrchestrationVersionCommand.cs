using Pelican.Mediator;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Represents update orchestration version command.
/// </summary>
public sealed record UpdateOrchestrationVersionCommand(
    string Id,
    string VersionLabel,
    string Description,
    string Checksum,
    string Notes,
    string UpdatedBy) : IRequest<bool>
{
    /// <summary>Optional inventory change for a single graph port.</summary>
    public GraphInventoryEdit InventoryEdit { get; init; }
    /// <summary>Indicates that the lifecycle duration settings should be updated.</summary>
    public bool UpdateInstanceDurations { get; init; }
    /// <summary>Maximum lifetime in seconds; null inherits the runtime default and zero disables expiration.</summary>
    public int? MaxInstanceDurationSeconds { get; init; }
    /// <summary>Idle duration in seconds; null inherits the runtime default.</summary>
    public int? IdleDurationSeconds { get; init; }
    /// <summary>Indicates whether to replace or clear the trigger path graph.</summary>
    public bool UpdateTriggerPathGraph { get; init; }
    /// <summary>Replacement graph, or null to restore legacy linear execution.</summary>
    public TriggerPathGraphArtifact TriggerPathGraph { get; init; }
    /// <summary>Indicates whether to replace or clear the normalization gates.</summary>
    public bool UpdateNormalizationGates { get; init; }
    /// <summary>Replacement gates, or null to remove them.</summary>
    public IReadOnlyList<NormalizationGateArtifact> NormalizationGates { get; init; }
}


