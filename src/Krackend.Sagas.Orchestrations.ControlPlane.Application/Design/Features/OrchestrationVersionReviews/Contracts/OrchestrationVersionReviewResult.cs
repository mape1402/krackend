using Krackend.Sagas.Orchestrations.Abstractions.Validation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Carries an operation value and copied diagnostics without implying reference existence or approval.</summary>
public sealed class OrchestrationVersionReviewResult<T>
{
    /// <summary>Captures an operation value and its preparation diagnostics.</summary>
    public OrchestrationVersionReviewResult(T value, IReadOnlyList<BindingReferenceDiagnostic> diagnostics,
        bool snapshotPreparationPerformed, bool schemaLookupDiagnosticsAvailable)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        Value = value;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        SnapshotPreparationPerformed = snapshotPreparationPerformed;
        SchemaLookupDiagnosticsAvailable = schemaLookupDiagnosticsAvailable;
    }

    /// <summary>Gets the review identifier or application outcome.</summary>
    public T Value { get; }
    /// <summary>Gets read-only field diagnostics for this operation.</summary>
    public IReadOnlyList<BindingReferenceDiagnostic> Diagnostics { get; }
    /// <summary>Gets whether the owned preparation capability was used; false also covers non-deployment operations.</summary>
    public bool SnapshotPreparationPerformed { get; }
    /// <summary>Gets whether schema lookup diagnostics were available; an empty list with false is not verification.</summary>
    public bool SchemaLookupDiagnosticsAvailable { get; }
}
