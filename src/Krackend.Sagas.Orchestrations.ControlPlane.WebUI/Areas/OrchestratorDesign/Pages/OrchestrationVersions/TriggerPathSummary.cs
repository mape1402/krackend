using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions;

/// <summary>Describes configured paths without implying runtime execution.</summary>
public sealed record TriggerPathSummary(Id Trigger, Id Entry, IReadOnlyList<Id> Nodes,
    IReadOnlyList<TriggerPathEdgeArtifact> Connections, IReadOnlyList<Id> SharedNodes)
{
    /// <summary>Groups reachable nodes and connections by trigger and identifies shared nodes.</summary>
    public static IReadOnlyList<TriggerPathSummary> Build(TriggerPathGraphArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        artifact = artifact.WithCommandPaths();
        var graph = artifact.ToGraph();
        var reachable = artifact.Entries.Select(entry => graph.ReachableFrom(entry.Trigger)).ToArray();
        return artifact.Entries.Select((entry, index) => new TriggerPathSummary(
            entry.Trigger, entry.Entry,
            artifact.Nodes.Where(reachable[index].Contains).ToArray(),
            artifact.Edges.Where(edge => reachable[index].Contains(edge.From)).ToArray(),
            artifact.Nodes.Where(node => reachable[index].Contains(node) && reachable.Count(path => path.Contains(node)) > 1).ToArray()
        )).ToArray();
    }
}
