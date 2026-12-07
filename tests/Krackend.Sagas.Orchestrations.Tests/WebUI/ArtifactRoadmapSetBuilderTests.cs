namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using System.Text.Json;

public sealed class ArtifactRoadmapSetBuilderTests
{
    [Fact]
    public void BuildCreatesIndependentForwardAndCompensationViewsWithBidirectionalRelationMetadata()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var forwardTask = MessagingTask("reserve", "Reserve inventory");
        var compensationGroupId = Id.New();
        var compensationTask = new CompensationTaskArtifact(
            Id.New(), "release", "Release inventory", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, compensationGroupId, null!, null!,
            Messaging("commands.inventory.release"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var plan = new CompensationPlanArtifact(
            Id.New(),
            [new CompensationStageArtifact(
                Id.New(), "release-stage", "Release", 0, true, null!, [compensationTask],
                [new ParallelGroupArtifact(compensationGroupId, ParallelJoinPolicy.WaitAll, 2,
                    "Release group", ExecutionCondition: Condition("payload.release"))], [])],
            [
                new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Trigger, trigger.Id, compensationTask.Id),
                new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id,
                    CompensationActivationPolicy.AllCompleted)
            ]);
        var artifact = Artifact(trigger, forwardTask) with { CompensationPlan = plan };

        var result = new ArtifactRoadmapSetBuilder().Build(artifact);

