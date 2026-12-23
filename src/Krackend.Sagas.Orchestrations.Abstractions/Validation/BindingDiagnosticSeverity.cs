namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Distinguishes invalid bindings from external references requiring explicit attention.</summary>
public enum BindingDiagnosticSeverity
{
    /// <summary>The binding must be corrected before it can be used.</summary>
    Error,
    /// <summary>The host must display the unresolved reference before activation.</summary>
    Warning
}
