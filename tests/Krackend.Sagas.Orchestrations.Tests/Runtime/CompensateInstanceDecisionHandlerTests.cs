namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using NSubstitute;

public sealed class CompensateInstanceDecisionHandlerTests
{
    [Fact]
    public async Task HandleAsyncExecutesStandaloneExplicitTaskAndCompletesDurablePlan()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var explicitTask = ExplicitCompensationTask("release-reservation");
        var plan = ExplicitPlan([ExplicitCompensationStage("rollback", explicitTask)], []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("reserve"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{\"reservationId\":\"R-1\"}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.NotNull(fixture.PlanExecution);
        Assert.Equal("Completed", fixture.PlanExecution!.Status);
        var execution = Assert.Single(fixture.CreatedCompensations);
        Assert.Null(execution.SourceTaskExecutionId);
        Assert.Equal(explicitTask.Id, execution.CompensationTaskDefinitionId);
        Assert.Equal(fixture.PlanExecution.Id, execution.CompensationPlanExecutionId);
        var command = Assert.Single(fixture.RemoteCommands);
        Assert.Equal(execution.Id.ToString(), command.MessageMetadata.CompensationExecutionId);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationPlanStarted");
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationPlanCompleted");
    }

    [Fact]
    public async Task HandleAsyncTreatsNullRelationCollectionAsStandaloneCompensation()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var explicitTask = ExplicitCompensationTask("release-reservation");
        var plan = new CompensationPlanArtifact(
            Id.New(),
            [ExplicitCompensationStage("rollback", explicitTask)],
            null!);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("reserve"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal(explicitTask.Id, Assert.Single(fixture.CreatedCompensations).CompensationTaskDefinitionId);
    }

    [Fact]
    public async Task HandleAsyncHonorsAnyAndAllForwardRelations()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var stageDefinition = Stage("forward", MessagingTask("completed"), MessagingTask("not-completed"));
        var runtimeStage = StageExecution(instance.Id);
        runtimeStage.StageKey = stageDefinition.Key;
        var completed = CompletedTask(instance.Id, runtimeStage.Id, "completed");
        var anyTask = ExplicitCompensationTask("any-related");
        var allTask = ExplicitCompensationTask("all-related", order: 2);
        var planId = Id.New();
        var plan = new CompensationPlanArtifact(
            planId,
            [ExplicitCompensationStage("rollback", anyTask, allTask)],
            [
                new CompensationRelationArtifact(Id.New(), ForwardElementType.Task, stageDefinition.TaskDefinitions[0].Id, anyTask.Id),
                new CompensationRelationArtifact(Id.New(), ForwardElementType.Task, stageDefinition.TaskDefinitions[0].Id, allTask.Id, CompensationActivationPolicy.AllCompleted),
                new CompensationRelationArtifact(Id.New(), ForwardElementType.Task, stageDefinition.TaskDefinitions[1].Id, allTask.Id, CompensationActivationPolicy.AllCompleted)
            ]);
        fixture.Arrange(instance, [completed], [runtimeStage], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId, plan, stageDefinition));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        var execution = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal(anyTask.Id, execution.CompensationTaskDefinitionId);
        Assert.Equal(completed.Id, execution.SourceTaskExecutionId);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
    }