        Assert.Equal(1, result.Forward.TriggerCount);
        Assert.Equal(1, result.Forward.TaskCount);
        Assert.Equal(0, result.Compensation.TriggerCount);
        Assert.Equal(1, result.Compensation.StageCount);
        Assert.Equal(1, result.Compensation.TaskCount);
        Assert.Equal(2, result.Relations.Count);
        var compensationNode = result.Compensation.Document.Nodes.Single(node => node.Id == $"task-{compensationTask.Id}");
        Assert.Contains("events.orders.created", compensationNode.Data["Related forward elements"]);
        Assert.Contains("Reserve inventory", compensationNode.Data["Related forward elements"]);
        var forwardNode = result.Forward.Document.Nodes.Single(node => node.Id == $"task-{forwardTask.Id}");
        Assert.Equal("Release inventory", forwardNode.Data["Related compensation"]);
        Assert.Contains(result.Compensation.Document.Nodes, node =>
            node.Id == $"condition-parallel-group-{compensationGroupId}" &&
            node.Data["Expression"] == "payload.release");
        Assert.Contains(result.Compensation.Document.Edges, edge =>
            edge.FromNodeId == $"condition-parallel-group-{compensationGroupId}" &&
            edge.ToNodeId == $"parallel-split-{compensationGroupId}");
    }

    [Fact]
    public void BuildKeepsAnEmptyCompensationViewInsideTheSameRoadmapSet()
    {
        var result = new ArtifactRoadmapSetBuilder().Build(Artifact(
            new TriggerBindingArtifact(
                Id.New(), TriggerType.Event,
                new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
                true, "order-created", null!),
            MessagingTask("reserve", "Reserve inventory")));

        Assert.Empty(result.Compensation.Document.Nodes);
        Assert.Empty(result.Relations);
        Assert.Contains("no explicit compensation plan", result.Compensation.Document.Summary, StringComparison.OrdinalIgnoreCase);

        var componentResult = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Roadmap = result.Forward,
                CompensationRoadmap = result.Compensation,
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.NotNull(model.CompensationView);
        Assert.Empty(model.CompensationView.Nodes);
    }

    [Fact]
    public void EditableForwardRoadmapReservesSeparateTriggerAndStagePlaceholderBands()
    {
        var emptyRoadmap = new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, [], [], "draft", "Draft", "Draft"),
            0, 0, 0, 0, 0);

        var emptyResult = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Id = "draft-roadmap",
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true,
                Roadmap = emptyRoadmap
            }));
        var emptyModel = Assert.IsType<OrchestrationRoadmapViewModel>(emptyResult.ViewData!.Model);

        Assert.True(emptyModel.CanvasWidth >= 864m);
        Assert.True(emptyModel.CanvasHeight >= 520m);

        var stage = new OrchestrationRoadmapNode(
            "stage-one", OrchestrationRoadmapNodeKind.Stage, "Stage one",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Order"] = "1" });
        var stageOnlyRoadmap = emptyRoadmap with
        {
            Document = emptyRoadmap.Document with { Nodes = [stage] },
            StageCount = 1
        };
        var stageResult = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Id = "draft-roadmap",
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true,
                Roadmap = stageOnlyRoadmap
            }));
        var stageModel = Assert.IsType<OrchestrationRoadmapViewModel>(stageResult.ViewData!.Model);

        var group = Assert.Single(stageModel.Groups);
        var stageNode = Assert.Single(stageModel.Nodes, node => node.Node.Kind == OrchestrationRoadmapNodeKind.Stage);
        Assert.True(group.Y >= 298m);
        Assert.True(stageNode.Y >= 332m);
    }

    [Fact]
    public void EditableStageFlowCreatesOneContextualInsertionPerGap()
    {
        var stage = new OrchestrationRoadmapNode(
            "stage-one", OrchestrationRoadmapNodeKind.Stage, "Stage one",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Order"] = "1" });
        var first = new OrchestrationRoadmapNode(
            "task-one", OrchestrationRoadmapNodeKind.Task, "First task",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?>(), ParentNodeId: stage.Id);
        var second = new OrchestrationRoadmapNode(
            "task-two", OrchestrationRoadmapNodeKind.Task, "Second task",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?>(), ParentNodeId: stage.Id);
        var roadmap = new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(
                1,
                [stage, first, second],
                [
                    new OrchestrationRoadmapEdge("stage-first", stage.Id, first.Id),
                    new OrchestrationRoadmapEdge("first-second", first.Id, second.Id)
                ],
                "draft", "Draft", "Draft"),
            0, 1, 2, 0, 0);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Id = "draft-roadmap",
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true,
                Roadmap = roadmap
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);

        Assert.Collection(model.Insertions,
            insertion =>
            {
                Assert.Null(insertion.AfterNodeId);
                Assert.Equal(first.Id, insertion.BeforeNodeId);
                Assert.True(insertion.IsEndpoint);
                Assert.False(insertion.IsTerminal);
            },
            insertion =>
            {
                Assert.Equal(first.Id, insertion.AfterNodeId);
                Assert.Equal(second.Id, insertion.BeforeNodeId);
                Assert.False(insertion.IsEndpoint);
            },
            insertion =>
            {
                Assert.Equal(second.Id, insertion.AfterNodeId);
                Assert.Null(insertion.BeforeNodeId);
                Assert.True(insertion.IsEndpoint);
                Assert.True(insertion.IsTerminal);
            });

        var firstRender = Assert.Single(model.Nodes, node => node.Node.Id == first.Id);
        var secondRender = Assert.Single(model.Nodes, node => node.Node.Id == second.Id);
        var stageFrame = Assert.Single(model.Groups);
        var firstInsertion = model.Insertions[0];
        var between = model.Insertions[1];
        var terminal = model.Insertions[2];
        var firstEdge = Assert.Single(model.Edges, edge => edge.Edge.Id == "stage-first");
        Assert.Equal(firstEdge.InsertionX, firstInsertion.X + 19m);
        Assert.Equal(firstEdge.InsertionY, firstInsertion.Y + 19m);
        Assert.NotEqual(firstRender.X + (firstRender.Width / 2m), firstInsertion.X + 19m);
        Assert.True(between.X > firstRender.X + firstRender.Width);
        Assert.True(between.X + 38m < secondRender.X);
        Assert.True(terminal.X + 38m < stageFrame.X + stageFrame.Width);
        Assert.True(stageFrame.X + stageFrame.Width - (terminal.X + 38m) >= 34m);
    }

    [Fact]
    public void ParallelFanOutUsesDedicatedSpacingAndOneTrackPerLane()
    {
        var stage = new OrchestrationRoadmapNode(
            "stage-parallel", OrchestrationRoadmapNodeKind.Stage, "Parallel stage",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Order"] = "1" });
        var split = new OrchestrationRoadmapNode(
            "parallel-split-group", OrchestrationRoadmapNodeKind.ParallelSplit, "Fork",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Group"] = "group", ["Tasks"] = "6" },
            ParentNodeId: stage.Id);
        var tasks = Enumerable.Range(1, 6).Select(index => new OrchestrationRoadmapNode(
            $"task-{index}", OrchestrationRoadmapNodeKind.Task, $"Task {index}",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Parallel group"] = "group" },
            ParentNodeId: stage.Id)).ToArray();
        var join = new OrchestrationRoadmapNode(
            "parallel-join-group", OrchestrationRoadmapNodeKind.ParallelJoin, "Join",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Group"] = "group", ["Tasks"] = "6" },
            ParentNodeId: stage.Id);
        var edges = new List<OrchestrationRoadmapEdge>
        {
            new("stage-split", stage.Id, split.Id)
        };
        edges.AddRange(tasks.Select((task, index) =>
            new OrchestrationRoadmapEdge($"split-{index}", split.Id, task.Id)));
        edges.AddRange(tasks.Select((task, index) =>
            new OrchestrationRoadmapEdge($"join-{index}", task.Id, join.Id)));
        var roadmap = new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, [stage, split, .. tasks, join], edges,
                "draft", "Parallel", "Parallel"),
            0, 1, tasks.Length, 1, 0);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Roadmap = roadmap,
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);
        var renderedSplit = Assert.Single(model.Nodes, node => node.Node.Id == split.Id);
        var renderedJoin = Assert.Single(model.Nodes, node => node.Node.Id == join.Id);
        var renderedTasks = model.Nodes.Where(node => tasks.Any(task => task.Id == node.Node.Id)).ToArray();

        Assert.All(renderedTasks, task =>
            Assert.True(task.X - (renderedSplit.X + renderedSplit.Width) >= 190m));
        Assert.All(renderedTasks, task =>
            Assert.True(renderedJoin.X - (task.X + task.Width) >= 190m));
        var fanEdges = model.Edges.Where(edge => edge.Edge.FromNodeId == split.Id || edge.Edge.ToNodeId == join.Id)
            .ToArray();
        Assert.Equal(12, fanEdges.Length);
        Assert.All(fanEdges, edge => Assert.Equal(1, edge.Path.Count(character => character == 'C')));
        Assert.Equal(fanEdges.Length, fanEdges.Select(edge => edge.Path).Distinct().Count());
        var orderedTasks = renderedTasks.OrderBy(task => task.Y).ToArray();
        for (var index = 1; index < orderedTasks.Length; index++)
            Assert.True(orderedTasks[index].Y - (orderedTasks[index - 1].Y + orderedTasks[index - 1].Height) >= 74m);
        var stageEntrance = Assert.Single(model.Edges, edge => edge.Edge.Id == "stage-split");
        Assert.Equal(3, stageEntrance.Path.Count(character => character == 'C'));
        var parallelFrame = Assert.Single(model.ParallelGroups);
        Assert.True(stageEntrance.LabelY < parallelFrame.Y);
        var beforeGroup = Assert.Single(model.Insertions, insertion => insertion.BeforeGroupId == "group");
        Assert.Equal(stageEntrance.InsertionX, beforeGroup.X + 19m);
        Assert.Equal(stageEntrance.InsertionY, beforeGroup.Y + 19m);
        Assert.True(beforeGroup.X + 38m < parallelFrame.X);
    }

    [Fact]
    public void StageEntranceAndFirstInsertionStayClearOfLaterParallelGroup()
    {
        var stage = new OrchestrationRoadmapNode(
            "stage-mixed", OrchestrationRoadmapNodeKind.Stage, "Mixed stage",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Order"] = "1" });
        var leading = new OrchestrationRoadmapNode(
            "task-leading", OrchestrationRoadmapNodeKind.Task, "Leading task",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?>(), ParentNodeId: stage.Id);
        var split = new OrchestrationRoadmapNode(
            "parallel-split-later", OrchestrationRoadmapNodeKind.ParallelSplit, "Fork",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Group"] = "later", ["Tasks"] = "6" },
            ParentNodeId: stage.Id);
        var lanes = Enumerable.Range(1, 6).Select(index => new OrchestrationRoadmapNode(
            $"lane-{index}", OrchestrationRoadmapNodeKind.Task, $"Lane {index}",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Parallel group"] = "later" },
            ParentNodeId: stage.Id)).ToArray();
        var join = new OrchestrationRoadmapNode(
            "parallel-join-later", OrchestrationRoadmapNodeKind.ParallelJoin, "Join",
            new OrchestrationRoadmapPoint(0, 0), true, null,
            new Dictionary<string, string?> { ["Group"] = "later", ["Tasks"] = "6" },
            ParentNodeId: stage.Id);
        var edges = new List<OrchestrationRoadmapEdge>
        {
            new("stage-leading", stage.Id, leading.Id),
            new("leading-split", leading.Id, split.Id)
        };
        edges.AddRange(lanes.Select((lane, index) =>
            new OrchestrationRoadmapEdge($"later-split-{index}", split.Id, lane.Id)));
        edges.AddRange(lanes.Select((lane, index) =>
            new OrchestrationRoadmapEdge($"later-join-{index}", lane.Id, join.Id)));
        var roadmap = new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, [stage, leading, split, .. lanes, join], edges,
                "draft", "Mixed", "Mixed"),
            0, 1, lanes.Length + 1, 1, 0);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Roadmap = roadmap,
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);
        var parallelFrame = Assert.Single(model.ParallelGroups);
        var leadingRender = Assert.Single(model.Nodes, node => node.Node.Id == leading.Id);
        var entrance = Assert.Single(model.Edges, edge => edge.Edge.Id == "stage-leading");
        var firstInsertion = Assert.Single(model.Insertions, insertion =>
            insertion.BeforeNodeId == leading.Id && insertion.AfterNodeId is null);

        Assert.Equal(3, entrance.Path.Count(character => character == 'C'));
        Assert.True(entrance.LabelY < parallelFrame.Y);
        Assert.Equal(entrance.InsertionX, firstInsertion.X + 19m);
        Assert.Equal(entrance.InsertionY, firstInsertion.Y + 19m);
        Assert.NotEqual(leadingRender.X + (leadingRender.Width / 2m), firstInsertion.X + 19m);
        Assert.True(firstInsertion.X + 38m < parallelFrame.X);
    }

    [Fact]
    public void ProjectedCompensationBackboneIsInverseAndOverlaysOnlyExplicitConfiguration()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var first = MessagingTask("reserve", "Reserve inventory") with { Order = 0 };
        var second = MessagingTask("charge", "Charge payment") with { Order = 1 };
        var forwardStageId = Id.New();
        var artifact = new OrchestrationArtifact(
            Id.New(), Id.New(), "orders.flow", "Orders", "sales", new SemanticVersion(1, 0, 0),
            new Checksum("checksum"), [trigger], [],
            [new StageArtifact(forwardStageId, "execute", "Execute", 0, true, null!, [first, second], [], [])]);
        var compensationTask = new CompensationTaskArtifact(
            Id.New(), "refund", "Refund payment", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.payments.refund"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var independentTask = new CompensationTaskArtifact(
            Id.New(), "audit", "Audit rollback", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.audit.rollback"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true, InsertBeforeForwardTaskId: first.Id);
        var emptyGroup = new ParallelGroupArtifact(
            Id.New(), ParallelJoinPolicy.WaitAll, 2, "Optional cleanup", 1,
            InsertBeforeForwardTaskId: first.Id,
            ExecutionCondition: Condition("payload.cleanup"));
        var plan = new CompensationPlanArtifact(
            Id.New(),
            [new CompensationStageArtifact(
                Id.New(), "rollback-execute", "Rollback execute", 0, true, null!,
                [compensationTask, independentTask], [emptyGroup], [], ForwardStageId: forwardStageId)],
            [new CompensationRelationArtifact(
                Id.New(), ForwardElementType.Task, second.Id, compensationTask.Id)]);
        var forward = new ArtifactRoadmapBuilder().Build(artifact);

        var result = new ArtifactRoadmapSetBuilder().Build(
            forward, plan, artifact.Version.ToString(), artifact.Name, projectForwardBackbone: true);

        var compensationTasks = result.Compensation.Document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Task)
            .ToArray();
        Assert.Equal(3, compensationTasks.Length);
        Assert.Equal($"task-{compensationTask.Id}", compensationTasks[0].Id);
        Assert.Equal("Active", compensationTasks[0].Data["Backbone"]);
        Assert.Equal($"task-{second.Id}", compensationTasks[0].Data["Forward node"]);
        Assert.Equal($"task-{independentTask.Id}", compensationTasks[1].Id);
        Assert.Equal($"backbone-task-{first.Id}", compensationTasks[2].Id);
        Assert.Equal("Projected", compensationTasks[2].Data["Backbone"]);
        var independentIndex = Array.FindIndex(result.Compensation.Document.Nodes.ToArray(), node =>
            node.Id == $"task-{independentTask.Id}");
        var groupIndex = Array.FindIndex(result.Compensation.Document.Nodes.ToArray(), node =>
            node.Id == $"parallel-split-{emptyGroup.Id}");
        var projectedIndex = Array.FindIndex(result.Compensation.Document.Nodes.ToArray(), node =>
            node.Id == $"backbone-task-{first.Id}");
        Assert.True(independentIndex < groupIndex && groupIndex < projectedIndex);
        Assert.Contains(result.Compensation.Document.Nodes, node =>
            node.Id == $"condition-parallel-group-{emptyGroup.Id}" &&
            node.Data["Expression"] == "payload.cleanup");
        Assert.Contains(result.Compensation.Document.Edges, edge =>
            edge.FromNodeId == $"condition-parallel-group-{emptyGroup.Id}" &&
            edge.ToNodeId == $"parallel-split-{emptyGroup.Id}");
        Assert.Contains(result.Compensation.Document.Nodes, node =>
            node.Kind == OrchestrationRoadmapNodeKind.Trigger &&
            node.Data["Backbone"] == "Projected" &&
            node.Data["Forward node"] == $"trigger-{trigger.Id}");
        Assert.Equal(2, result.Compensation.TaskCount);
    }

    [Fact]
    public void ProjectedCompensationBackbonePlacesIndependentStagesAroundForwardAnchorsAndKeepsRoutes()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var forwardTask = MessagingTask("reserve", "Reserve inventory");
        var forwardStageId = Id.New();
        var artifact = new OrchestrationArtifact(
            Id.New(), Id.New(), "orders.flow", "Orders", "sales", new SemanticVersion(1, 0, 0),
            new Checksum("checksum"), [trigger], [],
            [new StageArtifact(forwardStageId, "execute", "Execute", 0, true, null!, [forwardTask], [], [])]);
        var beforeStageId = Id.New();
        var afterStageId = Id.New();
        var beforeGroup = new ParallelGroupArtifact(
            Id.New(), ParallelJoinPolicy.WaitAll, 2, "Rollback inventory", 0);
        var beforeTask = new CompensationTaskArtifact(
            Id.New(), "prepare-rollback", "Prepare rollback", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, beforeGroup.Id, null!, null!,
            Messaging("commands.rollback.prepare"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var afterTask = new CompensationTaskArtifact(
            Id.New(), "audit-rollback", "Audit rollback", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.rollback.audit"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var branch = new BranchRuleArtifact(
            Id.New(), ElementType.Stage, beforeStageId,
            new ExecutionConditionArtifact(
                EngineType.DSL,
                new DslConditionConfigurationArtifact(new Expression("payload.audit"))),
            ElementType.Stage, afterStageId);
        var plan = new CompensationPlanArtifact(
            Id.New(),
            [
                new CompensationStageArtifact(
                    beforeStageId, "before", "Before forward rollback", 0, true, null!,
                    [beforeTask], [beforeGroup], [branch], InsertBeforeForwardStageId: forwardStageId),
                new CompensationStageArtifact(
                    afterStageId, "after", "After forward rollback", 1, true, null!,
                    [afterTask], [], [])
            ],
            [new CompensationRelationArtifact(
                Id.New(), ForwardElementType.Task, forwardTask.Id, beforeTask.Id)]);

        var result = new ArtifactRoadmapSetBuilder().Build(
            new ArtifactRoadmapBuilder().Build(artifact),
            plan,
            artifact.Version.ToString(),
            artifact.Name,
            projectForwardBackbone: true);

        var stageNodes = result.Compensation.Document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Stage)
            .ToArray();
        Assert.Equal($"stage-{beforeStageId}", stageNodes[0].Id);
        Assert.Equal($"backbone-stage-{forwardStageId}", stageNodes[1].Id);
        Assert.Equal($"stage-{afterStageId}", stageNodes[2].Id);
        var anchoredTask = result.Compensation.Document.Nodes.Single(node => node.Id == $"task-{beforeTask.Id}");
        Assert.Equal($"backbone-stage-{forwardStageId}", anchoredTask.ParentNodeId);
        Assert.Equal("None", anchoredTask.Data["Parallel group"]);
        Assert.DoesNotContain(result.Compensation.Document.Nodes, node =>
            node.Id is var id && (id == $"parallel-split-{beforeGroup.Id}" || id == $"parallel-join-{beforeGroup.Id}"));
        Assert.Contains(result.Compensation.Document.Edges, edge => edge.IsBranch &&
            edge.ToNodeId == $"stage-{afterStageId}");
    }

    [Fact]
    public void BuildRejectsMissingPayloadAndDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder(null!));
        Assert.Throws<InvalidOperationException>(() => new ArtifactRoadmapSetBuilder().Build("  "));
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder().Build((OrchestrationArtifact)null!));
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder().Build(
            null!, null, "1.0.0", "Orders"));
        Assert.Throws<InvalidOperationException>(() => new ArtifactRoadmapSetBuilder().Build("null"));
    }

    [Fact]
    public void BuildSupportsSerializedArtifactsAndSafeCompensationMetadataFallbacks()
    {
        var artifact = Artifact(
            new TriggerBindingArtifact(
                Id.New(), TriggerType.Event,
                new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
                true, "order-created", null!),
            MessagingTask("reserve", "Reserve inventory"));
        var json = JsonSerializer.Serialize(artifact, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var builder = new ArtifactRoadmapSetBuilder();

        Assert.Equal(1, builder.Build(json).Forward.TaskCount);

        var forward = builder.Build(artifact).Forward;
        var emptyPlan = new CompensationPlanArtifact(Id.New(), [], []);
        Assert.Equal(string.Empty,
            builder.Build(forward, null, null!, "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, null!, " ").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "x.0.0", "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "1.x.0", "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "1.0.x", "Orders").Compensation.Document.Version);
    }

    [Fact]
    public void ViewComponentLoadsBothRoadmapsAndRelationsWithoutChangingPageContext()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var forwardTask = MessagingTask("reserve", "Reserve inventory");
        var compensationTask = new CompensationTaskArtifact(
            Id.New(), "release", "Release inventory", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.inventory.release"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var artifact = Artifact(trigger, forwardTask) with
        {
            CompensationPlan = new CompensationPlanArtifact(
                Id.New(),
                [new CompensationStageArtifact(
                    Id.New(), "release-stage", "Release", 0, true, null!, [compensationTask], [], [])],
                [new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id)])
        };
        var roadmaps = new ArtifactRoadmapSetBuilder().Build(artifact);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Id = "artifact-roadmap",
                Heading = "Forward roadmap",
                Description = "Forward path",
                DiagramTitle = "Forward",
                DiagramSummary = "Forward summary",
                AriaLabel = "Forward roadmap",
                CssClass = "fill",
                InitialZoom = .9m,
                ShowLegend = false,
                Size = OrchestrationRoadmapSize.Fill,
                Roadmap = roadmaps.Forward,
                CompensationRoadmap = roadmaps.Compensation,
                Relations = roadmaps.Relations,
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);

        Assert.Equal("artifact-roadmap", model.Options.Id);
        Assert.NotNull(model.CompensationView);
        Assert.Equal("artifact-roadmap-compensation", model.CompensationView.Options.Id);
        Assert.Equal("Compensation roadmap", model.CompensationView.Options.Heading);
        Assert.Equal("fill", model.CompensationView.Options.CssClass);
        Assert.Equal(.9m, model.CompensationView.Options.InitialZoom);
        Assert.False(model.CompensationView.Options.ShowLegend);
        Assert.Equal(OrchestrationRoadmapSize.Fill, model.CompensationView.Options.Size);
        Assert.Same(roadmaps.Relations, model.CompensationView.Options.Relations);
        Assert.NotEmpty(model.CompensationView.Nodes);
    }

    [Fact]
    public void ViewComponentLaysOutLooseGatesAndIncompleteParallelGroupsWithoutClipping()
    {
        var stage = new OrchestrationRoadmapNode(
            "stage-1",
            OrchestrationRoadmapNodeKind.Stage,
            "Stage",
            new OrchestrationRoadmapPoint(0, 0),
            true,
            null,
            new Dictionary<string, string?> { ["Order"] = "not-a-number" });
        var split = new OrchestrationRoadmapNode(
            "split-1",
            OrchestrationRoadmapNodeKind.ParallelSplit,
            "Parallel",
            new OrchestrationRoadmapPoint(0, 0),
            true,
            null,
            new Dictionary<string, string?>(),
            null,
            stage.Id);
        var looseValidation = new OrchestrationRoadmapNode(
            "validation-loose",
            OrchestrationRoadmapNodeKind.Validation,
            "Loose validation",
            new OrchestrationRoadmapPoint(0, 0),
            true,
            null,
            new Dictionary<string, string?>
            {
                ["Target node"] = "missing-task",
                ["Gate position"] = "After"
            },
            null,
            stage.Id);
        var orphanJoin = new OrchestrationRoadmapNode(
            "join-orphan",
            OrchestrationRoadmapNodeKind.ParallelJoin,
            "Orphan join",
            new OrchestrationRoadmapPoint(0, 0),
            true,
            null,
            new Dictionary<string, string?>());
        var roadmap = new OrchestrationRoadmap(
            new OrchestrationRoadmapDocument(1, [stage, split, looseValidation, orphanJoin], [], "1.0.0", "Layout", "Layout"),
            0,
            1,
            0,
            1,
            0);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions { Roadmap = roadmap }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);

        var stageGroup = Assert.Single(model.Groups);
        var parallelGroup = Assert.Single(model.ParallelGroups);
        Assert.Equal("Stage", stageGroup.Label);
        Assert.True(parallelGroup.Y + parallelGroup.Height <= stageGroup.Y + stageGroup.Height);
        Assert.Contains(model.Nodes, node => node.Node.Id == looseValidation.Id && node.Width > 0);
        Assert.Contains(model.Nodes, node => node.Node.Id == orphanJoin.Id && node.Height > 0);
        Assert.True(model.CanvasHeight >= 360m);
        Assert.Equal(40, InvokeViewComponentPrivate<int>("ConditionRank", looseValidation));
        Assert.Equal(50, InvokeViewComponentPrivate<int>("ConditionRank", stage));
        Assert.Equal(30, InvokeViewComponentPrivate<int>("ConditionRank", looseValidation with
        {
            Id = "validation-before",
            Data = new Dictionary<string, string?> { ["Gate position"] = "Before" }
        }));
        Assert.Equal(20, InvokeViewComponentPrivate<int>("ConditionRank", looseValidation with
        {
            Id = "transformation",
            Kind = OrchestrationRoadmapNodeKind.Transformation
        }));
        Assert.Equal(10, InvokeViewComponentPrivate<int>("ConditionRank", looseValidation with
        {
            Id = "condition",
            Kind = OrchestrationRoadmapNodeKind.Condition,
            Data = new Dictionary<string, string?>()
        }));
        Assert.Equal(0, InvokeViewComponentPrivate<int>("ConditionRank", looseValidation with
        {
            Id = "branch-condition",
            Kind = OrchestrationRoadmapNodeKind.Condition,
            Data = new Dictionary<string, string?> { ["Condition kind"] = "Branch route" }
        }));
        Assert.True(InvokeViewComponentPrivate<bool>("IsGate", looseValidation));
        Assert.False(InvokeViewComponentPrivate<bool>("IsGate", stage));
        var validationSize = InvokeViewComponentPrivate<(decimal Width, decimal Height)>("Dimensions", looseValidation);
        Assert.True(validationSize.Width > validationSize.Height);
    }

    private static OrchestrationArtifact Artifact(TriggerBindingArtifact trigger, TaskArtifact task)
        => new(
            Id.New(), Id.New(), "orders.flow", "Orders", "sales", new SemanticVersion(1, 0, 0),
            new Checksum("checksum"), [trigger], [],
            [new StageArtifact(Id.New(), "reserve", "Reserve", 0, true, null!, [task], [], [])]);

    private static TaskArtifact MessagingTask(string key, string name)
        => new(
            Id.New(), key, name, 0, string.Empty, TaskKind.Messaging,
            TaskExecutionMode.Sequential, null, null!, null!, Messaging("commands.inventory.reserve"),
            null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndWaitCallback, true);

    private static MessagingTaskConfigurationArtifact Messaging(string topic)
        => new(topic, new SemanticVersion(1, 0, 0), null!);

    private static ExecutionConditionArtifact Condition(string expression)
        => new(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression(expression)))
        {
            IsEnabled = true
        };

    private static T InvokeViewComponentPrivate<T>(string methodName, params object?[] args)
    {
        var method = typeof(OrchestrationRoadmapViewComponent)
            .GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == methodName && candidate.GetParameters().Length == args.Length);
        return (T)method.Invoke(null, args)!;
    }
}
