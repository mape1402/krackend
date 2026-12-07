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
        var nodeCount = artifact.TriggerBindings.Count + artifact.TriggerBindings.Sum(TriggerGateCount) + artifact.StageDefinitions.Count +
            artifact.StageDefinitions.Sum(stage => stage.TaskDefinitions.Count + stage.BranchRules.Count +
                (stage.ParallelGroups.Count * 2) +
                stage.ParallelGroups.Count(group => group.ExecutionCondition?.IsEnabled == true) +
                (stage.ExecutionCondition?.IsEnabled == true ? 1 : 0) +
                stage.TaskDefinitions.Sum(TaskGateCount));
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
            var triggerExit = id;
            if (trigger.TriggerChannel is EventTriggerChannelArtifact eventChannel)
            {
                if (eventChannel.Validation?.IsEnabled == true)
                {
                    var validationId = $"validation-trigger-{trigger.Id}";
                    nodes.Add(Node(validationId, OrchestrationRoadmapNodeKind.Validation,
                        "Input validation", FirstColumnX, triggerY, trigger.IsEnabled,
                        new Dictionary<string, string?>
                        {
                            ["Element"] = "Validation",
                            ["Target node"] = id,
                            ["Gate position"] = "After",
                            ["Phase"] = "Trigger input",
                            ["Engine"] = eventChannel.Validation.Engine.ToString(),
                            ["Error code"] = eventChannel.Validation.ErrorCode,
                            ["DSL"] = (eventChannel.Validation.Configuration as DslValidationConfigurationArtifact)?.Dsl
                        }, id));
                    AddEdge(edges, edgePairs, triggerExit, validationId);
                    triggerExit = validationId;
                }
                if (eventChannel.SchemaBinding?.IsValidationEnabled == true)
                {
                    var schemaId = $"validation-trigger-schema-{trigger.Id}";
                    nodes.Add(Node(schemaId, OrchestrationRoadmapNodeKind.Validation,
                        "Schema validation", FirstColumnX, triggerY, trigger.IsEnabled,
                        new Dictionary<string, string?>
                        {
                            ["Element"] = "Validation",
                            ["Target node"] = id,
                            ["Gate position"] = "After",
                            ["Phase"] = "Trigger schema",
                            ["Contract"] = eventChannel.SchemaBinding.ContractKey,
                            ["Contract version"] = eventChannel.SchemaBinding.ContractVersion.ToString()
                        }, id));
                    AddEdge(edges, edgePairs, triggerExit, schemaId);
                    triggerExit = schemaId;
                }
            }
            frontier.Add(triggerExit);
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
            void AddEmptyGroup(ParallelGroupArtifact group)
            {
                var groupKey = group.Id.ToString();
                var split = $"parallel-split-{groupKey}";
                var join = $"parallel-join-{groupKey}";
                var groupName = string.IsNullOrWhiteSpace(group.Name) ? "Parallel group" : group.Name;
                nodes.Add(Node(split, OrchestrationRoadmapNodeKind.ParallelSplit,
                    groupName, nextX, CenterY, true,
                    new Dictionary<string, string?>
                    {
                        ["Element"] = "Parallel split", ["Group"] = groupKey,
                        ["Group name"] = groupName, ["Tasks"] = "0",
                        ["Join policy"] = group.JoinPolicy.ToString(),
                        ["Maximum agents"] = group.MaxParallelAgents?.ToString() ?? "Runtime default"
                    }, stageNode));
                var groupEntry = AddExecutionCondition(nodes, edges, edgePairs,
                    $"condition-parallel-group-{group.Id}", group.ExecutionCondition,
                    split, stageNode, "Parallel group");
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, groupEntry);
                nextX += ColumnGap;
                nodes.Add(Node(join, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", nextX, CenterY, true,
                    new Dictionary<string, string?>
                    {
                        ["Element"] = "Parallel join", ["Group"] = groupKey,
                        ["Group name"] = groupName, ["Tasks"] = "0",
                        ["Join policy"] = group.JoinPolicy.ToString()
                    }, stageNode));
                AddEdge(edges, edgePairs, split, join);
                frontier = [join];
                nextX += ColumnGap;
            }
            foreach (var task in tasks)
            {
                foreach (var empty in stage.ParallelGroups.Where(group =>
                             !consumedGroups.Contains(group.Id.ToString()) &&
                             tasks.All(candidate => candidate.ParallelGroupId != group.Id) &&
                             group.Order <= task.Order).OrderBy(group => group.Order))
                {
                    consumedGroups.Add(empty.Id.ToString());
                    AddEmptyGroup(empty);
                }
                if (task.ParallelGroupId.HasValue)
                {
                    var groupKey = task.ParallelGroupId.Value.ToString();
                    if (!consumedGroups.Add(groupKey)) continue;
                    var group = stage.ParallelGroups.FirstOrDefault(x => x.Id == task.ParallelGroupId.Value);
                    var groupTasks = tasks.Where(x => x.ParallelGroupId == task.ParallelGroupId).ToArray();
                    var split = $"parallel-split-{groupKey}";
                    var join = $"parallel-join-{groupKey}";
                    var groupName = string.IsNullOrWhiteSpace(group?.Name) ? "Parallel group" : group.Name;
                    nodes.Add(Node(split, OrchestrationRoadmapNodeKind.ParallelSplit, groupName, nextX, CenterY, true,
                        new Dictionary<string, string?> { ["Element"] = "Parallel split", ["Group"] = groupKey, ["Group name"] = groupName, ["Tasks"] = groupTasks.Length.ToString(), ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default", ["Maximum agents"] = group?.MaxParallelAgents?.ToString() ?? "Runtime default" }, stageNode));
                    var groupEntry = AddExecutionCondition(nodes, edges, edgePairs,
                        $"condition-parallel-group-{groupKey}", group?.ExecutionCondition,
                        split, stageNode, "Parallel group");
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, groupEntry);
                    nextX += ColumnGap;
                    for (var parallelIndex = 0; parallelIndex < groupTasks.Length; parallelIndex++)
                    {
                        var parallelTask = groupTasks[parallelIndex];
                        var taskY = CenterY + ((parallelIndex - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, edges, edgePairs, elementNodes,
                            elementEntryNodes, elementExitNodes, parallelTask, nextX, taskY, stageNode);
                        AddEdge(edges, edgePairs, split, taskNode.EntryNodeId);
                    }
                    nextX += ColumnGap;
                    nodes.Add(Node(join, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", nextX, CenterY, true,
                        new Dictionary<string, string?> { ["Element"] = "Parallel join", ["Group"] = groupKey, ["Group name"] = groupName, ["Tasks"] = groupTasks.Length.ToString(), ["Join policy"] = group?.JoinPolicy.ToString() ?? "Default" }, stageNode));
                    foreach (var parallelTask in groupTasks)
                        AddEdge(edges, edgePairs, elementExitNodes[(ElementType.Task, parallelTask.Id.ToString())], join);
                    frontier = [join];
                    nextX += ColumnGap;
                    continue;
                }

                var sequentialTask = AddTask(nodes, edges, edgePairs, elementNodes,
                    elementEntryNodes, elementExitNodes, task, nextX, CenterY, stageNode);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, sequentialTask.EntryNodeId);
                frontier = [sequentialTask.ExitNodeId];
                nextX += ColumnGap;
            }

            foreach (var group in stage.ParallelGroups.Where(group => !consumedGroups.Contains(group.Id.ToString())).OrderBy(group => group.Order))
                AddEmptyGroup(group);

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
                        ["Owner stage"] = $"stage-{stage.Id}",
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
        Dictionary<(ElementType Type, string Id), string> elementExitNodes,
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
                ["Parallel group"] = task.ParallelGroupId.HasValue ? task.ParallelGroupId.Value.ToString() : "None",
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
        var preDispatch = new List<string>();
        if (task.ExecutionCondition?.IsEnabled == true)
        {
            var conditionId = $"condition-task-{task.Id}";
            nodes.Add(Node(conditionId, OrchestrationRoadmapNodeKind.Condition, "Run task when", 0m, 0m, true,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Condition",
                    ["Condition kind"] = "Execution guard",
                    ["Applies to"] = "Task",
                    ["Engine"] = task.ExecutionCondition.Engine.ToString(),
                    ["Expression"] = Expression(task.ExecutionCondition),
                    ["Target node"] = id,
                    ["Gate position"] = "Before"
                }, parentNodeId));
            preDispatch.Add(conditionId);
        }

        if (task.Transformation?.IsEnabled == true)
        {
            var transformationId = $"transformation-task-{task.Id}";
            nodes.Add(Node(transformationId, OrchestrationRoadmapNodeKind.Transformation, "Transform request", 0m, 0m, true,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Transformation",
                    ["Applies to"] = "Task request",
                    ["Engine"] = task.Transformation.Engine.ToString(),
                    ["Expression"] = TransformationDsl(task.Transformation),
                    ["Target node"] = id,
                    ["Gate position"] = "Before"
                }, parentNodeId));
            preDispatch.Add(transformationId);
        }

        var requestValidation = RequestValidation(task.Configuration);
        if (requestValidation is not null)
        {
            var requestValidationId = $"validation-request-task-{task.Id}";
            nodes.Add(Node(requestValidationId, OrchestrationRoadmapNodeKind.Validation, "Validate request", 0m, 0m, true,
                ValidationData(requestValidation.Value.Binding, requestValidation.Value.Validation, id, "Request", "Before"),
                parentNodeId));
            preDispatch.Add(requestValidationId);
        }

        for (var index = 0; index < preDispatch.Count; index++)
            AddEdge(edges, edgePairs, preDispatch[index], index + 1 < preDispatch.Count ? preDispatch[index + 1] : id);

        var entry = preDispatch.Count == 0 ? id : preDispatch[0];
        var exit = id;
        var responseValidation = ResponseValidation(task.Configuration);
        if (responseValidation is not null)
        {
            exit = $"validation-response-task-{task.Id}";
            nodes.Add(Node(exit, OrchestrationRoadmapNodeKind.Validation, "Validate response", 0m, 0m, true,
                ValidationData(responseValidation.Value.Binding, responseValidation.Value.Validation, id, "Response", "After"),
                parentNodeId));
            AddEdge(edges, edgePairs, id, exit);
        }

        elementEntryNodes[(ElementType.Task, task.Id.ToString())] = entry;
        elementExitNodes[(ElementType.Task, task.Id.ToString())] = exit;
        return new TaskNodes(entry, id, exit);
    }

    private static void AddTaskConfiguration(IDictionary<string, string?> data,
        ITaskConfigurationArtifact? configuration)
    {
        switch (configuration)
        {
            case MessagingTaskConfigurationArtifact messaging:
                data["Destination"] = messaging.Topic;
                data["Message version"] = messaging.Version.ToString();
                if (!string.IsNullOrWhiteSpace(messaging.RoutingScope))
                    data["Routing scope"] = messaging.RoutingScope;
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

    private static int TaskGateCount(TaskArtifact task)
        => (task.ExecutionCondition?.IsEnabled == true ? 1 : 0)
            + (task.Transformation?.IsEnabled == true ? 1 : 0)
            + (RequestValidation(task.Configuration) is not null ? 1 : 0)
            + (ResponseValidation(task.Configuration) is not null ? 1 : 0);

    private static int TriggerGateCount(TriggerBindingArtifact trigger)
        => trigger.TriggerChannel is EventTriggerChannelArtifact channel
            ? (channel.Validation?.IsEnabled == true ? 1 : 0) +
              (channel.SchemaBinding?.IsValidationEnabled == true ? 1 : 0)
            : 0;

    private static (SchemaBindingArtifact? Binding, ValidationArtifact? Validation)? RequestValidation(
        ITaskConfigurationArtifact? configuration)
        => configuration switch
        {
            MessagingTaskConfigurationArtifact messaging when
                messaging.RequestValidation?.IsEnabled == true || messaging.RequestSchemaBinding?.IsValidationEnabled == true
                => (messaging.RequestSchemaBinding, messaging.RequestValidation),
            HttpTaskConfigurationArtifact http when http.SchemaBinding?.IsValidationEnabled == true
                => (http.SchemaBinding, null),
            _ => null
        };

    private static (SchemaBindingArtifact? Binding, ValidationArtifact? Validation)? ResponseValidation(
        ITaskConfigurationArtifact? configuration)
        => configuration switch
        {
            MessagingTaskConfigurationArtifact messaging when
                messaging.ResponseValidation?.IsEnabled == true || messaging.ResponseSchemaBinding?.IsValidationEnabled == true
                => (messaging.ResponseSchemaBinding, messaging.ResponseValidation),
            _ => null
        };

    private static IReadOnlyDictionary<string, string?> ValidationData(
        SchemaBindingArtifact? binding,
        ValidationArtifact? validation,
        string targetNodeId,
        string phase,
        string position)
        => new Dictionary<string, string?>
        {
            ["Element"] = "Validation",
            ["Validation phase"] = phase,
            ["Engine"] = validation?.Engine.ToString() ?? "Schema",
            ["Expression"] = ValidationDsl(validation),
            ["Error code"] = validation?.ErrorCode,
            ["Contract"] = binding is null ? null : $"{binding.ContractKey} {binding.ContractVersion}".Trim(),
            ["Strict"] = binding is null ? null : YesNo(binding.StrictMode),
            ["Target node"] = targetNodeId,
            ["Gate position"] = position
        };

    private static string? TransformationDsl(TransformationArtifact transformation)
        => transformation.Configuration is DslTransformationConfigurationArtifact dsl ? dsl.Dsl : null;

    private static string? ValidationDsl(ValidationArtifact? validation)
        => validation?.Configuration is DslValidationConfigurationArtifact dsl ? dsl.Dsl : null;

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
                ["Target node"] = targetNodeId,
                ["Gate position"] = "Before"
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

    private sealed record TaskNodes(string EntryNodeId, string TaskNodeId, string ExitNodeId);
}
