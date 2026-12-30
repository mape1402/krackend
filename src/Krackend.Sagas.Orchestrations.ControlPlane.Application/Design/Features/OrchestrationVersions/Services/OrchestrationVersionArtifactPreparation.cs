using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>An immutable preparation result that owns its snapshot bytes and diagnostic list.</summary>
public sealed class OrchestrationVersionArtifactPreparation
{
    private readonly string _snapshot;

    /// <summary>Captures an owned copy of a prepared snapshot and its invocation diagnostics.</summary>
    /// <param name="snapshot">The hydrated and validated snapshot.</param>
    /// <param name="diagnostics">Diagnostics for this preparation, copied before returning.</param>
    /// <param name="schemaLookupDiagnosticsAvailable">Whether the resolver reports schema-lookup diagnostics.</param>
    public OrchestrationVersionArtifactPreparation(OrchestrationVersion snapshot,
        IReadOnlyList<BindingReferenceDiagnostic> diagnostics, bool schemaLookupDiagnosticsAvailable)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(diagnostics);
        _snapshot = OrchestrationSnapshotSerialization.Serialize(snapshot);
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        SchemaLookupDiagnosticsAvailable = schemaLookupDiagnosticsAvailable;
    }

    /// <summary>Gets the read-only diagnostics for this invocation.</summary>
    public IReadOnlyList<BindingReferenceDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Gets whether schema lookup diagnostics are available. True does not establish reference
    /// existence, topic lookup coverage or complete activation qualification.
    /// </summary>
    public bool SchemaLookupDiagnosticsAvailable { get; }

    /// <summary>Creates a fresh mutable copy; modifying it cannot change the prepared result.</summary>
    public OrchestrationVersion CreateSnapshot() => OrchestrationSnapshotSerialization.Deserialize<OrchestrationVersion>(_snapshot);
}
