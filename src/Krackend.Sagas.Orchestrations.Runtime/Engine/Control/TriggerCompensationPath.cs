namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

/// <summary>Validate the whole forward history before dispatching any undo command.</summary>
internal sealed record TriggerCompensationPath(TaskExecution[] Tasks, TriggerBindingArtifact Trigger, string RawPayload)
{
    internal static TriggerCompensationPath Restore(OrchestrationInstance instance,
        ResolvedOrchestrationArtifact resolved, IEnumerable<TaskExecution> completed, IEnumerable<StageExecution> stages)
    {
        var artifact = resolved.Artifact;
        var journal = TriggerEventJournalState.Read(instance)?.Freeze()
            ?? throw new InvalidOperationException("Missing forward history for graph compensation.");
        if (artifact.CompensationPlan is not null ||
            instance.RuntimeOrchestrationArtifactId != resolved.RuntimeArtifact.Id ||
            instance.OrchestrationVersion != resolved.RuntimeArtifact.Version.ToString() ||
            !instance.Metadata.TryGetValue("TriggerBindingId", out var binding) ||
            !Ulid.TryParse(binding?.ToString(), out var trigger) || new Id(trigger) != journal.Plan.Trigger)
            throw new InvalidOperationException("Graph compensation requires the initiating trigger and pinned artifact.");
        if (instance.SnapshotPayload?["trigger"] is not JsonObject envelope || !envelope.ContainsKey("payload"))
            throw new InvalidOperationException("Missing initiating trigger payload.");
        var plan = TriggerSwitchPath.Restore(artifact, instance, journal);
        var scopes = stages.ToDictionary(s => s.Id);
        var rows = new Dictionary<Id, TaskExecution>();
        foreach (var row in completed)
        {
            var id = TriggerPortState.DefinitionId(row);
            if (row.Status != TaskExecutionStatus.Completed || row.OrchestrationInstanceId != instance.Id ||
                !scopes.TryGetValue(row.StageExecutionId, out var scope) || scope.OrchestrationInstanceId != instance.Id ||
                !plan.Tasks.TryGetValue(id, out var definition) || definition.Stage.Key != scope.StageKey ||
                definition.Task.Key != row.TaskKey || !rows.TryAdd(id, row))
                throw new InvalidOperationException("Completed execution does not match the pinned graph.");
        }
        var ordered = new List<TaskExecution>();
        foreach (var receipt in journal.Events.Reverse().Where(e => e.Port.Kind == TriggerEventPortKind.TaskCompleted))
        {
            if (!rows.Remove(receipt.Port.Element, out var row))
                throw new InvalidOperationException("Missing completed task for graph receipt.");
            _ = TriggerPortState.Payload(instance, receipt.Port.Element, false);
            ordered.Add(row);
        }
        if (rows.Count != 0) throw new InvalidOperationException("Completed task lacks a graph receipt.");
        return new(ordered.ToArray(), artifact.TriggerBindings.Single(t => t.IsEnabled && t.Id == journal.Plan.Trigger),
            envelope["payload"]?.ToJsonString());
    }
}
