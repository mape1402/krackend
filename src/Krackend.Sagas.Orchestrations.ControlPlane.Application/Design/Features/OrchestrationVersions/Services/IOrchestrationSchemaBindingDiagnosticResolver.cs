using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Adds explicit schema-lookup diagnostics to the existing snapshot resolution contract.
/// </summary>
/// <remarks>
/// Diagnostics describe this invocation only and are not stored in bindings or artifacts.
/// Existing scalar lifecycle callers must adopt a diagnostics-aware result before they can
/// present these warnings. This contract does not verify messaging destination existence.
/// </remarks>
public interface IOrchestrationSchemaBindingDiagnosticResolver : IOrchestrationSchemaBindingSnapshotResolver
{
    /// <summary>
    /// Resolves enabled schema bindings and returns read-only field warnings for optional unresolved lookups.
    /// Existing format, provider-rejection and required-resolution failures still throw.
    /// </summary>
    /// <param name="version">The complete hydrated version to enrich.</param>
    /// <param name="cancellationToken">Cancellation token passed to provider lookups.</param>
    /// <returns>Warnings for this call, using stored collection indexes in field paths.</returns>
    Task<IReadOnlyList<BindingReferenceDiagnostic>> ResolveWithDiagnosticsAsync(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default);
}
