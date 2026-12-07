#nullable enable

using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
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
        IReadOnlyDictionary<string, IReadOnlyCollection<TaskDefinitionModel>> tasksByStage,
        IReadOnlyDictionary<string, IReadOnlyCollection<BranchRuleDefinitionModel>>? branchesByStage = null,
        IReadOnlyDictionary<string, IReadOnlyCollection<ParallelGroupDefinitionModel>>? parallelGroupsByStage = null)
    {
        ArgumentNullException.ThrowIfNull(triggers);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(tasksByStage);
        branchesByStage ??= new Dictionary<string, IReadOnlyCollection<BranchRuleDefinitionModel>>(StringComparer.Ordinal);

        var taskCount = tasksByStage.Values.Sum(tasks => tasks.Count);
        var groupCount = parallelGroupsByStage is null
            ? tasksByStage.Values.SelectMany(tasks => tasks)
                .Where(task => !string.IsNullOrWhiteSpace(task.ParallelGroupId))
                .Select(task => task.ParallelGroupId)
                .Distinct(StringComparer.Ordinal)
                .Count()
            : parallelGroupsByStage.Values.Sum(groups => groups.Count);
        var branchCount = branchesByStage.Values.Sum(branches => branches.Count);
        var conditionCount = triggers.Sum(TriggerGateCount) + branchCount +
            stages.Count(stage => stage.HasExecutionCondition && stage.ExecutionCondition is not null) +
            (parallelGroupsByStage?.Values.Sum(groups => groups.Count(group => group.HasExecutionCondition && group.ExecutionCondition is not null)) ?? 0) +
            tasksByStage.Values.Sum(tasks => tasks.Sum(TaskGateCount));
        var nodeCount = triggers.Count + stages.Count + taskCount + (groupCount * 2) + conditionCount;
        if (nodeCount > MaximumNodes)
            throw new InvalidOperationException($"The review contains {nodeCount} roadmap nodes; the viewer supports at most {MaximumNodes}.");

        var nodes = new List<OrchestrationRoadmapNode>(nodeCount);
        var edges = new List<OrchestrationRoadmapEdge>(nodeCount * 2);
        var edgePairs = new HashSet<string>(StringComparer.Ordinal);
        var entryNodes = new Dictionary<string, string>(StringComparer.Ordinal);
        var exitNodes = new Dictionary<string, string>(StringComparer.Ordinal);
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
            var triggerExit = nodeId;
            if (trigger.TriggerChannel is EventTriggerChannel eventChannel)
            {
                if (eventChannel.HasValidation && eventChannel.Validation is not null)
                {
                    var validationId = $"validation-trigger-{trigger.Id}";
                    nodes.Add(Node(validationId, OrchestrationRoadmapNodeKind.Validation,
                        "Input validation", FirstColumnX, y, trigger.IsEnabled,
                        new Dictionary<string, string?>
                        {
                            ["Element"] = "Validation",
                            ["Target node"] = nodeId,
                            ["Gate position"] = "After",
                            ["Phase"] = "Trigger input",
                            ["Engine"] = eventChannel.Validation.Engine.ToString(),
                            ["Error code"] = eventChannel.Validation.ErrorCode,
                            ["DSL"] = (eventChannel.Validation.Configuration as DslValidationConfiguration)?.Dsl
                        }, nodeId));
                    AddEdge(edges, edgePairs, triggerExit, validationId);
                    triggerExit = validationId;
                }
                if (eventChannel.HasSchemaValidation && eventChannel.SchemaBinding?.IsValidationEnabled == true)
                {
                    var schemaId = $"validation-trigger-schema-{trigger.Id}";
                    nodes.Add(Node(schemaId, OrchestrationRoadmapNodeKind.Validation,
                        "Schema validation", FirstColumnX, y, trigger.IsEnabled,
                        new Dictionary<string, string?>
                        {
                            ["Element"] = "Validation",
                            ["Target node"] = nodeId,
                            ["Gate position"] = "After",
                            ["Phase"] = "Trigger schema",
                            ["Contract"] = eventChannel.SchemaBinding.ContractKey,
                            ["Contract version"] = eventChannel.SchemaBinding.ContractVersion.ToString()
                        }, nodeId));
                    AddEdge(edges, edgePairs, triggerExit, schemaId);
                    triggerExit = schemaId;
                }
            }
            frontier.Add(triggerExit);
        }

        var x = orderedTriggers.Length == 0 ? FirstColumnX : FirstColumnX + ColumnGap;
        foreach (var stage in stages.OrderBy(stage => stage.Order).ThenBy(stage => stage.Key, StringComparer.Ordinal))
        {
            var stageId = $"stage-{stage.Id}";
            var stageTasks = tasksByStage.GetValueOrDefault(stage.Id) ?? Array.Empty<TaskDefinitionModel>();
            var stageGroups = parallelGroupsByStage?.GetValueOrDefault(stage.Id) ?? Array.Empty<ParallelGroupDefinitionModel>();
            var stageParallelGroups = parallelGroupsByStage is null
                ? stageTasks.Where(task => !string.IsNullOrWhiteSpace(task.ParallelGroupId))
                    .Select(task => task.ParallelGroupId).Distinct(StringComparer.Ordinal).Count()
                : stageGroups.Count;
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
            entryNodes[stageId] = stageEntry;
            foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, stageEntry);
            frontier = [stageId];
            x += ColumnGap;

            var orderedTasks = stageTasks.OrderBy(task => task.Order).ThenBy(task => task.Key, StringComparer.Ordinal).ToArray();
            var consumedGroups = new HashSet<string>(StringComparer.Ordinal);
            string AddGroupCondition(ParallelGroupDefinitionModel? group, string splitId)
            {
                if (group?.HasExecutionCondition != true || group.ExecutionCondition is null) return splitId;
                var conditionId = $"condition-parallel-group-{group.Id}";
                nodes.Add(Node(conditionId, OrchestrationRoadmapNodeKind.Condition,
                    "Group condition", x, CenterY, true,
                    new Dictionary<string, string?>
                    {
                        ["Element"] = "Condition",
                        ["Target node"] = splitId,
                        ["Target entry node"] = splitId,
                        ["Owner parallel group"] = group.Id,
                        ["Owner stage"] = stageId,
                        ["Gate position"] = "Before",
                        ["Condition kind"] = "Parallel group execution",
                        ["Expression"] = Condition(true, group.ExecutionCondition)
                    }, splitId));
                return conditionId;
            }
            void AddEmptyGroup(ParallelGroupDefinitionModel group)
            {
                var splitId = $"parallel-split-{group.Id}";
                var joinId = $"parallel-join-{group.Id}";
                var splitX = group.HasExecutionCondition && group.ExecutionCondition is not null ? x + ColumnGap : x;
                var groupData = new Dictionary<string, string?>
                {
                    ["Element"] = "Parallel split", ["Group"] = group.Id,
                    ["Group name"] = group.Name, ["Tasks"] = "0",
                    ["Join policy"] = group.JoinPolicy.ToString(),
                    ["Maximum agents"] = group.MaxParallelAgents?.ToString() ?? "Runtime default",
                    ["Condition"] = Condition(group.HasExecutionCondition, group.ExecutionCondition)
                };
                nodes.Add(Node(splitId, OrchestrationRoadmapNodeKind.ParallelSplit,
                    string.IsNullOrWhiteSpace(group.Name) ? "Parallel" : group.Name, splitX, CenterY, true, groupData, stageId));
                var groupEntry = AddGroupCondition(group, splitId);
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, groupEntry);
                if (!string.Equals(groupEntry, splitId, StringComparison.Ordinal))
                    AddEdge(edges, edgePairs, groupEntry, splitId);
                x = splitX;
                x += ColumnGap;
                nodes.Add(Node(joinId, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", x, CenterY, true,
                    new Dictionary<string, string?>(groupData) { ["Element"] = "Parallel join" }, stageId));
                AddEdge(edges, edgePairs, splitId, joinId);
                frontier = [joinId];
                x += ColumnGap;
            }
            foreach (var task in orderedTasks)
            {
                foreach (var empty in stageGroups.Where(group =>
                             !consumedGroups.Contains(group.Id) &&
                             orderedTasks.All(candidate => !string.Equals(candidate.ParallelGroupId, group.Id, StringComparison.Ordinal)) &&
                             group.Order <= task.Order).OrderBy(group => group.Order))
                {
                    consumedGroups.Add(empty.Id);
                    AddEmptyGroup(empty);
                }
                if (!string.IsNullOrWhiteSpace(task.ParallelGroupId))
                {
                    if (!consumedGroups.Add(task.ParallelGroupId)) continue;
                    var groupTasks = orderedTasks.Where(item => string.Equals(item.ParallelGroupId, task.ParallelGroupId, StringComparison.Ordinal)).ToArray();
                    var group = stageGroups.FirstOrDefault(item => string.Equals(item.Id, task.ParallelGroupId, StringComparison.Ordinal));
                    var splitId = $"parallel-split-{task.ParallelGroupId}";
                    var splitX = group?.HasExecutionCondition == true && group.ExecutionCondition is not null ? x + ColumnGap : x;
                    nodes.Add(Node(splitId, OrchestrationRoadmapNodeKind.ParallelSplit, group?.Name ?? "Parallel", splitX, CenterY,
                        true, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel split",
                            ["Group"] = task.ParallelGroupId,
                            ["Group name"] = group?.Name ?? "Parallel group",
                            ["Tasks"] = groupTasks.Length.ToString(),
                            ["Join policy"] = group?.JoinPolicy.ToString() ?? "WaitAll",
                            ["Maximum agents"] = group?.MaxParallelAgents?.ToString() ?? "Runtime default",
                            ["Condition"] = group is null ? "None" : Condition(group.HasExecutionCondition, group.ExecutionCondition)
                        }, stageId));
                    var groupEntry = AddGroupCondition(group, splitId);
                    foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, groupEntry);
                    if (!string.Equals(groupEntry, splitId, StringComparison.Ordinal))
                        AddEdge(edges, edgePairs, groupEntry, splitId);
                    x = splitX;
                    x += ColumnGap;
                    for (var index = 0; index < groupTasks.Length; index++)
                    {
                        var taskY = CenterY + ((index - ((groupTasks.Length - 1) / 2m)) * LaneGap);
                        var taskNode = AddTask(nodes, edges, edgePairs, groupTasks[index], x, taskY, stageId);
                        exitNodes[$"task-{groupTasks[index].Id}"] = taskNode.ExitNodeId;
                        AddEdge(edges, edgePairs, splitId, taskNode.EntryNodeId);
                    }
                    x += ColumnGap;
                    var joinId = $"parallel-join-{task.ParallelGroupId}";
                    nodes.Add(Node(joinId, OrchestrationRoadmapNodeKind.ParallelJoin, "Continue", x, CenterY,
                        true, new Dictionary<string, string?>
                        {
                            ["Element"] = "Parallel join",
                            ["Group"] = task.ParallelGroupId,
                            ["Group name"] = group?.Name ?? "Parallel group",
                            ["Tasks"] = groupTasks.Length.ToString()
                        }, stageId));
                    foreach (var groupTask in groupTasks)
                        AddEdge(edges, edgePairs, TaskExitNodeId(groupTask), joinId);
                    frontier = [joinId];
                    x += ColumnGap;
                    continue;
                }

                var taskId = AddTask(nodes, edges, edgePairs, task, x, CenterY, stageId);
                exitNodes[$"task-{task.Id}"] = taskId.ExitNodeId;
                foreach (var previous in frontier) AddEdge(edges, edgePairs, previous, taskId.EntryNodeId);
                frontier = [taskId.ExitNodeId];
                x += ColumnGap;
            }
            foreach (var group in stageGroups.Where(group => !consumedGroups.Contains(group.Id)).OrderBy(group => group.Order))
                AddEmptyGroup(group);
            exitNodes[stageId] = frontier[0];
        }

        foreach (var stage in stages)
        {
            foreach (var branch in branchesByStage.GetValueOrDefault(stage.Id) ?? Array.Empty<BranchRuleDefinitionModel>())
            {
                var sourceNode = branch.FromType == ElementType.Stage
                    ? $"stage-{branch.FromId}"
                    : $"task-{branch.FromId}";
                var targetNode = branch.NavigateToType == ElementType.Stage
                    ? $"stage-{branch.NavigateToId}"
                    : $"task-{branch.NavigateToId}";
                if (!exitNodes.TryGetValue(sourceNode, out var sourceExit) ||
                    !entryNodes.TryGetValue(targetNode, out var targetEntry) ||
                    string.Equals(sourceExit, targetEntry, StringComparison.OrdinalIgnoreCase)) continue;
                var conditionId = $"condition-{branch.Id}";
                nodes.Add(Node(conditionId, OrchestrationRoadmapNodeKind.Condition, "Route when", 0, 0, true,
                    new Dictionary<string, string?>
                    {
                        ["Element"] = "Condition",
                        ["Target node"] = targetNode,
                        ["Target entry node"] = targetEntry,
                        ["Source node"] = sourceExit,
                        ["Condition kind"] = "Branch route",
                        ["Owner stage"] = $"stage-{stage.Id}",
                        ["Gate position"] = "Before",
                        ["Expression"] = Condition(true, branch.Condition),
                        ["Source"] = $"{branch.FromType} {branch.FromId}",
                        ["Target"] = $"{branch.NavigateToType} {branch.NavigateToId}"
                    }, targetNode));
                AddEdge(edges, edgePairs, sourceExit, conditionId, null, true);
                AddEdge(edges, edgePairs, conditionId, targetEntry, "Route", true);
            }
        }

        return new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, nodes, edges, version ?? string.Empty,
                string.IsNullOrWhiteSpace(title) ? "Lifecycle review" : title,
                "Read-only orchestration roadmap used by this review"),
            triggers.Count, stages.Count, taskCount, groupCount, branchCount);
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
        var preDispatch = new List<string>();
        if (task.HasExecutionCondition && task.ExecutionCondition is not null)
        {
            var conditionId = $"condition-task-{task.Id}";
            nodes.Add(Node(conditionId, OrchestrationRoadmapNodeKind.Condition, "Run task when", 0m, 0m, true,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Condition",
                    ["Condition kind"] = "Execution guard",
                    ["Applies to"] = "Task",
                    ["Engine"] = task.ExecutionCondition.Engine.ToString(),
                    ["Expression"] = (task.ExecutionCondition.Configuration as DslConditionConfiguration)?.Expression.ToString(),
                    ["Target node"] = id,
                    ["Gate position"] = "Before"
                }, parentNodeId));
            preDispatch.Add(conditionId);
        }

        if (task.HasTransformation && task.Transformation is not null)
        {
            var transformationId = $"transformation-task-{task.Id}";
            nodes.Add(Node(transformationId, OrchestrationRoadmapNodeKind.Transformation, "Transform request", 0m, 0m, true,
                new Dictionary<string, string?>
                {
                    ["Element"] = "Transformation",
                    ["Applies to"] = "Task request",
                    ["Engine"] = task.Transformation.Engine.ToString(),
                    ["Expression"] = (task.Transformation.Configuration as DslTransformationConfiguration)?.Dsl,
                    ["Target node"] = id,
                    ["Gate position"] = "Before"
                }, parentNodeId));
            preDispatch.Add(transformationId);
        }

        var requestValidation = RequestValidation(task.Configuration);
        if (requestValidation is not null)
        {
            var validationId = $"validation-request-task-{task.Id}";
            nodes.Add(Node(validationId, OrchestrationRoadmapNodeKind.Validation, "Validate request", 0m, 0m, true,
                ValidationData(requestValidation.Value.Binding, requestValidation.Value.Validation, id, "Request", "Before"),
                parentNodeId));
            preDispatch.Add(validationId);
        }

        for (var index = 0; index < preDispatch.Count; index++)
            AddEdge(edges, edgePairs, preDispatch[index], index + 1 < preDispatch.Count ? preDispatch[index + 1] : id);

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

        return new TaskNodes(preDispatch.Count == 0 ? id : preDispatch[0], id, exit);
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
                if (!string.IsNullOrWhiteSpace(messaging.RoutingScope))
                    data["Routing scope"] = messaging.RoutingScope;
                data["Schema"] = Schema(messaging.SchemaBinding);
                data["Request schema"] = Schema(messaging.RequestSchemaBinding);
                data["Response schema"] = Schema(messaging.ResponseSchemaBinding);
                data["Schema validation"] = YesNo(messaging.HasSchemaValidation);
                data["Input contract validation"] = YesNo(messaging.HasRequestValidation);
                data["Result contract validation"] = YesNo(messaging.HasResponseValidation);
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

    private static int TaskGateCount(TaskDefinitionModel task)
        => (task.HasExecutionCondition && task.ExecutionCondition is not null ? 1 : 0)
            + (task.HasTransformation && task.Transformation is not null ? 1 : 0)
            + (RequestValidation(task.Configuration) is not null ? 1 : 0)
            + (ResponseValidation(task.Configuration) is not null ? 1 : 0);

    private static int TriggerGateCount(TriggerBindingModel trigger)
        => trigger.TriggerChannel is EventTriggerChannel channel
            ? (channel.HasValidation && channel.Validation is not null ? 1 : 0) +
              (channel.HasSchemaValidation && channel.SchemaBinding?.IsValidationEnabled == true ? 1 : 0)
            : 0;

    private static string TaskExitNodeId(TaskDefinitionModel task)
        => ResponseValidation(task.Configuration) is null
            ? $"task-{task.Id}"
            : $"validation-response-task-{task.Id}";

    private static (SchemaBinding? Binding, ValidationDefinition? Validation)? RequestValidation(
        ITaskConfiguration? configuration)
        => configuration switch
        {
            MessagingTaskConfiguration messaging when
                messaging.HasRequestValidation || messaging.RequestSchemaBinding?.IsValidationEnabled == true
                => (messaging.RequestSchemaBinding, messaging.RequestValidation),
            HttpTaskConfiguration http when http.HasSchemaValidation || http.SchemaBinding?.IsValidationEnabled == true
                => (http.SchemaBinding, null),
            _ => null
        };

    private static (SchemaBinding? Binding, ValidationDefinition? Validation)? ResponseValidation(
        ITaskConfiguration? configuration)
        => configuration switch
        {
            MessagingTaskConfiguration messaging when
                messaging.HasResponseValidation || messaging.ResponseSchemaBinding?.IsValidationEnabled == true
                => (messaging.ResponseSchemaBinding, messaging.ResponseValidation),
            _ => null
        };

    private static IReadOnlyDictionary<string, string?> ValidationData(
        SchemaBinding? binding,
        ValidationDefinition? validation,
        string targetNodeId,
        string phase,
        string position)
        => new Dictionary<string, string?>
        {
            ["Element"] = "Validation",
            ["Validation phase"] = phase,
            ["Engine"] = validation?.Engine.ToString() ?? "Schema",
            ["Expression"] = (validation?.Configuration as DslValidationConfiguration)?.Dsl,
            ["Error code"] = validation?.ErrorCode,
            ["Contract"] = binding is null ? null : $"{binding.ContractKey} {binding.ContractVersion}".Trim(),
            ["Strict"] = binding is null ? null : YesNo(binding.StrictMode),
            ["Target node"] = targetNodeId,
            ["Gate position"] = position
        };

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

    private sealed record TaskNodes(string EntryNodeId, string TaskNodeId, string ExitNodeId);
}
