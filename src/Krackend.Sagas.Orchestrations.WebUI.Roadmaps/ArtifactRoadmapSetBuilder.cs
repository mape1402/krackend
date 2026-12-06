namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json;

/// <summary>
/// Builds forward and compensation roadmap views from one immutable artifact.
/// </summary>
public sealed class ArtifactRoadmapSetBuilder
{
    private readonly ArtifactRoadmapBuilder _forwardBuilder;
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Creates a roadmap-set builder with the default forward roadmap builder.</summary>
    public ArtifactRoadmapSetBuilder()
        : this(new ArtifactRoadmapBuilder())
    {
    }

    /// <summary>Creates a roadmap-set builder from the existing shared forward builder.</summary>
    public ArtifactRoadmapSetBuilder(ArtifactRoadmapBuilder forwardBuilder)
        => _forwardBuilder = forwardBuilder ?? throw new ArgumentNullException(nameof(forwardBuilder));

    /// <summary>Deserializes an artifact and builds both views.</summary>
    public OrchestrationRoadmapSet Build(string artifactJson)
    {
        if (string.IsNullOrWhiteSpace(artifactJson))
        {
            throw new InvalidOperationException("The artifact payload is empty.");
        }

        var artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(artifactJson, SerializerOptions)
            ?? throw new InvalidOperationException("The artifact payload is not an orchestration artifact.");
        return Build(artifact);
    }

    /// <summary>Builds both views and their optional cross-view relations.</summary>
    public OrchestrationRoadmapSet Build(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var forward = _forwardBuilder.Build(artifact);
        return Build(forward, artifact.CompensationPlan, artifact.Version.ToString(), artifact.Name);
    }

    /// <summary>Combines an already-built forward preview with an optional compensation artifact.</summary>
    public OrchestrationRoadmapSet Build(
        OrchestrationRoadmap forward,
        CompensationPlanArtifact? compensationPlan,
        string version,
        string title,
        bool projectForwardBackbone = false)
    {
        ArgumentNullException.ThrowIfNull(forward);
        var compensation = compensationPlan is null
            ? EmptyCompensation(version, title)
            : BuildCompensation(version, title, compensationPlan);
        var forwardNodes = forward.Document.Nodes.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var compensationNodes = compensation.Document.Nodes.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var relations = (compensationPlan?.Relations ?? [])
            .Select(relation =>
            {
                var forwardNodeId = relation.ForwardElementType == ForwardElementType.Trigger
                    ? $"trigger-{relation.ForwardElementId}"
                    : $"task-{relation.ForwardElementId}";
                var compensationNodeId = $"task-{relation.CompensationTaskId}";
                return forwardNodes.TryGetValue(forwardNodeId, out var forwardNode) &&
                       compensationNodes.TryGetValue(compensationNodeId, out var compensationNode)
                    ? new OrchestrationRoadmapRelation(
                        forwardNodeId,
                        compensationNodeId,
                        forwardNode.Title,
                        compensationNode.Title)
                    : null;
            })
            .Where(x => x is not null)
            .Cast<OrchestrationRoadmapRelation>()
            .ToArray();

        if (projectForwardBackbone)
        {
            compensation = ProjectForwardBackbone(forward, compensation, compensationPlan, relations, version, title);
        }

        return new OrchestrationRoadmapSet(
            AttachRelations(forward, relations, forwardSide: true),
            AttachRelations(compensation, relations, forwardSide: false),
            relations);
    }

