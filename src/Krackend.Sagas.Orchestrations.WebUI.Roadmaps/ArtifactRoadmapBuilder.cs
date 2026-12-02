#nullable enable

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Zoorce.Web.UI.Diagrams;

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
        var nodeCount = artifact.TriggerBindings.Count + artifact.StageDefinitions.Count +
            artifact.StageDefinitions.Sum(stage => stage.TaskDefinitions.Count + (stage.ParallelGroups.Count * 2));
        if (nodeCount > MaximumNodes)
            throw new InvalidOperationException($"The artifact contains {nodeCount} roadmap nodes; the read-only viewer supports at most {MaximumNodes}.");

        var nodes = new List<ZoorceDiagramNode>(nodeCount);
        var edges = new List<ZoorceDiagramEdge>(nodeCount * 2);
        var edgePairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var elementNodes = new Dictionary<(ElementType Type, string Id), string>();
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
            nodes.Add(Node(id, ZoorceDiagramNodeKinds.InputOutput, title,
                FirstColumnX, triggerY, trigger.IsEnabled ? ZoorceDiagramTone.Success : ZoorceDiagramTone.Neutral, data));
            frontier.Add(id);
        }

        var stages = artifact.StageDefinitions.OrderBy(x => x.Order).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var nextX = triggers.Length > 0 ? FirstColumnX + ColumnGap : FirstColumnX;
        foreach (var stage in stages)
        {
            var stageNode = $"stage-{stage.Id}";
            nodes.Add(Node(stageNode, ZoorceDiagramNodeKinds.Subprocess, stage.Name, nextX, CenterY,
                stage.IsEnabled ? ZoorceDiagramTone.Info : ZoorceDiagramTone.Neutral,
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
            foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, stageNode);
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
                    nodes.Add(Node(split, ZoorceDiagramNodeKinds.Connector, "Parallel", nextX, CenterY, ZoorceDiagramTone.Warning,
                        new Dictionary<string, string?> { ["Element"] = "Parallel split", ["Tasks"] = groupTasks.Length.ToString(), ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default", ["Maximum agents"] = group?.MaxParallelAgents?.ToString() ?? "Runtime default" }));
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, split);
                    nextX += ColumnGap;
                    for (var parallelIndex = 0; parallelIndex < groupTasks.Length; parallelIndex++)
                    {
                        var parallelTask = groupTasks[parallelIndex];
                        var taskY = CenterY + ((parallelIndex - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, elementNodes, parallelTask, nextX, taskY);
                        AddEdge(edges, edgePairs, split, taskNode);
                    }
                    nextX += ColumnGap;
                    nodes.Add(Node(join, ZoorceDiagramNodeKinds.Connector, "Continue", nextX, CenterY, ZoorceDiagramTone.Warning,
                        new Dictionary<string, string?> { ["Element"] = "Parallel join", ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default" }));
                    foreach (var parallelTask in groupTasks) AddEdge(edges, edgePairs, $"task-{parallelTask.Id}", join);
                    frontier = [join];
                    nextX += ColumnGap;
                    continue;
                }

                var sequentialTask = AddTask(nodes, elementNodes, task, nextX, CenterY);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, sequentialTask);
                frontier = [sequentialTask];
                nextX += ColumnGap;
            }
        }

        foreach (var stage in stages)
        {
            foreach (var rule in stage.BranchRules)
            {
                if (!TryResolveNode(elementNodes, rule.FromType, rule.FromId, out var source) ||
                    !TryResolveNode(elementNodes, rule.NavigateToType, rule.NavigateToId, out var target) ||
                    string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) continue;
                AddEdge(edges, edgePairs, source, target, Condition(rule.Condition), ZoorceDiagramTone.Primary, "branch");
            }
        }

        var document = new ZoorceDiagramDocument(1, nodes, edges, artifact.Version.ToString(),
            $"{artifact.Name} {artifact.Version}", "Read-only orchestration execution roadmap");
        return new OrchestrationRoadmap(document, triggers.Length, stages.Length,
            stages.Sum(stage => stage.TaskDefinitions.Count),
            stages.Sum(stage => stage.ParallelGroups.Count),
            stages.Sum(stage => stage.BranchRules.Count));
    }

    private static string AddTask(List<ZoorceDiagramNode> nodes,
        Dictionary<(ElementType Type, string Id), string> elementNodes, TaskArtifact task, decimal x, decimal y)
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
                ["Condition"] = Condition(task.ExecutionCondition),
                ["Retries"] = task.RetryPolicy?.MaxRetries.ToString() ?? "0",
                ["Retry strategy"] = task.RetryPolicy?.StrategyType.ToString() ?? "None",
                ["Timeout"] = task.TimeoutPolicy?.Timeout.ToString() ?? "Runtime default",
                ["Timeout behavior"] = task.TimeoutPolicy?.TimeoutBehavior.ToString() ?? "Runtime default",
                ["On error"] = task.OnErrorPolicy.ToString(),
                ["Compensation"] = task.Compensation is null ? "None" : task.Compensation.CompensationTaskKind.ToString(),
                ["Capability"] = string.IsNullOrWhiteSpace(task.CapabilityKey) ? "Built-in" : $"{task.CapabilityKey} {task.CapabilityVersion}".Trim(),
                ["Notes"] = task.Notes
            }));
        elementNodes[(ElementType.Task, task.Id.ToString())] = id;
        return id;
    }

    private static ZoorceDiagramNode Node(string id, string kind, string title, decimal x, decimal y,
        ZoorceDiagramTone tone, IReadOnlyDictionary<string, string?> data)
        => new(id, kind, string.IsNullOrWhiteSpace(title) ? id : title, new ZoorceDiagramPoint(x, y),
            data.GetValueOrDefault("Description"), tone, false, null, data, null, data.GetValueOrDefault("Key"));

    private static void AddEdge(List<ZoorceDiagramEdge> edges, HashSet<string> pairs, string from, string to,
        string? label = null, ZoorceDiagramTone tone = ZoorceDiagramTone.Neutral, string? kind = null)
    {
        if (!pairs.Add($"{from}\u001f{to}")) return;
        edges.Add(new ZoorceDiagramEdge($"edge-{edges.Count + 1}", from, to, label, tone, kind,
            null, ZoorceDiagramPortSide.Auto, ZoorceDiagramPortSide.Auto));
    }

    private static bool TryResolveNode(IReadOnlyDictionary<(ElementType Type, string Id), string> nodes,
        ElementType type, Id id, out string node) => nodes.TryGetValue((type, id.ToString()), out node!);

    private static string Condition(ExecutionConditionArtifact? condition)
        => condition?.IsEnabled == true ? condition.Engine.ToString() : "Always";

    private static string YesNo(bool value) => value ? "Yes" : "No";
}
