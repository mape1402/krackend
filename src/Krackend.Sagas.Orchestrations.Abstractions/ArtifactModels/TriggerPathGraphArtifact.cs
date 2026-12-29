namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Serializable trigger entry points and directed stage or task transitions.</summary>
public sealed record TriggerPathGraphArtifact(
    IReadOnlyList<Id> Nodes,
    IReadOnlyList<TriggerPathEdgeArtifact> Edges,
    IReadOnlyList<TriggerPathEntryArtifact> Entries)
{
    /// <summary>Builds and validates the graph for traversal.</summary>
    public TriggerPathGraph ToGraph() => new(
        Nodes,
        Edges.Select(edge => (edge.From, edge.To)),
        Entries.Select(entry => (entry.Trigger, entry.Entry)));

    /// <summary>Validates graph references against the orchestration's trigger, stage and task definitions.</summary>
    public void ValidateReferences(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var gates = artifact.NormalizationGates ?? Array.Empty<NormalizationGateArtifact>();
        foreach (var gate in gates)
        {
            if (gate is null) throw new ArgumentException("Normalization gate definitions cannot be null.");
            gate.Validate();
        }
        var switches = artifact.SwitchGates ?? Array.Empty<SwitchGateArtifact>();
        foreach (var gate in switches)
        {
            if (gate is null) throw new ArgumentException("Switch gate definitions cannot be null.");
            gate.Validate();
            if (gate.Options.Any(option => !Nodes.Contains(option.Target)))
                throw new ArgumentException($"Switch gate '{gate.Id}' has an option targeting a node outside the graph.");
        }
        var stages = artifact.StageDefinitions ?? Array.Empty<StageArtifact>();
        var definitions = stages.Select(stage => stage.Id)
            .Concat(stages.SelectMany(stage => stage.TaskDefinitions ?? Array.Empty<TaskArtifact>())
                .Select(task => task.Id))
            .Concat(gates.Select(gate => gate.Id)).Concat(switches.Select(gate => gate.Id)).ToArray();
        var triggers = artifact.TriggerBindings ?? Array.Empty<TriggerBindingArtifact>();
        ValidateReferences(definitions, triggers.Select(trigger => (trigger.Id, trigger.IsEnabled)));
    }

    /// <summary>Validates references against a design snapshot before an artifact exists.</summary>
    public void ValidateReferences(IEnumerable<Id> definitionIds, IEnumerable<(Id Id, bool IsEnabled)> triggers,
        bool requireEnabledTriggerEntries = true)
    {
        ArgumentNullException.ThrowIfNull(definitionIds);
        ArgumentNullException.ThrowIfNull(triggers);
        _ = ToGraph();
        var definitions = definitionIds.ToArray();
        if (definitions.Distinct().Count() != definitions.Length || Nodes.Any(node => !definitions.Contains(node)))
            throw new ArgumentException("Graph nodes must reference unique stage, task or gate definitions.");
        var triggerList = triggers.ToArray();
        var triggerIds = triggerList.Select(trigger => trigger.Id).ToHashSet();
        var entryIds = Entries.Select(entry => entry.Trigger).ToHashSet();
        if (Entries.Any(entry => !triggerIds.Contains(entry.Trigger)) ||
            (requireEnabledTriggerEntries && triggerList.Any(trigger => trigger.IsEnabled && !entryIds.Contains(trigger.Id))))
            throw new ArgumentException("Every enabled trigger needs an entry and every entry must reference a trigger.");
    }
}

/// <summary>A directed connection between two stage or task identifiers.</summary>
public sealed record TriggerPathEdgeArtifact(Id From, Id To);

/// <summary>The first node to execute for a trigger binding.</summary>
public sealed record TriggerPathEntryArtifact(Id Trigger, Id Entry);
