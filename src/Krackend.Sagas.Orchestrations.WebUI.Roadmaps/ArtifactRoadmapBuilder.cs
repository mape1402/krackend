#nullable enable

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Builds a transport-neutral, read-only execution map from an immutable artifact.</summary>
public sealed class ArtifactRoadmapBuilder
{
    private const int MaximumNodes = 1000;
    private const decimal FirstColumnX = 48;
    private const decimal ColumnGap = 286;
    private const decimal CenterY = 132;
    private const decimal LaneGap = 138;
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Deserializes an immutable artifact payload and builds its roadmap.</summary>
    public OrchestrationRoadmap Build(string artifactJson)
    {
        if (string.IsNullOrWhiteSpace(artifactJson)) throw new InvalidOperationException("The artifact payload is empty.");
        var artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(artifactJson, SerializerOptions)
            ?? throw new InvalidOperationException("The artifact payload is not an orchestration artifact.");
        if (artifact.TriggerBindings is null || artifact.StageDefinitions is null)
            throw new InvalidOperationException("The artifact payload is not an orchestration artifact.");
        return Build(artifact);
    }

    /// <summary>Builds a roadmap from an immutable orchestration artifact.</summary>
    public OrchestrationRoadmap Build(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.TriggerBindings is null || artifact.StageDefinitions is null)
        {
            throw new InvalidOperationException("The artifact payload is not an orchestration artifact.");
        }
        var nodeCount = artifact.TriggerBindings.Count + artifact.StageDefinitions.Count +
            artifact.StageDefinitions.Sum(stage => stage.TaskDefinitions.Count + stage.BranchRules.Count +
                (stage.ParallelGroups.Count * 2) +
                (stage.ExecutionCondition?.IsEnabled == true ? 1 : 0) +
                stage.TaskDefinitions.Count(task => task.ExecutionCondition?.IsEnabled == true));
        if (nodeCount > MaximumNodes)
            throw new InvalidOperationException($"The artifact contains {nodeCount} roadmap nodes; the read-only viewer supports at most {MaximumNodes}.");

        var nodes = new List<OrchestrationRoadmapNode>(nodeCount);
        var edges = new List<OrchestrationRoadmapEdge>(nodeCount * 2);
        var edgePairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var elementNodes = new Dictionary<(ElementType Type, string Id), string>();
        var elementEntryNodes = new Dictionary<(ElementType Type, string Id), string>();
        var elementExitNodes = new Dictionary<(ElementType Type, string Id), string>();
        var frontier = new List<string>();

        var triggers = artifact.TriggerBindings.OrderBy(x => x.Id.ToString(), StringComparer.Ordinal).ToArray();
        for (var triggerIndex = 0; triggerIndex < triggers.Length; triggerIndex++)
        {
            var trigger = triggers[triggerIndex];
            var id = $"trigger-{trigger.Id}";
            var title = trigger.TriggerType.ToString();
            var data = new Dictionary<string, string?>
            {
                ["Element"] = "Trigger",
                ["Type"] = trigger.TriggerType.ToString(),
                ["Enabled"] = YesNo(trigger.IsEnabled),
                ["Description"] = trigger.Description,
                ["Compensation"] = trigger.Compensation is null ? "None" : trigger.Compensation.CompensationTaskKind.ToString()
            };
            if (trigger.TriggerChannel is EventTriggerChannelArtifact eventTrigger)
            {
                data["Origin"] = eventTrigger.Topic;
                data["Schema version"] = eventTrigger.Version.ToString();
                title = eventTrigger.Topic;
            }
            var triggerY = CenterY + ((triggerIndex - ((triggers.Length - 1) / 2m)) * LaneGap);
            nodes.Add(Node(id, OrchestrationRoadmapNodeKind.Trigger, title,
                FirstColumnX, triggerY, trigger.IsEnabled, data));
            frontier.Add(id);
        }

