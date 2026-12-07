using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class ControlPlaneReviewRoadmapBuilderTests
{
    [Fact]
    public void DesignWebUiRegistersTheReviewRoadmapBuilder()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOrchestratorDesignWebUI();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<ReviewRoadmapBuilder>());
    }

    [Fact]
    public void BuildShowsTriggersStagesSequentialAndParallelTasksWithoutMutationCapabilities()
    {
        var stages = new[]
        {
            new StageDefinitionModel { Id = "stage-1", Key = "prepare", Name = "Prepare", Order = 1, IsEnabled = true },
            new StageDefinitionModel { Id = "stage-2", Key = "finish", Name = "Finish", Order = 2, IsEnabled = false }
        };
        var tasks = new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>(StringComparer.Ordinal)
        {
            ["stage-1"] =
            [
                new()
                {
                    Id = "task-1", Key = "validate", Name = "Validate", Order = 1, IsEnabled = true,
                    Kind = TaskKind.Messaging, DispatchType = TaskDispatchType.FireAndWaitCallback,
                    OnErrorPolicy = OnErrorPolicy.StopAndCompensate,
                    Configuration = new MessagingTaskConfiguration
                    {
                        Topic = "commands.orders.validate",
                        Version = new SemanticVersion(2, 1, 0)
                    },
                    RetryPolicy = new RetryPolicy
                    {
                        MaxRetries = 3,
                        StrategyType = RetryStrategyType.Fixed,
                        Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(2) },
                        RetryableErrorCodes = ["TEMPORARY"]
                    },
                    TimeoutPolicy = new TimeoutPolicy
                    {
                        Timeout = Duration.FromSeconds(15),
                        TimeoutBehavior = TimeoutBehavior.Reconcile
                    },
                    CompensationDefinition = new CompensationDefinition
                    {
                        CompensationTaskKind = TaskKind.Messaging
                    }
                },
                new()
                {
                    Id = "task-2", Key = "reserve", Name = "Reserve", Order = 2, IsEnabled = true,
                    Kind = TaskKind.Messaging, ParallelGroupId = "group-1",
                    Configuration = new MessagingTaskConfiguration
                    {
                        Topic = "commands.reserve",
                        HasResponseValidation = true,
                        ResponseValidation = Validation("require payload.accepted", "INVALID_RESPONSE")
                    }
                },
                new() { Id = "task-3", Key = "charge", Name = "Charge", Order = 3, IsEnabled = false, Kind = TaskKind.Messaging, ParallelGroupId = "group-1" }
            ],
            ["stage-2"] = []
        };
        var triggers = new[]
        {
            new TriggerBindingModel
            {
                Id = "trigger-1", Key = "orders.created", TriggerType = TriggerType.Event, IsEnabled = true,
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = "events.orders.created",
                    Version = new SemanticVersion(1, 4, 0),
                    HasSchemaValidation = true
                }
            },
            new TriggerBindingModel { Id = "trigger-2", Key = "manual", TriggerType = TriggerType.Event, IsEnabled = false }
        };

        var roadmap = new ReviewRoadmapBuilder().Build("1.4.0", "Orders", triggers, stages, tasks);
        Assert.Equal(2, roadmap.TriggerCount);
        Assert.Equal(2, roadmap.StageCount);
        Assert.Equal(3, roadmap.TaskCount);
        Assert.Equal(1, roadmap.ParallelGroupCount);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "stage-stage-2" && !node.IsEnabled && node.Data["Enabled"] == "No");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "task-task-3" && !node.IsEnabled && node.Data["Enabled"] == "No");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "parallel-split-group-1" && node.Kind == OrchestrationRoadmapNodeKind.ParallelSplit);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "parallel-join-group-1" && node.Kind == OrchestrationRoadmapNodeKind.ParallelJoin);
        Assert.All(roadmap.Document.Nodes.Where(node => node.Kind is OrchestrationRoadmapNodeKind.Task or OrchestrationRoadmapNodeKind.ParallelSplit or OrchestrationRoadmapNodeKind.ParallelJoin),
            node => Assert.StartsWith("stage-", node.ParentNodeId, StringComparison.Ordinal));
        Assert.Contains(roadmap.Document.Edges, edge => edge.FromNodeId == "task-task-1" && edge.ToNodeId == "parallel-split-group-1");
        var triggerNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == "trigger-trigger-1");
        Assert.Equal("events.orders.created", triggerNode.Data["Origin"]);
        Assert.Equal("1.4.0", triggerNode.Data["Event version"]);
        Assert.Equal("Yes", triggerNode.Data["Schema validation"]);
        var taskNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == "task-task-1");
        Assert.Equal("commands.orders.validate", taskNode.Data["Destination"]);
        Assert.False(taskNode.Data.ContainsKey("Origin"));
        Assert.Equal("3", taskNode.Data["Retries"]);
        Assert.Equal("00:00:02", taskNode.Data["Retry delay"]);
        Assert.Equal("00:00:15", taskNode.Data["Timeout"]);
        Assert.Equal("Reconcile", taskNode.Data["Timeout behavior"]);
        Assert.Equal("StopAndCompensate", taskNode.Data["On error"]);
        Assert.Equal("Messaging", taskNode.Data["Compensation"]);

        var componentResult = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(
            new OrchestrationRoadmapViewComponent().Invoke(new OrchestrationRoadmapOptions
            {
                Id = "review-roadmap",
                Roadmap = roadmap
            }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.Equal(2, view.Groups.Count);
        Assert.Equal(["Stage 1", "Stage 2"], view.Groups.Select(group => group.Label));
        Assert.True(view.Groups[1].Y > view.Groups[0].Y + view.Groups[0].Height);
        Assert.All(view.Edges, edge => Assert.Contains(" C ", edge.Path, StringComparison.Ordinal));
        Assert.All(view.Edges, edge => Assert.EndsWith(" Z", edge.ArrowPath, StringComparison.Ordinal));
        var reserveNode = Assert.Single(view.Nodes, node => node.Node.Id == "task-task-2");
        var chargeNode = Assert.Single(view.Nodes, node => node.Node.Id == "task-task-3");
        Assert.Equal(reserveNode.X, chargeNode.X);
        Assert.NotEqual(reserveNode.Y, chargeNode.Y);
        var joinNode = Assert.Single(view.Nodes, node => node.Node.Id == "parallel-join-group-1");
        var parallelGroup = Assert.Single(view.ParallelGroups, group => group.Id == "group-1");
        var stageExit = Assert.Single(view.Edges, edge =>
            edge.Edge.FromNodeId == "parallel-join-group-1" &&
            edge.Edge.ToNodeId == "stage-stage-2");
        var expectedLateralStart = FormattableString.Invariant(
            $"M {joinNode.X + joinNode.Width:0.###} {joinNode.Y + (joinNode.Height / 2m):0.###} ");
        Assert.StartsWith(expectedLateralStart, stageExit.Path, StringComparison.Ordinal);
        Assert.True(stageExit.LabelY > parallelGroup.Y + parallelGroup.Height,
            "The inter-stage rail must turn only after it has cleared the parallel group.");
    }

    [Fact]
    public void BuildRejectsRoadmapsThatExceedTheViewerLimit()
    {
        var triggers = Enumerable.Range(1, 1001)
            .Select(index => new TriggerBindingModel { Id = index.ToString(), Key = $"trigger-{index}", IsEnabled = true })
            .ToArray();

        var exception = Assert.Throws<InvalidOperationException>(() => new ReviewRoadmapBuilder().Build(
            string.Empty, string.Empty, triggers, [], new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>()));

        Assert.Contains("1001 roadmap nodes", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildKeepsEmptyParallelGroupsVisibleAsEditableFlowBlocks()
    {
        var stage = new StageDefinitionModel
        {
            Id = "stage-1",
            Key = "prepare",
            Name = "Prepare",
            Order = 1,
            IsEnabled = true
        };
        var group = new ParallelGroupDefinitionModel
        {
            Id = "group-empty",
            StageDefinitionId = stage.Id,
            Name = "Independent checks",
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = 4,
            Order = 0
        };
        var trailingGroup = new ParallelGroupDefinitionModel
        {
            Id = "group-trailing",
            StageDefinitionId = stage.Id,
            Name = "Postflight",
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            Order = 2
        };
        var sequential = new TaskDefinitionModel
        {
            Id = "task-after-empty-group",
            StageDefinitionId = stage.Id,
            Key = "continue",
            Name = "Continue",
            Order = 1,
            IsEnabled = true,
            Kind = TaskKind.Messaging,
            Configuration = new MessagingTaskConfiguration { Topic = "commands.continue" }
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "draft",
            "Orders",
            [],
            [stage],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>> { [stage.Id] = [sequential] },
            parallelGroupsByStage: new Dictionary<string, IReadOnlyCollection<ParallelGroupDefinitionModel>>
            {
                [stage.Id] = [group, trailingGroup]
            });

        Assert.Equal(2, roadmap.ParallelGroupCount);
        var split = Assert.Single(roadmap.Document.Nodes, node => node.Id == "parallel-split-group-empty");
        var join = Assert.Single(roadmap.Document.Nodes, node => node.Id == "parallel-join-group-empty");
        Assert.Equal("Independent checks", split.Data["Group name"]);
        Assert.Equal("WaitAll", split.Data["Join policy"]);
        Assert.Equal("4", split.Data["Maximum agents"]);
        Assert.Contains(roadmap.Document.Edges,
            edge => edge.FromNodeId == split.Id && edge.ToNodeId == join.Id);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "parallel-split-group-trailing");

        var result = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(
            new OrchestrationRoadmapViewComponent().Invoke(new OrchestrationRoadmapOptions
            {
                Id = "empty-group-roadmap",
                Roadmap = roadmap,
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true
            }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);
        var renderedGroup = Assert.Single(view.ParallelGroups, candidate => candidate.Id == "group-empty");
        Assert.Equal("group-empty", renderedGroup.Id);
        Assert.Equal("Independent checks", renderedGroup.Name);
        Assert.Equal(0, renderedGroup.TaskCount);
        Assert.True(renderedGroup.Width > 0);
        Assert.True(renderedGroup.Height > 0);
    }

    [Fact]
    public void BuildTreatsAConditionFlagWithoutDefinitionAsAnUngatedParallelGroup()
    {
        var stage = new StageDefinitionModel
        {
            Id = "stage-incomplete-condition", Key = "stage", Name = "Stage", Order = 1, IsEnabled = true
        };
        var group = new ParallelGroupDefinitionModel
        {
            Id = "group-incomplete-condition",
            StageDefinitionId = stage.Id,
            Name = null!,
            Order = 1,
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = 4,
            HasExecutionCondition = true,
            ExecutionCondition = null!
        };
        var task = new TaskDefinitionModel
        {
            Id = "task-incomplete-condition",
            Key = "task",
            Name = "Task",
            Order = 1,
            IsEnabled = true,
            Kind = TaskKind.Messaging,
            ParallelGroupId = group.Id
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "1.0.0",
            "Incomplete condition",
            [],
            [stage],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>> { [stage.Id] = [task] },
            parallelGroupsByStage: new Dictionary<string, IReadOnlyCollection<ParallelGroupDefinitionModel>>
            {
                [stage.Id] = [group]
            });

        var split = Assert.Single(roadmap.Document.Nodes, node =>
            node.Id == $"parallel-split-{group.Id}");
        Assert.Equal("Parallel", split.Title);
        Assert.DoesNotContain(roadmap.Document.Nodes, node =>
            node.Id == $"condition-parallel-group-{group.Id}");
        Assert.Contains(roadmap.Document.Edges, edge =>
            edge.FromNodeId == $"stage-{stage.Id}" && edge.ToNodeId == $"parallel-split-{group.Id}");
    }

    [Fact]
    public void BuildKeepsAMissingParallelDefinitionReadable()
    {
        var stage = new StageDefinitionModel
        {
            Id = "stage-missing-group", Key = "stage", Name = "Stage", Order = 1, IsEnabled = true
        };
        var task = new TaskDefinitionModel
        {
            Id = "task-missing-group",
            Key = "task",
            Name = "Task",
            Order = 1,
            IsEnabled = true,
            Kind = TaskKind.Messaging,
            ParallelGroupId = "group-missing"
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "1.0.0",
            "Missing group",
            [],
            [stage],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>> { [stage.Id] = [task] },
            parallelGroupsByStage: new Dictionary<string, IReadOnlyCollection<ParallelGroupDefinitionModel>>
            {
                [stage.Id] = []
            });

        var split = Assert.Single(roadmap.Document.Nodes, node => node.Id == "parallel-split-group-missing");
        Assert.Equal("Parallel", split.Title);
        Assert.DoesNotContain(roadmap.Document.Nodes, node =>
            node.Id == "condition-parallel-group-group-missing");
        Assert.Contains(roadmap.Document.Edges, edge =>
            edge.FromNodeId == $"stage-{stage.Id}" && edge.ToNodeId == split.Id);
    }

    [Fact]
    public void BuildPlacesParallelGroupConditionBeforeForkForPopulatedAndEmptyGroups()
    {
        var stage = new StageDefinitionModel
        {
            Id = "stage-1", Key = "prepare", Name = "Prepare", Order = 1, IsEnabled = true
        };
        var condition = new ExecutionCondition
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression("payload.enabled") }
        };
        var populated = new ParallelGroupDefinitionModel
        {
            Id = "group-populated", StageDefinitionId = stage.Id, Name = "Checks", Order = 0,
            JoinPolicy = ParallelJoinPolicy.WaitAll, HasExecutionCondition = true, ExecutionCondition = condition
        };
        var empty = new ParallelGroupDefinitionModel
        {
            Id = "group-empty", StageDefinitionId = stage.Id, Name = "Optional work", Order = 2,
            JoinPolicy = ParallelJoinPolicy.WaitAll, HasExecutionCondition = true, ExecutionCondition = condition
        };
        var groupedTask = new TaskDefinitionModel
        {
            Id = "task-1", StageDefinitionId = stage.Id, Key = "check", Name = "Check", Order = 1,
            IsEnabled = true, Kind = TaskKind.Messaging, ParallelGroupId = populated.Id
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "draft", "Orders", [], [stage],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>> { [stage.Id] = [groupedTask] },
            parallelGroupsByStage: new Dictionary<string, IReadOnlyCollection<ParallelGroupDefinitionModel>>
            {
                [stage.Id] = [populated, empty]
            });

        foreach (var group in new[] { populated, empty })
        {
            var gateId = $"condition-parallel-group-{group.Id}";
            var splitId = $"parallel-split-{group.Id}";
            var gate = Assert.Single(roadmap.Document.Nodes, node => node.Id == gateId);
            Assert.Equal(OrchestrationRoadmapNodeKind.Condition, gate.Kind);
            Assert.Equal(splitId, gate.Data["Target node"]);
            Assert.Equal("DSL", gate.Data["Expression"]);
            Assert.Contains(roadmap.Document.Edges, edge => edge.FromNodeId == gateId && edge.ToNodeId == splitId);
        }
    }

    [Fact]
    public void BuildProjectsTriggerAndTaskGatesPlusEditableBranchRoutes()
    {
        var first = new StageDefinitionModel { Id = "stage-1", Key = "prepare", Name = "Prepare", Order = 1, IsEnabled = true };
        var second = new StageDefinitionModel { Id = "stage-2", Key = "finish", Name = "Finish", Order = 2, IsEnabled = true };
        var requestValidation = new ValidationDefinition
        {
            Engine = EngineType.DSL,
            ErrorCode = "INVALID_REQUEST",
            Configuration = new DslValidationConfiguration { Dsl = "require payload.id" }
        };
        var task = new TaskDefinitionModel
        {
            Id = "task-1", Key = "reserve", Name = "Reserve", Order = 1, IsEnabled = true,
            Kind = TaskKind.Messaging,
            HasTransformation = true,
            Transformation = new TransformationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslTransformationConfiguration { Dsl = "map payload" }
            },
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "commands.reserve",
                Version = new SemanticVersion(1, 0, 0),
                HasRequestValidation = true,
                RequestValidation = requestValidation
            }
        };
        var trigger = new TriggerBindingModel
        {
            Id = "trigger-1", Key = "orders", IsEnabled = true, TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.orders",
                Version = new SemanticVersion(1, 0, 0),
                HasValidation = true,
                Validation = new ValidationDefinition
                {
                    Engine = EngineType.DSL,
                    ErrorCode = "INVALID_INPUT",
                    Configuration = new DslValidationConfiguration { Dsl = "require payload.orderId" }
                }
            }
        };
        var branch = new BranchRuleDefinitionModel
        {
            Id = "branch-1",
            FromType = ElementType.Stage,
            FromId = first.Id,
            NavigateToType = ElementType.Stage,
            NavigateToId = second.Id,
            Condition = new ExecutionCondition
            {
                Engine = EngineType.DSL,
                Configuration = new DslConditionConfiguration { Expression = new Expression("outputs.reserve.accepted") }
            }
        };
        var roadmap = new ReviewRoadmapBuilder().Build(
            "draft", "Orders", [trigger], [first, second],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>
            {
                [first.Id] = [task],
                [second.Id] = []
            },
            new Dictionary<string, IReadOnlyCollection<BranchRuleDefinitionModel>>
            {
                [first.Id] = [branch],
                [second.Id] = []
            });

        var triggerGate = Assert.Single(roadmap.Document.Nodes,
            node => node.Id == "validation-trigger-trigger-1");
        Assert.Equal(OrchestrationRoadmapNodeKind.Validation, triggerGate.Kind);
        Assert.Equal("trigger-trigger-1", triggerGate.Data["Target node"]);
        Assert.Contains(roadmap.Document.Nodes,
            node => node.Id == "transformation-task-task-1" && node.Kind == OrchestrationRoadmapNodeKind.Transformation);
        Assert.Contains(roadmap.Document.Nodes,
            node => node.Id == "validation-request-task-task-1" && node.Kind == OrchestrationRoadmapNodeKind.Validation);
        var branchGate = Assert.Single(roadmap.Document.Nodes, node => node.Id == "condition-branch-1");
        Assert.Equal("stage-stage-1", branchGate.Data["Owner stage"]);
        Assert.Contains(roadmap.Document.Edges,
            edge => edge.FromNodeId == "validation-trigger-trigger-1" && edge.ToNodeId == "stage-stage-1");

        var component = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(
            new OrchestrationRoadmapViewComponent().Invoke(new OrchestrationRoadmapOptions
            {
                Id = "design-roadmap",
                Roadmap = roadmap,
                Interaction = OrchestrationRoadmapInteraction.Design,
                CanEdit = true
            }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(component.ViewData!.Model);
        var renderedTrigger = Assert.Single(view.Nodes, node => node.Node.Id == "trigger-trigger-1");
        var renderedTriggerGate = Assert.Single(view.Nodes, node => node.Node.Id == triggerGate.Id);
        Assert.True(renderedTriggerGate.X > renderedTrigger.X + renderedTrigger.Width);
        Assert.True(view.Options.CanEdit);
    }

    [Fact]
    public void BuildProjectsEveryGateConfigurationAndTaskPresentationVariant()
    {
        var first = new StageDefinitionModel
        {
            Id = "stage-rich",
            Key = "rich",
            Name = "Rich stage",
            Order = 1,
            IsEnabled = true,
            HasExecutionCondition = true,
            ExecutionCondition = Condition("payload.enabled")
        };
        var second = new StageDefinitionModel
        {
            Id = "stage-target",
            Key = "target",
            Name = "Target stage",
            Order = 2,
            IsEnabled = true
        };
        var requestBinding = Schema("task-message", "commands.orders.request", true);
        var responseBinding = Schema("task-message", "commands.orders.response", true);
        var message = new TaskDefinitionModel
        {
            Id = "task-message",
            StageDefinitionId = first.Id,
            Key = "message",
            Name = "Message",
            Order = 1,
            IsEnabled = true,
            Kind = TaskKind.Messaging,
            HasExecutionCondition = true,
            ExecutionCondition = Condition("payload.canSend"),
            HasTransformation = true,
            Transformation = new TransformationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslTransformationConfiguration { Dsl = "map request" }
            },
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "commands.orders.send",
                Version = new SemanticVersion(2, 0, 0),
                HasRequestValidation = true,
                RequestValidation = Validation("require payload.id", "INVALID_REQUEST"),
                RequestSchemaBinding = requestBinding,
                HasResponseValidation = true,
                ResponseValidation = Validation("require payload.accepted", "INVALID_RESPONSE"),
                ResponseSchemaBinding = responseBinding
            }
        };
        var http = new TaskDefinitionModel
        {
            Id = "task-http",
            StageDefinitionId = first.Id,
            Key = "http",
            Name = "HTTP",
            Order = 2,
            IsEnabled = true,
            Kind = TaskKind.Http,
            Configuration = new HttpTaskConfiguration
            {
                BaseUrlVariableRef = "services.orders",
                RelativePath = "/orders/{id}",
                Method = "PATCH",
                ExpectedStatusCodes = [],
                AllowSyncResponse = true,
                HasSchemaValidation = true,
                SchemaBinding = Schema("task-http", "commands.orders.patch", true)
            }
        };
        var pluginId = Id.New();
        var plugin = new TaskDefinitionModel
        {
            Id = "task-plugin",
            StageDefinitionId = first.Id,
            Key = "plugin",
            Name = "Plugin",
            Order = 3,
            IsEnabled = true,
            Kind = TaskKind.Plugin,
            Configuration = new PluginTaskConfiguration { PluginId = pluginId }
        };
        var approval = new TaskDefinitionModel
        {
            Id = "task-approval",
            StageDefinitionId = first.Id,
            Key = "approval",
            Name = "Approval",
            Order = 4,
            IsEnabled = true,
            Kind = TaskKind.HumanApproval,
            Configuration = new HumanApprovalTaskConfiguration()
        };
        var custom = new TaskDefinitionModel
        {
            Id = "task-custom",
            StageDefinitionId = first.Id,
            Key = "custom",
            Name = "Custom",
            Order = 5,
            IsEnabled = true,
            Kind = TaskKind.Plugin,
            Configuration = new CustomTaskConfiguration()
        };
        var trigger = new TriggerBindingModel
        {
            Id = "trigger-rich",
            Key = "orders.rich",
            IsEnabled = true,
            TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.orders.rich",
                Version = new SemanticVersion(2, 0, 0),
                HasValidation = true,
                Validation = Validation("require payload.id", "INVALID_TRIGGER"),
                HasSchemaValidation = true,
                SchemaBinding = Schema("trigger-rich", "events.orders.rich", true)
            }
        };
        var routes = new Dictionary<string, IReadOnlyCollection<BranchRuleDefinitionModel>>
        {
            [first.Id] =
            [
                new BranchRuleDefinitionModel
                {
                    Id = "route-task-stage",
                    FromType = ElementType.Task,
                    FromId = message.Id,
                    NavigateToType = ElementType.Stage,
                    NavigateToId = second.Id,
                    Condition = Condition("outputs.message.accepted")
                },
                new BranchRuleDefinitionModel
                {
                    Id = "route-stage-task",
                    FromType = ElementType.Stage,
                    FromId = first.Id,
                    NavigateToType = ElementType.Task,
                    NavigateToId = http.Id,
                    Condition = Condition("outputs.http.accepted")
                }
            ],
            [second.Id] = []
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "2.0.0",
            "Rich",
            [trigger],
            [first, second],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>
            {
                [first.Id] = [message, http, plugin, approval, custom],
                [second.Id] = []
            },
            routes);

        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-trigger-schema-trigger-rich");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "condition-stage-stage-rich");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "condition-task-task-message");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "transformation-task-task-message");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-request-task-task-message" &&
            node.Data["Error code"] == "INVALID_REQUEST");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-response-task-task-message" &&
            node.Data["Error code"] == "INVALID_RESPONSE");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-request-task-task-http" &&
            node.Data["Engine"] == "Schema");
        Assert.Equal("Any success status", roadmap.Document.Nodes.Single(node => node.Id == "task-task-http").Data["Expected statuses"]);
        Assert.Equal(pluginId.ToString(), roadmap.Document.Nodes.Single(node => node.Id == "task-task-plugin").Data["Plugin"]);
        Assert.Equal("Human approval", roadmap.Document.Nodes.Single(node => node.Id == "task-task-approval").Data["Configuration"]);
        Assert.Equal("Custom", roadmap.Document.Nodes.Single(node => node.Id == "task-task-custom").Data["Configuration"]);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "condition-route-task-stage");
        Assert.DoesNotContain(roadmap.Document.Nodes, node => node.Id == "condition-route-stage-task");
    }

    [Fact]
    public void BuildHandlesIndependentGateFlagsAndDefinitionsWithoutDroppingSchemaOnlyGates()
    {
        var validation = Validation("require payload.id", "INVALID");
        var condition = Condition("payload.enabled");
        var transformation = new TransformationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration { Dsl = "map payload" }
        };
        var triggers = new[]
        {
            new TriggerBindingModel
            {
                Id = "trigger-validation-flag",
                Key = "validation-flag",
                IsEnabled = true,
                TriggerChannel = new EventTriggerChannel
                {
                    HasValidation = true,
                    Validation = null!,
                    HasSchemaValidation = true,
                    SchemaBinding = null!
                }
            },
            new TriggerBindingModel
            {
                Id = "trigger-validation-definition",
                Key = "validation-definition",
                IsEnabled = true,
                TriggerChannel = new EventTriggerChannel
                {
                    HasValidation = false,
                    Validation = validation,
                    HasSchemaValidation = false,
                    SchemaBinding = Schema("trigger", "events.optional", true)
                }
            },
            new TriggerBindingModel
            {
                Id = "trigger-custom-validation",
                Key = "custom-validation",
                IsEnabled = true,
                TriggerChannel = new EventTriggerChannel
                {
                    HasValidation = true,
                    Validation = new ValidationDefinition
                    {
                        Engine = EngineType.DSL,
                        ErrorCode = "CUSTOM",
                        Configuration = new CustomValidationConfiguration()
                    }
                }
            }
        };
        var tasks = new[]
        {
            new TaskDefinitionModel
            {
                Id = "task-flags",
                Key = "flags",
                Name = "Flags",
                Order = 1,
                IsEnabled = true,
                HasExecutionCondition = true,
                ExecutionCondition = null!,
                HasTransformation = true,
                Transformation = null!,
                Configuration = new MessagingTaskConfiguration
                {
                    Topic = "commands.flags",
                    HasRequestValidation = false,
                    RequestSchemaBinding = Schema("task-flags", "commands.flags.request", true),
                    HasResponseValidation = false,
                    ResponseSchemaBinding = Schema("task-flags", "commands.flags.response", true)
                }
            },
            new TaskDefinitionModel
            {
                Id = "task-definitions",
                Key = "definitions",
                Name = "Definitions",
                Order = 2,
                IsEnabled = true,
                HasExecutionCondition = false,
                ExecutionCondition = condition,
                HasTransformation = false,
                Transformation = transformation,
                Configuration = new HttpTaskConfiguration
                {
                    BaseUrlVariableRef = "services",
                    RelativePath = "/optional",
                    Method = "GET",
                    HasSchemaValidation = false,
                    SchemaBinding = Schema("task-definitions", "commands.optional", true)
                }
            },
            new TaskDefinitionModel
            {
                Id = "task-http-flag-only",
                Key = "http-flag-only",
                Name = "HTTP flag only",
                Order = 3,
                IsEnabled = true,
                Configuration = new HttpTaskConfiguration
                {
                    BaseUrlVariableRef = "services",
                    RelativePath = "/flag",
                    Method = "GET",
                    HasSchemaValidation = true,
                    SchemaBinding = null!
                }
            },
            new TaskDefinitionModel
            {
                Id = "task-http-empty",
                Key = "http-empty",
                Name = "HTTP empty",
                Order = 4,
                IsEnabled = true,
                Configuration = new HttpTaskConfiguration
                {
                    BaseUrlVariableRef = "services",
                    RelativePath = "/empty",
                    Method = "GET",
                    HasSchemaValidation = false,
                    SchemaBinding = null!
                }
            },
            new TaskDefinitionModel
            {
                Id = "task-custom-gates",
                Key = "custom-gates",
                Name = "Custom gates",
                Order = 5,
                IsEnabled = true,
                HasExecutionCondition = true,
                ExecutionCondition = new ExecutionCondition
                {
                    Engine = EngineType.DSL,
                    Configuration = new CustomConditionConfiguration()
                },
                HasTransformation = true,
                Transformation = new TransformationDefinition
                {
                    Engine = EngineType.DSL,
                    Configuration = new CustomTransformationConfiguration()
                },
                Configuration = new HumanApprovalTaskConfiguration()
            }
        };
        var stage = new StageDefinitionModel
        {
            Id = "stage-flags",
            Key = "flags",
            Name = "Flags",
            Order = 1,
            IsEnabled = true
        };

        var roadmap = new ReviewRoadmapBuilder().Build(
            "1.0.0",
            "Flags",
            triggers,
            [stage],
            new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>> { [stage.Id] = tasks });

        Assert.Single(roadmap.Document.Nodes, node => node.Id.StartsWith("validation-trigger-", StringComparison.Ordinal));
        Assert.Null(roadmap.Document.Nodes.Single(node => node.Id == "validation-trigger-trigger-custom-validation").Data["DSL"]);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-request-task-task-flags" &&
            node.Data["Engine"] == "Schema");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-response-task-task-flags" &&
            node.Data["Engine"] == "Schema");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-request-task-task-definitions");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "validation-request-task-task-http-flag-only");
        Assert.DoesNotContain(roadmap.Document.Nodes, node => node.Id == "condition-task-task-flags");
        Assert.DoesNotContain(roadmap.Document.Nodes, node => node.Id == "transformation-task-task-definitions");
    }

    private static ExecutionCondition Condition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(expression) }
        };

    private static ValidationDefinition Validation(string dsl, string errorCode)
        => new()
        {
            Engine = EngineType.DSL,
            ErrorCode = errorCode,
            Configuration = new DslValidationConfiguration { Dsl = dsl }
        };

    private static SchemaBinding Schema(string elementId, string contractKey, bool validationEnabled)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = contractKey,
            ContractVersion = new SemanticVersion(2, 0, 0),
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "knowl",
            StrictMode = true,
            IsValidationEnabled = validationEnabled
        };

    private sealed class CustomTaskConfiguration : ITaskConfiguration
    {
        public TaskKind Kind => TaskKind.Plugin;
    }

    private sealed class CustomConditionConfiguration : IConditionConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class CustomTransformationConfiguration : ITransformationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class CustomValidationConfiguration : IValidationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }
}