    [Fact]
    public async Task HandleAsyncUsesTheActualTriggerForExplicitRelations()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var firstTrigger = Trigger("orders.created");
        var actualTrigger = Trigger("orders.cancelled");
        instance.Metadata["TriggerBindingId"] = JsonValue.Create(actualTrigger.Id.ToString());
        var firstTask = ExplicitCompensationTask("undo-created");
        var actualTask = ExplicitCompensationTask("undo-cancelled", order: 2);
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", firstTask, actualTask)],
            [
                new CompensationRelationArtifact(Id.New(), ForwardElementType.Trigger, firstTrigger.Id, firstTask.Id),
                new CompensationRelationArtifact(Id.New(), ForwardElementType.Trigger, actualTrigger.Id, actualTask.Id)
            ]);
        var resolved = CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId, plan, Stage("forward", MessagingTask("work")));
        resolved = new ResolvedOrchestrationArtifact
        {
            RuntimeArtifact = resolved.RuntimeArtifact,
            Artifact = resolved.Artifact with { TriggerBindings = [firstTrigger, actualTrigger] }
        };
        fixture.Arrange(instance, [], [], resolved);

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        var execution = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal(actualTask.Id, execution.CompensationTaskDefinitionId);
        Assert.Null(execution.SourceTaskExecutionId);
    }

    [Fact]
    public async Task HandleAsyncLeavesExplicitPlanRunningWhenDeliveryIsUncertain()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        fixture.Dispatcher.DispatchAsync(Arg.Any<RemoteCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new RemoteCommandDeliveryUncertainException("Unconfirmed.", new TimeoutException())));
        var instance = CreateInstance();
        var plan = ExplicitPlan([ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo"))], []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId, plan, Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensating, instance.Status);
        Assert.Equal("Running", fixture.PlanExecution?.Status);
        Assert.Equal("Pending", Assert.Single(fixture.CreatedCompensations).Status);
        Assert.DoesNotContain(fixture.Transitions, transition => transition.TransitionType == "CompensationPlanCompleted");
    }

    [Fact]
    public async Task HandleAsyncDispatchesExplicitParallelGroupConcurrentlyWithinItsLimit()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var active = 0;
        var peak = 0;
        fixture.Dispatcher.DispatchAsync(Arg.Any<RemoteCommand>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var current = Interlocked.Increment(ref active);
                int observed;
                do
                {
                    observed = Volatile.Read(ref peak);
                }
                while (current > observed && Interlocked.CompareExchange(ref peak, current, observed) != observed);

                await Task.Delay(40, (CancellationToken)call[1]);
                Interlocked.Decrement(ref active);
            });

        var instance = CreateInstance();
        var groupId = Id.New();
        var tasks = new[]
        {
            ExplicitCompensationTask("undo-one", 1, groupId),
            ExplicitCompensationTask("undo-two", 2, groupId),
            ExplicitCompensationTask("undo-three", 3, groupId)
        };
        var stage = ExplicitCompensationStage("rollback", tasks) with
        {
            ParallelGroups = [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2, ExecutionCondition: EnabledCondition())]
        };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([stage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        Assert.Equal(2, peak);
        Assert.Equal(3, fixture.CreatedCompensations.Count);
        Assert.Equal(3, fixture.RemoteCommands.Count);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal("Completed", fixture.PlanExecution?.Status);
    }

    [Fact]
    public async Task HandleAsyncSkipsExplicitParallelGroupWhenItsConditionIsFalse()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        fixture.ConditionEvaluator
            .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                ((OrchestrationConditionEvaluationRequest)call[0]).Condition is null
                    ? OrchestrationConditionEvaluationResult.Success(true)
                    : OrchestrationConditionEvaluationResult.Success(false)));
        var instance = CreateInstance();
        var groupId = Id.New();
        var stage = ExplicitCompensationStage(
            "rollback",
            ExplicitCompensationTask("undo-one", 1, groupId),
            ExplicitCompensationTask("undo-two", 2, groupId)) with
        {
            ParallelGroups = [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2, ExecutionCondition: EnabledCondition())]
        };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([stage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Empty(fixture.CreatedCompensations);
        Assert.Empty(fixture.RemoteCommands);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationParallelGroupSkipped");
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitPlanWhenParallelGroupConditionCannotBeEvaluated()
    {
        var fixture = new CompensationFixture();
        fixture.ConditionEvaluator
            .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                ((OrchestrationConditionEvaluationRequest)call[0]).Condition is null
                    ? OrchestrationConditionEvaluationResult.Success(true)
                    : OrchestrationConditionEvaluationResult.Failure(
                        "ParallelGroupConditionFailed",
                        "The compensation group condition failed.")));
        var instance = CreateInstance();
        var groupId = Id.New();
        var stage = ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo", 1, groupId)) with
        {
            ParallelGroups = [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2, ExecutionCondition: EnabledCondition())]
        };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([stage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Failed", fixture.PlanExecution?.Status);
        Assert.Empty(fixture.CreatedCompensations);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanFailed" &&
            transition.Message.Contains("ParallelGroupConditionFailed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleAsyncFailsCompensationWhenAdapterIsMissing()
    {
        var fixture = new CompensationFixture();
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var completedTask = CompletedTask(instance.Id, stage.Id, "task-one");
        var compensation = Compensation("commands.undo");
        fixture.Arrange(instance, [completedTask], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one", MessagingTask("task-one") with { Compensation = compensation })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            """{"value":"fallback"}"""));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.True(instance.Metadata["Compensation.TerminalFailure"]!.GetValue<bool>());
        var compensationExecution = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal("Messaging", compensationExecution.CompensationTaskKey);
        Assert.Equal("Failed", compensationExecution.Status);
        Assert.Equal(
            "CompensationTaskRuntimeAdapterNotConfigured",
            compensationExecution.Metadata["ExecutionErrorCode"]!.GetValue<string>());
        Assert.Single(fixture.Transitions, transition => transition.TransitionType == "CompensationFailed");
        Assert.Empty(fixture.RemoteCommands);
    }

    [Fact]
    public async Task HandleAsyncMarksTransformationFailureAsTerminal()
    {
        var fixture = new CompensationFixture();
        var adapter = new RecordingTaskRuntimeAdapter();
        fixture.AdapterRegistry.Adapter = adapter;
        fixture.TransformationExecutor
            .TransformAsync(Arg.Any<OrchestrationTransformationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OrchestrationTransformationResult.Failure(
                string.Empty,
                string.Empty,
                new Dictionary<string, JsonNode>
                {
                    ["path"] = JsonValue.Create("$.customer")
                })));
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var completedTask = CompletedTask(instance.Id, stage.Id, "task-one");
        var compensation = Compensation(
            "commands.undo",
            new TransformationArtifact(EngineType.DSL, null!) { IsEnabled = true });
        fixture.Arrange(instance, [completedTask], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one", MessagingTask("task-one") with { Compensation = compensation })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            """{"value":"fallback"}"""));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Compensation transformation failed.", instance.ErrorSummary);
        var compensationExecution = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal("Failed", compensationExecution.Status);
        Assert.Equal(
            "CompensationTransformationFailed",
            compensationExecution.Metadata["TransformationErrorCode"]!.GetValue<string>());
        Assert.Equal(
            "Compensation transformation failed.",
            compensationExecution.Metadata["TransformationErrorMessage"]!.GetValue<string>());
        Assert.Equal("$.customer", compensationExecution.Metadata["Transformation.path"]!.GetValue<string>());
        Assert.Single(fixture.Transitions, transition => transition.TransitionType == "CompensationTransformationFailed");
        Assert.Empty(fixture.RemoteCommands);
    }

    [Fact]
    public async Task HandleAsyncContinuesCompensationWhenOnErrorPolicyAllowsContinue()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        fixture.TransformationExecutor
            .TransformAsync(Arg.Any<OrchestrationTransformationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OrchestrationTransformationResult.Failure(
                "TransformFailed",
                "Transform failed.",
                new Dictionary<string, JsonNode>())));
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var failedCompensationTask = CompletedTask(
            instance.Id,
            stage.Id,
            "task-two",
            DateTime.UtcNow.AddMinutes(-1));
        var nextCompensationTask = CompletedTask(
            instance.Id,
            stage.Id,
            "task-one",
            DateTime.UtcNow.AddMinutes(-2));

        fixture.Arrange(instance, [nextCompensationTask, failedCompensationTask], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage(
                "stage-one",
                MessagingTask("task-one") with
                {
                    Compensation = Compensation("commands.undo.one")
                },
                MessagingTask("task-two") with
                {
                    Compensation = Compensation(
                        "commands.undo.two",
                        new TransformationArtifact(EngineType.DSL, null!) { IsEnabled = true },
                        OnErrorPolicy.Continue)
                })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            """{"value":"fallback"}"""));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.False(instance.Metadata.ContainsKey("Compensation.TerminalFailure"));
        Assert.Contains(fixture.CreatedCompensations, compensation => compensation.Status == "Failed");
        Assert.Contains(fixture.CreatedCompensations, compensation => compensation.Status == "Completed");
        Assert.Single(fixture.RemoteCommands);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationTransformationFailed");
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationCompleted");
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "InstanceCompensated");
    }

    [Fact]
    public async Task HandleAsyncFallsBackToKindWhenAdapterCannotResolveCompensationDestination()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter { ThrowOnDestination = true };
        fixture.ConditionEvaluator
            .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OrchestrationConditionEvaluationResult.Success(false)));
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var completedTask = CompletedTask(instance.Id, stage.Id, "task-one");
        fixture.Arrange(instance, [completedTask], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one", MessagingTask("task-one") with { Compensation = Compensation("commands.undo") })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            """{"value":"fallback"}"""));

        var compensationExecution = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal("Messaging", compensationExecution.CompensationTaskKey);
        Assert.Equal("Skipped", compensationExecution.Status);
        Assert.False(compensationExecution.Metadata["ConditionResult"]!.GetValue<bool>());
        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationSkipped");
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "InstanceCompensated");
    }

    [Fact]
    public async Task HandleAsyncCompletesWhenCompletedTasksHaveNoRunnableCompensation()
    {
        var fixture = new CompensationFixture();
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var missingArtifactTask = CompletedTask(instance.Id, stage.Id, "missing-task");
        var taskWithoutCompensation = CompletedTask(instance.Id, stage.Id, "task-without-compensation");
        fixture.Arrange(instance, [missingArtifactTask, taskWithoutCompensation], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one", MessagingTask("task-without-compensation"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            """{"value":"fallback"}"""));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Empty(fixture.CreatedCompensations);
        var transition = Assert.Single(fixture.Transitions);
        Assert.Equal("InstanceCompensated", transition.TransitionType);
    }

    [Fact]
    public async Task HandleAsyncResolvesRepeatedTaskKeysWithinTheirOwnStages()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var firstStage = StageExecution(instance.Id);
        var secondStage = new StageExecution
        {
            Id = Id.New(),
            OrchestrationInstanceId = instance.Id,
            StageKey = "stage-two",
            Order = 2,
            Status = StageExecutionStatus.Completed,
            CompletedOnUtc = DateTime.UtcNow.AddMinutes(-1)
        };
        var firstTask = CompletedTask(
            instance.Id, firstStage.Id, "task-one", DateTime.UtcNow.AddMinutes(-2));
        var secondTask = CompletedTask(
            instance.Id, secondStage.Id, "task-one", DateTime.UtcNow.AddMinutes(-1));
        fixture.Arrange(
            instance,
            [firstTask, secondTask],
            [firstStage, secondStage],
            CreateResolvedArtifact(
                instance.RuntimeOrchestrationArtifactId,
                Stage("stage-one", MessagingTask("task-one") with
                {
                    Compensation = Compensation("commands.undo.first")
                }),
                Stage("stage-two", MessagingTask("task-one") with
                {
                    Compensation = Compensation("commands.undo.second")
                })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal(2, fixture.CreatedCompensations.Count);
        Assert.Equal(2, fixture.RemoteCommands.Count);
        Assert.Equal(
            ["stage-one", "stage-two"],
            fixture.RemoteCommands
                .Select(command => command.MessageMetadata.CurrentStage)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Fact]
    public async Task HandleAsyncRetainsAPersistedCompensationIntentWhenDeliveryCannotBeConfirmed()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        fixture.Dispatcher.DispatchAsync(Arg.Any<RemoteCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new RemoteCommandDeliveryUncertainException(
                "Mule did not confirm the delivery.",
                new TimeoutException())));
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        var completedTask = CompletedTask(instance.Id, stage.Id, "task-one");
        fixture.Arrange(instance, [completedTask], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one", MessagingTask("task-one") with { Compensation = Compensation("commands.undo") })));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{\"value\":\"fallback\"}"));

        var compensation = Assert.Single(fixture.CreatedCompensations);
        Assert.Equal("Pending", compensation.Status);
        Assert.True(compensation.Metadata.ContainsKey("Runtime.Compensation.Delivery.Command"));
        Assert.Equal(OrchestrationInstanceStatus.Compensating, instance.Status);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "CompensationDispatchDeferred");
        Assert.DoesNotContain(fixture.Transitions, transition => transition.TransitionType == "InstanceCompensated");
    }

    [Fact]
    public async Task HandleAsyncCancelsUndeliveredForwardDispatchesBeforeStartingCompensation()
    {
        var fixture = new CompensationFixture();
        var instance = CreateInstance();
        var stage = StageExecution(instance.Id);
        fixture.Arrange(instance, [], [stage], CreateResolvedArtifact(
            instance.RuntimeOrchestrationArtifactId,
            Stage("stage-one")));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        await fixture.DispatchCancellationCoordinator.Received(1).CancelPendingAsync(
            instance,
            Arg.Is<string>(reason => reason.Contains("entered compensation", StringComparison.OrdinalIgnoreCase)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitGraphWhenPlanRepositoryIsNotConfigured()
    {
        var fixture = new CompensationFixture(configurePlanRepository: false);
        var instance = CreateInstance();
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo"))],
            []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Contains(
            "compensation-plan repository",
            instance.ErrorSummary,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanFailed");
        Assert.Empty(fixture.CreatedCompensations);
    }

    [Fact]
    public async Task HandleAsyncCompletesInstanceWhenDurableExplicitPlanAlreadyCompleted()
    {
        var fixture = new CompensationFixture();
        var instance = CreateInstance();
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo"))],
            []);
        fixture.SetPlanExecution(instance, plan, "Completed");
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "InstanceCompensated" &&
            transition.Message.Contains("already completed", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(fixture.CreatedCompensations);
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitPlanWhenStageConditionCannotBeEvaluated()
    {
        var fixture = new CompensationFixture();
        fixture.ConditionEvaluator
            .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OrchestrationConditionEvaluationResult.Failure(
                "ConditionFailed",
                "The compensation stage condition failed.")));
        var instance = CreateInstance();
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo"))],
            []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Failed", fixture.PlanExecution?.Status);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanFailed" &&
            transition.Message.Contains("ConditionFailed", StringComparison.Ordinal));
        Assert.Empty(fixture.CreatedCompensations);
    }

    [Fact]
    public async Task HandleAsyncSkipsStageWhenItsConditionIsFalseAndContinuesTheGraph()
    {
        var fixture = new CompensationFixture();
        fixture.ConditionEvaluator
            .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OrchestrationConditionEvaluationResult.Success(false)));
        var instance = CreateInstance();
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", ExplicitCompensationTask("undo"))],
            []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal("Completed", fixture.PlanExecution?.Status);
        Assert.Empty(fixture.CreatedCompensations);
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitPlanWhenParallelGroupIsMissing()
    {
        var fixture = new CompensationFixture();
        var instance = CreateInstance();
        var missingGroupId = Id.New();
        var task = ExplicitCompensationTask("undo", parallelGroupId: missingGroupId);
        var plan = ExplicitPlan([ExplicitCompensationStage("rollback", task)], []);
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Failed", fixture.PlanExecution?.Status);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanFailed" &&
            transition.Message.Contains("CompensationParallelGroupMissing", StringComparison.Ordinal));
        Assert.Empty(fixture.CreatedCompensations);
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitPlanWhenParallelDispatchFailsTerminally()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        fixture.Dispatcher
            .DispatchAsync(Arg.Any<RemoteCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("Broker unavailable.")));
        var instance = CreateInstance();
        var groupId = Id.New();
        var stage = ExplicitCompensationStage(
            "rollback",
            ExplicitCompensationTask("undo-one", 1, groupId),
            ExplicitCompensationTask("undo-two", 2, groupId)) with
        {
            ParallelGroups = [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2)]
        };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([stage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Failed", fixture.PlanExecution?.Status);
        Assert.Equal(2, fixture.CreatedCompensations.Count);
        Assert.All(fixture.UpdatedCompensations, compensation =>
            Assert.Equal("Failed", compensation.Status));
        Assert.DoesNotContain(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanCompleted");
    }

    [Fact]
    public async Task HandleAsyncNavigatesFromTaskBranchWithoutExecutingSkippedStage()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var firstTask = ExplicitCompensationTask("undo-first");
        var skippedTask = ExplicitCompensationTask("undo-skipped");
        var targetTask = ExplicitCompensationTask("undo-target");
        var targetStage = ExplicitCompensationStage("target", targetTask) with { Order = 3 };
        var firstStage = ExplicitCompensationStage("first", firstTask) with
        {
            Order = 1,
            BranchRules =
            [
                new BranchRuleArtifact(
                    Id.New(),
                    ElementType.Task,
                    firstTask.Id,
                    null!,
                    ElementType.Stage,
                    targetStage.Id)
            ]
        };
        var skippedStage = ExplicitCompensationStage("skipped", skippedTask) with { Order = 2 };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([firstStage, skippedStage, targetStage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal(
            [firstTask.Id, targetTask.Id],
            fixture.CreatedCompensations.Select(execution => execution.CompensationTaskDefinitionId).ToArray());
    }

    [Fact]
    public async Task HandleAsyncFailsExplicitPlanWhenBranchTargetsUnsupportedElement()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var task = ExplicitCompensationTask("undo");
        var stage = ExplicitCompensationStage("rollback", task) with
        {
            BranchRules =
            [
                new BranchRuleArtifact(
                    Id.New(),
                    ElementType.Task,
                    task.Id,
                    null!,
                    ElementType.Task,
                    task.Id)
            ]
        };
        fixture.Arrange(instance, [], [], CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            ExplicitPlan([stage], []),
            Stage("forward", MessagingTask("work"))));

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Failed, instance.Status);
        Assert.Equal("Failed", fixture.PlanExecution?.Status);
        Assert.Contains(fixture.Transitions, transition =>
            transition.TransitionType == "CompensationPlanFailed" &&
            transition.Message.Contains("CompensationBranchTargetTypeNotSupported", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleAsyncDoesNotGuessTriggerForLegacyInstanceWithMultipleTriggers()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var first = Trigger("orders.created"); var second = Trigger("orders.cancelled");
        var firstTask = ExplicitCompensationTask("undo-created");
        var secondTask = ExplicitCompensationTask("undo-cancelled", order: 2);
        var plan = ExplicitPlan([ExplicitCompensationStage("rollback", firstTask, secondTask)],
        [
            new CompensationRelationArtifact(Id.New(), ForwardElementType.Trigger, first.Id, firstTask.Id),
            new CompensationRelationArtifact(Id.New(), ForwardElementType.Trigger, second.Id, secondTask.Id)
        ]);
        var resolved = CreateResolvedArtifactWithPlan(instance.RuntimeOrchestrationArtifactId, plan, Stage("forward", MessagingTask("work")));
        fixture.Arrange(instance, [], [], new ResolvedOrchestrationArtifact
        { RuntimeArtifact = resolved.RuntimeArtifact, Artifact = resolved.Artifact with { TriggerBindings = [first, second] } });

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(instance.Id, instance.RuntimeOrchestrationArtifactId.ToString(), "{}"));

        Assert.Empty(fixture.CreatedCompensations);
        Assert.False(instance.Metadata.ContainsKey("TriggerBindingId"));
    }

    [Fact]
    public async Task HandleAsyncUsesSingleEnabledTriggerWhenMetadataHasNoTriggerIdentity()
    {
        var fixture = new CompensationFixture();
        fixture.AdapterRegistry.Adapter = new RecordingTaskRuntimeAdapter();
        var instance = CreateInstance();
        var trigger = Trigger("orders.cancelled");
        var task = ExplicitCompensationTask("undo-trigger");
        var plan = ExplicitPlan(
            [ExplicitCompensationStage("rollback", task)],
            [new CompensationRelationArtifact(
                Id.New(),
                ForwardElementType.Trigger,
                trigger.Id,
                task.Id)]);
        var resolved = CreateResolvedArtifactWithPlan(
            instance.RuntimeOrchestrationArtifactId,
            plan,
            Stage("forward", MessagingTask("work")));
        fixture.Arrange(instance, [], [], new ResolvedOrchestrationArtifact
        {
            RuntimeArtifact = resolved.RuntimeArtifact,
            Artifact = resolved.Artifact with { TriggerBindings = [trigger] }
        });

        await fixture.Handler.HandleAsync(new CompensateInstanceDecision(
            instance.Id,
            instance.RuntimeOrchestrationArtifactId.ToString(),
            "{}"));

        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal(task.Id, Assert.Single(fixture.CreatedCompensations).CompensationTaskDefinitionId);
    }

    [Fact]
    public void PrivateCompensationHelpersHandleFallbacksAndNullDiagnostics()
    {
        var instance = CreateInstance();
        instance.SagaId = " ";
        var trigger = new TriggerBindingArtifact(
            Id.New(),
            TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "orders.created", new SemanticVersion(1, 0, 0)),
            true,
            null!,
            Compensation("commands.undo", onErrorPolicy: OnErrorPolicy.Continue));
        var metadata = new Dictionary<string, JsonNode>();

        var sagaId = InvokePrivateStatic<string>("GetSagaId", instance);
        var task = InvokePrivateStatic<TaskArtifact>("CreateTriggerCompensationTask", trigger, "trigger.orders.created");
        InvokePrivateStatic<object?>("CopyDiagnostics", metadata, null!, "Condition");
        InvokePrivateStatic<object?>(
            "CopyDiagnostics",
            metadata,
            new Dictionary<string, JsonNode>
            {
                ["nullable"] = null!,
                ["path"] = JsonValue.Create("$.customer")!
            },
            "Transformation");

        Assert.Equal(instance.Id.ToString(), sagaId);
        Assert.NotNull(task);
        Assert.Equal("trigger.orders.created", task!.Name);
        Assert.Equal(OnErrorPolicy.Continue, task.OnErrorPolicy);
        Assert.True(metadata.ContainsKey("Transformation.nullable"));
        Assert.Null(metadata["Transformation.nullable"]);
        Assert.Equal("$.customer", metadata["Transformation.path"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Completed", OnErrorPolicy.Stop, true)]
    [InlineData("Skipped", OnErrorPolicy.Stop, true)]
    [InlineData("Failed", OnErrorPolicy.Continue, true)]
    [InlineData("Failed", OnErrorPolicy.Stop, false)]
    [InlineData("Pending", OnErrorPolicy.Stop, false)]
    public void ExistingCompensationResolutionHonorsTerminalStatusAndErrorPolicy(
        string status,
        OnErrorPolicy onErrorPolicy,
        bool expected)
    {
        var execution = new CompensationExecution
        {
            CompensationTaskKey = "undo",
            Status = status
        };
        var artifact = Compensation("commands.undo", onErrorPolicy: onErrorPolicy);

        var result = InvokePrivateStatic<bool>("ResolveExistingCompensation", execution, artifact);

        Assert.Equal(expected, result);
    }

    private static OrchestrationInstance CreateInstance()
        => new()
        {
            Id = Id.New(),
            OrchestrationDefinitionKey = "order.flow",
            RuntimeOrchestrationArtifactId = Id.New(),
            TriggerIntakeId = Id.New(),
            CorrelationId = "correlation-1",
            SagaId = "saga-1",
            ExecutionKey = "execution-1",
            Status = OrchestrationInstanceStatus.Failed,
            CurrentStageKey = "stage-one",
            CurrentTaskKey = "task-one",
            StartedOnUtc = DateTime.UtcNow.AddMinutes(-10),
            LastUpdatedOnUtc = DateTime.UtcNow.AddMinutes(-1),
            FailedOnUtc = DateTime.UtcNow.AddMinutes(-1),
            ErrorSummary = "task failed",
            SnapshotPayload = JsonNode.Parse("""{"value":"snapshot"}""")!
        };

    private static StageExecution StageExecution(Id instanceId)
        => new()
        {
            Id = Id.New(),
            OrchestrationInstanceId = instanceId,
            StageKey = "stage-one",
            Order = 1,
            Status = StageExecutionStatus.Completed,
            CompletedOnUtc = DateTime.UtcNow.AddMinutes(-2)
        };

    private static TaskExecution CompletedTask(
        Id instanceId,
        Id stageExecutionId,
        string taskKey,
        DateTime? completedOnUtc = null)
        => new()
        {
            Id = Id.New(),
            OrchestrationInstanceId = instanceId,
            StageExecutionId = stageExecutionId,
            TaskKey = taskKey,
            TaskKind = TaskKind.Messaging,
            Status = TaskExecutionStatus.Completed,
            CompletedOnUtc = completedOnUtc ?? DateTime.UtcNow.AddMinutes(-1),
            LastAttemptNumber = 1,
            CorrelationId = "task-correlation"
        };

    private static ResolvedOrchestrationArtifact CreateResolvedArtifact(Id artifactId, params StageArtifact[] stages)
    {
        var artifact = new OrchestrationArtifact(
            Id.New(),
            Id.New(),
            "order.flow",
            "Order Flow",
            "sales",
            new SemanticVersion(1, 0, 0),
            new Checksum("checksum"),
            Array.Empty<TriggerBindingArtifact>(),
            Array.Empty<VariableDefinitionArtifact>(),
            stages);

        return new ResolvedOrchestrationArtifact
        {
            RuntimeArtifact = new RuntimeOrchestrationArtifact
            {
                Id = artifactId,
                OrchestrationDefinitionKey = artifact.Key,
                ArtifactType = "orchestration.deploy",
                Version = artifact.Version,
                ArtifactChecksum = artifact.Checksum,
                ArtifactPayload = JsonNode.Parse("""{}""")!
            },
            Artifact = artifact
        };
    }

    private static ResolvedOrchestrationArtifact CreateResolvedArtifactWithPlan(
        Id artifactId,
        CompensationPlanArtifact plan,
        params StageArtifact[] stages)
    {
        var resolved = CreateResolvedArtifact(artifactId, stages);
        return new ResolvedOrchestrationArtifact
        {
            RuntimeArtifact = resolved.RuntimeArtifact,
            Artifact = resolved.Artifact with { CompensationPlan = plan }
        };
    }

    private static CompensationPlanArtifact ExplicitPlan(
        IReadOnlyList<CompensationStageArtifact> stages,
        IReadOnlyList<CompensationRelationArtifact> relations)
        => new(Id.New(), stages, relations);

    private static CompensationStageArtifact ExplicitCompensationStage(
        string key,
        params CompensationTaskArtifact[] tasks)
        => new(
            Id.New(),
            key,
            key,
            1,
            true,
            null!,
            tasks,
            Array.Empty<ParallelGroupArtifact>(),
            Array.Empty<BranchRuleArtifact>());

    private static CompensationTaskArtifact ExplicitCompensationTask(
        string key,
        int order = 1,
        Id? parallelGroupId = null)
        => new(
            Id.New(),
            key,
            key,
            order,
            string.Empty,
            TaskKind.Messaging,
            parallelGroupId.HasValue ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential,
            parallelGroupId,
            null!,
            null!,
            MessagingConfiguration($"commands.{key}"),
            null!,
            null!,
            OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget,
            true);

    private static TriggerBindingArtifact Trigger(string topic)
        => new(
            Id.New(),
            TriggerType.Event,
            new EventTriggerChannelArtifact(null!, topic, new SemanticVersion(1, 0, 0)),
            true,
            topic,
            null!);

    private static StageArtifact Stage(string key, params TaskArtifact[] tasks)
        => new(
            Id.New(),
            key,
            key,
            1,
            true,
            null!,
            tasks,
            Array.Empty<ParallelGroupArtifact>(),
            Array.Empty<BranchRuleArtifact>());

    private static TaskArtifact MessagingTask(string key)
        => new(
            Id.New(),
            key,
            key,
            1,
            string.Empty,
            TaskKind.Messaging,
            TaskExecutionMode.Sequential,
            null,
            null!,
            null!,
            MessagingConfiguration("orders.forward"),
            null!,
            null!,
            OnErrorPolicy.Stop,
            null!,
            TaskDispatchType.FireAndWaitCallback,
            true);

    private static CompensationArtifact Compensation(
        string topic,
        TransformationArtifact? transformation = null,
        OnErrorPolicy onErrorPolicy = OnErrorPolicy.Stop)
        => new(
            TaskKind.Messaging,
            transformation,
            null!,
            MessagingConfiguration(topic),
            null!,
            null!,
            TaskDispatchType.FireAndForget,
            onErrorPolicy);

    private static ExecutionConditionArtifact EnabledCondition()
        => new(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("payload.enabled")))
        {
            IsEnabled = true
        };

    private static MessagingTaskConfigurationArtifact MessagingConfiguration(string topic)
        => new(topic, new SemanticVersion(1, 0, 0), null!);

    private static T? InvokePrivateStatic<T>(string methodName, params object?[] arguments)
    {
        var method = typeof(CompensateInstanceDecisionHandler).GetMethod(
            methodName,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        return (T?)method.Invoke(null, arguments);
    }

    private sealed class CompensationFixture
    {
        public CompensationFixture(bool configurePlanRepository = true)
        {
            InstanceRepository.Update(Arg.Any<OrchestrationInstance>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            CompensationRepository
                .Create(Arg.Do<CompensationExecution>(execution => CreatedCompensations.Add(execution)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            CompensationPlanRepository
                .TryGetByInstanceId(Arg.Any<Id>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(PlanExecution));
            CompensationPlanRepository
                .Create(Arg.Do<CompensationPlanExecution>(execution => PlanExecution = execution), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            CompensationPlanRepository
                .Update(Arg.Do<CompensationPlanExecution>(execution => PlanExecution = execution), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            CompensationRepository
                .Update(Arg.Do<CompensationExecution>(execution => UpdatedCompensations.Add(execution)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            TransitionRepository
                .Create(Arg.Do<ExecutionTransition>(transition => Transitions.Add(transition)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            Dispatcher
                .DispatchAsync(Arg.Do<RemoteCommand>(command => RemoteCommands.Add(command)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            ConditionEvaluator
                .EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OrchestrationConditionEvaluationResult.Success(true)));
            PayloadContextFactory
                .Create(
                    Arg.Any<OrchestrationInstance>(),
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<IReadOnlyCollection<MetadataDescriptorArtifact>>())
                .Returns(call => new OrchestrationPayloadContext
                {
                    StageKey = (string)call[1],
                    TaskKey = (string)call[2],
                    ContextPayload = JsonNode.Parse("""{}""")!,
                    TriggerPayload = JsonNode.Parse("""{}""")!
                });
            TransformationExecutor
                .TransformAsync(Arg.Any<OrchestrationTransformationRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OrchestrationTransformationResult.Success(JsonNode.Parse("""{"value":"transformed"}""")!)));

            Handler = new CompensateInstanceDecisionHandler(
                ArtifactResolver,
                InstanceRepository,
                StageRepository,
                TaskRepository,
                CompensationRepository,
                TransitionRepository,
                Dispatcher,
                AdapterRegistry,
                ConditionEvaluator,
                PayloadContextFactory,
                TransformationExecutor,
                dispatchCancellationCoordinator: DispatchCancellationCoordinator,
                compensationPlanRepository: configurePlanRepository ? CompensationPlanRepository : null);
        }

        public IRuntimeArtifactResolver ArtifactResolver { get; } =
            Substitute.For<IRuntimeArtifactResolver>();

        public IOrchestrationInstanceRepository InstanceRepository { get; } =
            Substitute.For<IOrchestrationInstanceRepository>();

        public IStageExecutionRepository StageRepository { get; } =
            Substitute.For<IStageExecutionRepository>();

        public ITaskExecutionRepository TaskRepository { get; } =
            Substitute.For<ITaskExecutionRepository>();

        public ICompensationExecutionRepository CompensationRepository { get; } =
            Substitute.For<ICompensationExecutionRepository>();

        public ICompensationPlanExecutionRepository CompensationPlanRepository { get; } =
            Substitute.For<ICompensationPlanExecutionRepository>();

        public CompensationPlanExecution? PlanExecution { get; private set; }

        public IExecutionTransitionRepository TransitionRepository { get; } =
            Substitute.For<IExecutionTransitionRepository>();

        public IRemoteCommandDispatcher Dispatcher { get; } =
            Substitute.For<IRemoteCommandDispatcher>();

        public TestTaskRuntimeAdapterRegistry AdapterRegistry { get; } = new();

        public IOrchestrationConditionEvaluator ConditionEvaluator { get; } =
            Substitute.For<IOrchestrationConditionEvaluator>();

        public IOrchestrationPayloadContextFactory PayloadContextFactory { get; } =
            Substitute.For<IOrchestrationPayloadContextFactory>();

        public IOrchestrationTransformationExecutor TransformationExecutor { get; } =
            Substitute.For<IOrchestrationTransformationExecutor>();

        public IOrchestrationDispatchCancellationCoordinator DispatchCancellationCoordinator { get; } =
            Substitute.For<IOrchestrationDispatchCancellationCoordinator>();

        public CompensateInstanceDecisionHandler Handler { get; }

        public List<CompensationExecution> CreatedCompensations { get; } = [];

        public List<CompensationExecution> UpdatedCompensations { get; } = [];

        public List<ExecutionTransition> Transitions { get; } = [];

        public List<RemoteCommand> RemoteCommands { get; } = [];

        public void SetPlanExecution(
            OrchestrationInstance instance,
            CompensationPlanArtifact plan,
            string status)
        {
            PlanExecution = new CompensationPlanExecution
            {
                Id = Id.New(),
                OrchestrationInstanceId = instance.Id,
                RuntimeArtifactId = instance.RuntimeOrchestrationArtifactId,
                CompensationPlanId = plan.Id,
                Status = status,
                StartedOnUtc = DateTime.UtcNow.AddMinutes(-1),
                LastUpdatedOnUtc = DateTime.UtcNow
            };
        }

        public void Arrange(
            OrchestrationInstance instance,
            IReadOnlyCollection<TaskExecution> completedTasks,
            IReadOnlyCollection<StageExecution> stages,
            ResolvedOrchestrationArtifact resolvedArtifact)
        {
            InstanceRepository
                .GetById(instance.Id, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(instance));
            TaskRepository
                .GetByInstanceId(instance.Id, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(completedTasks));
            ArtifactResolver
                .ResolveAsync(instance.RuntimeOrchestrationArtifactId.ToString(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resolvedArtifact));

            foreach (var stage in stages)
            {
                StageRepository
                    .GetById(stage.Id, Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(stage));
            }
        }
    }

    private sealed class TestTaskRuntimeAdapterRegistry : ITaskRuntimeAdapterRegistry
    {
        public ITaskRuntimeAdapter? Adapter { get; set; }

        public bool TryGet(TaskKind taskKind, out ITaskRuntimeAdapter adapter)
        {
            adapter = Adapter!;
            return adapter is not null && taskKind == adapter.TaskKind;
        }
    }

    private sealed class RecordingTaskRuntimeAdapter : ITaskRuntimeAdapter
    {
        public TaskKind TaskKind => TaskKind.Messaging;

        public bool ThrowOnDestination { get; init; }

        public RuntimeArtifactCompatibilityValidationResult ValidateTask(TaskArtifact task, string stageKey)
            => throw new NotSupportedException();

        public RuntimeArtifactCompatibilityValidationResult ValidateCompensation(TaskArtifact task, string stageKey)
            => throw new NotSupportedException();

        public string GetDestination(TaskArtifact task)
            => throw new NotSupportedException();

        public string GetCompensationDestination(CompensationArtifact compensation)
            => ThrowOnDestination ? throw new InvalidOperationException("Destination unavailable.") : "commands.undo";

        public Task<TaskRuntimeCommandDescriptor> BuildCommandAsync(
            TaskRuntimeCommandRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<TaskRuntimeCommandDescriptor> BuildCompensationCommandAsync(
            TaskRuntimeCompensationCommandRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskRuntimeCommandDescriptor
            {
                Transport = RemoteCommandTransport.Messaging,
                SettingsPayload = """{"topic":"commands.undo"}"""
            });
    }
}
