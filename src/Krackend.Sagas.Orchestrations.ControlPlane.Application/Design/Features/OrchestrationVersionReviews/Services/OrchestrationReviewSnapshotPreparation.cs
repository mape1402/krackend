using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Adapts an opt-in prepared snapshot or explicitly marks a legacy builder's unknown coverage.</summary>
internal sealed record OrchestrationReviewSnapshotPreparation(OrchestrationVersion Snapshot,
    IReadOnlyList<BindingReferenceDiagnostic> Diagnostics, bool SnapshotPreparationPerformed,
    bool SchemaLookupDiagnosticsAvailable)
{
    internal static async Task<OrchestrationReviewSnapshotPreparation> Prepare(
        IOrchestrationVersionArtifactSnapshotBuilder builder, OrchestrationVersion version, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (builder is IOrchestrationVersionArtifactPreparationBuilder preparationBuilder)
        {
            var prepared = await preparationBuilder.Prepare(version, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(prepared.CreateSnapshot(), prepared.Diagnostics, true, prepared.SchemaLookupDiagnosticsAvailable);
        }

        var snapshot = await builder.Build(version, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(snapshot, [new(nameof(OrchestrationVersion), "SnapshotPreparationDiagnosticsUnavailable",
            "This snapshot builder does not support owned preparation diagnostics. Verify external references before activating the artifact.",
            BindingDiagnosticSeverity.Warning)], false, false);
    }
}
