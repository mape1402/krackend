namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Propagates frozen schema identities without examining business values.</summary>
public static class TriggerPayloadContracts
{
    /// <summary>Checks all selected inputs, including every possible switch option before activation.</summary>
    public static void Validate(TriggerPathGraphArtifact graph, TriggerEventPlanArtifact plan,
        SchemaBindingArtifact trigger, IReadOnlyDictionary<Id, MessagingTaskConfigurationArtifact> tasks,
        IReadOnlyList<NormalizationGateArtifact> gates, IReadOnlyList<SwitchGateArtifact> switches,
        SchemaBindingArtifact callableResult = null)
    {
        var selected = graph.ToGraph().ReachableFrom(plan.Trigger);
        var incoming = graph.Edges.Where(e => selected.Contains(e.From)).ToLookup(e => e.To, e => e.From);
        var normalized = gates.ToDictionary(gate => gate.Id);
        var outputs = new Dictionary<Id, SchemaContractSnapshotArtifact>();
        var initial = Require(trigger, plan.Trigger);
        SchemaContractSnapshotArtifact Input(Id target)
        {
            var join = graph.Joins?.SingleOrDefault(j => j.Target.Element == target);
            if (join is not null) return Require(join.CanonicalPayload, target);
            return incoming[target].Select(source => Output(source)).SingleOrDefault() ?? initial;
        }
        SchemaContractSnapshotArtifact Output(Id source)
        {
            if (outputs.TryGetValue(source, out var existing)) return existing;
            if (normalized.TryGetValue(source, out var gate))
                return outputs[source] = Require(gate.CanonicalOutput, source);
            if (tasks.TryGetValue(source, out var task))
                return outputs[source] = Require(task.ResponseSchemaBinding, source);
            // Stage scope and switch selection preserve their incoming token.
            return outputs[source] = Input(source);
        }
        TriggerJoinArtifact.Validate(graph, plan, Output, graph, switches.Select(s => s.Id).Where(selected.Contains).ToHashSet());
        foreach (var id in selected)
        {
            var input = Input(id);
            _ = Output(id);
            if (normalized.TryGetValue(id, out var gate)) gate.SelectInput(input);
            if (tasks.TryGetValue(id, out var task))
            {
                var request = Require(task.RequestSchemaBinding ?? task.SchemaBinding, id);
                Match(id, input, request);
                if (graph.Calls?.Any(call => call.Task == id && !call.WaitForCompletion) == true)
                    Match(id, Require(task.ResponseSchemaBinding, id), request);
            }
        }
        if (callableResult is not null)
        {
            var result = Require(callableResult, plan.Trigger);
            var terminals = graph.Terminals.Where(t => selected.Contains(t.Node) && t.Outcome == TriggerPathTerminalOutcome.Success).ToArray();
            if (terminals.Length == 0) throw new ArgumentException($"Callable entry {plan.Trigger} has no successful terminal.");
            if (TriggerJoinArtifact.CanActivateTogether(graph, plan.Trigger,
                terminals.Select(t => t.Node).ToHashSet(), switches.Select(s => s.Id).Where(selected.Contains).ToHashSet()))
                throw new ArgumentException($"Callable entry {plan.Trigger} can activate multiple successful terminals. Declare one result after convergence.");
            foreach (var terminal in terminals) Match(terminal.Node, Output(terminal.Node), result);
        }
        foreach (var branch in switches.Where(s => selected.Contains(s.Id)))
            foreach (var option in branch.Options)
                Match(option.Id, Input(branch.Id), Require(option.PayloadSchema, option.Id));
    }

    private static SchemaContractSnapshotArtifact Require(SchemaBindingArtifact binding, Id node)
    {
        var snapshot = binding?.Snapshot;
        if (!NormalizationGateArtifact.HasIdentity(snapshot) ||
            !string.Equals(binding.ContractKey, snapshot.ContractKey, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(binding.RegistryProviderKey, snapshot.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) ||
            binding.ContractVersion.ToString() != snapshot.ContractVersion)
            throw new ArgumentException($"Node {node} has a missing or stale schema snapshot for {binding?.ContractKey} {binding?.ContractVersion}.");
        if (!TriggerSchemaSupport.Supports(snapshot))
            throw new ArgumentException($"Unsupported schema at node {node}: {snapshot.ContractKey} {snapshot.ContractVersion}.");
        return snapshot;
    }

    private static void Match(Id node, SchemaContractSnapshotArtifact actual, SchemaContractSnapshotArtifact expected)
    {
        if (!NormalizationGateArtifact.SameIdentity(actual, expected))
            throw new ArgumentException($"Node {node} requires {expected.ContractKey} {expected.ContractVersion} " +
                $"but receives {actual.ContractKey} {actual.ContractVersion}. Add explicit normalization.");
    }
}
