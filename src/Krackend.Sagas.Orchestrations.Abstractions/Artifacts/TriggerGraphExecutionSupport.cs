namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Shared Review/runtime checks for the execution semantics supported by port plans.</summary>
public static class TriggerGraphExecutionSupport
{
    /// <summary>Rejects unsupported legacy task policies before freezing a graph for execution.</summary>
    public static void Validate(TriggerEventPlanArtifact plan, IReadOnlyList<StageArtifact> stages,
        IReadOnlyList<OrchestrationCallArtifact> calls)
    {
        var enabled = stages.Where(stage => stage.IsEnabled).ToArray();
        if (enabled.Select(s => s.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != enabled.Length ||
            enabled.Any(s => s.TaskDefinitions.Select(t => t.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != s.TaskDefinitions.Count))
            throw new ArgumentException("A graph requires unique stage and scoped task keys.");
        var selected = plan.Ports.Select(p => p.Element).ToHashSet();
        foreach (var stage in enabled.Where(s => selected.Contains(s.Id)))
        {
            if (stage.ExecutionCondition?.IsEnabled == true || stage.BranchRules?.Count > 0)
                throw new ArgumentException($"Stage {stage.Id} requires explicit graph alternatives for legacy conditions and branches.");
            foreach (var task in stage.TaskDefinitions.Where(t => selected.Contains(t.Id)))
            {
                var call = calls?.SingleOrDefault(call => call.Task == task.Id);
                if (call is { WaitForCompletion: false } &&
                    (call.DetachedPolicy is not { } policy || !Enum.IsDefined(policy)))
                    throw new ArgumentException($"Task {task.Id} requires an explicit detached compensation policy.");
                var detached = call is { WaitForCompletion: false };
                if (task.ExecutionCondition?.IsEnabled == true || task.ParallelGroupId.HasValue ||
                    task.OnErrorPolicy == OnErrorPolicy.Continue || (task.DispatchType == TaskDispatchType.FireAndForget && !detached))
                    throw new ArgumentException($"Task {task.Id} requires an execution policy supported by the graph.");
            }
        }
    }
}