        var stages = artifact.StageDefinitions.OrderBy(x => x.Order).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var nextX = triggers.Length > 0 ? FirstColumnX + ColumnGap : FirstColumnX;
        foreach (var stage in stages)
        {
            var stageNode = $"stage-{stage.Id}";
            nodes.Add(Node(stageNode, OrchestrationRoadmapNodeKind.Stage, stage.Name, nextX, CenterY,
                stage.IsEnabled,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Stage",
                    ["Key"] = stage.Key,
                    ["Order"] = stage.Order.ToString(),
                    ["Enabled"] = YesNo(stage.IsEnabled),
                    ["Tasks"] = stage.TaskDefinitions.Count.ToString(),
                    ["Parallel groups"] = stage.ParallelGroups.Count.ToString(),
                    ["Branches"] = stage.BranchRules.Count.ToString(),
                    ["Condition"] = Condition(stage.ExecutionCondition),
                    ["Description"] = stage.Description
                }));
            elementNodes[(ElementType.Stage, stage.Id.ToString())] = stageNode;
            var stageEntry = AddExecutionCondition(nodes, edges, edgePairs,
                $"condition-stage-{stage.Id}", stage.ExecutionCondition, stageNode, stageNode, "Stage");
            elementEntryNodes[(ElementType.Stage, stage.Id.ToString())] = stageEntry;
            foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, stageEntry);
            frontier = [stageNode];
            nextX += ColumnGap;

            var tasks = stage.TaskDefinitions.OrderBy(x => x.Order).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
            var consumedGroups = new HashSet<string>(StringComparer.Ordinal);
            foreach (var task in tasks)
            {
                if (task.ParallelGroupId.HasValue)
                {
                    var groupKey = task.ParallelGroupId.Value.ToString();
                    if (!consumedGroups.Add(groupKey)) continue;
                    var group = stage.ParallelGroups.FirstOrDefault(x => x.Id == task.ParallelGroupId.Value);
                    var groupTasks = tasks.Where(x => x.ParallelGroupId == task.ParallelGroupId).ToArray();
                    var split = $"parallel-split-{groupKey}";
                    var join = $"parallel-join-{groupKey}";
                    nodes.Add(Node(split, OrchestrationRoadmapNodeKind.ParallelSplit, "Parallel", nextX, CenterY, true,
                        new Dictionary<string, string?> { ["Element"] = "Parallel split", ["Tasks"] = groupTasks.Length.ToString(), ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default", ["Maximum agents"] = group?.MaxParallelAgents?.ToString() ?? "Runtime default" }, stageNode));
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, split);
                    nextX += ColumnGap;
                    for (var parallelIndex = 0; parallelIndex < groupTasks.Length; parallelIndex++)
                    {
                        var parallelTask = groupTasks[parallelIndex];
                        var taskY = CenterY + ((parallelIndex - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, edges, edgePairs, elementNodes,
                            elementEntryNodes, parallelTask, nextX, taskY, stageNode);
                        AddEdge(edges, edgePairs, split, taskNode.EntryNodeId);
                    }
                    nextX += ColumnGap;
                    nodes.Add(Node(join, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", nextX, CenterY, true,
                        new Dictionary<string, string?> { ["Element"] = "Parallel join", ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default" }, stageNode));
                    foreach (var parallelTask in groupTasks) AddEdge(edges, edgePairs, $"task-{parallelTask.Id}", join);
                    frontier = [join];
                    nextX += ColumnGap;
                    continue;
                }

                var sequentialTask = AddTask(nodes, edges, edgePairs, elementNodes,
                    elementEntryNodes, task, nextX, CenterY, stageNode);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, sequentialTask.EntryNodeId);
                frontier = [sequentialTask.TaskNodeId];
                nextX += ColumnGap;
            }

            elementExitNodes[(ElementType.Stage, stage.Id.ToString())] = frontier[0];
        }

        foreach (var stage in stages)
        {
            foreach (var rule in stage.BranchRules)
            {
                if (!TryResolveNode(elementExitNodes, elementNodes, rule.FromType, rule.FromId, out var source) ||
                    !TryResolveNode(elementNodes, rule.NavigateToType, rule.NavigateToId, out var target) ||
                    string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) continue;
                var targetEntry = TryResolveNode(elementEntryNodes, rule.NavigateToType, rule.NavigateToId,
                    out var entry) ? entry : target;
                var conditionId = $"condition-{rule.Id}";
                var targetNode = nodes.First(node => string.Equals(node.Id, target, StringComparison.OrdinalIgnoreCase));
                var conditionParent = targetNode.Kind == OrchestrationRoadmapNodeKind.Stage
                    ? targetNode.Id
                    : targetNode.ParentNodeId ?? $"stage-{stage.Id}";
                nodes.Add(Node(conditionId, OrchestrationRoadmapNodeKind.Condition, "Route when",
                    0m, 0m, rule.Condition.IsEnabled,
                    new Dictionary<string, string?>
                    {
                        ["Element"] = "Condition",
                        ["Engine"] = rule.Condition.Engine.ToString(),
                        ["Expression"] = Expression(rule.Condition),
                        ["Source"] = $"{rule.FromType} {rule.FromId}",
                        ["Target"] = $"{rule.NavigateToType} {rule.NavigateToId}",
                        ["Source node"] = source,
                        ["Target node"] = target,
                        ["Target entry node"] = targetEntry,
                        ["Condition kind"] = "Branch route",
                        ["Applies to"] = targetNode.Kind.ToString()
                    }, conditionParent));
                AddEdge(edges, edgePairs, source, conditionId, null, true);
                AddEdge(edges, edgePairs, conditionId, targetEntry, "Route", true);
            }
        }

        var document = new OrchestrationRoadmapDocument(1, nodes, edges, artifact.Version.ToString(),
            $"{artifact.Name} {artifact.Version}", "Read-only orchestration execution roadmap");
        return new OrchestrationRoadmap(document, triggers.Length, stages.Length,
            stages.Sum(stage => stage.TaskDefinitions.Count),
            stages.Sum(stage => stage.ParallelGroups.Count),
            stages.Sum(stage => stage.BranchRules.Count));
    }

    private static TaskNodes AddTask(List<OrchestrationRoadmapNode> nodes,
        List<OrchestrationRoadmapEdge> edges, HashSet<string> edgePairs,
        Dictionary<(ElementType Type, string Id), string> elementNodes,
        Dictionary<(ElementType Type, string Id), string> elementEntryNodes,
        TaskArtifact task, decimal x, decimal y,
        string parentNodeId)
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
                ["Condition"] = Condition(task.ExecutionCondition),
                ["Retries"] = task.RetryPolicy?.MaxRetries.ToString() ?? "0",
                ["Retry strategy"] = task.RetryPolicy?.StrategyType.ToString() ?? "None",
                ["Timeout"] = task.TimeoutPolicy?.Timeout.ToString() ?? "Runtime default",
                ["Timeout behavior"] = task.TimeoutPolicy?.TimeoutBehavior.ToString() ?? "Runtime default",
                ["On error"] = task.OnErrorPolicy.ToString(),
                ["Compensation"] = task.Compensation is null ? "None" : task.Compensation.CompensationTaskKind.ToString(),
                ["Capability"] = string.IsNullOrWhiteSpace(task.CapabilityKey) ? "Built-in" : $"{task.CapabilityKey} {task.CapabilityVersion}".Trim(),
                ["Notes"] = task.Notes
            };
        AddTaskConfiguration(data, task.Configuration);
        nodes.Add(Node(id, OrchestrationRoadmapNodeKind.Task, task.Name, x, y,
            task.IsEnabled, data, parentNodeId));
        elementNodes[(ElementType.Task, task.Id.ToString())] = id;
        var entry = AddExecutionCondition(nodes, edges, edgePairs,
            $"condition-task-{task.Id}", task.ExecutionCondition, id, parentNodeId, "Task");
        elementEntryNodes[(ElementType.Task, task.Id.ToString())] = entry;
        return new TaskNodes(entry, id);
    }

    private static void AddTaskConfiguration(IDictionary<string, string?> data,
        ITaskConfigurationArtifact? configuration)
    {
        switch (configuration)
        {
            case MessagingTaskConfigurationArtifact messaging:
                data["Destination"] = messaging.Topic;
                data["Message version"] = messaging.Version.ToString();
                break;
            case HttpTaskConfigurationArtifact http:
                data["Destination"] = $"{http.Method} {http.RelativePath}".Trim();
                data["Base URL reference"] = http.BaseUrlVariableRef;
                data["Expected statuses"] = http.ExpectedStatusCodes.Count > 0
                    ? string.Join(", ", http.ExpectedStatusCodes)
                    : "Any success status";
                data["Synchronous response"] = YesNo(http.AllowSyncResponse);
                break;
        }
    }

    private static string AddExecutionCondition(List<OrchestrationRoadmapNode> nodes,
        List<OrchestrationRoadmapEdge> edges, HashSet<string> edgePairs, string id,
        ExecutionConditionArtifact? condition, string targetNodeId, string parentNodeId, string scope)
    {
        if (condition?.IsEnabled != true) return targetNodeId;
        nodes.Add(Node(id, OrchestrationRoadmapNodeKind.Condition, $"Run {scope.ToLowerInvariant()} when", 0m, 0m, true,
            new Dictionary<string, string?>
            {
                ["Element"] = "Condition",
                ["Condition kind"] = "Execution guard",
                ["Applies to"] = scope,
                ["Engine"] = condition.Engine.ToString(),
                ["Expression"] = Expression(condition),
                ["Target node"] = targetNodeId
            }, parentNodeId));
        AddEdge(edges, edgePairs, id, targetNodeId, "Pass");
        return id;
    }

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

    private static bool TryResolveNode(IReadOnlyDictionary<(ElementType Type, string Id), string> nodes,
        ElementType type, Id id, out string node) => nodes.TryGetValue((type, id.ToString()), out node!);

    private static bool TryResolveNode(IReadOnlyDictionary<(ElementType Type, string Id), string> preferred,
        IReadOnlyDictionary<(ElementType Type, string Id), string> fallback,
        ElementType type, Id id, out string node)
        => TryResolveNode(preferred, type, id, out node) || TryResolveNode(fallback, type, id, out node);

    private static string Condition(ExecutionConditionArtifact? condition)
        => condition?.IsEnabled == true ? condition.Engine.ToString() : "Always";

    private static string? Expression(ExecutionConditionArtifact condition)
        => condition.Configuration is DslConditionConfigurationArtifact dsl ? dsl.Expression.Value : null;

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private sealed record TaskNodes(string EntryNodeId, string TaskNodeId);
}
