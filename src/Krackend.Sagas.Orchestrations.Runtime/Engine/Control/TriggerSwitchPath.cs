namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

/// <summary>A choice removes edges from this instance only. Frozen artifacts remain unchanged.</summary>
internal static class TriggerSwitchPath
{
    private const string Key = "TriggerGraph.Switches";
    private sealed record Choice(Id Gate, Id Option, IReadOnlyList<TriggerEventPort> Excluded);

    private static Choice[] Read(OrchestrationInstance instance)
        => instance.Metadata.TryGetValue(Key, out var node)
            ? node?.Deserialize<Choice[]>() ?? throw new InvalidOperationException("Missing switch selection.")
            : [];

    public static TriggerPortPlan Restore(OrchestrationArtifact artifact, OrchestrationInstance instance,
        TriggerEventJournalArtifact journal)
    {
        if (artifact.SwitchGates is not { Count: > 0 })
            return new TriggerPortPlan(artifact, journal.Plan);
        var switches = artifact.SwitchGates.ToDictionary(s => s.Id);
        var receipts = journal.Events.Where(e => e.Port.Kind == TriggerEventPortKind.GateCompleted &&
            switches.ContainsKey(e.Port.Element)).ToArray();
        var choices = Read(instance);
        if (receipts.Length != choices.Length)
            throw new InvalidOperationException("Switch decisions do not match their receipts.");
        var current = artifact.TriggerEventPlans.Single(p => p.Trigger == journal.Plan.Trigger);
        var graph = artifact.TriggerPathGraph;
        var decided = new HashSet<Id>();
        for (var i = 0; i < choices.Length; i++)
        {
            var choice = choices[i];
            if (choice is null || !decided.Add(choice.Gate) || receipts[i].Port.Element != choice.Gate ||
                receipts[i].EventId != EventId(choice.Gate, choice.Option))
                throw new InvalidOperationException("Invalid switch delivery identity.");
            var option = switches[choice.Gate].Options.Single(o => o.Id == choice.Option);
            graph = Select(graph, choice.Gate, option);
            var next = Expand(artifact, graph, current.Trigger);
            if (choice.Excluded is null || !current.Ports.Except(next.Ports).SequenceEqual(choice.Excluded))
                throw new InvalidOperationException("Invalid switch exclusion list.");
            current = next;
        }
        if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(current), JsonSerializer.SerializeToNode(journal.Plan)))
            throw new InvalidOperationException("Switch decisions do not match the remaining plan.");
        return new TriggerPortPlan(artifact, current, graph, decided);
    }

    private static string EventId(Id gate, Id option) => $"Switch:{gate}:{option}";

    public static void Commit(OrchestrationArtifact artifact, OrchestrationInstance instance, TriggerPortPlan plan,
        SwitchGateArtifact gate, SwitchOptionArtifact option)
    {
        var choices = Read(instance);
        var journal = TriggerEventJournalState.Read(instance);
        var receipt = journal.Append(EventId(gate.Id, option.Id), new(gate.Id, TriggerEventPortKind.GateCompleted));
        if (ReferenceEquals(journal, receipt)) return;
        var selected = Select(plan.Graph, gate.Id, option);
        var previous = receipt.Freeze();
        var next = Expand(artifact, selected, previous.Plan.Trigger);
        var excluded = previous.Plan.Ports.Except(next.Ports).ToArray();
        var updated = choices.Append(new Choice(gate.Id, option.Id, excluded)).ToArray();
        _ = new TriggerPortPlan(artifact, next, selected, updated.Select(x => x.Gate).ToHashSet());
        // Reject a choice that would retract work or invalidate an already observed prerequisite.
        var narrowed = TriggerEventJournal.Restore(previous with { Plan = next });
        var data = JsonSerializer.SerializeToNode(updated);
        TriggerEventJournalState.ApplySelection(instance, narrowed);
        instance.Metadata[Key] = data;
        instance.TotalTaskCount = next.Ports.Count(p => p.Kind == TriggerEventPortKind.TaskStarted);
    }

    private static TriggerPathGraphArtifact Select(TriggerPathGraphArtifact graph, Id gate, SwitchOptionArtifact option)
        => graph with { Edges = graph.Edges.Where(e => e.From != gate || e.To == option.Target).ToArray() };

    private static TriggerEventPlanArtifact Expand(OrchestrationArtifact artifact, TriggerPathGraphArtifact graph, Id trigger)
        => TriggerEventGraph.Expand(graph, trigger, artifact.StageDefinitions.Select(s => s.Id),
            artifact.StageDefinitions.SelectMany(s => s.TaskDefinitions.Select(t => (t.Id, s.Id))),
            (artifact.NormalizationGates ?? []).Select(g => g.Id).Concat(artifact.SwitchGates.Select(g => g.Id))).Freeze();
}
