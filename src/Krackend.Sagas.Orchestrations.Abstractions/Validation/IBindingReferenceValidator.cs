namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Validates portable binding input and reports the host's external-resolution outcome.</summary>
public interface IBindingReferenceValidator
{
    /// <summary>Checks one binding without network access or changes to its value.</summary>
    /// <param name="input">The binding field and actual provider lookup outcome.</param>
    /// <returns>Errors to reject and warnings the host must display before activation.</returns>
    IReadOnlyList<BindingReferenceDiagnostic> Validate(BindingReferenceInput input);
}
