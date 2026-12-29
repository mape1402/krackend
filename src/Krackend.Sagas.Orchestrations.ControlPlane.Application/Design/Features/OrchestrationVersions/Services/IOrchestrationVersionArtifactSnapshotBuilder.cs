using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Builds complete orchestration version snapshots ready for artifact serialization.
/// </summary>
public interface IOrchestrationVersionArtifactSnapshotBuilder
{
    /// <summary>
    /// Builds a complete snapshot of the specified orchestration version.
    /// </summary>
    /// <param name="version">Version to snapshot.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The complete orchestration version snapshot.</returns>
    Task<OrchestrationVersion> Build(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default);

    /// <summary>Loads the references needed for graph editing without requiring a deployable draft.</summary>
    Task<OrchestrationVersion> BuildForGraphEditing(OrchestrationVersion version, CancellationToken cancellationToken = default)
        => Build(version, cancellationToken);
}
