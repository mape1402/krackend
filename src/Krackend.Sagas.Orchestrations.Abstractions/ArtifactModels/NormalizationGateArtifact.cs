namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>A graph gate mapping declared input contracts to one canonical output contract.</summary>
public sealed record NormalizationGateArtifact(
    Id Id,
    string Key,
    SchemaBindingArtifact CanonicalOutput,
    IReadOnlyList<NormalizationInputArtifact> Inputs)
{
    /// <summary>Checks that each distinct input has an enabled mapping and a canonical output.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Key) || CanonicalOutput is null || Inputs is null || Inputs.Count == 0)
            throw new ArgumentException("A normalization gate requires a key, canonical output and input mappings.");
        if (Inputs.Any(input => input is null || string.IsNullOrWhiteSpace(input.Key) || input.InputSchema is null || input.Mapping is null ||
            !input.Mapping.IsEnabled || input.Mapping.Configuration is null))
            throw new ArgumentException("Every normalization input requires a key, schema and enabled mapping.");
        if (Inputs.Select(input => input.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Inputs.Count)
            throw new ArgumentException("Normalization input keys must be unique.");
    }
}

/// <summary>Maps one input schema variant to its gate's canonical output.</summary>
public sealed record NormalizationInputArtifact(string Key, SchemaBindingArtifact InputSchema, TransformationArtifact Mapping);
