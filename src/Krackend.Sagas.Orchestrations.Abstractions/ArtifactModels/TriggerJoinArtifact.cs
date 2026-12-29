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
        Func<Id, SchemaContractSnapshotArtifact> output)
    {
        var joins = graph.Joins ?? [];
        var selected = graph.ToGraph().ReachableFrom(plan.Trigger);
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
            _ = join.SelectSource(selected);
            var canonical = join.CanonicalPayload?.Snapshot;
            if (!NormalizationGateArtifact.HasIdentity(canonical) ||
                join.CanonicalPayload.ContractVersion.ToString() != canonical.ContractVersion ||
                !string.Equals(join.CanonicalPayload.ContractKey, canonical.ContractKey, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(join.CanonicalPayload.RegistryProviderKey, canonical.RegistryProviderKey, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A join requires a consistent frozen canonical contract.");
            foreach (var source in join.Sources.Where(selected.Contains))
            {
                var snapshot = output(source);
                if (!NormalizationGateArtifact.HasIdentity(snapshot) ||
                    !NormalizationGateArtifact.SameIdentity(snapshot, canonical))
                    throw new ArgumentException($"Join input {source} must be normalized to the canonical contract.");
            }
        }
    }
}
