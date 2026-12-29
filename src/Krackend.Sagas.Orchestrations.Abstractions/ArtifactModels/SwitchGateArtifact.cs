namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>A conditional graph node whose options lead to alternative paths.</summary>
public sealed record SwitchGateArtifact(Id Id, string Key, IReadOnlyList<SwitchOptionArtifact> Options)
{
    /// <summary>Checks identities, enabled conditions and explicit option payload contracts.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Key) || Options is null || Options.Count == 0)
            throw new ArgumentException("A switch gate requires a key and at least one option.");
        if (Options.Any(option => option is null || string.IsNullOrWhiteSpace(option.Key) || option.Condition?.IsEnabled != true ||
            option.Condition.Configuration is null || option.PayloadSchema is null))
            throw new ArgumentException("Every switch option requires a key, enabled condition and payload contract.");
        if (Options.Select(option => option.Id).Distinct().Count() != Options.Count ||
            Options.Select(option => option.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Options.Count)
            throw new ArgumentException("Switch option IDs and keys must be unique.");
    }
}

/// <summary>A conditional option and its destination and payload contract.</summary>
public sealed record SwitchOptionArtifact(Id Id, string Key, ExecutionConditionArtifact Condition, Id Target, SchemaBindingArtifact PayloadSchema);
