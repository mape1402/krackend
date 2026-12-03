#nullable enable

using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;

/// <summary>Builds a compact, immutable review map from the exact version being approved.</summary>
public sealed class ReviewRoadmapBuilder
{
    private const int MaximumNodes = 1000;
    private static decimal FirstColumnX => 44;
    private static decimal ColumnGap => 270;
    private static decimal CenterY => 128;
    private static decimal LaneGap => 132;

    public OrchestrationRoadmap Build(
        string version,
        string title,
        IReadOnlyCollection<TriggerBindingModel> triggers,
        IReadOnlyCollection<StageDefinitionModel> stages,
        IReadOnlyDictionary<string, IReadOnlyCollection<TaskDefinitionModel>> tasksByStage)
    {
        ArgumentNullException.ThrowIfNull(triggers);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(tasksByStage);

        var taskCount = tasksByStage.Values.Sum(tasks => tasks.Count);
        var groupCount = tasksByStage.Values.SelectMany(tasks => tasks)
            .Where(task => !string.IsNullOrWhiteSpace(task.ParallelGroupId))
            .Select(task => task.ParallelGroupId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var conditionCount = stages.Count(stage => stage.HasExecutionCondition && stage.ExecutionCondition is not null) +
            tasksByStage.Values.Sum(tasks => tasks.Count(task => task.HasExecutionCondition && task.ExecutionCondition is not null));
        var nodeCount = triggers.Count + stages.Count + taskCount + (groupCount * 2) + conditionCount;
        if (nodeCount > MaximumNodes)
            throw new InvalidOperationException($"The review contains {nodeCount} roadmap nodes; the viewer supports at most {MaximumNodes}.");

        var nodes = new List<OrchestrationRoadmapNode>(nodeCount);
        var edges = new List<OrchestrationRoadmapEdge>(nodeCount * 2);
        var edgePairs = new HashSet<string>(StringComparer.Ordinal);
        var frontier = new List<string>();
        var orderedTriggers = triggers.OrderBy(trigger => trigger.Key, StringComparer.Ordinal).ToArray();

        for (var index = 0; index < orderedTriggers.Length; index++)
        {
            var trigger = orderedTriggers[index];
            var nodeId = $"trigger-{trigger.Id}";
            var y = CenterY + ((index - ((orderedTriggers.Length - 1) / 2m)) * LaneGap);
            var triggerData = new Dictionary<string, string?>
            {
                ["Element"] = "Trigger",
                ["Key"] = trigger.Key,
                ["Type"] = trigger.TriggerType.ToString(),
                ["Enabled"] = YesNo(trigger.IsEnabled),
                ["Compensation"] = Compensation(trigger.CompensationDefinition),
                ["Description"] = trigger.Description
            };
            AddTriggerChannel(triggerData, trigger.TriggerChannel);
            nodes.Add(Node(nodeId, OrchestrationRoadmapNodeKind.Trigger,
                string.IsNullOrWhiteSpace(trigger.Key) ? trigger.TriggerType.ToString() : trigger.Key,
                FirstColumnX, y, trigger.IsEnabled,
                triggerData));
            frontier.Add(nodeId);
        }

        var x = orderedTriggers.Length == 0 ? FirstColumnX : FirstColumnX + ColumnGap;
        foreach (var stage in stages.OrderBy(stage => stage.Order).ThenBy(stage => stage.Key, StringComparer.Ordinal))
        {
            var stageId = $"stage-{stage.Id}";
            var stageTasks = tasksByStage.GetValueOrDefault(stage.Id) ?? Array.Empty<TaskDefinitionModel>();
            var stageParallelGroups = stageTasks
                .Where(task => !string.IsNullOrWhiteSpace(task.ParallelGroupId))
                .Select(task => task.ParallelGroupId)
                .Distinct(StringComparer.Ordinal)
                .Count();
            nodes.Add(Node(stageId, OrchestrationRoadmapNodeKind.Stage, stage.Name, x, CenterY,
                stage.IsEnabled,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Stage",
                    ["Key"] = stage.Key,
                    ["Order"] = stage.Order.ToString(),
                    ["Enabled"] = YesNo(stage.IsEnabled),
                    ["Tasks"] = stageTasks.Count.ToString(),
                    ["Parallel groups"] = stageParallelGroups.ToString(),
                    ["Condition"] = Condition(stage.HasExecutionCondition, stage.ExecutionCondition),
                    ["Description"] = stage.Description
                }));
            var stageEntry = AddExecutionCondition(nodes, edges, edgePairs,
                $"condition-stage-{stage.Id}", stage.HasExecutionCondition, stage.ExecutionCondition,
                stageId, stageId, "Stage");
            foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, stageEntry);
            frontier = [stageId];
            x += ColumnGap;

            var orderedTasks = stageTasks.OrderBy(task => task.Order).ThenBy(task => task.Key, StringComparer.Ordinal).ToArray();
            var consumedGroups = new HashSet<string>(StringComparer.Ordinal);
            foreach (var task in orderedTasks)
            {
                if (!string.IsNullOrWhiteSpace(task.ParallelGroupId))
                {
                    if (!consumedGroups.Add(task.ParallelGroupId)) continue;
                    var groupTasks = orderedTasks.Where(item => string.Equals(item.ParallelGroupId, task.ParallelGroupId, StringComparison.Ordinal)).ToArray();
                    var splitId = $"parallel-split-{task.ParallelGroupId}";
                    nodes.Add(Node(splitId, OrchestrationRoadmapNodeKind.ParallelSplit, "Parallel", x, CenterY,
                        true, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel split",
                            ["Group"] = task.ParallelGroupId,
                            ["Tasks"] = groupTasks.Length.ToString()
                        }, stageId));
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, splitId);
                    x += ColumnGap;
                    for (var index = 0; index < groupTasks.Length; index++)
                    {
                        var taskY = CenterY + ((index - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, edges, edgePairs, groupTasks[index], x, taskY, stageId);
                        AddEdge(edges, edgePairs, splitId, taskNode.EntryNodeId);
                    }
                    x += ColumnGap;
                    var joinId = $"parallel-join-{task.ParallelGroupId}";
                    nodes.Add(Node(joinId, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", x, CenterY,
                        true, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel join",
                            ["Group"] = task.ParallelGroupId,
                            ["Tasks"] = groupTasks.Length.ToString()
                        }, stageId));
                    foreach (var groupTask in groupTasks) AddEdge(edges, edgePairs, $"task-{groupTask.Id}", joinId);
                    frontier = [joinId];
                    x += ColumnGap;
                    continue;
                }

