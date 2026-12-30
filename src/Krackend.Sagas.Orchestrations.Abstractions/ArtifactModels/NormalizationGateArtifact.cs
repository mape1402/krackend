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

    /// <summary>Selects the only input matching the incoming frozen contract identity.</summary>
    /// <remarks>Binding IDs identify locations, not contracts. Missing snapshots fail closed.</remarks>
    public NormalizationInputArtifact SelectInput(SchemaContractSnapshotArtifact incoming)
    {
        Validate();
        if (!HasIdentity(incoming))
            throw new InvalidOperationException($"Normalization gate '{Key}' received an incomplete contract snapshot.");
        foreach (var input in Inputs)
        {
            var binding = input.InputSchema;
            var snapshot = binding.Snapshot;
            if (!HasIdentity(snapshot) ||
                !string.Equals(binding.ContractKey, snapshot.ContractKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(binding.RegistryProviderKey, snapshot.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(binding.ContractVersion.ToString(), snapshot.ContractVersion, StringComparison.Ordinal))
                throw new InvalidOperationException($"Normalization gate '{Key}' input '{input.Key}' has a missing or stale contract snapshot.");
        }

        var matches = Inputs.Where(input => SameIdentity(input.InputSchema.Snapshot, incoming)).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException($"Normalization gate '{Key}' has no input for the incoming contract."),
            _ => throw new InvalidOperationException($"Normalization gate '{Key}' has ambiguous inputs for the incoming contract.")
        };
    }

    /// <summary>Checks the required frozen contract identity fields.</summary>
    public static bool HasIdentity(SchemaContractSnapshotArtifact snapshot) => snapshot is not null &&
        (!string.IsNullOrWhiteSpace(snapshot.RegistryProviderId) || !string.IsNullOrWhiteSpace(snapshot.RegistryProviderKey)) &&
        (!string.IsNullOrWhiteSpace(snapshot.ContractId) || !string.IsNullOrWhiteSpace(snapshot.ContractKey)) &&
        !string.IsNullOrWhiteSpace(snapshot.ContractVersion) && !string.IsNullOrWhiteSpace(snapshot.ContentHash) &&
        !string.IsNullOrWhiteSpace(snapshot.SchemaFormat) && !string.IsNullOrWhiteSpace(snapshot.SchemaJson);

    /// <summary>Compares complete frozen contracts without relying on the binding location.</summary>
    public static bool SameIdentity(SchemaContractSnapshotArtifact left, SchemaContractSnapshotArtifact right) =>
        string.Equals(left.RegistryProviderId, right.RegistryProviderId, StringComparison.Ordinal) &&
        string.Equals(left.RegistryProviderKey, right.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.ContractId, right.ContractId, StringComparison.Ordinal) &&
        string.Equals(left.ContractKey, right.ContractKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.ContractVersion, right.ContractVersion, StringComparison.Ordinal) &&
        string.Equals(left.SourceArtifactId, right.SourceArtifactId, StringComparison.Ordinal) &&
        string.Equals(left.SchemaFormat, right.SchemaFormat, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.ContentHash, right.ContentHash, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.SchemaJson, right.SchemaJson, StringComparison.Ordinal);
}

/// <summary>Maps one input schema variant to its gate's canonical output.</summary>
public sealed record NormalizationInputArtifact(string Key, SchemaBindingArtifact InputSchema, TransformationArtifact Mapping);
