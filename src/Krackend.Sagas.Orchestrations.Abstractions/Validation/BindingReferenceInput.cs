namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Captures one provider-owned binding without imposing a broker or registry naming grammar.</summary>
/// <param name="FieldPath">The host field that should display diagnostics.</param>
/// <param name="Value">The exact reference value; validation never normalizes it.</param>
/// <param name="Resolution">The outcome of an actual host/provider lookup, never a user assertion.</param>
public sealed record BindingReferenceInput(
    string FieldPath,
    string Value,
    BindingReferenceResolution Resolution = BindingReferenceResolution.Unverified);
