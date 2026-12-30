namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Validates safe portable input while preserving provider-specific names and case.</summary>
public sealed class BindingReferenceValidator : IBindingReferenceValidator
{
    /// <inheritdoc />
    public IReadOnlyList<BindingReferenceDiagnostic> Validate(BindingReferenceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var field = string.IsNullOrWhiteSpace(input.FieldPath) ? nameof(input.Value) : input.FieldPath;
        if (string.IsNullOrWhiteSpace(input.Value))
        {
            return [new(field, "BindingRequired", "Capture a binding reference for this field.", BindingDiagnosticSeverity.Error)];
        }

        if (input.Value.Any(char.IsControl))
        {
            return [new(field, "BindingControlCharacter", "Remove control characters from this binding reference.", BindingDiagnosticSeverity.Error)];
        }

        return input.Resolution switch
        {
            BindingReferenceResolution.Found => [],
            BindingReferenceResolution.NotFound =>
                [new(field, "BindingNotFound", "The configured provider did not find this reference. Select an existing destination or contract.", BindingDiagnosticSeverity.Error)],
            BindingReferenceResolution.Unavailable =>
                [new(field, "BindingLookupUnavailable", "The provider lookup is unavailable. Verify this external reference before activating the artifact.", BindingDiagnosticSeverity.Warning)],
            BindingReferenceResolution.Unverified =>
                [new(field, "BindingUnverified", "Existence of this external reference is unverified. Confirm it with its provider before activating the artifact.", BindingDiagnosticSeverity.Warning)],
            _ => [new(field, "BindingResolutionInvalid", "Supply a supported provider lookup outcome for this reference.", BindingDiagnosticSeverity.Error)]
        };
    }
}