                var taskId = AddTask(nodes, edges, edgePairs, task, x, CenterY, stageId);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, taskId.EntryNodeId);
                frontier = [taskId.TaskNodeId];
                x += ColumnGap;
            }
        }

        return new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, nodes, edges, version ?? string.Empty,
                string.IsNullOrWhiteSpace(title) ? "Lifecycle review" : title,
                "Read-only orchestration roadmap used by this review"),
            triggers.Count, stages.Count, taskCount, groupCount, 0);
    }

    private static TaskNodes AddTask(List<OrchestrationRoadmapNode> nodes,
        List<OrchestrationRoadmapEdge> edges, HashSet<string> edgePairs,
        TaskDefinitionModel task, decimal x, decimal y, string parentNodeId)
    {
        var id = $"task-{task.Id}";
        var data = new Dictionary<string, string?>
        {
            ["Element"] = "Task",
            ["Key"] = task.Key,
            ["Order"] = task.Order.ToString(),
            ["Enabled"] = YesNo(task.IsEnabled),
            ["Kind"] = task.Kind.ToString(),
            ["Execution"] = task.ExecutionMode.ToString(),
            ["Dispatch"] = task.DispatchType.ToString(),
            ["Condition"] = Condition(task.HasExecutionCondition, task.ExecutionCondition),
            ["Parallel group"] = string.IsNullOrWhiteSpace(task.ParallelGroupId) ? "None" : task.ParallelGroupId,
            ["Transformation"] = task.HasTransformation && task.Transformation is not null
                ? task.Transformation.Engine.ToString()
                : "None",
            ["Retries"] = task.RetryPolicy?.MaxRetries.ToString() ?? "0",
            ["Retry strategy"] = task.RetryPolicy?.StrategyType.ToString() ?? "None",
            ["Retry delay"] = task.RetryPolicy?.Strategy is FixedRetryStrategy fixedRetry
                ? fixedRetry.Delay.ToString()
                : null,
            ["Retryable errors"] = task.RetryPolicy?.RetryableErrorCodes?.Count > 0
                ? string.Join(", ", task.RetryPolicy.RetryableErrorCodes)
                : "Any",
            ["Stop on non-retryable"] = YesNo(task.RetryPolicy?.StopOnNonRetryableError == true),
            ["Timeout"] = task.TimeoutPolicy?.Timeout.ToString() ?? "Runtime default",
            ["Timeout behavior"] = task.TimeoutPolicy?.TimeoutBehavior.ToString() ?? "Runtime default",
            ["On error"] = task.OnErrorPolicy.ToString(),
            ["Compensation"] = Compensation(task.CompensationDefinition),
            ["Notes"] = task.Notes
        };
        AddTaskConfiguration(data, task.Configuration);
        nodes.Add(Node(id, OrchestrationRoadmapNodeKind.Task, task.Name, x, y,
            task.IsEnabled,
            data, parentNodeId));
        var entry = AddExecutionCondition(nodes, edges, edgePairs,
            $"condition-task-{task.Id}", task.HasExecutionCondition, task.ExecutionCondition,
            id, parentNodeId, "Task");
        return new TaskNodes(entry, id);
    }

    private static string AddExecutionCondition(List<OrchestrationRoadmapNode> nodes,
        List<OrchestrationRoadmapEdge> edges, HashSet<string> edgePairs, string id,
        bool enabled, ExecutionCondition? condition, string targetNodeId, string parentNodeId, string scope)
    {
        if (!enabled || condition is null) return targetNodeId;
        nodes.Add(Node(id, OrchestrationRoadmapNodeKind.Condition, $"Run {scope.ToLowerInvariant()} when", 0m, 0m, true,
            new Dictionary<string, string?>
            {
                ["Element"] = "Condition",
                ["Condition kind"] = "Execution guard",
                ["Applies to"] = scope,
                ["Engine"] = condition.Engine.ToString(),
                ["Expression"] = (condition.Configuration as DslConditionConfiguration)?.Expression.ToString(),
                ["Target node"] = targetNodeId
            }, parentNodeId));
        AddEdge(edges, edgePairs, id, targetNodeId, "Pass");
        return id;
    }

    private static void AddTriggerChannel(IDictionary<string, string?> data, ITriggerChannel? channel)
    {
        if (channel is null) return;
        data["Channel"] = channel.GetType().Name.Replace("TriggerChannel", string.Empty, StringComparison.Ordinal);
        data["Schema"] = Schema(channel.SchemaBinding);
        if (channel is not EventTriggerChannel eventChannel) return;
        data["Origin"] = eventChannel.Topic;
        data["Event version"] = eventChannel.Version.ToString();
        data["Schema validation"] = YesNo(eventChannel.HasSchemaValidation);
        data["Payload validation"] = YesNo(eventChannel.HasValidation);
    }

    private static void AddTaskConfiguration(IDictionary<string, string?> data, ITaskConfiguration? configuration)
    {
        switch (configuration)
        {
            case MessagingTaskConfiguration messaging:
                data["Destination"] = messaging.Topic;
                data["Message version"] = messaging.Version.ToString();
                data["Schema"] = Schema(messaging.SchemaBinding);
                data["Request schema"] = Schema(messaging.RequestSchemaBinding);
                data["Response schema"] = Schema(messaging.ResponseSchemaBinding);
                data["Schema validation"] = YesNo(messaging.HasSchemaValidation);
                data["Request validation"] = YesNo(messaging.HasRequestValidation);
                data["Response validation"] = YesNo(messaging.HasResponseValidation);
                break;
            case HttpTaskConfiguration http:
                data["Endpoint"] = $"{http.Method} {http.RelativePath}".Trim();
                data["Base URL reference"] = http.BaseUrlVariableRef;
                data["Expected statuses"] = http.ExpectedStatusCodes.Count > 0
                    ? string.Join(", ", http.ExpectedStatusCodes)
                    : "Any success status";
                data["Synchronous response"] = YesNo(http.AllowSyncResponse);
                data["Schema"] = Schema(http.SchemaBinding);
                data["Schema validation"] = YesNo(http.HasSchemaValidation);
                break;
            case PluginTaskConfiguration plugin:
                data["Plugin"] = plugin.PluginId == default ? "Not assigned" : plugin.PluginId.ToString();
                break;
            case HumanApprovalTaskConfiguration:
                data["Configuration"] = "Human approval";
                break;
            case not null:
                data["Configuration"] = configuration.GetType().Name.Replace("TaskConfiguration", string.Empty, StringComparison.Ordinal);
                break;
        }
    }

    private static string Schema(SchemaBinding? binding)
    {
        if (binding is null || string.IsNullOrWhiteSpace(binding.ContractKey)) return "None";
        var result = $"{binding.ContractKey} {binding.ContractVersion}";
        if (!string.IsNullOrWhiteSpace(binding.RegistryProviderKey)) result += $" · {binding.RegistryProviderKey}";
        return result;
    }

    private static string Condition(bool enabled, ExecutionCondition? condition)
        => enabled && condition is not null ? condition.Engine.ToString() : "Always";

    private static string Compensation(CompensationDefinition? compensation)
        => compensation is null ? "None" : compensation.CompensationTaskKind.ToString();

    private static OrchestrationRoadmapNode Node(string id, OrchestrationRoadmapNodeKind kind, string title,
        decimal x, decimal y, bool isEnabled, IReadOnlyDictionary<string, string?> data, string? parentNodeId = null)
        => new(id, kind, string.IsNullOrWhiteSpace(title) ? id : title, new OrchestrationRoadmapPoint(x, y),
            isEnabled, data.GetValueOrDefault("Description"), data, data.GetValueOrDefault("Key"), parentNodeId);

    private static void AddEdge(List<OrchestrationRoadmapEdge> edges, HashSet<string> pairs, string from, string to,
        string? label = null, bool isBranch = false)
    {
        if (!pairs.Add($"{from}\u001f{to}")) return;
        edges.Add(new OrchestrationRoadmapEdge($"edge-{edges.Count + 1}", from, to, label, isBranch));
    }

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private sealed record TaskNodes(string EntryNodeId, string TaskNodeId);
}
