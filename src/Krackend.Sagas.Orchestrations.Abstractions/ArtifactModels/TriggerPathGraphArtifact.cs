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
}

/// <summary>A directed connection between two stage or task identifiers.</summary>
public sealed record TriggerPathEdgeArtifact(Id From, Id To);

/// <summary>The first node to execute for a trigger binding.</summary>
public sealed record TriggerPathEntryArtifact(Id Trigger, Id Entry);
