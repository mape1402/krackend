namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Exclusive alternatives or a barrier over all selected inputs.</summary>
public enum TriggerJoinMode { Exclusive = 1, AllActive = 2 }

/// <summary>Each source and the target port identify one authored edge.</summary>
public sealed record TriggerJoinArtifact(TriggerEventPort Target, IReadOnlyList<Id> Sources,
    TriggerJoinMode Mode, SchemaBindingArtifact CanonicalPayload, Id? PayloadSource = null)
{
    /// <summary>Resolve from the frozen path, independently of event arrival order.</summary>
    public Id SelectSource(IReadOnlySet<Id> selected)
    {
        var active = Sources.Where(selected.Contains).ToArray();
        return Mode switch
        {
            TriggerJoinMode.Exclusive when active.Length == 1 && PayloadSource is null => active[0],
            TriggerJoinMode.AllActive when PayloadSource is Id source && active.Contains(source) => source,
            _ => throw new ArgumentException($"Join {Target.Element} has an ambiguous or inactive payload source.")
        };
    }

    /// <summary>Validate authored convergence and all active edge contracts for one expanded plan.</summary>
    public static void Validate(TriggerPathGraphArtifact graph, TriggerEventPlanArtifact plan,
        Func<Id, SchemaContractSnapshotArtifact> output,
        TriggerPathGraphArtifact activeGraph = null, IReadOnlySet<Id> unresolved = null)
    {
        var joins = graph.Joins ?? [];
        activeGraph ??= graph;
        var selected = activeGraph.ToGraph().ReachableFrom(plan.Trigger);
        if (joins.Any(j => j is null) || joins.Select(j => j.Target.Element).Distinct().Count() != joins.Count)
            throw new ArgumentException("Join declarations must be unique.");
        var incoming = graph.Edges.ToLookup(edge => edge.To, edge => edge.From);
        foreach (var group in incoming.Where(group => group.Count() > 1))
            if (!joins.Any(join => join.Target.Element == group.Key))
                throw new ArgumentException($"Missing join declaration at {group.Key}.");
        foreach (var join in joins)
        {
            var target = join.Target;
            if (join.Sources is null || join.Sources.Count < 2 ||
                join.Sources.Distinct().Count() != join.Sources.Count ||
                !join.Sources.ToHashSet().SetEquals(incoming[target.Element]) ||
                target.Kind is not (TriggerEventPortKind.StageEntered or TriggerEventPortKind.TaskStarted or TriggerEventPortKind.GateStarted))
                throw new ArgumentException($"Invalid incoming edges or target at {target.Element}.");
            if (!selected.Contains(target.Element)) continue;
            if (!plan.Ports.Contains(target)) throw new ArgumentException("Join target does not match the frozen port.");
            var active = activeGraph.Edges.Where(e => e.To == target.Element && selected.Contains(e.From))
                .Select(e => e.From).ToHashSet();
            if (join.Mode != TriggerJoinMode.Exclusive || unresolved is not { Count: > 0 })
                _ = join.SelectSource(active);
            else if (join.PayloadSource.HasValue || active.Count == 0 ||
                CanCoexist(activeGraph, plan.Trigger, target.Element, active, unresolved))
                throw new ArgumentException($"Exclusive join {target.Element} requires exactly one active input.");
            if (join.Mode == TriggerJoinMode.AllActive && unresolved is { Count: > 0 } &&
                join.PayloadSource is Id sourceId &&
                CanBypassSource(activeGraph, plan.Trigger, target.Element, sourceId, unresolved))
                throw new ArgumentException($"Join {target.Element} can exclude its payload source {sourceId}.");
            var canonical = join.CanonicalPayload?.Snapshot;
            if (!NormalizationGateArtifact.HasIdentity(canonical) ||
                join.CanonicalPayload.ContractVersion.ToString() != canonical.ContractVersion ||
                !string.Equals(join.CanonicalPayload.ContractKey, canonical.ContractKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(join.CanonicalPayload.RegistryProviderKey, canonical.RegistryProviderKey, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A join requires a consistent frozen canonical contract.");
            foreach (var source in join.Sources.Where(active.Contains))
            {
                var snapshot = output(source);
                if (!NormalizationGateArtifact.HasIdentity(snapshot) ||
                    !NormalizationGateArtifact.SameIdentity(snapshot, canonical))
                    throw new ArgumentException($"Join input {source} must be normalized to the canonical contract.");
            }
        }
    }

    // A switch selects one edge. A fan-out activates every edge, so even an
    // independent sibling can guarantee delivery of the designated input.
    private static bool CanBypassSource(TriggerPathGraphArtifact graph, Id trigger, Id target, Id source,
        IReadOnlySet<Id> switches)
    {
        var outgoing = graph.Edges.ToLookup(e => e.From);
        var memo = new Dictionary<Id, (bool CanAvoid, bool ReachesJoin)>();
        (bool CanAvoid, bool ReachesJoin) Visit(Id node)
        {
            if (node == target) return (true, true);
            if (memo.TryGetValue(node, out var cached)) return cached;
            var exclusive = switches.Contains(node);
            var avoid = !exclusive;
            var reaches = false;
            foreach (var edge in outgoing[node])
            {
                (bool CanAvoid, bool ReachesJoin) child = node == source && edge.To == target ? (false, false) : Visit(edge.To);
                avoid = exclusive ? avoid || child.CanAvoid : avoid && child.CanAvoid;
                reaches |= child.ReachesJoin;
            }
            return memo[node] = (avoid, avoid && reaches);
        }
        return Visit(graph.Entries.Single(e => e.Trigger == trigger).Entry).ReachesJoin;
    }

    // Walk a pair of paths backwards in topological order. Only distinct outgoing
    // edges of the same switch are mutually exclusive. Memoization avoids enumerating
    // all combinations of independent switches.
    internal static bool CanActivateTogether(TriggerPathGraphArtifact graph, Id trigger,
        IReadOnlySet<Id> nodes, IReadOnlySet<Id> switches)
        => CanCoexist(graph, trigger, default, nodes, switches);

    private static bool CanCoexist(TriggerPathGraphArtifact graph, Id trigger, Id target,
        IReadOnlySet<Id> sources, IReadOnlySet<Id> switches)
    {
        var selected = graph.ToGraph().ReachableFrom(trigger);
        var incoming = graph.Edges.Where(e => selected.Contains(e.From)).ToLookup(e => e.To);
        var rank = new Dictionary<Id, int>();
        int Depth(Id node)
        {
            if (!rank.TryGetValue(node, out var depth))
                rank[node] = depth = incoming[node].Select(e => Depth(e.From) + 1).DefaultIfEmpty().Max();
            return depth;
        }
        var memo = new Dictionary<(TriggerPathEdgeArtifact, TriggerPathEdgeArtifact), bool>();
        bool Compatible(TriggerPathEdgeArtifact a, TriggerPathEdgeArtifact b)
        {
            if (a.From == b.From) return a.To == b.To || !switches.Contains(a.From);
            if (Depth(a.From) < Depth(b.From)) return Compatible(b, a);
            if (!memo.TryGetValue((a, b), out var result))
                memo[(a, b)] = result = incoming[a.From].Any(previous => Compatible(previous, b));
            return result;
        }
        var edges = sources.Select(id => new TriggerPathEdgeArtifact(id, target)).ToArray();
        for (var i = 0; i < edges.Length; i++)
            for (var j = i + 1; j < edges.Length; j++)
                if (Compatible(edges[i], edges[j])) return true;
        return false;
    }
}