    private OrchestrationRoadmap BuildCompensation(
        string version,
        string title,
        CompensationPlanArtifact plan)
    {
        var synthetic = new OrchestrationArtifact(
            Id.New(),
            Id.New(),
            "compensation-preview",
            string.IsNullOrWhiteSpace(title) ? "Compensation" : title,
            "preview",
            ParseVersion(version),
            new Checksum("preview"),
            Array.Empty<TriggerBindingArtifact>(),
            Array.Empty<VariableDefinitionArtifact>(),
            plan.StageDefinitions.Select(stage => new StageArtifact(
                stage.Id,
                stage.Key,
                stage.Name,
                stage.Order,
                stage.IsEnabled,
                stage.ExecutionCondition,
                stage.TaskDefinitions.Select(MapTask).ToArray(),
                stage.ParallelGroups,
                stage.BranchRules,
                stage.Description)).ToArray());
        var roadmap = _forwardBuilder.Build(synthetic);
        var stageOrigins = plan.StageDefinitions.ToDictionary(
            stage => $"stage-{stage.Id}",
            stage => stage.ForwardStageId?.ToString(),
            StringComparer.OrdinalIgnoreCase);
        var enrichedNodes = roadmap.Document.Nodes.Select(node =>
        {
            if (!stageOrigins.TryGetValue(node.Id, out var forwardStageId) || string.IsNullOrWhiteSpace(forwardStageId))
            {
                return node;
            }

            return node with
            {
                Data = new Dictionary<string, string?>(node.Data, StringComparer.OrdinalIgnoreCase)
                {
                    ["Forward stage"] = forwardStageId,
                },
            };
        }).ToArray();
        return roadmap with
        {
            Document = roadmap.Document with
            {
                Nodes = enrichedNodes,
                Title = $"{title} compensation",
                Summary = "Independent compensation path deployed with this artifact.",
            },
        };
    }

