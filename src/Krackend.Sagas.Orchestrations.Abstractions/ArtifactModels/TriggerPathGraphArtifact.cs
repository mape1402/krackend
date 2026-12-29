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
        _ = ToGraph();
        var stages = artifact.StageDefinitions ?? Array.Empty<StageArtifact>();
        var definitions = stages.Select(stage => stage.Id)
            .Concat(stages.SelectMany(stage => stage.TaskDefinitions ?? Array.Empty<TaskArtifact>())
                .Select(task => task.Id)).ToArray();
        if (definitions.Distinct().Count() != definitions.Length || Nodes.Any(node => !definitions.Contains(node)))
            throw new ArgumentException("Graph nodes must reference unique stage or task definitions.");

        var triggers = artifact.TriggerBindings ?? Array.Empty<TriggerBindingArtifact>();
        var triggerIds = triggers.Select(trigger => trigger.Id).ToHashSet();
        var entryIds = Entries.Select(entry => entry.Trigger).ToHashSet();
        if (Entries.Any(entry => !triggerIds.Contains(entry.Trigger)) ||
            triggers.Any(trigger => trigger.IsEnabled && !entryIds.Contains(trigger.Id)))
            throw new ArgumentException("Every enabled trigger needs an entry and every entry must reference a trigger.");
    }
}

/// <summary>A directed connection between two stage or task identifiers.</summary>
public sealed record TriggerPathEdgeArtifact(Id From, Id To);

/// <summary>The first node to execute for a trigger binding.</summary>
public sealed record TriggerPathEntryArtifact(Id Trigger, Id Entry);
