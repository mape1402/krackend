namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

/// <summary>Copies gates into a new version while preserving schema contracts and remapping local identities.</summary>
internal static class NormalizationGateRemapper
{
    public static (IReadOnlyList<NormalizationGateArtifact> Gates, IReadOnlyDictionary<Id, Id> GateIds) Copy(
        IReadOnlyList<NormalizationGateArtifact> gates, IReadOnlyDictionary<Id, Id> localIds)
    {
        var source = gates ?? [];
        var gateIds = source.ToDictionary(gate => gate.Id, _ => Id.New());
        SchemaBindingArtifact CopyBinding(SchemaBindingArtifact binding) => binding is null ? null : binding with
        {
            Id = Id.New(),
            ElementId = gateIds.TryGetValue(binding.ElementId, out var gateId) ? gateId
                : localIds.TryGetValue(binding.ElementId, out var mapped) ? mapped : binding.ElementId
        };
        return (source.Select(gate => gate with
        {
            Id = gateIds[gate.Id],
            CanonicalOutput = CopyBinding(gate.CanonicalOutput),
            Inputs = gate.Inputs?.Select(input => input with { InputSchema = CopyBinding(input.InputSchema) }).ToArray()
        }).ToArray(), gateIds);
    }

    public static void ValidateSwitches(TriggerPathGraphArtifact graph, IReadOnlyList<SwitchGateArtifact> switches)
    {
        if (switches is not { Count: > 0 }) return;
        if (graph is null)
            throw new InvalidOperationException("A switch requires a trigger graph.");
        if (switches.Any(s => s is null) || switches.Select(s => s.Id).Distinct().Count() != switches.Count)
            throw new InvalidOperationException("Invalid or duplicate switch identity.");
        foreach (var gate in switches) gate.ValidateConnections(graph);
    }

    public static void CopyGraph(TriggerPathGraphArtifact graph, IReadOnlyList<SwitchGateArtifact> switches,
        Dictionary<Id, Id> localIds, IReadOnlyDictionary<Id, Id> gateIds, OrchestrationVersion target)
    {
        foreach (var pair in gateIds) localIds.Add(pair.Key, pair.Value);
        foreach (var gate in switches ?? []) localIds.Add(gate.Id, Id.New());
        foreach (var entry in graph.CallableEntries ?? []) localIds.Add(entry.Id, Id.New());
        Id Map(Id id) => localIds.TryGetValue(id, out var mapped) ? mapped
            : throw new InvalidOperationException($"Unknown trigger graph reference {id}.");
        SchemaBindingArtifact Binding(SchemaBindingArtifact binding) => binding is null
            ? throw new InvalidOperationException("A switch or join binding is missing.")
            : binding with { Id = Id.New(), ElementId = localIds.GetValueOrDefault(binding.ElementId, binding.ElementId) };

        target.SwitchGates = switches?.Select(gate => gate with
        {
            Id = Map(gate.Id),
            Options = gate.Options.Select(option => option with
            {
                Id = Id.New(), Target = Map(option.Target), PayloadSchema = Binding(option.PayloadSchema)
            }).ToArray()
        }).ToArray();
        target.TriggerPathGraph = new TriggerPathGraphArtifact(
            graph.Nodes.Select(Map).ToArray(),
            graph.Edges.Select(e => new TriggerPathEdgeArtifact(Map(e.From), Map(e.To))).ToArray(),
            graph.Entries.Select(e => new TriggerPathEntryArtifact(Map(e.Trigger), Map(e.Entry))).ToArray())
        {
            Calls = graph.Calls?.Select(call => call with { Task = Map(call.Task) }).ToArray(),
            CallableEntries = graph.CallableEntries?.Select(entry => entry with
            {
                Id = Map(entry.Id), EntryNode = Map(entry.EntryNode),
                Request = Binding(entry.Request), Result = Binding(entry.Result)
            }).ToArray(),
            Terminals = graph.Terminals?.Select(t => t with { Node = Map(t.Node) }).ToArray(),
            Joins = graph.Joins?.Select(j => j with
            {
                Target = j.Target with { Element = Map(j.Target.Element) },
                Sources = j.Sources.Select(Map).ToArray(),
                PayloadSource = j.PayloadSource is Id source ? Map(source) : null,
                CanonicalPayload = Binding(j.CanonicalPayload)
            }).ToArray()
        };
    }
}
