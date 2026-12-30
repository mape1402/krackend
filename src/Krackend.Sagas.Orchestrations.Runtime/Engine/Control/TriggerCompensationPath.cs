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
        ResolvedOrchestrationArtifact resolved, IEnumerable<TaskExecution> executions, IEnumerable<StageExecution> stages)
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
        var pending = new Dictionary<Id, TaskExecution>();
        foreach (var row in executions)
        {
            var id = TriggerPortState.DefinitionId(row);
            if (row.OrchestrationInstanceId != instance.Id ||
                !scopes.TryGetValue(row.StageExecutionId, out var scope) || scope.OrchestrationInstanceId != instance.Id ||
                !plan.Tasks.TryGetValue(id, out var definition) || definition.Stage.Key != scope.StageKey ||
                definition.Task.Key != row.TaskKey)
                throw new InvalidOperationException("Execution does not match the pinned graph.");
            if (row.Status == TaskExecutionStatus.Completed)
            {
                if (!rows.TryAdd(id, row)) throw new InvalidOperationException("Duplicate completed graph task.");
            }
            else if (definition.Task.LinkedCall is not null && !pending.TryAdd(id, row))
                throw new InvalidOperationException("Duplicate pending child.");
        }
        var ordered = new List<TaskExecution>();
        // Fence outstanding children before undoing any completed work. A timeout
        // or a lost delivery acknowledgement does not prove the child never ran.
        foreach (var receipt in journal.Events.Reverse().Where(e => e.Port.Kind == TriggerEventPortKind.TaskStarted))
        {
            var id = receipt.Port.Element;
            if (plan.Tasks[id].Task.LinkedCall is null || rows.ContainsKey(id)) continue;
            if (!pending.Remove(id, out var child))
                throw new InvalidOperationException("Missing started child execution.");
            if (child.LastAttemptNumber > 0 &&
                plan.Tasks[id].Task.LinkedCall.DetachedPolicy != DetachedChildPolicy.LeaveRunning) ordered.Add(child);
        }
        if (pending.Count != 0) throw new InvalidOperationException("Child execution lacks a start receipt.");
        foreach (var receipt in journal.Events.Reverse().Where(e => e.Port.Kind == TriggerEventPortKind.TaskCompleted))
        {
            if (!rows.Remove(receipt.Port.Element, out var row))
                throw new InvalidOperationException("Missing completed task for graph receipt.");
            _ = TriggerPortState.Payload(instance, receipt.Port.Element, false);
            if (plan.Tasks[receipt.Port.Element].Task.LinkedCall?.DetachedPolicy != DetachedChildPolicy.LeaveRunning)
                ordered.Add(row);
        }
        if (rows.Count != 0) throw new InvalidOperationException("Completed task lacks a graph receipt.");
        return new(ordered.ToArray(), artifact.TriggerBindings.Single(t => t.IsEnabled && t.Id == journal.Plan.Trigger),
            envelope["payload"]?.ToJsonString());
    }
}
