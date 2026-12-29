namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

/// <summary>One instance's selected path. Containment edges constrain timing but never select payloads.</summary>
internal sealed class TriggerPortPlan
{
    private readonly TriggerPathGraphArtifact _graph;
    private readonly IReadOnlySet<Id> _selected;
    private readonly Dictionary<Id, SchemaContractSnapshotArtifact> _contracts = [];
    private readonly SchemaContractSnapshotArtifact _triggerContract;
    public Dictionary<Id, StageArtifact> Stages { get; }
    public Dictionary<Id, (StageArtifact Stage, TaskArtifact Task)> Tasks { get; }
    public Dictionary<Id, NormalizationGateArtifact> Gates { get; }

    public TriggerPathGraphArtifact Graph => _graph;
    public Dictionary<Id, SwitchGateArtifact> Switches { get; }

    public TriggerPortPlan(OrchestrationArtifact artifact, TriggerEventPlanArtifact plan,
        TriggerPathGraphArtifact projected = null, IReadOnlySet<Id> decided = null)
    {
        _graph = projected ?? artifact.TriggerPathGraph;
        _graph.ValidateAuthoredLeaves();
        _selected = _graph.ToGraph().ReachableFrom(plan.Trigger);
        var trigger = artifact.TriggerBindings.Single(x => x.Id == plan.Trigger && x.IsEnabled);
        _triggerContract = (trigger.TriggerChannel as EventTriggerChannelArtifact)?.SchemaBinding?.Snapshot;
        Stages = artifact.StageDefinitions.Where(s => s.IsEnabled).ToDictionary(s => s.Id);
        Tasks = Stages.Values.SelectMany(s => s.TaskDefinitions.Where(t => t.IsEnabled)
            .Select(t => (Stage: s, Task: t))).ToDictionary(x => x.Task.Id);
        Gates = (artifact.NormalizationGates ?? []).ToDictionary(g => g.Id);
        Switches = (artifact.SwitchGates ?? []).ToDictionary(s => s.Id);
        if (Stages.Values.Select(s => s.Key).Distinct(StringComparer.Ordinal).Count() != Stages.Count ||
            Stages.Values.Any(s => s.TaskDefinitions.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count() != s.TaskDefinitions.Count))
            throw new ArgumentException("Graph execution requires unique stage and scoped task keys.");
        var expected = TriggerEventGraph.Expand(_graph, plan.Trigger, Stages.Keys,
            Tasks.Values.Select(pair => (pair.Task.Id, pair.Stage.Id)), Gates.Keys.Concat(Switches.Keys)).Freeze();
        if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(plan)))
            throw new InvalidOperationException("The journal does not match the selected artifact path.");
        foreach (var port in plan.Ports)
        {
            if (port.Kind == TriggerEventPortKind.StageEntered &&
                (Stages[port.Element].ExecutionCondition?.IsEnabled == true || Stages[port.Element].BranchRules?.Count > 0))
                throw new NotSupportedException("Legacy stage conditions and branch rules require graph alternatives.");
            if (port.Kind != TriggerEventPortKind.TaskStarted) continue;
            var task = Tasks[port.Element].Task;
            if (task.ExecutionCondition?.IsEnabled == true || task.DispatchType == TaskDispatchType.FireAndForget ||
                task.ParallelGroupId.HasValue || task.OnErrorPolicy == OnErrorPolicy.Continue)
                throw new NotSupportedException("This task requires unsupported graph execution semantics.");
        }
        var unresolved = Switches.Keys.Where(id => _selected.Contains(id) && decided?.Contains(id) != true).ToHashSet();
        TriggerJoinArtifact.Validate(artifact.TriggerPathGraph, plan, Contract, _graph, unresolved);
        foreach (var gate in Switches.Values.Where(s => _selected.Contains(s.Id)))
        {
            var incoming = Incoming(gate.Id);
            if (!NormalizationGateArtifact.HasIdentity(incoming) ||
                gate.Options.Any(o => o.PayloadSchema.Snapshot is not { } snapshot ||
                    !NormalizationGateArtifact.SameIdentity(incoming, snapshot)))
                throw new ArgumentException($"Switch {gate.Id} cannot implicitly change the incoming contract.");
        }
        foreach (var gate in Gates.Values.Where(gate => _selected.Contains(gate.Id)))
            gate.SelectInput(Incoming(gate.Id));
    }

    public bool HasFailure => _graph.Terminals.Any(t => _selected.Contains(t.Node) && t.Outcome == TriggerPathTerminalOutcome.Failure);

    private HashSet<Id> ActiveSources(Id target) =>
        _graph.Edges.Where(e => e.To == target && _selected.Contains(e.From)).Select(e => e.From).ToHashSet();

    private Id? Source(Id target)
    {
        var join = _graph.Joins?.SingleOrDefault(j => j.Target.Element == target);
        if (!_selected.Contains(target)) return null;
        return join is null
            ? _graph.Edges.Where(e => e.To == target && _selected.Contains(e.From)).Select(e => (Id?)e.From).SingleOrDefault()
            : join.SelectSource(ActiveSources(target));
    }

    public SchemaContractSnapshotArtifact Incoming(Id target) =>
        _graph.Joins?.SingleOrDefault(j => j.Target.Element == target)?.CanonicalPayload.Snapshot ??
        (Source(target) is Id source ? Contract(source) : _triggerContract);

    private SchemaContractSnapshotArtifact Contract(Id id)
    {
        if (_contracts.TryGetValue(id, out var cached)) return cached;
        if (Gates.TryGetValue(id, out var gate)) return _contracts[id] = gate.CanonicalOutput.Snapshot;
        if (Stages.ContainsKey(id) || Switches.ContainsKey(id)) return _contracts[id] = Incoming(id);
        var messaging = Tasks[id].Task.Configuration as MessagingTaskConfigurationArtifact;
        return _contracts[id] = (messaging?.ResponseSchemaBinding ?? messaging?.SchemaBinding)?.Snapshot;
    }

    public async Task<(Id? Source, JsonNode Payload)> InputAsync(OrchestrationInstance instance, Id target,
        IOrchestrationSchemaSnapshotValidator validator, CancellationToken cancellationToken)
    {
        var source = Source(target);
        JsonNode Read(Id id)
        {
            if (!Gates.ContainsKey(id)) return TriggerPortState.Payload(instance, id, Stages.ContainsKey(id) || Switches.ContainsKey(id));
            var result = TriggerEventJournalState.ReadGate(instance, id)
                ?? throw new InvalidOperationException("Missing normalization output.");
            if (result.OutputContract != Gates[id].CanonicalOutput.Snapshot)
                throw new InvalidOperationException("Gate output contract drift.");
            return result.OutputPayload;
        }
        var trigger = instance.SnapshotPayload?["trigger"] as JsonObject;
        if (trigger is null || !trigger.ContainsKey("payload")) throw new InvalidOperationException("Missing trigger input.");
        var payload = source.HasValue ? Read(source.Value) : trigger["payload"]?.DeepClone();
        var join = _graph.Joins?.SingleOrDefault(j => j.Target.Element == target);
        if (join is not null && _selected.Contains(target))
        {
            if (validator is null) throw new InvalidOperationException("Canonical payload validation is unavailable.");
            foreach (var id in ActiveSources(target))
            {
                var check = await validator.ValidateAsync(join.CanonicalPayload, Read(id), "TriggerJoin", cancellationToken);
                if (!check.Succeeded) throw new InvalidJoinPayloadException(target, id);
            }
        }
        return (source, payload);
    }
}

internal sealed class InvalidJoinPayloadException(Id target, Id source)
    : InvalidOperationException($"Invalid canonical payload from {source} at join {target}.");