    private static OrchestrationRoadmap ProjectForwardBackbone(
        OrchestrationRoadmap forward,
        OrchestrationRoadmap active,
        CompensationPlanArtifact? plan,
        IReadOnlyList<OrchestrationRoadmapRelation> relations,
        string version,
        string title)
    {
        var forwardNodes = forward.Document.Nodes;
        var activeNodes = active.Document.Nodes.ToDictionary(node => node.Id, StringComparer.OrdinalIgnoreCase);
        var relationsByForward = relations
            .GroupBy(relation => relation.ForwardNodeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var usedCompensation = relations.Select(relation => relation.CompensationNodeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodes = new List<OrchestrationRoadmapNode>();
        var edges = new List<OrchestrationRoadmapEdge>();
        var edgeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static int Order(OrchestrationRoadmapNode node)
            => int.TryParse(node.Data.GetValueOrDefault("Order"), out var order) ? order : int.MaxValue;
        static string Raw(string nodeId, string prefix)
            => nodeId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? nodeId[prefix.Length..] : nodeId;
        static Dictionary<string, string?> BackboneData(OrchestrationRoadmapNode source, string state,
            string forwardNodeId, string editorElement)
            => new(source.Data, StringComparer.OrdinalIgnoreCase)
            {
                ["Backbone"] = state,
                ["Forward node"] = forwardNodeId,
                ["Editor element"] = editorElement,
                ["Compensation state"] = state == "Active" ? "Configured" : "Not configured",
            };
        void AddNode(OrchestrationRoadmapNode node)
        {
            if (nodeKeys.Add(node.Id)) nodes.Add(node);
        }
        void Edge(string from, string to, string? label = null, bool isBranch = false)
        {
            var key = $"{from}>{to}";
            if (edgeKeys.Add(key))
                edges.Add(new OrchestrationRoadmapEdge($"backbone-edge-{edges.Count}", from, to, label, isBranch));
        }
        OrchestrationRoadmapNode Anchor(OrchestrationRoadmapNode forwardNode, string parentNodeId,
            OrchestrationRoadmapNodeKind? projectedKind = null)
        {
            if (relationsByForward.TryGetValue(forwardNode.Id, out var relation) &&
                activeNodes.TryGetValue(relation.CompensationNodeId, out var configured))
            {
                return configured with
                {
                    Kind = projectedKind ?? configured.Kind,
                    ParentNodeId = parentNodeId,
                    Data = BackboneData(configured, "Active", forwardNode.Id, "Task"),
                };
            }

            return new OrchestrationRoadmapNode(
                $"backbone-{forwardNode.Id}",
                projectedKind ?? forwardNode.Kind,
                forwardNode.Title,
                new OrchestrationRoadmapPoint(0, 0),
                true,
                $"Projected from {forwardNode.Title}; no compensation is configured.",
                BackboneData(forwardNode, "Projected", forwardNode.Id,
                    forwardNode.Kind.ToString()),
                forwardNode.Key,
                parentNodeId);
        }

        static OrchestrationRoadmapNode WithParallelGroup(
            OrchestrationRoadmapNode node,
            string? groupId)
            => node with
            {
                Data = new Dictionary<string, string?>(node.Data, StringComparer.OrdinalIgnoreCase)
                {
                    ["Parallel group"] = string.IsNullOrWhiteSpace(groupId) ? "None" : groupId,
                },
            };

        OrchestrationRoadmapNode OrderedStage(OrchestrationRoadmapNode stage, int order,
            string? forwardOrder = null)
            => stage with
            {
                Data = new Dictionary<string, string?>(stage.Data, StringComparer.OrdinalIgnoreCase)
                {
                    ["Order"] = order.ToString(),
                    ["Forward order"] = forwardOrder,
                },
            };

        var frontiers = new List<string>();
        void Connect(IEnumerable<string> sources, string target)
        {
            foreach (var source in sources.Where(source => !string.IsNullOrWhiteSpace(source))) Edge(source, target);
        }
        IReadOnlyList<OrchestrationRoadmapNode> GatesFor(string targetNodeId, string parentNodeId)
            => active.Document.Nodes
                .Where(node => node.Kind is OrchestrationRoadmapNodeKind.Condition or
                        OrchestrationRoadmapNodeKind.Transformation or OrchestrationRoadmapNodeKind.Validation &&
                    string.Equals(node.Data.GetValueOrDefault("Target node"), targetNodeId,
                        StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => string.Equals(node.Data.GetValueOrDefault("Gate position"), "Before",
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Select(node => node with { ParentNodeId = parentNodeId })
                .ToArray();
        void AppendTask(OrchestrationRoadmapNode taskNode, string stageNodeId, IEnumerable<string> sources)
        {
            var gates = GatesFor(taskNode.Id, stageNodeId);
            var before = gates.Where(gate => string.Equals(gate.Data.GetValueOrDefault("Gate position"), "Before",
                StringComparison.OrdinalIgnoreCase)).ToArray();
            var after = gates.Except(before).ToArray();
            var entry = before.FirstOrDefault()?.Id ?? taskNode.Id;
            Connect(sources, entry);
            string? previous = null;
            foreach (var gate in before)
            {
                AddNode(gate);
                if (previous is not null) Edge(previous, gate.Id);
                previous = gate.Id;
            }
            AddNode(taskNode with { ParentNodeId = stageNodeId });
            if (previous is not null) Edge(previous, taskNode.Id);
            previous = taskNode.Id;
            foreach (var gate in after)
            {
                AddNode(gate);
                Edge(previous, gate.Id);
                previous = gate.Id;
            }
            frontiers = [previous];
        }

        void AppendParallelGroupEntry(string splitNodeId, string stageNodeId, IEnumerable<string> sources)
        {
            var gates = GatesFor(splitNodeId, stageNodeId);
            if (gates.Count == 0)
            {
                Connect(sources, splitNodeId);
                return;
            }

            Connect(sources, gates[0].Id);
            for (var index = 0; index < gates.Count; index++)
            {
                AddNode(gates[index]);
                if (index > 0) Edge(gates[index - 1].Id, gates[index].Id);
            }
            Edge(gates[^1].Id, splitNodeId, "Pass");
        }

        // Triggers are independent entry points, so they are projected as a band and are
        // intentionally not reversed or chained.
        foreach (var trigger in forwardNodes.Where(node => node.Kind == OrchestrationRoadmapNodeKind.Trigger))
        {
            AddNode(Anchor(trigger, string.Empty, OrchestrationRoadmapNodeKind.Trigger));
        }

        var forwardStages = forwardNodes.Where(node => node.Kind == OrchestrationRoadmapNodeKind.Stage)
            .OrderByDescending(Order)
            .ThenByDescending(node => node.Id, StringComparer.Ordinal)
            .ToArray();
        var planStages = plan?.StageDefinitions ?? [];
        var independentStages = planStages
            .Where(stage => !stage.ForwardStageId.HasValue &&
                (!string.Equals(stage.Key, "trigger-compensation", StringComparison.OrdinalIgnoreCase) ||
                 stage.TaskDefinitions.Any(task => !usedCompensation.Contains($"task-{task.Id}"))))
            .OrderBy(stage => stage.Order)
            .ToArray();
        var emittedIndependentStages = new HashSet<Id>();
        var stageSequence = new List<(OrchestrationRoadmapNode? Forward, CompensationStageArtifact? Independent)>();
        foreach (var forwardStage in forwardStages)
        {
            var forwardStageId = Raw(forwardStage.Id, "stage-");
            foreach (var independent in independentStages.Where(stage =>
                         string.Equals(stage.InsertBeforeForwardStageId?.ToString(), forwardStageId,
                             StringComparison.OrdinalIgnoreCase)))
            {
                stageSequence.Add((null, independent));
                emittedIndependentStages.Add(independent.Id);
            }
            stageSequence.Add((forwardStage, null));
        }
        foreach (var independent in independentStages.Where(stage => !emittedIndependentStages.Contains(stage.Id)))
            stageSequence.Add((null, independent));

        void AppendIndependentStage(CompensationStageArtifact stage, int visualOrder)
        {
            var stageId = $"stage-{stage.Id}";
            if (!activeNodes.TryGetValue(stageId, out var activeStage)) return;
            var stageNode = OrderedStage(activeStage, visualOrder);
            var stageChildren = active.Document.Nodes
                .Where(node => string.Equals(node.ParentNodeId, stageId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var retainedGroupIds = stageChildren
                .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Task &&
                    !usedCompensation.Contains(node.Id))
                .Select(node => node.Data.GetValueOrDefault("Parallel group"))
                .Where(group => !string.IsNullOrWhiteSpace(group) &&
                    !string.Equals(group, "None", StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var childIds = stageChildren
                .Where(node => !usedCompensation.Contains(node.Id))
                .Where(node => node.Kind is not (OrchestrationRoadmapNodeKind.Condition or
                        OrchestrationRoadmapNodeKind.Transformation or OrchestrationRoadmapNodeKind.Validation) ||
                    !usedCompensation.Contains(node.Data.GetValueOrDefault("Target node") ?? string.Empty))
                .Where(node => node.Kind is not (OrchestrationRoadmapNodeKind.ParallelSplit or
                        OrchestrationRoadmapNodeKind.ParallelJoin) ||
                    retainedGroupIds.Contains(node.Data.GetValueOrDefault("Group") ?? string.Empty))
                .Select(node => node.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var subgraph = new HashSet<string>(childIds, StringComparer.OrdinalIgnoreCase) { stageId };
            var stageEntry = active.Document.Nodes
                .Where(node => childIds.Contains(node.Id) &&
                    (node.Kind is OrchestrationRoadmapNodeKind.Condition or
                        OrchestrationRoadmapNodeKind.Transformation or OrchestrationRoadmapNodeKind.Validation) &&
                    string.Equals(node.Data.GetValueOrDefault("Target node"), stageId,
                        StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => string.Equals(node.Data.GetValueOrDefault("Gate position"), "Before",
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .FirstOrDefault()?.Id ?? stageId;
            Connect(frontiers, stageEntry);
            AddNode(stageNode);
            foreach (var child in active.Document.Nodes.Where(node => childIds.Contains(node.Id))) AddNode(child);
            foreach (var edge in active.Document.Edges.Where(edge =>
                         subgraph.Contains(edge.FromNodeId) && subgraph.Contains(edge.ToNodeId)))
                Edge(edge.FromNodeId, edge.ToNodeId, edge.Label, edge.IsBranch);
            var outgoing = edges.Where(edge => subgraph.Contains(edge.FromNodeId) && subgraph.Contains(edge.ToNodeId))
                .Select(edge => edge.FromNodeId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            frontiers = subgraph.Where(id => !string.Equals(id, stageId, StringComparison.OrdinalIgnoreCase) &&
                    !outgoing.Contains(id) && activeNodes.GetValueOrDefault(id)?.Kind is not
                        (OrchestrationRoadmapNodeKind.Condition or OrchestrationRoadmapNodeKind.Transformation or
                         OrchestrationRoadmapNodeKind.Validation))
                .ToList();
            if (frontiers.Count == 0) frontiers = [stageId];
        }

        void AppendMappedStage(OrchestrationRoadmapNode forwardStage, int visualOrder)
        {
            var forwardStageId = Raw(forwardStage.Id, "stage-");
            var mappedStage = planStages.FirstOrDefault(stage =>
                string.Equals(stage.ForwardStageId?.ToString(), forwardStageId, StringComparison.OrdinalIgnoreCase));
            var activeStageId = mappedStage is null ? null : $"stage-{mappedStage.Id}";
            var stageNode = activeStageId is not null && activeNodes.TryGetValue(activeStageId, out var configuredStage)
                ? configuredStage with
                {
                    Data = BackboneData(configuredStage, "Active", forwardStage.Id, "Stage"),
                }
                : Anchor(forwardStage, string.Empty, OrchestrationRoadmapNodeKind.Stage);
            stageNode = OrderedStage(stageNode, visualOrder, forwardStage.Data.GetValueOrDefault("Order"));
            var stageGates = GatesFor(stageNode.Id, stageNode.Id);
            var stageEntry = stageGates.FirstOrDefault()?.Id ?? stageNode.Id;
            Connect(frontiers, stageEntry);
            foreach (var gate in stageGates) AddNode(gate);
            for (var index = 1; index < stageGates.Count; index++) Edge(stageGates[index - 1].Id, stageGates[index].Id);
            if (stageGates.Count > 0) Edge(stageGates[^1].Id, stageNode.Id);
            AddNode(stageNode);
            frontiers = [stageNode.Id];

            var stageTasks = forwardNodes
                .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Task &&
                    string.Equals(node.ParentNodeId, forwardStage.Id, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(Order)
                .ThenByDescending(node => node.Id, StringComparer.Ordinal)
                .ToArray();
            var blocks = new List<(string? Group, List<OrchestrationRoadmapNode> Tasks)>();
            foreach (var task in stageTasks)
            {
                var group = task.Data.GetValueOrDefault("Parallel group");
                if (string.Equals(group, "None", StringComparison.OrdinalIgnoreCase)) group = null;
                if (!string.IsNullOrWhiteSpace(group))
                {
                    var existing = blocks.FirstOrDefault(block => string.Equals(block.Group, group, StringComparison.OrdinalIgnoreCase));
                    if (existing.Tasks is not null) existing.Tasks.Add(task);
                    else blocks.Add((group, [task]));
                }
                else blocks.Add((null, [task]));
            }

            var independentBlocks = new List<(Id? Before, int Order, Id? GroupId,
                ParallelGroupArtifact? Group, List<CompensationTaskArtifact> Tasks)>();
            if (mappedStage is not null)
            {
                var consumedIndependentGroups = new HashSet<Id>();
                foreach (var independentTask in mappedStage.TaskDefinitions.OrderBy(task => task.Order)
                             .Where(task => !usedCompensation.Contains($"task-{task.Id}")))
                {
                    var group = independentTask.ParallelGroupId.HasValue
                        ? mappedStage.ParallelGroups.FirstOrDefault(candidate => candidate.Id == independentTask.ParallelGroupId.Value)
                        : null;
                    if (group is not null)
                    {
                        if (!consumedIndependentGroups.Add(group.Id)) continue;
                        independentBlocks.Add((group.InsertBeforeForwardTaskId, group.Order, group.Id, group,
                            mappedStage.TaskDefinitions.Where(task => task.ParallelGroupId == group.Id &&
                                !usedCompensation.Contains($"task-{task.Id}")).OrderBy(task => task.Order).ToList()));
                    }
                    else
                    {
                        independentBlocks.Add((independentTask.InsertBeforeForwardTaskId, independentTask.Order,
                            null, null, [independentTask]));
                    }
                }
                foreach (var group in mappedStage.ParallelGroups.Where(group =>
                             !group.ForwardParallelGroupId.HasValue && !consumedIndependentGroups.Contains(group.Id)))
                    independentBlocks.Add((group.InsertBeforeForwardTaskId, group.Order, group.Id, group, []));
            }
            var emittedIndependentBlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AppendIndependentBlock((Id? Before, int Order, Id? GroupId, ParallelGroupArtifact? Group,
                List<CompensationTaskArtifact> Tasks) block)
            {
                var key = block.GroupId.HasValue ? $"g:{block.GroupId}" : $"t:{block.Tasks[0].Id}";
                if (!emittedIndependentBlocks.Add(key)) return;
                if (block.Group is null)
                {
                    if (activeNodes.TryGetValue($"task-{block.Tasks[0].Id}", out var independentTaskNode))
                        AppendTask(independentTaskNode, stageNode.Id, frontiers);
                    return;
                }
                var groupId = block.Group.Id.ToString();
                var splitId = $"parallel-split-{groupId}";
                var joinId = $"parallel-join-{groupId}";
                var groupData = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Element"] = "Parallel split", ["Group"] = groupId,
                    ["Group name"] = string.IsNullOrWhiteSpace(block.Group.Name) ? "Parallel group" : block.Group.Name,
                    ["Tasks"] = block.Tasks.Count.ToString(), ["Join policy"] = block.Group.JoinPolicy.ToString(),
                    ["Maximum agents"] = block.Group.MaxParallelAgents?.ToString() ?? "Runtime default"
                };
                AppendParallelGroupEntry(splitId, stageNode.Id, frontiers);
                AddNode(new OrchestrationRoadmapNode(splitId, OrchestrationRoadmapNodeKind.ParallelSplit,
                    groupData["Group name"]!, new OrchestrationRoadmapPoint(0, 0), true, null, groupData,
                    ParentNodeId: stageNode.Id));
                var exits = new List<string>();
                foreach (var task in block.Tasks)
                {
                    if (!activeNodes.TryGetValue($"task-{task.Id}", out var taskNode)) continue;
                    AppendTask(taskNode, stageNode.Id, [splitId]);
                    exits.AddRange(frontiers);
                }
                var joinData = new Dictionary<string, string?>(groupData) { ["Element"] = "Parallel join" };
                AddNode(new OrchestrationRoadmapNode(joinId, OrchestrationRoadmapNodeKind.ParallelJoin,
                    "Continue", new OrchestrationRoadmapPoint(0, 0), true, null, joinData,
                    ParentNodeId: stageNode.Id));
                if (exits.Count == 0) exits.Add(splitId);
                Connect(exits, joinId);
                frontiers = [joinId];
            }

            foreach (var block in blocks)
            {
                var blockAnchor = Raw(block.Tasks[0].Id, "task-");
                foreach (var independent in independentBlocks
                             .Where(candidate => string.Equals(candidate.Before?.ToString(), blockAnchor,
                                 StringComparison.OrdinalIgnoreCase)).OrderBy(candidate => candidate.Order))
                    AppendIndependentBlock(independent);

                if (string.IsNullOrWhiteSpace(block.Group))
                {
                    var taskNode = WithParallelGroup(Anchor(block.Tasks[0], stageNode.Id), null);
                    AppendTask(taskNode, stageNode.Id, frontiers);
                    continue;
                }

                var groupId = block.Group;
                var mappedGroup = mappedStage?.ParallelGroups.FirstOrDefault(group =>
                    string.Equals(group.ForwardParallelGroupId?.ToString(), groupId, StringComparison.OrdinalIgnoreCase));
                var visualGroupId = mappedGroup?.Id.ToString() ?? $"backbone-{groupId}";
                var splitId = mappedGroup is null
                    ? $"backbone-parallel-split-{forwardStageId}-{groupId}"
                    : $"parallel-split-{mappedGroup.Id}";
                var joinId = mappedGroup is null
                    ? $"backbone-parallel-join-{forwardStageId}-{groupId}"
                    : $"parallel-join-{mappedGroup.Id}";
                var groupName = forwardNodes.FirstOrDefault(node =>
                    node.Kind == OrchestrationRoadmapNodeKind.ParallelSplit &&
                    string.Equals(node.Data.GetValueOrDefault("Group"), groupId, StringComparison.OrdinalIgnoreCase))
                    ?.Data.GetValueOrDefault("Group name") ?? "Parallel group";
                var groupData = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Element"] = "Parallel split",
                    ["Group"] = visualGroupId,
                    ["Group name"] = string.IsNullOrWhiteSpace(mappedGroup?.Name) ? groupName : mappedGroup.Name,
                    ["Tasks"] = block.Tasks.Count.ToString(),
                    ["Backbone"] = mappedGroup is null ? "Projected" : "Active",
                    ["Forward node"] = $"parallel-group-{groupId}",
                };
                AppendParallelGroupEntry(splitId, stageNode.Id, frontiers);
                AddNode(new OrchestrationRoadmapNode(splitId, OrchestrationRoadmapNodeKind.ParallelSplit,
                    groupName, new OrchestrationRoadmapPoint(0, 0), true, null, groupData, ParentNodeId: stageNode.Id));
                var exits = new List<string>();
                foreach (var task in block.Tasks)
                {
                    var taskNode = WithParallelGroup(Anchor(task, stageNode.Id), visualGroupId);
                    AppendTask(taskNode, stageNode.Id, [splitId]);
                    exits.AddRange(frontiers);
                }
                AddNode(new OrchestrationRoadmapNode(joinId, OrchestrationRoadmapNodeKind.ParallelJoin,
                    "Continue", new OrchestrationRoadmapPoint(0, 0), true, null,
                    new Dictionary<string, string?>(groupData) { ["Element"] = "Parallel join" },
                    ParentNodeId: stageNode.Id));
                Connect(exits.Count == 0 ? [splitId] : exits, joinId);
                frontiers = [joinId];
            }

            foreach (var independent in independentBlocks
                         .Where(candidate => !emittedIndependentBlocks.Contains(candidate.GroupId.HasValue
                             ? $"g:{candidate.GroupId}" : $"t:{candidate.Tasks[0].Id}"))
                         .OrderBy(candidate => candidate.Order))
                AppendIndependentBlock(independent);
        }

        for (var index = 0; index < stageSequence.Count; index++)
        {
            var entry = stageSequence[index];
            if (entry.Forward is not null) AppendMappedStage(entry.Forward, index);
            else if (entry.Independent is not null) AppendIndependentStage(entry.Independent, index);
        }

        // Re-attach explicit branch routes only when both endpoints survived projection.
        foreach (var edge in active.Document.Edges.Where(edge => edge.IsBranch &&
                     nodeKeys.Contains(edge.FromNodeId) && nodeKeys.Contains(edge.ToNodeId)))
            Edge(edge.FromNodeId, edge.ToNodeId, edge.Label, true);

        // A branch condition that routes to the next element replaces the ordinary
        // source-to-target transition. Keeping both paths renders a misleading bypass
        // and makes the same gate appear to have two independent ways through it.
        var routedTransitions = edges
            .Where(edge => edge.IsBranch)
            .SelectMany(branch => edges.Where(next => next.IsBranch &&
                    string.Equals(next.FromNodeId, branch.ToNodeId, StringComparison.OrdinalIgnoreCase))
                .Select(next => (Source: branch.FromNodeId, Target: next.ToNodeId)))
            .ToHashSet();
        edges.RemoveAll(edge => !edge.IsBranch && routedTransitions.Contains((edge.FromNodeId, edge.ToNodeId)));

        return new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(
                2,
                nodes,
                edges,
                version ?? string.Empty,
                $"{title} compensation",
                "Inverse forward backbone with configured and independent compensation work."),
            active.TriggerCount,
            active.StageCount,
            active.TaskCount,
            active.ParallelGroupCount,
            active.BranchCount);
    }

    private static TaskArtifact MapTask(CompensationTaskArtifact task)
        => new(
            task.Id,
            task.Key,
            task.Name,
            task.Order,
            task.Notes,
            task.Kind,
            task.ExecutionMode,
            task.ParallelGroupId,
            task.ExecutionCondition,
            task.Transformation,
            task.Configuration,
            task.RetryPolicy,
            task.TimeoutPolicy,
            task.OnErrorPolicy,
            null,
            task.DispatchType,
            task.IsEnabled);

    private static OrchestrationRoadmap AttachRelations(
        OrchestrationRoadmap roadmap,
        IReadOnlyList<OrchestrationRoadmapRelation> relations,
        bool forwardSide)
    {
        var byNode = relations
            .GroupBy(x => forwardSide ? x.ForwardNodeId : x.CompensationNodeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.OrdinalIgnoreCase);
        var nodes = roadmap.Document.Nodes.Select(node =>
        {
            if (!byNode.TryGetValue(node.Id, out var nodeRelations))
            {
                return node;
            }

            var data = new Dictionary<string, string?>(node.Data, StringComparer.OrdinalIgnoreCase)
            {
                [forwardSide ? "Related compensation" : "Related forward elements"] = string.Join(", ",
                    nodeRelations.Select(x => forwardSide ? x.CompensationLabel : x.ForwardLabel)),
            };
            return node with { Data = data };
        }).ToArray();
        return roadmap with { Document = roadmap.Document with { Nodes = nodes } };
    }

    private static OrchestrationRoadmap EmptyCompensation(string version, string title)
        => new(
            new OrchestrationRoadmapDocument(
                1,
                Array.Empty<OrchestrationRoadmapNode>(),
                Array.Empty<OrchestrationRoadmapEdge>(),
                version ?? string.Empty,
                $"{title} compensation",
                "This artifact has no explicit compensation plan."),
            0,
            0,
            0,
            0,
            0);

    private static SemanticVersion ParseVersion(string value)
    {
        var parts = (value ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && int.TryParse(parts[0], out var major) &&
               int.TryParse(parts[1], out var minor) && int.TryParse(parts[2], out var patch)
            ? new SemanticVersion(major, minor, patch)
            : new SemanticVersion(0, 0, 0);
    }
}
