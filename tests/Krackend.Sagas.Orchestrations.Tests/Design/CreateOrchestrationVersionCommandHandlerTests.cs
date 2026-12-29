using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class CreateOrchestrationVersionCommandHandlerTests
{
    [Fact]
    public async Task CloneRejectsSwitchGatesWithoutAGraph()
    {
        var fixture = new Fixture(); var definitionId = Id.New();
        var previous = Version(definitionId, "1.0.0"); var source = SourceSnapshot(definitionId);
        source.SwitchGates = [new SwitchGateArtifact(Id.New(), "switch", [])];
        fixture.VersionRepository.GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>()).Returns(previous);
        fixture.SnapshotBuilder.Build(previous, Arg.Any<CancellationToken>()).Returns(source);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None));
        Assert.Contains("switch requires a trigger graph", error.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.CreatedTriggers);
        Assert.Empty(fixture.CreatedStages);
    }

    [Fact]
    public async Task CloneRetainsJoinSourceAndRemapsSwitchAndOptionIdentities()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();
        var previous = Version(definitionId, "1.0.0");
        var source = SourceSnapshot(definitionId);
        var stage = source.StageDefinitions[0].Id;
        var task = source.StageDefinitions[0].TaskDefinitions[0].Id;
        var gate = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Task, task, Id.New(), "order",
            new SemanticVersion(1, 0, 0), Id.New(), true);
        var condition = new ExecutionConditionArtifact(EngineType.DSL,
            new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        var option = new SwitchOptionArtifact(Id.New(), "yes", condition, task, schema);
        source.SwitchGates = [new SwitchGateArtifact(gate, "route", [option])];
        source.TriggerPathGraph = new TriggerPathGraphArtifact([stage, gate, task],
            [new(stage, gate), new(gate, task), new(stage, task)], [new(source.TriggerBindings[0].Id, stage)])
        {
            Joins = [new(new(task, TriggerEventPortKind.TaskStarted), [stage, gate], TriggerJoinMode.AllActive, schema, gate)]
        };
        fixture.VersionRepository.GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>()).Returns(previous);
        fixture.SnapshotBuilder.Build(previous, Arg.Any<CancellationToken>()).Returns(source);
        await fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None);
        var copy = Assert.Single(fixture.CreatedVersions);
        var branch = Assert.Single(copy.SwitchGates);
        var join = Assert.Single(copy.TriggerPathGraph.Joins);
        Assert.NotEqual(gate, branch.Id);
        Assert.NotEqual(option.Id, branch.Options.Single().Id);
        Assert.Equal(branch.Id, join.PayloadSource);
        Assert.Equal(branch.Options.Single().Target, join.Target.Element);
        Assert.Equal(join.Target.Element, join.CanonicalPayload.ElementId);
        Assert.NotEqual(task, join.Target.Element);
        Assert.Equal(schema.ContractId, join.CanonicalPayload.ContractId);
        Assert.Equal(gate, source.TriggerPathGraph.Joins.Single().PayloadSource);
    }

    [Fact]
    public async Task CloneRemapsNormalizationGatesAndTheirGraphReferences()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();
        var previous = Version(definitionId, "1.0.0");
        var source = SourceSnapshot(definitionId);
        var gateId = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(),
            "input", new SemanticVersion(1, 0, 0), Id.New(), false);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        var inputSchema = schema with { Id = Id.New(), ElementType = ElementType.Task, ElementId = source.StageDefinitions[0].TaskDefinitions[0].Id };
        source.NormalizationGates = [new NormalizationGateArtifact(gateId, "normalize", schema,
            [new NormalizationInputArtifact("v1", inputSchema, mapping)])];
        var sourceStage = source.StageDefinitions[0].Id;
        source.TriggerPathGraph = new TriggerPathGraphArtifact([gateId, sourceStage], [new(gateId, sourceStage)],
            [new(source.TriggerBindings[0].Id, gateId)]);
        fixture.VersionRepository.GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>()).Returns(previous);
        fixture.SnapshotBuilder.Build(previous, Arg.Any<CancellationToken>()).Returns(source);

        await fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None);
        var cloned = Assert.Single(fixture.CreatedVersions);
        var gate = Assert.Single(cloned.NormalizationGates);
        Assert.NotEqual(gateId, gate.Id);
        Assert.NotEqual(schema.Id, gate.CanonicalOutput.Id);
        Assert.Equal(gate.Id, gate.CanonicalOutput.ElementId);
        Assert.Equal(schema.ContractId, gate.CanonicalOutput.ContractId);
        Assert.Equal(fixture.CreatedTasks.Single(task => task.Key == "inventories.reserve").Id, gate.Inputs[0].InputSchema.ElementId);
        Assert.Equal(inputSchema.ContractId, gate.Inputs[0].InputSchema.ContractId);
        Assert.Equal(gate.Id, Assert.Single(cloned.TriggerPathGraph.Entries).Entry);
        Assert.Contains(gate.Id, cloned.TriggerPathGraph.Nodes);
    }

    [Fact]
    public async Task HandleCreatesVersionWithoutRoadmapWhenThereIsNoPreviousVersion()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();
        fixture.VersionRepository
            .GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>())
            .Returns((OrchestrationVersion)null!);

        var createdId = await fixture.Handler.Handle(Command(definitionId, "2.0.0"), CancellationToken.None);

        var created = Assert.Single(fixture.CreatedVersions);
        Assert.Equal(created.Id.ToString(), createdId);
        Assert.Equal(definitionId, created.OrchestrationDefinitionId);
        Assert.Null(created.Version);
        Assert.Equal(OrchestrationVersionStatus.Draft, created.Status);
        Assert.Equal(string.Empty, created.VersionLabel);
        Assert.Equal(string.Empty, created.Description);
        Assert.Equal(string.Empty, created.Notes);
        Assert.StartsWith("draft:", created.Checksum.Value, StringComparison.Ordinal);
        Assert.Equal($"open:{definitionId}", created.DraftSlot);
        Assert.Equal("operator", created.CreatedBy);
        Assert.Empty(fixture.CreatedStages);
        Assert.Empty(fixture.CreatedTasks);
        Assert.Empty(fixture.CreatedParallelGroups);
        Assert.Empty(fixture.CreatedBranchRules);
        Assert.Empty(fixture.CreatedTriggers);
        Assert.Empty(fixture.CreatedVariables);
        await fixture.SnapshotBuilder.DidNotReceiveWithAnyArgs().Build(default!, default);
    }

    [Fact]
    public async Task HandleClonesPreviousVersionRoadmapAndRemapsStageTaskAndGroupIds()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();
        var previous = Version(definitionId, "1.0.0");
        var source = SourceSnapshot(definitionId);
        var sourceStage = source.StageDefinitions[0].Id;
        var sourceTask = source.StageDefinitions[0].TaskDefinitions[0].Id;
        source.TriggerPathGraph = new TriggerPathGraphArtifact([sourceStage, sourceTask],
            [new(sourceStage, sourceTask)], [new(source.TriggerBindings[0].Id, sourceStage)])
        {
            Terminals = [new(sourceTask, TriggerPathTerminalOutcome.Success)]
        };
        fixture.VersionRepository
            .GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>())
            .Returns(previous);
        fixture.SnapshotBuilder.Build(previous, Arg.Any<CancellationToken>()).Returns(source);

        var createdId = await fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None);

        var targetVersionId = PrimitiveParser.ParseId(createdId);
        Assert.Equal(targetVersionId, Assert.Single(fixture.CreatedVersions).Id);
        Assert.Single(fixture.CreatedTriggers);
        Assert.Single(fixture.CreatedVariables);
        Assert.Equal(2, fixture.CreatedStages.Count);
        Assert.Equal(2, fixture.CreatedTasks.Count);
        Assert.Single(fixture.CreatedParallelGroups);
        Assert.Equal(2, fixture.CreatedBranchRules.Count);

        var clonedTrigger = fixture.CreatedTriggers.Single();
        Assert.Equal(targetVersionId, clonedTrigger.OrchestrationVersionId);
        Assert.Equal("sale-created", clonedTrigger.Key);
        Assert.Same(source.TriggerBindings[0].TriggerChannel, clonedTrigger.TriggerChannel);

        var clonedVariable = fixture.CreatedVariables.Single();
        Assert.Equal(targetVersionId, clonedVariable.OrchestrationVersionId);
        Assert.Equal("tenant", clonedVariable.Key);
        Assert.True(clonedVariable.IsRequired);

        var inventoryStage = fixture.CreatedStages.Single(x => x.Key == "inventory");
        var paymentStage = fixture.CreatedStages.Single(x => x.Key == "payment");
        Assert.Equal(targetVersionId, inventoryStage.OrchestrationVersionId);
        Assert.Equal(targetVersionId, paymentStage.OrchestrationVersionId);
        Assert.NotEqual(source.StageDefinitions[0].Id, inventoryStage.Id);
        Assert.NotEqual(source.StageDefinitions[1].Id, paymentStage.Id);
        Assert.Same(source.StageDefinitions[0].ExecutionCondition, inventoryStage.ExecutionCondition);
        Assert.True(inventoryStage.HasExecutionCondition);
        Assert.False(inventoryStage.IsEnabled);
        Assert.True(paymentStage.IsEnabled);

        var clonedGroup = fixture.CreatedParallelGroups.Single();
        Assert.Equal(inventoryStage.Id, clonedGroup.StageDefinitionId);
        Assert.NotEqual(source.StageDefinitions[0].ParallelGroups[0].Id, clonedGroup.Id);
        Assert.True(clonedGroup.HasExecutionCondition);
        Assert.Same(source.StageDefinitions[0].ParallelGroups[0].ExecutionCondition, clonedGroup.ExecutionCondition);

        var reserveTask = fixture.CreatedTasks.Single(x => x.Key == "inventories.reserve");
        var chargeTask = fixture.CreatedTasks.Single(x => x.Key == "payments.charge");
        var clonedGraph = Assert.Single(fixture.CreatedVersions).TriggerPathGraph;
        Assert.Contains(inventoryStage.Id, clonedGraph.Nodes);
        Assert.Contains(reserveTask.Id, clonedGraph.Nodes);
        Assert.Equal(clonedTrigger.Id, Assert.Single(clonedGraph.Entries).Trigger);
        Assert.Equal(inventoryStage.Id, Assert.Single(clonedGraph.Entries).Entry);
        Assert.Equal(reserveTask.Id, Assert.Single(clonedGraph.Edges).To);
        Assert.Equal(reserveTask.Id, Assert.Single(clonedGraph.Terminals).Node);
        Assert.Equal(TriggerPathTerminalOutcome.Success, Assert.Single(clonedGraph.Terminals).Outcome);
        Assert.Equal(sourceTask, Assert.Single(source.TriggerPathGraph.Terminals).Node);
        Assert.Equal(inventoryStage.Id, reserveTask.StageDefinitionId);
        Assert.Equal(paymentStage.Id, chargeTask.StageDefinitionId);
        Assert.Equal(clonedGroup.Id, reserveTask.ParallelGroupId);
        Assert.NotEqual(source.StageDefinitions[0].TaskDefinitions[0].Id, reserveTask.Id);
        Assert.Same(source.StageDefinitions[0].TaskDefinitions[0].Configuration, reserveTask.Configuration);
        Assert.Same(source.StageDefinitions[0].TaskDefinitions[0].Transformation, reserveTask.Transformation);
        Assert.True(reserveTask.HasExecutionCondition);
        Assert.Same(source.StageDefinitions[0].TaskDefinitions[0].ExecutionCondition, reserveTask.ExecutionCondition);

        var taskBranch = fixture.CreatedBranchRules.Single(x => x.FromType == ElementType.Task);
        Assert.Equal(reserveTask.Id, taskBranch.FromId);
        Assert.Equal(paymentStage.Id, taskBranch.NavigateToId);

        var stageBranch = fixture.CreatedBranchRules.Single(x => x.FromType == ElementType.Stage);
        Assert.Equal(inventoryStage.Id, stageBranch.FromId);
        Assert.Equal(chargeTask.Id, stageBranch.NavigateToId);
    }

    [Fact]
    public async Task HandleClonesIndependentCompensationGraphAndPreservesDisabledState()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();
        var previous = Version(definitionId, "1.0.0");
        var source = SourceSnapshot(definitionId);
        var planId = Id.New();
        var stageOneId = Id.New();
        var stageTwoId = Id.New();
        var taskId = Id.New();
        var groupId = Id.New();
        source.CompensationPlan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = source.Id,
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = stageOneId,
                    CompensationPlanId = planId,
                    Key = "release",
                    Name = "Release",
                    Order = 0,
                    ForwardStageId = source.StageDefinitions[0].Id,
                    IsEnabled = false,
                    ParallelGroups =
                    [
                        new CompensationParallelGroupDefinition
                        {
                            Id = groupId,
                            CompensationStageDefinitionId = stageOneId,
                            Name = "parallel-release",
                            Order = 5,
                            ForwardParallelGroupId = source.StageDefinitions[0].ParallelGroups[0].Id,
                            InsertBeforeForwardTaskId = source.StageDefinitions[0].TaskDefinitions[0].Id,
                            JoinPolicy = ParallelJoinPolicy.WaitAll,
                            MaxParallelAgents = 2,
                            HasExecutionCondition = true,
                            ExecutionCondition = Condition("payload.releaseGroup")
                        }
                    ],
                    TaskDefinitions =
                    [
                        new CompensationTaskDefinition
                        {
                            Id = taskId,
                            CompensationStageDefinitionId = stageOneId,
                            Key = "release-stock",
                            Name = "Release stock",
                            Order = 0,
                            InsertBeforeForwardTaskId = source.StageDefinitions[1].TaskDefinitions[0].Id,
                            Kind = TaskKind.Messaging,
                            ExecutionMode = TaskExecutionMode.Parallel,
                            ParallelGroupId = groupId,
                            Configuration = MessagingConfiguration("commands.stock.release"),
                            DispatchType = TaskDispatchType.FireAndForget,
                            IsEnabled = false
                        }
                    ],
                    BranchRules =
                    [
                        new CompensationBranchRuleDefinition
                        {
                            Id = Id.New(),
                            CompensationStageDefinitionId = stageOneId,
                            FromType = ElementType.Task,
                            FromId = taskId,
                            Condition = Condition("true"),
                            NavigateToType = ElementType.Stage,
                            NavigateToId = stageTwoId
                        }
                    ]
                },
                new CompensationStageDefinition
                {
                    Id = stageTwoId,
                    CompensationPlanId = planId,
                    Key = "notify",
                    Name = "Notify",
                    Order = 1,
                    InsertBeforeForwardStageId = source.StageDefinitions[1].Id,
                    IsEnabled = true
                }
            ],
            Relations =
            [
                new CompensationRelation
                {
                    Id = Id.New(),
                    CompensationPlanId = planId,
                    ForwardElementType = ForwardElementType.Trigger,
                    ForwardElementId = source.TriggerBindings[0].Id,
                    CompensationTaskId = taskId
                },
                new CompensationRelation
                {
                    Id = Id.New(),
                    CompensationPlanId = planId,
                    ForwardElementType = ForwardElementType.Task,
                    ForwardElementId = source.StageDefinitions[0].TaskDefinitions[0].Id,
                    CompensationTaskId = taskId
                }
            ]
        };
        fixture.VersionRepository
            .GetLatestByOrchestrationDefinitionId(definitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>())
            .Returns(previous);
        fixture.SnapshotBuilder.Build(previous, Arg.Any<CancellationToken>()).Returns(source);

        var createdId = await fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None);

        var clone = Assert.Single(fixture.CreatedCompensationPlans);
        Assert.Equal(PrimitiveParser.ParseId(createdId), clone.OrchestrationVersionId);
        Assert.NotEqual(planId, clone.Id);
        var clonedFirstStage = clone.StageDefinitions[0];
        var clonedSecondStage = clone.StageDefinitions[1];
        var clonedTask = Assert.Single(clonedFirstStage.TaskDefinitions);
        var clonedGroup = Assert.Single(clonedFirstStage.ParallelGroups);
        Assert.False(clonedFirstStage.IsEnabled);
        Assert.False(clonedTask.IsEnabled);
        Assert.NotEqual(stageOneId, clonedFirstStage.Id);
        Assert.NotEqual(taskId, clonedTask.Id);
        Assert.NotEqual(groupId, clonedGroup.Id);
        Assert.Equal(clonedGroup.Id, clonedTask.ParallelGroupId);
        Assert.Equal(fixture.CreatedStages.Single(stage => stage.Key == "inventory").Id, clonedFirstStage.ForwardStageId);
        Assert.Equal(fixture.CreatedStages.Single(stage => stage.Key == "payment").Id, clonedSecondStage.InsertBeforeForwardStageId);
        Assert.Equal(5, clonedGroup.Order);
        Assert.True(clonedGroup.HasExecutionCondition);
        Assert.Equal("payload.releaseGroup",
            Assert.IsType<DslConditionConfiguration>(clonedGroup.ExecutionCondition.Configuration).Expression.ToString());
        Assert.Equal(fixture.CreatedParallelGroups.Single().Id, clonedGroup.ForwardParallelGroupId);
        Assert.Equal(fixture.CreatedTasks.Single(task => task.Key == "inventories.reserve").Id, clonedGroup.InsertBeforeForwardTaskId);
        Assert.Equal(fixture.CreatedTasks.Single(task => task.Key == "payments.charge").Id, clonedTask.InsertBeforeForwardTaskId);
        var clonedBranch = Assert.Single(clonedFirstStage.BranchRules);
        Assert.Equal(clonedTask.Id, clonedBranch.FromId);
        Assert.Equal(clonedSecondStage.Id, clonedBranch.NavigateToId);
        Assert.All(clone.Relations, relation => Assert.Equal(clonedTask.Id, relation.CompensationTaskId));
        Assert.Contains(clone.Relations, relation => relation.ForwardElementType == ForwardElementType.Trigger &&
                                                    relation.ForwardElementId == fixture.CreatedTriggers.Single().Id);
        Assert.Contains(clone.Relations, relation => relation.ForwardElementType == ForwardElementType.Task &&
                                                    relation.ForwardElementId == fixture.CreatedTasks.Single(task => task.Key == "inventories.reserve").Id);
    }

    [Fact]
    public async Task HandleDoesNotReserveASemanticVersionUntilTheApprovedDraftIsApplied()
    {
        var fixture = new Fixture();
        var definitionId = Id.New();

        await fixture.Handler.Handle(Command(definitionId, "1.1.0"), CancellationToken.None);

        Assert.Single(fixture.CreatedVersions);
        Assert.Empty(fixture.CreatedStages);
        Assert.Empty(fixture.CreatedTasks);
        await fixture.VersionRepository.DidNotReceive().Exists(Arg.Any<Id>(), Arg.Any<SemanticVersion>(), Arg.Any<CancellationToken>());
        await fixture.SnapshotBuilder.DidNotReceiveWithAnyArgs().Build(default!, default);
    }

    private static CreateOrchestrationVersionCommand Command(Id definitionId, string version)
        => new(
            definitionId.ToString(),
            version,
            OrchestrationVersionStatus.Draft,
            "Version 2",
            "Second version",
            "checksum-2",
            "notes",
            "operator");

    private static OrchestrationVersion Version(Id definitionId, string version)
        => new()
        {
            Id = Id.New(),
            OrchestrationDefinitionId = definitionId,
            Version = PrimitiveParser.ParseSemanticVersion(version),
            Status = OrchestrationVersionStatus.Deployed,
            VersionLabel = $"Version {version}",
            Description = "Previous",
            Checksum = new Checksum($"checksum-{version}"),
            Notes = "previous notes",
            CreatedBy = "operator"
        };

    private static OrchestrationVersion SourceSnapshot(Id definitionId)
    {
        var source = Version(definitionId, "1.0.0");
        var inventoryStageId = Id.New();
        var paymentStageId = Id.New();
        var reserveTaskId = Id.New();
        var chargeTaskId = Id.New();
        var groupId = Id.New();
        var condition = Condition("event.total > 0");
        var transformation = new TransformationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration { Dsl = "map request" }
        };

        source.TriggerBindings =
        [
            new TriggerBinding
            {
                Id = Id.New(),
                OrchestrationVersionId = source.Id,
                Key = "sale-created",
                TriggerType = TriggerType.Event,
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = "events.sales.sale.created",
                    Version = new SemanticVersion(1, 0, 0),
                    HasValidation = true
                },
                IsEnabled = true,
                Description = "Sale created trigger"
            }
        ];
        source.VariableDefinitions =
        [
            new VariableDefinition
            {
                Id = Id.New(),
                OrchestrationVersionId = source.Id,
                Key = "tenant",
                DisplayName = "Tenant",
                Description = "Tenant id",
                Scope = VariableScope.Instance,
                ValueType = VariableValueType.String,
                DefaultValue = "default",
                IsRequired = true,
                IsSensitive = false
            }
        ];
        source.StageDefinitions =
        [
            new StageDefinition
            {
                Id = inventoryStageId,
                OrchestrationVersionId = source.Id,
                Key = "inventory",
                Name = "Inventory",
                Description = "Reserve inventory",
                Order = 1,
                IsEnabled = false,
                HasExecutionCondition = true,
                ExecutionCondition = condition,
                ParallelGroups =
                [
                    new ParallelGroupDefinition
                    {
                        Id = groupId,
                        StageDefinitionId = inventoryStageId,
                        Name = "reserve-group",
                        JoinPolicy = ParallelJoinPolicy.WaitAll,
                        MaxParallelAgents = 2,
                        HasExecutionCondition = true,
                        ExecutionCondition = condition
                    }
                ],
                TaskDefinitions =
                [
                    new TaskDefinition
                    {
                        Id = reserveTaskId,
                        StageDefinitionId = inventoryStageId,
                        Key = "inventories.reserve",
                        Name = "Reserve inventory",
                        Order = 1,
                        Notes = "reserve notes",
                        Kind = TaskKind.Messaging,
                        ExecutionMode = TaskExecutionMode.Parallel,
                        ParallelGroupId = groupId,
                        HasExecutionCondition = true,
                        ExecutionCondition = condition,
                        HasTransformation = true,
                        Transformation = transformation,
                        Configuration = MessagingConfiguration("commands.inventories.reserve"),
                        OnErrorPolicy = OnErrorPolicy.StopAndCompensate,
                        DispatchType = TaskDispatchType.FireAndWaitCallback,
                        IsEnabled = true
                    }
                ],
                BranchRules =
                [
                    new BranchRuleDefinition
                    {
                        Id = Id.New(),
                        FromType = ElementType.Task,
                        FromId = reserveTaskId,
                        Condition = Condition("reserve.ok"),
                        NavigateToType = ElementType.Stage,
                        NavigateToId = paymentStageId
                    },
                    new BranchRuleDefinition
                    {
                        Id = Id.New(),
                        FromType = ElementType.Stage,
                        FromId = inventoryStageId,
                        Condition = Condition("inventory.completed"),
                        NavigateToType = ElementType.Task,
                        NavigateToId = chargeTaskId
                    }
                ]
            },
            new StageDefinition
            {
                Id = paymentStageId,
                OrchestrationVersionId = source.Id,
                Key = "payment",
                Name = "Payment",
                Description = "Charge payment",
                Order = 2,
                TaskDefinitions =
                [
                    new TaskDefinition
                    {
                        Id = chargeTaskId,
                        StageDefinitionId = paymentStageId,
                        Key = "payments.charge",
                        Name = "Charge payment",
                        Order = 1,
                        Kind = TaskKind.Messaging,
                        ExecutionMode = TaskExecutionMode.Sequential,
                        Configuration = MessagingConfiguration("commands.payments.charge"),
                        DispatchType = TaskDispatchType.FireAndWaitCallback,
                        IsEnabled = true
                    }
                ]
            }
        ];

        return source;
    }

    private static MessagingTaskConfiguration MessagingConfiguration(string topic)
        => new()
        {
            Topic = topic,
            Version = new SemanticVersion(1, 0, 0)
        };

    private static ExecutionCondition Condition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(expression) }
        };

    private sealed class Fixture
    {
        public Fixture()
        {
            VersionRepository.Create(Arg.Do<OrchestrationVersion>(CreatedVersions.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            StageRepository.Create(Arg.Do<StageDefinition>(CreatedStages.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            TaskRepository.Create(Arg.Do<TaskDefinition>(CreatedTasks.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            ParallelGroupRepository.Create(Arg.Do<ParallelGroupDefinition>(CreatedParallelGroups.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            BranchRuleRepository.Create(Arg.Do<BranchRuleDefinition>(CreatedBranchRules.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            TriggerBindingRepository.Create(Arg.Do<TriggerBinding>(CreatedTriggers.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            VariableDefinitionRepository.Create(Arg.Do<VariableDefinition>(CreatedVariables.Add), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            CompensationPlanRepository.Upsert(
                    Arg.Do<CompensationPlanDefinition>(CreatedCompensationPlans.Add),
                    Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            UnitOfWork
                .ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.ArgAt<Func<CancellationToken, Task>>(0)(call.ArgAt<CancellationToken>(1)));

            Handler = new CreateOrchestrationVersionCommandHandler(
                VersionRepository,
                StageRepository,
                TaskRepository,
                ParallelGroupRepository,
                BranchRuleRepository,
                TriggerBindingRepository,
                VariableDefinitionRepository,
                SnapshotBuilder,
                UnitOfWork,
                CompensationPlanRepository);
        }

        public IOrchestrationVersionRepository VersionRepository { get; } = Substitute.For<IOrchestrationVersionRepository>();

        public IStageRepository StageRepository { get; } = Substitute.For<IStageRepository>();

        public ITaskRepository TaskRepository { get; } = Substitute.For<ITaskRepository>();

        public IParallelGroupRepository ParallelGroupRepository { get; } = Substitute.For<IParallelGroupRepository>();

        public IBranchRuleRepository BranchRuleRepository { get; } = Substitute.For<IBranchRuleRepository>();

        public ITriggerBindingRepository TriggerBindingRepository { get; } = Substitute.For<ITriggerBindingRepository>();

        public IVariableDefinitionRepository VariableDefinitionRepository { get; } = Substitute.For<IVariableDefinitionRepository>();

        public ICompensationPlanRepository CompensationPlanRepository { get; } = Substitute.For<ICompensationPlanRepository>();

        public IOrchestrationVersionArtifactSnapshotBuilder SnapshotBuilder { get; } =
            Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();

        public IControlPlaneUnitOfWork UnitOfWork { get; } = Substitute.For<IControlPlaneUnitOfWork>();

        public CreateOrchestrationVersionCommandHandler Handler { get; }

        public List<OrchestrationVersion> CreatedVersions { get; } = new();

        public List<StageDefinition> CreatedStages { get; } = new();

        public List<TaskDefinition> CreatedTasks { get; } = new();

        public List<ParallelGroupDefinition> CreatedParallelGroups { get; } = new();

        public List<BranchRuleDefinition> CreatedBranchRules { get; } = new();

        public List<TriggerBinding> CreatedTriggers { get; } = new();

        public List<VariableDefinition> CreatedVariables { get; } = new();

        public List<CompensationPlanDefinition> CreatedCompensationPlans { get; } = new();
    }
}
