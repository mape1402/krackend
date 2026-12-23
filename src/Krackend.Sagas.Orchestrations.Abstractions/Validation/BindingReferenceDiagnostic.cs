namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Provides a reusable, actionable diagnostic for a specific binding field.</summary>
/// <param name="FieldPath">The field that should display this diagnostic.</param>
/// <param name="Code">The stable machine-readable diagnostic identifier.</param>
/// <param name="Message">The user-facing corrective action.</param>
/// <param name="Severity">Whether the binding is invalid or requires an explicit warning.</param>
public sealed record BindingReferenceDiagnostic(
    string FieldPath,
    string Code,
    string Message,
    BindingDiagnosticSeverity Severity);
