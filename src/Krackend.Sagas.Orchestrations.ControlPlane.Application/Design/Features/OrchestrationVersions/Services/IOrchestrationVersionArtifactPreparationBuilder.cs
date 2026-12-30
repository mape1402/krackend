using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Adds an owned snapshot and explicit schema-diagnostic coverage to the legacy snapshot builder.</summary>
public interface IOrchestrationVersionArtifactPreparationBuilder : IOrchestrationVersionArtifactSnapshotBuilder
{
    /// <summary>
    /// Hydrates and validates one isolated snapshot, resolves schemas once and freezes its result.
    /// This applies the existing snapshot format/schema/structural checks. DSL, lifecycle,
    /// authorization and transaction consistency remain caller responsibilities. It does not
    /// publish an artifact or establish destination existence or human approval.
    /// </summary>
    /// <param name="version">Version metadata to prepare without mutating it or repository-owned graphs.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An owned snapshot with immutable diagnostics and explicit resolver coverage.</returns>
    Task<OrchestrationVersionArtifactPreparation> Prepare(OrchestrationVersion version, CancellationToken cancellationToken = default);
}
