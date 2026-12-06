using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Execution;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

public sealed class EvaluateParallelGroupDecisionHandlerTests
{
    [Fact]
    public async Task FalseConditionSkipsWholeGroupAndTracksDurableExecutions()
    {
        var fixture = new Fixture(OrchestrationConditionEvaluationResult.Success(false));
        var decision = fixture.Decision("first", "second");

        await fixture.Handler.HandleAsync(decision);

        Assert.Equal(2, fixture.CreatedTasks.Count);
        Assert.All(fixture.CreatedTasks, task =>
        {
            Assert.Equal(TaskExecutionStatus.Skipped, task.Status);
            Assert.True(task.WasSkipped);
            Assert.False(task.ExecutionConditionResult);
            Assert.Equal(decision.Group.Id, task.ParallelGroupId);
        });
        Assert.Equal(2, fixture.Instance.CompletedTaskCount);
        Assert.True(fixture.Stage.Metadata[EvaluateParallelGroupDecision.ResultMetadataKey(decision.Group.Id)]!.GetValue<bool>() == false);
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "ParallelGroupSkipped");
        Assert.True(decision.State!.TryGetTasks(fixture.Stage.Id, out var tracked));
        Assert.Equal(2, tracked.Count);
    }

    [Fact]
    public async Task TrueConditionRecordsReadyTransitionWithoutCreatingTaskExecutions()
    {
        var fixture = new Fixture(OrchestrationConditionEvaluationResult.Success(true));
        var decision = fixture.Decision("first");

        await fixture.Handler.HandleAsync(decision);

        Assert.Empty(fixture.CreatedTasks);
        Assert.True(fixture.Stage.Metadata[EvaluateParallelGroupDecision.ResultMetadataKey(decision.Group.Id)]!.GetValue<bool>());
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "ParallelGroupConditionPassed");
        Assert.Equal(OrchestrationInstanceStatus.Running, fixture.Instance.Status);
    }

    [Fact]
    public async Task EvaluationFailureFailsStageAndInstance()
    {
        var fixture = new Fixture(OrchestrationConditionEvaluationResult.Failure("INVALID_CONDITION", "could not evaluate"));

        await fixture.Handler.HandleAsync(fixture.Decision("first"));

        Assert.Equal(StageExecutionStatus.Failed, fixture.Stage.Status);
        Assert.Equal(OrchestrationInstanceStatus.Failed, fixture.Instance.Status);
        Assert.Equal("could not evaluate", fixture.Stage.ErrorSummary);
        Assert.Equal("INVALID_CONDITION", fixture.Stage.Metadata.Single(pair => pair.Key.EndsWith(".ErrorCode", StringComparison.Ordinal)).Value!.GetValue<string>());
        Assert.Contains(fixture.Transitions, transition => transition.TransitionType == "ParallelGroupConditionFailed");
    }

    [Fact]
    public async Task ExistingConditionResultMakesHandlerIdempotent()
    {
        var fixture = new Fixture(OrchestrationConditionEvaluationResult.Success(true));
        var decision = fixture.Decision("first");
        fixture.Stage.Metadata[EvaluateParallelGroupDecision.ResultMetadataKey(decision.Group.Id)] = JsonValue.Create(true);

        await fixture.Handler.HandleAsync(decision);

        await fixture.Evaluator.DidNotReceiveWithAnyArgs().EvaluateAsync(default!, default);
        Assert.Empty(fixture.Transitions);
    }

    private sealed class Fixture
    {
        private readonly IOrchestrationInstanceRepository _instances = Substitute.For<IOrchestrationInstanceRepository>();
        private readonly IStageExecutionRepository _stages = Substitute.For<IStageExecutionRepository>();
        private readonly ITaskExecutionRepository _tasks = Substitute.For<ITaskExecutionRepository>();
        private readonly IExecutionTransitionRepository _transitions = Substitute.For<IExecutionTransitionRepository>();
        private readonly IOrchestrationPayloadContextFactory _payloads = Substitute.For<IOrchestrationPayloadContextFactory>();

        public Fixture(OrchestrationConditionEvaluationResult evaluation)
        {
            Instance = new OrchestrationInstance
            {
                Id = Id.New(), OrchestrationDefinitionKey = "orders", RuntimeOrchestrationArtifactId = Id.New(),
                TriggerIntakeId = Id.New(), CorrelationId = "correlation", SagaId = "saga", ExecutionKey = "execution",
                Status = OrchestrationInstanceStatus.Running, CurrentStageKey = "prepare", CurrentTaskKey = string.Empty,
                StartedOnUtc = DateTime.UtcNow, LastUpdatedOnUtc = DateTime.UtcNow, TotalTaskCount = 2, CompletedTaskCount = 0
            };
            Stage = new StageExecution
            {
                Id = Id.New(), OrchestrationInstanceId = Instance.Id, StageKey = "prepare", Order = 0,
                Status = StageExecutionStatus.Running, StartedOnUtc = DateTime.UtcNow
            };
            Evaluator.EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(evaluation));
            _payloads.Create(Arg.Any<OrchestrationInstance>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<IReadOnlyCollection<MetadataDescriptorArtifact>>())
                .Returns(new OrchestrationPayloadContext
                {
                    StageKey = "prepare", TaskKey = "group", ContextPayload = new JsonObject(), TriggerPayload = new JsonObject()
                });
            _tasks.Create(Arg.Do<TaskExecution>(task => CreatedTasks.Add(task)), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            _transitions.Create(Arg.Do<ExecutionTransition>(transition => Transitions.Add(transition)), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            _instances.Update(Arg.Any<OrchestrationInstance>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            _stages.Update(Arg.Any<StageExecution>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            Handler = new EvaluateParallelGroupDecisionHandler(_instances, _stages, _tasks, _transitions, Evaluator, _payloads);
        }

        public OrchestrationInstance Instance { get; }
        public StageExecution Stage { get; }
        public IOrchestrationConditionEvaluator Evaluator { get; } = Substitute.For<IOrchestrationConditionEvaluator>();
        public EvaluateParallelGroupDecisionHandler Handler { get; }
        public List<TaskExecution> CreatedTasks { get; } = [];
        public List<ExecutionTransition> Transitions { get; } = [];

        public EvaluateParallelGroupDecision Decision(params string[] taskKeys)
        {
            var groupId = Id.New();
            var state = new OrchestrationDecisionState(Instance);
            state.SetTasks(Stage.Id, []);
            return new EvaluateParallelGroupDecision(
                Instance.Id,
                Stage.Id,
                Stage.StageKey,
                new ParallelGroupArtifact(
                    groupId,
                    ParallelJoinPolicy.WaitAll,
                    null,
                    "Checks",
                    ExecutionCondition: new ExecutionConditionArtifact(
                        EngineType.DSL,
                        new DslConditionConfigurationArtifact(new Expression("payload.enabled"))) { IsEnabled = true }),
                taskKeys.Select((key, order) => new TaskArtifact(
                    Id.New(), key, key, order, string.Empty, TaskKind.Messaging, TaskExecutionMode.Parallel,
                    groupId, null!, null!, null!, null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndForget, true)).ToArray(),
                "{}")
            {
                Instance = Instance,
                StageExecution = Stage,
                State = state
            };
        }
    }
}
