#nullable enable

using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Zoorce.Web.UI.Diagrams;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;

/// <summary>Builds a compact, immutable review map from the exact version being approved.</summary>
public sealed class ReviewRoadmapBuilder
{
    private const int MaximumNodes = 1000;
    private static decimal FirstColumnX => 44;
    private static decimal ColumnGap => 270;
    private static decimal CenterY => 128;
    private static decimal LaneGap => 132;

    public ReviewRoadmap Build(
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
        var nodeCount = triggers.Count + stages.Count + taskCount + (groupCount * 2);
        if (nodeCount > MaximumNodes)
            throw new InvalidOperationException($"The review contains {nodeCount} roadmap nodes; the viewer supports at most {MaximumNodes}.");

        var nodes = new List<ZoorceDiagramNode>(nodeCount);
        var edges = new List<ZoorceDiagramEdge>(nodeCount * 2);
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
            nodes.Add(Node(nodeId, ZoorceDiagramNodeKinds.InputOutput,
                string.IsNullOrWhiteSpace(trigger.Key) ? trigger.TriggerType.ToString() : trigger.Key,
                FirstColumnX, y, trigger.IsEnabled ? ZoorceDiagramTone.Success : ZoorceDiagramTone.Neutral,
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
            nodes.Add(Node(stageId, ZoorceDiagramNodeKinds.Subprocess, stage.Name, x, CenterY,
                stage.IsEnabled ? ZoorceDiagramTone.Info : ZoorceDiagramTone.Neutral,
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
            foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, stageId);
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
                    nodes.Add(Node(splitId, ZoorceDiagramNodeKinds.Connector, "Parallel", x, CenterY,
                        ZoorceDiagramTone.Warning, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel split",
                            ["Group"] = task.ParallelGroupId,
                            ["Tasks"] = groupTasks.Length.ToString()
                        }));
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, splitId);
                    x += ColumnGap;
                    for (var index = 0; index < groupTasks.Length; index++)
                    {
                        var taskY = CenterY + ((index - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, groupTasks[index], x, taskY);
                        AddEdge(edges, edgePairs, splitId, taskNode);
                    }
                    x += ColumnGap;
                    var joinId = $"parallel-join-{task.ParallelGroupId}";
                    nodes.Add(Node(joinId, ZoorceDiagramNodeKinds.Connector, "Continue", x, CenterY,
                        ZoorceDiagramTone.Warning, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel join",
                            ["Group"] = task.ParallelGroupId,
                            ["Tasks"] = groupTasks.Length.ToString()
                        }));
                    foreach (var groupTask in groupTasks) AddEdge(edges, edgePairs, $"task-{groupTask.Id}", joinId);
                    frontier = [joinId];
                    x += ColumnGap;
                    continue;
                }

                var taskId = AddTask(nodes, task, x, CenterY);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, taskId);
                frontier = [taskId];
                x += ColumnGap;
            }
        }

        return new ReviewRoadmap(
            new ZoorceDiagramDocument(1, nodes, edges, version ?? string.Empty,
                string.IsNullOrWhiteSpace(title) ? "Lifecycle review" : title,
                "Read-only orchestration roadmap used by this review"),
            triggers.Count, stages.Count, taskCount, groupCount);
    }

    private static string AddTask(List<ZoorceDiagramNode> nodes, TaskDefinitionModel task, decimal x, decimal y)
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
        nodes.Add(Node(id, ZoorceDiagramNodeKinds.Process, task.Name, x, y,
            task.IsEnabled ? ZoorceDiagramTone.Primary : ZoorceDiagramTone.Neutral,
            data));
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
                data["Origin"] = messaging.Topic;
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

    private static ZoorceDiagramNode Node(string id, string kind, string title, decimal x, decimal y,
        ZoorceDiagramTone tone, IReadOnlyDictionary<string, string?> data)
        => new(id, kind, string.IsNullOrWhiteSpace(title) ? id : title, new ZoorceDiagramPoint(x, y),
            data.GetValueOrDefault("Description"), tone, false, null, data, null, data.GetValueOrDefault("Key"));

    private static void AddEdge(List<ZoorceDiagramEdge> edges, HashSet<string> pairs, string from, string to)
    {
        if (!pairs.Add($"{from}\u001f{to}")) return;
        edges.Add(new ZoorceDiagramEdge($"edge-{edges.Count + 1}", from, to, null,
            ZoorceDiagramTone.Neutral, null, null, ZoorceDiagramPortSide.Auto, ZoorceDiagramPortSide.Auto));
    }

    private static string YesNo(bool value) => value ? "Yes" : "No";
}

public sealed record ReviewRoadmap(
    ZoorceDiagramDocument Document,
    int TriggerCount,
    int StageCount,
    int TaskCount,
    int ParallelGroupCount);
