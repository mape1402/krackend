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

    /// <summary>Checks that each option maps to an explicit connection in the graph.</summary>
    public void ValidateConnections(TriggerPathGraphArtifact graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Validate();
        if (!graph.Nodes.Contains(Id)) throw new ArgumentException($"Switch gate '{Id}' is not a graph node.");
        if (graph.Edges.Any(edge => edge.From == Id && !Options.Any(option => option.Target == edge.To)))
            throw new ArgumentException($"Switch '{Id}' has an outgoing edge without an option.");
        foreach (var option in Options)
        {
            if (!graph.Nodes.Contains(option.Target) || !graph.Edges.Any(edge => edge.From == Id && edge.To == option.Target))
                throw new ArgumentException($"Switch gate '{Id}' option '{option.Id}' does not have a graph connection to '{option.Target}'.");
        }
    }
}

/// <summary>A conditional option and its destination and payload contract.</summary>
public sealed record SwitchOptionArtifact(Id Id, string Key, ExecutionConditionArtifact Condition, Id Target, SchemaBindingArtifact PayloadSchema);
