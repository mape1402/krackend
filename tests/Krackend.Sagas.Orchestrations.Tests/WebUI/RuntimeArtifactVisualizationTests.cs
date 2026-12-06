using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Artifacts;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using NSubstitute;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class RuntimeArtifactVisualizationTests
{
    [Fact]
    public void RoadmapRejectsArtifactsWithoutRequiredGraphCollections()
    {
        var builder = new ArtifactRoadmapBuilder();
        var artifact = Artifact([]);

        Assert.Throws<InvalidOperationException>(() =>
            builder.Build(artifact with { TriggerBindings = null! }));
        Assert.Throws<InvalidOperationException>(() =>
            builder.Build(artifact with { StageDefinitions = null! }));
    }

    [Fact]
    public void RuntimeArtifactRoadmapIsNullBeforeTheArtifactIsLoaded()
    {
        var page = new DetailModel(
            Substitute.For<IRuntimeArtifactRepository>(),
            Substitute.For<IRuntimeIngressConfigurationRepository>(),
            Substitute.For<IRuntimeArtifactSerializer>(),
            new ArtifactRoadmapBuilder(),
            []);

        Assert.Null(page.Roadmap);
    }

    [Fact]
    public void RoadmapBuildsOneValidReadOnlyFlowForMultipleTriggersParallelTasksAndBranches()
    {
        var groupId = Id.New();
        var emptyGroupId = Id.New();
        var taskCondition = Condition("trigger.reserveAllowed == true");
        var firstTask = Task("reserve", 1, groupId, true, taskCondition);
        var secondTask = Task("charge", 2, groupId, false);
        var firstStageId = Id.New();
        var finalStageId = Id.New();
        var branchId = Id.New();
        var branchCondition = Condition("outputs.reserve.accepted == true");
        var stageCondition = Condition("trigger.finishAllowed == true");
        var groupCondition = Condition("trigger.runParallel == true");
        var firstStage = new StageArtifact(firstStageId, "prepare", "Prepare", 1, true, null!,
            [firstTask, secondTask],
            [
                new ParallelGroupArtifact(emptyGroupId, ParallelJoinPolicy.WaitAll, 2, "Preflight", 0),
                new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 4, "Parallel work", 1,
                    ExecutionCondition: groupCondition)
            ],
            [new BranchRuleArtifact(branchId, ElementType.Stage, firstStageId, branchCondition, ElementType.Stage, finalStageId)]);
        var finalStage = new StageArtifact(finalStageId, "finish", "Finish", 2, true, stageCondition, [], [], []);
        var artifact = Artifact([firstStage, finalStage]);

        var roadmap = new ArtifactRoadmapBuilder().Build(artifact);
        Assert.Equal(2, roadmap.TriggerCount);
        Assert.Equal(2, roadmap.StageCount);
        Assert.Equal(2, roadmap.TaskCount);
        Assert.Equal(2, roadmap.ParallelGroupCount);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"parallel-split-{emptyGroupId}" &&
            node.Data["Tasks"] == "0");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"parallel-split-{groupId}" && node.Kind == OrchestrationRoadmapNodeKind.ParallelSplit);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"parallel-join-{groupId}" && node.Kind == OrchestrationRoadmapNodeKind.ParallelJoin);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"condition-parallel-group-{groupId}" &&
            node.Data["Expression"] == "trigger.runParallel == true" &&
            node.Data["Target node"] == $"parallel-split-{groupId}");
        Assert.Contains(roadmap.Document.Edges, edge => edge.FromNodeId == $"condition-parallel-group-{groupId}" &&
            edge.ToNodeId == $"parallel-split-{groupId}");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"task-{secondTask.Id}" && !node.IsEnabled && node.Data["Enabled"] == "No" && node.Position.X > 0);
        var runtimeTaskNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == $"task-{firstTask.Id}");
        Assert.Equal("commands.reserve", runtimeTaskNode.Data["Destination"]);
        Assert.False(runtimeTaskNode.Data.ContainsKey("Origin"));
        Assert.Contains(roadmap.Document.Nodes, node => node.Kind == OrchestrationRoadmapNodeKind.Condition &&
            node.Data["Expression"] == "outputs.reserve.accepted == true");
        Assert.Contains(roadmap.Document.Edges, edge => edge.IsBranch &&
            edge.ToNodeId == $"condition-stage-{finalStageId}");
        Assert.Contains(roadmap.Document.Edges, edge => edge.IsBranch &&
            edge.FromNodeId == $"parallel-join-{groupId}" && edge.ToNodeId == $"condition-{branchId}");
        Assert.Contains(roadmap.Document.Edges, edge => !edge.IsBranch &&
            edge.FromNodeId == $"condition-stage-{finalStageId}" && edge.ToNodeId == $"stage-{finalStageId}");

        var component = new OrchestrationRoadmapViewComponent();
        var componentResult = Assert.IsType<ViewViewComponentResult>(component.Invoke(new OrchestrationRoadmapOptions
        {
            Id = "semantic-roadmap",
            Roadmap = roadmap
        }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.Equal(2, view.Groups.Count);
        Assert.Equal(["Stage 1", "Stage 2"], view.Groups.Select(group => group.Label));
        Assert.True(view.Groups[1].Y > view.Groups[0].Y + view.Groups[0].Height);
        Assert.All(view.Edges, edge => Assert.Contains(" C ", edge.Path, StringComparison.Ordinal));
        Assert.All(view.Edges, edge => Assert.EndsWith(" Z", edge.ArrowPath, StringComparison.Ordinal));
        Assert.Equal(2, view.Nodes.Where(node => node.Node.Kind == OrchestrationRoadmapNodeKind.Trigger).Select(node => node.X).Distinct().Count());
        Assert.Single(view.Nodes.Where(node => node.Node.Kind == OrchestrationRoadmapNodeKind.Trigger).Select(node => node.Y).Distinct());
        var firstTaskNode = Assert.Single(view.Nodes, node => node.Node.Id == $"task-{firstTask.Id}");
        var secondTaskNode = Assert.Single(view.Nodes, node => node.Node.Id == $"task-{secondTask.Id}");
        var taskConditionNode = Assert.Single(view.Nodes, node => node.Node.Id == $"condition-task-{firstTask.Id}");
        var parallelSplit = Assert.Single(view.Nodes, node => node.Node.Id == $"parallel-split-{groupId}");
        var parallelJoin = Assert.Single(view.Nodes, node => node.Node.Id == $"parallel-join-{groupId}");
        var initialStageNode = Assert.Single(view.Nodes, node => node.Node.Id == $"stage-{firstStageId}");
        var finalStageNode = Assert.Single(view.Nodes, node => node.Node.Id == $"stage-{finalStageId}");
        var stageConditionNode = Assert.Single(view.Nodes, node => node.Node.Id == $"condition-stage-{finalStageId}");
        Assert.Equal(firstTaskNode.X, secondTaskNode.X);
        Assert.NotEqual(firstTaskNode.Y, secondTaskNode.Y);
        var laneCenter = (Math.Min(firstTaskNode.Y, secondTaskNode.Y) +
            Math.Max(firstTaskNode.Y + firstTaskNode.Height, secondTaskNode.Y + secondTaskNode.Height)) / 2m;
        Assert.Equal(laneCenter, parallelSplit.Y + (parallelSplit.Height / 2m));
        Assert.Equal(laneCenter, parallelJoin.Y + (parallelJoin.Height / 2m));
        Assert.True(taskConditionNode.X < firstTaskNode.X);
        Assert.True(stageConditionNode.Y < finalStageNode.Y);
        var finalGroup = Assert.Single(view.Groups, group => group.StageNodeId == $"stage-{finalStageId}");
        Assert.Equal(finalGroup.X + (finalGroup.Width / 2m),
            finalStageNode.X + (finalStageNode.Width / 2m));
        Assert.Contains(view.Edges, edge => edge.Edge.IsBranch &&
            edge.Edge.ToNodeId == $"condition-stage-{finalStageId}");
        var triggerEdges = view.Edges.Where(edge => edge.Edge.FromNodeId.StartsWith("trigger-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, triggerEdges.Length);
        Assert.All(triggerEdges, edge => Assert.Equal(initialStageNode.Y,
            decimal.Parse(edge.ArrowPath.Split(' ', StringSplitOptions.RemoveEmptyEntries)[2], CultureInfo.InvariantCulture)));
        Assert.Equal(view.Edges.Count, view.Edges
            .Select(edge => $"{edge.Edge.FromNodeId}|{edge.Edge.ToNodeId}|{edge.Edge.Label}|{edge.Edge.IsBranch}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count());
    }

    [Fact]
    public void RoadmapKeepsMalformedParallelReferenceReadableWithoutInventingACondition()
    {
        var missingGroupId = Id.New();
        var task = Task("orphaned-parallel-task", 1, missingGroupId, true);
        var stage = new StageArtifact(Id.New(), "orphaned", "Orphaned", 1, true, null!,
            [task], [], []);

        var roadmap = new ArtifactRoadmapBuilder().Build(Artifact([stage]));

        Assert.Contains(roadmap.Document.Nodes, node =>
            node.Id == $"parallel-split-{missingGroupId}" &&
            node.Data["Group name"] == "Parallel group");
        Assert.DoesNotContain(roadmap.Document.Nodes, node =>
            node.Id == $"condition-parallel-group-{missingGroupId}");
        Assert.Contains(roadmap.Document.Edges, edge =>
            edge.FromNodeId == $"stage-{stage.Id}" &&
            edge.ToNodeId == $"parallel-split-{missingGroupId}");
    }

    [Fact]
    public void RoadmapProjectsTriggerTaskAndSchemaGatesForMessagingAndHttpTasks()
    {
        var version = new SemanticVersion(3, 2, 1);
        var triggerId = Id.New();
        var triggerSchema = Schema(triggerId, ElementType.Orchestration, "events.orders.created", version, true);
        var trigger = new TriggerBindingArtifact(
            triggerId,
            TriggerType.Event,
            new EventTriggerChannelArtifact(triggerSchema, "events.orders.created", version)
            {
                Validation = Validation("require payload.orderId", "INVALID_TRIGGER")
            },
            true,
            "Validated trigger");

        var stageId = Id.New();
        var messagingTaskId = Id.New();
        var requestSchema = Schema(messagingTaskId, ElementType.Task, "commands.orders.reserve.request", version, true);
        var responseSchema = Schema(messagingTaskId, ElementType.Task, "commands.orders.reserve.response", version, true);
        var messagingTask = new TaskArtifact(
            messagingTaskId,
            "reserve",
            "Reserve",
            1,
            "Validated messaging task",
            TaskKind.Messaging,
            TaskExecutionMode.Sequential,
            null,
            Condition("payload.canReserve"),
            new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "map reserve" })
            {
                IsEnabled = true
            },
            new MessagingTaskConfigurationArtifact("commands.orders.reserve", version, requestSchema)
            {
                RequestSchemaBinding = requestSchema,
                ResponseSchemaBinding = responseSchema,
                RequestValidation = Validation("require payload.sku", "INVALID_REQUEST"),
                ResponseValidation = Validation("require payload.reservationId", "INVALID_RESPONSE")
            },
            null!,
            null!,
            OnErrorPolicy.Stop,
            null!,
            TaskDispatchType.FireAndWaitCallback,
            true);

        var httpTaskId = Id.New();
        var httpTask = new TaskArtifact(
            httpTaskId,
            "notify",
            "Notify",
            2,
            string.Empty,
            TaskKind.Http,
            TaskExecutionMode.Sequential,
            null,
            new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("payload.skip")))
            {
                IsEnabled = false
            },
            new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "unused" })
            {
                IsEnabled = false
            },
            new HttpTaskConfigurationArtifact(
                Schema(httpTaskId, ElementType.Task, "commands.orders.notify", version, true),
                "services.notifications",
                "/orders/{id}",
                "POST",
                null!,
                null!,
                [],
                true),
            null!,
            null!,
            OnErrorPolicy.Continue,
            null!,
            TaskDispatchType.FireAndForget,
            true);

        var stage = new StageArtifact(
            stageId,
            "process",
            "Process",
            1,
            true,
            null!,
            [messagingTask, httpTask],
            [],
            [
                new BranchRuleArtifact(Id.New(), ElementType.Task, messagingTaskId,
                    Condition("outputs.reserve.accepted"), ElementType.Task, httpTaskId),
                new BranchRuleArtifact(Id.New(), ElementType.Task, Id.New(),
                    Condition("false"), ElementType.Stage, stageId)
            ]);
        var artifact = Artifact([stage]) with { TriggerBindings = [trigger] };

        var roadmap = new ArtifactRoadmapBuilder().Build(artifact);

        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"validation-trigger-{triggerId}" &&
            node.Data["DSL"] == "require payload.orderId");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"validation-trigger-schema-{triggerId}" &&
            node.Data["Contract"] == "events.orders.created");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"condition-task-{messagingTaskId}");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"transformation-task-{messagingTaskId}" &&
            node.Data["Expression"] == "map reserve");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"validation-request-task-{messagingTaskId}" &&
            node.Data["Error code"] == "INVALID_REQUEST");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"validation-response-task-{messagingTaskId}" &&
            node.Data["Error code"] == "INVALID_RESPONSE");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == $"validation-request-task-{httpTaskId}" &&
            node.Data["Engine"] == "Schema");
        var httpNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == $"task-{httpTaskId}");
        Assert.Equal("Any success status", httpNode.Data["Expected statuses"]);
        Assert.DoesNotContain(roadmap.Document.Nodes, node => node.Id == $"condition-task-{httpTaskId}");
        Assert.Single(roadmap.Document.Nodes, node => node.Kind == OrchestrationRoadmapNodeKind.Condition &&
            node.Data.GetValueOrDefault("Condition kind") == "Branch route");
    }

    [Fact]
    public void RoadmapKeepsNonDslGatesVisibleWithoutInventingDslTextOrSchemaMetadata()
    {
        var version = new SemanticVersion(1, 0, 0);
        var triggerId = Id.New();
        var trigger = new TriggerBindingArtifact(
            triggerId,
            TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.custom", version)
            {
                Validation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = true,
                    ErrorCode = "CUSTOM_TRIGGER"
                }
            },
            true,
            string.Empty);
        var disabledTriggerId = Id.New();
        var disabledTrigger = new TriggerBindingArtifact(
            disabledTriggerId,
            TriggerType.Event,
            new EventTriggerChannelArtifact(
                Schema(disabledTriggerId, ElementType.Orchestration, "events.disabled", version, false),
                "events.disabled",
                version)
            {
                Validation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = false
                }
            },
            true,
            string.Empty);
        var stageId = Id.New();
        var taskId = Id.New();
        var task = new TaskArtifact(
            taskId,
            "custom",
            string.Empty,
            1,
            string.Empty,
            TaskKind.Messaging,
            TaskExecutionMode.Sequential,
            null,
            new ExecutionConditionArtifact(EngineType.DSL, new CustomConditionConfigurationArtifact()) { IsEnabled = true },
            new TransformationArtifact(EngineType.DSL, new CustomTransformationConfigurationArtifact()) { IsEnabled = true },
            new MessagingTaskConfigurationArtifact("commands.custom", version, null!)
            {
                RequestSchemaBinding = null!,
                ResponseSchemaBinding = null!,
                RequestValidation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = true
                },
                ResponseValidation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = true
                }
            },
            null!,
            null!,
            OnErrorPolicy.Stop,
            null!,
            TaskDispatchType.FireAndWaitCallback,
            true);
        var disabledValidationTaskId = Id.New();
        var disabledValidationTask = new TaskArtifact(
            disabledValidationTaskId,
            "disabled-validation",
            "Disabled validation",
            2,
            string.Empty,
            TaskKind.Messaging,
            TaskExecutionMode.Sequential,
            null,
            null!,
            null!,
            new MessagingTaskConfigurationArtifact(
                "commands.disabled",
                version,
                Schema(disabledValidationTaskId, ElementType.Task, "commands.disabled.request", version, true))
            {
                RequestSchemaBinding = Schema(
                    disabledValidationTaskId, ElementType.Task, "commands.disabled.request", version, true),
                ResponseSchemaBinding = Schema(
                    disabledValidationTaskId, ElementType.Task, "commands.disabled.response", version, true),
                RequestValidation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = false
                },
                ResponseValidation = new ValidationArtifact(EngineType.DSL, new CustomValidationConfigurationArtifact())
                {
                    IsEnabled = false
                }
            },
            null!,
            null!,
            OnErrorPolicy.Stop,
            null!,
            TaskDispatchType.FireAndWaitCallback,
            true);
        var disabledHttpId = Id.New();
        var disabledHttp = new TaskArtifact(
            disabledHttpId,
            "disabled-http",
            "Disabled HTTP schema",
            3,
            string.Empty,
            TaskKind.Http,
            TaskExecutionMode.Sequential,
            null,
            null!,
            null!,
            new HttpTaskConfigurationArtifact(
                Schema(disabledHttpId, ElementType.Task, "commands.disabled.http", version, false),
                "services",
                "/disabled",
                "GET",
                null!,
                null!,
                [200],
                false),
            null!,
            null!,
            OnErrorPolicy.Stop,
            null!,
            TaskDispatchType.FireAndForget,
            true);
        var nullHttpId = Id.New();
        var nullHttp = disabledHttp with
        {
            Id = nullHttpId,
            Key = "null-http",
            Name = "Null HTTP schema",
            Order = 4,
            Configuration = new HttpTaskConfigurationArtifact(
                null!, "services", "/null", "GET", null!, null!, [200], false)
        };
        var artifact = Artifact([
            new StageArtifact(stageId, "custom", string.Empty, 1, true, null!,
                [task, disabledValidationTask, disabledHttp, nullHttp], [], [])
        ]) with { TriggerBindings = [trigger, disabledTrigger] };

        var roadmap = new ArtifactRoadmapBuilder().Build(artifact);

        Assert.Equal("events.custom", roadmap.Document.Nodes.Single(node => node.Id == $"trigger-{triggerId}").Title);
        Assert.Equal($"task-{taskId}", roadmap.Document.Nodes.Single(node => node.Id == $"task-{taskId}").Title);
        Assert.Null(roadmap.Document.Nodes.Single(node => node.Id == $"condition-task-{taskId}").Data["Expression"]);
        Assert.Null(roadmap.Document.Nodes.Single(node => node.Id == $"transformation-task-{taskId}").Data["Expression"]);
        Assert.Null(roadmap.Document.Nodes.Single(node => node.Id == $"validation-request-task-{taskId}").Data["Contract"]);
        Assert.Null(roadmap.Document.Nodes.Single(node => node.Id == $"validation-response-task-{taskId}").Data["Expression"]);
    }

    [Fact]
    public void IngressPresentationUsesNormalizedTopicWithoutReturningSettingsPayload()
    {
        var configuration = Ingress(IngressTransport.Messaging,
            "{\"topic\":\"secret-fallback\",\"version\":\"9.0.0\",\"password\":\"must-not-leak\"}");
        configuration.RouteTopic = "ORDERS.CREATED";
        configuration.RouteVersion = "2.1.0";

        var result = new DefaultRuntimeIngressPresentationDescriptor().Describe(configuration);

        Assert.Equal("Topic", result.OriginLabel);
        Assert.Equal("ORDERS.CREATED", result.Origin);
        Assert.Equal("2.1.0", result.OriginVersion);
        Assert.DoesNotContain("password", string.Join('|', result.Type, result.OriginLabel, result.Origin, result.OriginVersion));
    }

    [Fact]
    public void HttpIngressPresentationRemovesCredentialsQueryAndFragment()
    {
        var configuration = Ingress(IngressTransport.Http,
            "{\"endpoint\":\"https://user:password@example.test:8443/orders?token=secret#fragment\"}");

        var result = new DefaultRuntimeIngressPresentationDescriptor().Describe(configuration);

        Assert.Equal("Endpoint", result.OriginLabel);
        Assert.Equal("https://example.test:8443/orders", result.Origin);
        Assert.DoesNotContain("secret", result.Origin);
        Assert.DoesNotContain("password", result.Origin);
    }

    [Fact]
    public async Task DetailRoadmapDisablesEveryDocumentMutationCapability()
    {
        var definition = Artifact([]);
        var runtimeArtifact = RuntimeArtifact(definition);
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtimeArtifact.Id, Arg.Any<CancellationToken>()).Returns(runtimeArtifact);
        var ingresses = Substitute.For<IRuntimeIngressConfigurationRepository>();
        var serializer = Substitute.For<IRuntimeArtifactSerializer>();
        serializer.Deserialize(Arg.Any<string>()).Returns(definition);
        var page = new DetailModel(artifacts, ingresses, serializer, new ArtifactRoadmapBuilder(),
            [new DefaultRuntimeIngressPresentationDescriptor()])
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await page.OnGetAsync(runtimeArtifact.Id.ToString(), "roadmap");

        Assert.IsType<PageResult>(result);
        Assert.NotNull(page.Roadmap);
        var component = new OrchestrationRoadmapViewComponent();
        var componentResult = Assert.IsType<ViewViewComponentResult>(component.Invoke(new OrchestrationRoadmapOptions
        {
            Id = "test-roadmap",
            Roadmap = page.Roadmap!
        }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.NotEmpty(view.Nodes);
        Assert.All(view.Nodes, node => Assert.True(node.Width > 0 && node.Height > 0));
        Assert.Equal(page.Roadmap!.Document.Edges.Count, view.Edges.Count);
        Assert.Single(page.Versions);
    }

    [Fact]
    public async Task SupersededReadyArtifactIsPresentedAsDrainingWithCallbacksActive()
    {
        var runtimeArtifact = RuntimeArtifact(Artifact([]));
        runtimeArtifact.Status = RuntimeOrchestrationArtifactStatus.Ready;
        runtimeArtifact.LifecycleStatus = RuntimeOrchestrationLifecycleStatus.Deprecated;
        runtimeArtifact.IsActive = true;
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtimeArtifact.Id, Arg.Any<CancellationToken>()).Returns(runtimeArtifact);
        var page = new DetailModel(
            artifacts,
            Substitute.For<IRuntimeIngressConfigurationRepository>(),
            Substitute.For<IRuntimeArtifactSerializer>(),
            new ArtifactRoadmapBuilder(),
            [new DefaultRuntimeIngressPresentationDescriptor()])
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await page.OnGetAsync(runtimeArtifact.Id.ToString(), "ingresses");

        Assert.IsType<PageResult>(result);
        Assert.Equal("Draining", page.RuntimeState);
        Assert.Equal("Callbacks active", page.IngressState);
        Assert.Equal("Draining", Assert.Single(page.Versions).Status);
    }

    [Fact]
    public async Task LegacyReadyArtifactWithoutActiveTriggersIsProjectedAsDraining()
    {
        var runtimeArtifact = RuntimeArtifact(Artifact([]));
        runtimeArtifact.Status = RuntimeOrchestrationArtifactStatus.Ready;
        runtimeArtifact.LifecycleStatus = RuntimeOrchestrationLifecycleStatus.Active;
        runtimeArtifact.IsActive = true;
        var artifacts = Substitute.For<IRuntimeArtifactRepository, IRuntimeArtifactUiCatalog>();
        artifacts.GetById(runtimeArtifact.Id, Arg.Any<CancellationToken>()).Returns(runtimeArtifact);
        var row = new RuntimeArtifactCatalogItem(
            runtimeArtifact.Id,
            runtimeArtifact.OrchestrationDefinitionKey,
            runtimeArtifact.Version.ToString(),
            runtimeArtifact.Status.ToString(),
            runtimeArtifact.LifecycleStatus.ToString(),
            runtimeArtifact.LastReleaseId,
            runtimeArtifact.LastControlPlaneArtifactId,
            runtimeArtifact.ReleaseStrategy,
            runtimeArtifact.IsActive,
            runtimeArtifact.IngressGeneration,
            runtimeArtifact.ArtifactChecksum.Value,
            runtimeArtifact.DeployedOnUtc,
            runtimeArtifact.ActivatedOnUtc,
            runtimeArtifact.ProjectionStartedOnUtc,
            runtimeArtifact.ProjectionCompletedOnUtc,
            runtimeArtifact.ProjectionFailedOnUtc,
            runtimeArtifact.ProjectionError)
        {
            ActiveTriggerCount = 0,
            TotalTriggerCount = 1
        };
        ((IRuntimeArtifactUiCatalog)artifacts).GetVersions(
            runtimeArtifact.OrchestrationDefinitionKey, 1, 100, string.Empty, Arg.Any<CancellationToken>())
            .Returns(new RuntimeArtifactVersionPage([row], 1, 1, 100));
        var page = new DetailModel(
            artifacts,
            Substitute.For<IRuntimeIngressConfigurationRepository>(),
            Substitute.For<IRuntimeArtifactSerializer>(),
            new ArtifactRoadmapBuilder(),
            [new DefaultRuntimeIngressPresentationDescriptor()])
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await page.OnGetAsync(runtimeArtifact.Id.ToString(), "ingresses");

        Assert.IsType<PageResult>(result);
        Assert.Equal("Draining", page.RuntimeState);
        Assert.Equal("Deprecated", page.LifecycleState);
        Assert.Equal("Callbacks active", page.IngressState);
    }

    [Fact]
    public async Task MatchingRoadmapEtagSkipsArtifactDeserializationAndGraphConstruction()
    {
        var definition = Artifact([]);
        var runtimeArtifact = RuntimeArtifact(definition);
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtimeArtifact.Id, Arg.Any<CancellationToken>()).Returns(runtimeArtifact);
        var serializer = Substitute.For<IRuntimeArtifactSerializer>();
        var context = new DefaultHttpContext();
        var checksumBytes = SHA256.HashData(Encoding.UTF8.GetBytes(runtimeArtifact.ArtifactChecksum.Value));
        context.Request.Headers.IfNoneMatch = $"\"artifact-{Convert.ToHexString(checksumBytes)}\"";
        var page = new DetailModel(artifacts, Substitute.For<IRuntimeIngressConfigurationRepository>(), serializer,
            new ArtifactRoadmapBuilder(), [new DefaultRuntimeIngressPresentationDescriptor()])
        {
            PageContext = new PageContext { HttpContext = context }
        };

        var result = Assert.IsType<StatusCodeResult>(await page.OnGetAsync(runtimeArtifact.Id.ToString(), "roadmap"));

        Assert.Equal(StatusCodes.Status304NotModified, result.StatusCode);
        serializer.DidNotReceive().Deserialize(Arg.Any<string>());
    }

    [Fact]
    public async Task IngressHandlerReturnsOnlySafePresentationFields()
    {
        var definition = Artifact([]);
        var runtimeArtifact = RuntimeArtifact(definition);
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtimeArtifact.Id, Arg.Any<CancellationToken>()).Returns(runtimeArtifact);
        var ingresses = Substitute.For<IRuntimeIngressConfigurationRepository, IRuntimeIngressConfigurationUiCatalog>();
        var configuration = Ingress(IngressTransport.Messaging, "{\"topic\":\"orders.created\",\"password\":\"must-not-leak\"}");
        configuration.RuntimeOrchestrationArtifactId = runtimeArtifact.Id;
        configuration.RouteTopic = "ORDERS.CREATED";
        ((IRuntimeIngressConfigurationUiCatalog)ingresses).GetPageByArtifactIdAsync(runtimeArtifact.Id, 1, 24,
            string.Empty, null, null, null, Arg.Any<CancellationToken>())
            .Returns(new RuntimeIngressConfigurationPage([configuration], 1, 1, 24));
        var page = new DetailModel(artifacts, ingresses, Substitute.For<IRuntimeArtifactSerializer>(),
            new ArtifactRoadmapBuilder(), [new DefaultRuntimeIngressPresentationDescriptor()]);

        var result = Assert.IsType<JsonResult>(await page.OnGetIngressesAsync(runtimeArtifact.Id.ToString()));
        var json = JsonSerializer.Serialize(result.Value);

        Assert.Contains("ORDERS.CREATED", json);
        Assert.DoesNotContain("SettingsPayload", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("must-not-leak", json);
        await artifacts.DidNotReceive().GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>());
    }

    private static OrchestrationArtifact Artifact(IReadOnlyList<StageArtifact> stages)
    {
        var version = new SemanticVersion(1, 2, 3);
        return new OrchestrationArtifact(Id.New(), Id.New(), "demo.orders", "Orders", "sales", version,
            new Checksum("roadmap-checksum"),
            [
                new TriggerBindingArtifact(Id.New(), TriggerType.Event, new EventTriggerChannelArtifact(null!, "orders.created", version), true, "Orders created"),
                new TriggerBindingArtifact(Id.New(), TriggerType.Event, new EventTriggerChannelArtifact(null!, "orders.replayed", version), false, "Replay")
            ], [], stages);
    }

    private static TaskArtifact Task(string key, int order, Id groupId, bool enabled,
        ExecutionConditionArtifact? condition = null)
        => new(Id.New(), key, key, order, string.Empty, TaskKind.Messaging, TaskExecutionMode.Parallel, groupId,
            condition!, null!, new MessagingTaskConfigurationArtifact($"commands.{key}", new SemanticVersion(1, 0, 0), null!),
            null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndWaitCallback, enabled);

    private static ExecutionConditionArtifact Condition(string expression)
        => new(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression(expression)))
        {
            IsEnabled = true
        };

    private static ValidationArtifact Validation(string dsl, string errorCode)
        => new(EngineType.DSL, new DslValidationConfigurationArtifact { Dsl = dsl })
        {
            IsEnabled = true,
            ErrorCode = errorCode
        };

    private static SchemaBindingArtifact Schema(
        Id elementId,
        ElementType elementType,
        string contractKey,
        SemanticVersion version,
        bool validationEnabled)
        => new(Id.New(), elementType, elementId, Id.New(), contractKey, version, Id.New(), true)
        {
            IsValidationEnabled = validationEnabled,
            RegistryProviderKey = "knowl"
        };

    private static RuntimeIngressConfiguration Ingress(IngressTransport transport, string settings)
        => new()
        {
            Id = Id.New(),
            RuntimeOrchestrationArtifactId = Id.New(),
            ConfigurationKey = "trigger:test",
            IngressKind = IngressKind.Trigger,
            IngressTransport = transport,
            SettingsPayload = settings,
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };

    private static RuntimeOrchestrationArtifact RuntimeArtifact(OrchestrationArtifact definition)
        => new()
        {
            Id = Id.New(),
            OrchestrationDefinitionKey = definition.Key,
            ArtifactType = "orchestration-version.deployed",
            SourceOrchestrationVersionId = definition.OrchestrationVersionId,
            Version = definition.Version,
            ArtifactChecksum = definition.Checksum,
            ArtifactPayload = JsonSerializer.SerializeToNode(definition) ?? new JsonObject(),
            Status = RuntimeOrchestrationArtifactStatus.Ready,
            LifecycleStatus = RuntimeOrchestrationLifecycleStatus.Active,
            IsActive = true,
            DeployedOnUtc = DateTime.UtcNow
        };

    private sealed class CustomConditionConfigurationArtifact : IConditionConfigurationArtifact
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class CustomTransformationConfigurationArtifact : ITransformationConfigurationArtifact
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class CustomValidationConfigurationArtifact : IValidationConfigurationArtifact
    {
        public EngineType Engine => EngineType.DSL;
    }
}
