#nullable enable

using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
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
            nodes.Add(Node(nodeId, ZoorceDiagramNodeKinds.InputOutput,
                string.IsNullOrWhiteSpace(trigger.Key) ? trigger.TriggerType.ToString() : trigger.Key,
                FirstColumnX, y, trigger.IsEnabled ? ZoorceDiagramTone.Success : ZoorceDiagramTone.Neutral,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Trigger",
                    ["Type"] = trigger.TriggerType.ToString(),
                    ["Enabled"] = YesNo(trigger.IsEnabled),
                    ["Description"] = trigger.Description
                }));
            frontier.Add(nodeId);
        }

        var x = orderedTriggers.Length == 0 ? FirstColumnX : FirstColumnX + ColumnGap;
        foreach (var stage in stages.OrderBy(stage => stage.Order).ThenBy(stage => stage.Key, StringComparer.Ordinal))
        {
            var stageId = $"stage-{stage.Id}";
            var stageTasks = tasksByStage.GetValueOrDefault(stage.Id) ?? Array.Empty<TaskDefinitionModel>();
            nodes.Add(Node(stageId, ZoorceDiagramNodeKinds.Subprocess, stage.Name, x, CenterY,
                stage.IsEnabled ? ZoorceDiagramTone.Info : ZoorceDiagramTone.Neutral,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Stage",
                    ["Key"] = stage.Key,
                    ["Order"] = stage.Order.ToString(),
                    ["Enabled"] = YesNo(stage.IsEnabled),
                    ["Tasks"] = stageTasks.Count.ToString(),
                    ["Condition"] = stage.HasExecutionCondition ? "Conditional" : "Always",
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
                        ZoorceDiagramTone.Warning, new Dictionary<string, string?> { ["Element"] = "Parallel split" }));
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
                        ZoorceDiagramTone.Warning, new Dictionary<string, string?> { ["Element"] = "Parallel join" }));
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
        nodes.Add(Node(id, ZoorceDiagramNodeKinds.Process, task.Name, x, y,
            task.IsEnabled ? ZoorceDiagramTone.Primary : ZoorceDiagramTone.Neutral,
            new Dictionary<string, string?>
            {
                ["Element"] = "Task",
                ["Key"] = task.Key,
                ["Order"] = task.Order.ToString(),
                ["Enabled"] = YesNo(task.IsEnabled),
                ["Kind"] = task.Kind.ToString(),
                ["Execution"] = task.ExecutionMode.ToString(),
                ["Dispatch"] = task.DispatchType.ToString(),
                ["Condition"] = task.HasExecutionCondition ? "Conditional" : "Always",
                ["Notes"] = task.Notes
            }));
        return id;
    }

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
