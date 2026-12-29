namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Abstractions;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Promotion;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using NSubstitute;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Branching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

public sealed class TriggerPortRuntimeTests
{
    private static readonly SemanticVersion Version = new(1, 0, 0);
    private static readonly SchemaBindingArtifact Schema = new(Id.New(), ElementType.Orchestration, Id.New(),
        Id.New(), "order", Version, Id.New(), true)
    {
        RegistryProviderKey = "registry",
        Snapshot = new SchemaContractSnapshotArtifact
        {
            RegistryProviderKey = "registry", ContractKey = "order", ContractVersion = "1.0.0", ContentHash = "v1"
        }
    };

    private static TaskArtifact Work(string key) => new(Id.New(), key, key, 0, "", TaskKind.Messaging,
        default, null, null!, null!, new MessagingTaskConfigurationArtifact(key, Version, Schema),
        null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndWaitCallback, true);

    private static StageArtifact Scope(string key, params TaskArtifact[] tasks) =>
        new(Id.New(), key, key, 0, true, null!, tasks, [], []);

    private static OrchestrationArtifact Build(bool parallel)
    {
        var left = Work("left");
        var right = Work("right");
        var a = Scope("a", left, Work("unselected"));
        var b = Scope("b", right);
        var start = Scope("start");
        var end = Scope("end");
        var first = Id.New();
        var second = Id.New();
        var graph = new TriggerPathGraphArtifact([start.Id, a.Id, b.Id, left.Id, right.Id, end.Id],
            [new(start.Id, a.Id), new(a.Id, left.Id), new(b.Id, right.Id), new(left.Id, end.Id),
                new(right.Id, end.Id), .. parallel ? new TriggerPathEdgeArtifact[] { new(start.Id, b.Id) } : []],
            parallel ? [new(first, start.Id)] : [new(first, start.Id), new(second, b.Id)])
        {
            Terminals = [new(end.Id, TriggerPathTerminalOutcome.Success)],
            Joins = [new(new(end.Id, TriggerEventPortKind.StageEntered), [left.Id, right.Id],
                parallel ? TriggerJoinMode.AllActive : TriggerJoinMode.Exclusive, Schema, parallel ? left.Id : null)]
        };
        StageArtifact[] stages = [start, a, b, end];
        var triggers = graph.Entries.Select(e => new TriggerBindingArtifact(e.Trigger, TriggerType.Event,
            new EventTriggerChannelArtifact(Schema, "orders", Version), true)).ToArray();
        return new OrchestrationArtifact(Id.New(), Id.New(), "order", "Order", "sales", Version,
            new Checksum("test"), triggers, [], stages)
        {
            TriggerPathGraph = graph,
            TriggerEventPlans = triggers.Select(t => TriggerEventGraph.Expand(graph, t.Id, stages.Select(s => s.Id),
                stages.SelectMany(s => s.TaskDefinitions.Select(task => (task.Id, s.Id)))).Freeze()).ToArray()
        };
    }

    [Theory]
    [InlineData(false, false, "left")]
    [InlineData(false, true, "right")]
    [InlineData(true, false, "left")]
    [InlineData(true, true, "left")]
    public async Task PromotionThroughCompletionSurvivesRestartAndCallbackReplay(bool parallel, bool reverse, string expected)
    {
        var artifact = new DefaultRuntimeArtifactSerializer().Deserialize(JsonSerializer.Serialize(Build(parallel)));
        var trigger = artifact.TriggerBindings[!parallel && reverse ? 1 : 0];
        var runtime = new RuntimeOrchestrationArtifact
        {
            Id = Id.New(), OrchestrationDefinitionKey = artifact.Key, ArtifactType = "orchestration.deploy",
            Version = Version, ArtifactChecksum = artifact.Checksum, ArtifactPayload = JsonSerializer.SerializeToNode(artifact)!,
            Status = RuntimeOrchestrationArtifactStatus.Ready, IsActive = true
        };
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtime.Id, default).Returns(runtime);
        var resolver = new DefaultRuntimeArtifactResolver(artifacts, new DefaultRuntimeArtifactSerializer());
        var instances = Substitute.For<IOrchestrationInstanceRepository>();
        var stages = Substitute.For<IStageExecutionRepository>();
        var tasks = Substitute.For<ITaskExecutionRepository>();
        var attempts = Substitute.For<ITaskExecutionAttemptRepository>();
        var dispatches = Substitute.For<ITaskDispatchRepository>();
        var transitions = Substitute.For<IExecutionTransitionRepository>();
        var validator = Substitute.For<ITriggerPayloadValidator>();
        validator.ValidateAsync(Arg.Any<ResolvedOrchestrationArtifact>(), Arg.Any<JsonNode>(), Arg.Any<string>(), default)
            .Returns(OrchestrationValidationResult.Success());
        var payloads = new DefaultOrchestrationPayloadState();
        var promoter = new Promoter(resolver, instances, transitions, Substitute.For<IResolvedOrchestrationArtifactAccessor>(),
            payloads, validator);
        var promotion = await promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = runtime.Id.ToString(), IngressConfigurationKey = $"trigger:{trigger.Id}", Payload = JsonValue.Create("raw")
        });
        Assert.True(promotion.Success, promotion.ErrorMessage);
        var instance = promotion.Instance;
        Assert.Equal(parallel ? 2 : 1, instance.TotalTaskCount);
        var opened = new List<StageExecution>();
        var dispatched = new List<TaskExecution>();
        instances.GetById(instance.Id, default).Returns(_ => instance);
        stages.GetByInstanceId(instance.Id, default).Returns(_ => opened.ToArray());
        tasks.GetByInstanceId(instance.Id, default).Returns(_ => dispatched.ToArray());
        stages.When(s => s.Create(Arg.Any<StageExecution>(), default)).Do(call => opened.Add(call.Arg<StageExecution>()));
        var conditions = Substitute.For<IOrchestrationConditionEvaluator>();
        conditions.EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), default)
            .Returns(OrchestrationConditionEvaluationResult.Success(true));
        var context = new DefaultOrchestrationPayloadContextFactory();
        var start = new StartStageDecisionHandler(instances, stages, transitions, conditions, context);
        var finish = new CompleteStageDecisionHandler(instances, stages, transitions, Substitute.For<IOrchestrationBranchNavigator>());
        var transport = Substitute.For<ITaskAttemptDispatcher>();
        transport.When(t => t.DispatchAsync(Arg.Any<TaskAttemptDispatchRequest>(), default)).Do(call =>
        {
            var request = call.Arg<TaskAttemptDispatchRequest>();
            var task = new TaskExecution
            {
                Id = Id.New(), OrchestrationInstanceId = instance.Id, StageExecutionId = request.StageExecutionId,
                TaskKey = request.Task.Key, Status = TaskExecutionStatus.WaitingResponse
            };
            TriggerPortState.Track(instance, task, request.Task.Id);
            dispatched.Add(task);
        });
        var dispatch = new DispatchTaskDecisionHandler(instances, tasks, transitions, context, conditions, transport);
        var callback = new CompleteCallbackDecisionHandler(instances, stages, tasks, attempts, dispatches, transitions,
            payloads, resolver, Substitute.For<IOrchestrationValidationExecutor>());
        var check = Substitute.For<IOrchestrationSchemaSnapshotValidator>();
        check.ValidateAsync(Arg.Any<SchemaBindingArtifact>(), Arg.Any<JsonNode>(), "TriggerJoin", default)
            .Returns(OrchestrationValidationResult.Success());

        async Task Drain()
        {
            for (var cycle = 0; cycle < 20; cycle++)
            {
                instance = JsonSerializer.Deserialize<OrchestrationInstance>(JsonSerializer.Serialize(instance))!;
                var control = new DecisionControl(resolver, instances, stages, tasks, attempts, dispatches, payloads,
                    graphValidator: check);
                var decisions = await control.DecideAsync(new DecisionRequest
                {
                    ArtifactId = runtime.Id.ToString(),
                    MessageMetadata = new OrchestrationMessageMetadata { OrchestrationInstanceId = instance.Id.ToString() }
                }, default);
                if (decisions.Count == 0) return;
                foreach (var decision in decisions)
                    switch (decision)
                    {
                        case StartStageDecision enter:
                            if (enter.Stage.Key == "end") Assert.Equal(JsonSerializer.Serialize(expected), enter.Payload);
                            await start.HandleAsync(enter);
                            break;
                        case CompleteStageDecision exit: await finish.HandleAsync(exit); break;
                        case DispatchTaskDecision send: await dispatch.HandleAsync(send); break;
                        case CompleteInstanceDecision done:
                            await new CompleteInstanceDecisionHandler(instances, transitions).HandleAsync(done);
                            break;
                        default: throw new InvalidOperationException(decision.Kind);
                    }
            }
            Assert.Fail("Graph did not settle.");
        }

        await Drain();
        Assert.Equal(parallel ? 2 : 1, dispatched.Count);
        Assert.DoesNotContain(dispatched, t => t.TaskKey == "unselected");
        Assert.All(opened.Where(s => s.StageKey is "a" or "b"), s => Assert.Equal(StageExecutionStatus.Running, s.Status));
        foreach (var task in dispatched.OrderBy(t => t.TaskKey == "right" ^ reverse).ToArray())
        {
            Assert.DoesNotContain(opened, stage => stage.StageKey == "end");
            var attempt = new TaskExecutionAttempt { Id = Id.New(), TaskExecutionId = task.Id, Status = TaskExecutionStatus.WaitingResponse };
            var delivery = new TaskDispatch { Id = Id.New(), TaskExecutionAttemptId = attempt.Id, DispatchStatus = "WaitingResponse", DispatchType = "test" };
            var decision = new CompleteCallbackDecision(instance.Id, task.Id, delivery.Id, JsonSerializer.Serialize(task.TaskKey),
                new OrchestrationExecutionResultMetadata { Succeeded = true })
            {
                Instance = instance, TaskExecution = task, Attempt = attempt, Dispatch = delivery,
                StageExecution = opened.Single(s => s.Id == task.StageExecutionId)
            };
            await callback.HandleAsync(decision);
            await callback.HandleAsync(decision);
            await Drain();
        }
        Assert.Equal(OrchestrationInstanceStatus.Completed, instance.Status);
        Assert.Single(opened, stage => stage.StageKey == "end");
        Assert.Equal(parallel ? 2 : 1, dispatched.Count);
        Assert.Equal("raw", instance.SnapshotPayload["trigger"]!["payload"]!.GetValue<string>());
        var journal = TriggerEventJournalState.Read(instance).Freeze();
        Assert.Equal(journal.Plan.Ports.Count, journal.Events.Count);
    }

    [Theory]
    [InlineData("undeclared")]
    [InlineData("missing-source")]
    [InlineData("inactive-source")]
    [InlineData("exclusive-parallel")]
    [InlineData("wrong-port")]
    [InlineData("missing-edge")]
    [InlineData("wrong-schema")]
    [InlineData("missing-plan")]
    [InlineData("missing-terminal")]
    public void MigrationRejectsUnsafeGraphBeforePromotion(string fault)
    {
        var artifact = Build(fault != "inactive-source");
        var graph = artifact.TriggerPathGraph;
        var join = graph.Joins.Single();
        join = fault switch
        {
            "missing-source" => join with { PayloadSource = null },
            "inactive-source" => join with { Mode = TriggerJoinMode.AllActive, PayloadSource = join.Sources[0] },
            "exclusive-parallel" => join with { Mode = TriggerJoinMode.Exclusive, PayloadSource = null },
            "wrong-port" => join with { Target = join.Target with { Kind = TriggerEventPortKind.TaskStarted } },
            "missing-edge" => join with { Sources = [join.Sources[0], Id.New()] },
            "wrong-schema" => join with { CanonicalPayload = Schema with { Snapshot = Schema.Snapshot with { ContentHash = "v2" } } },
            _ => join
        };
        var invalid = artifact with
        {
            TriggerEventPlans = fault == "missing-plan" ? [] : artifact.TriggerEventPlans,
            TriggerPathGraph = graph with
            {
                Joins = fault == "undeclared" ? [] : [join],
                Terminals = fault == "missing-terminal" ? [] : graph.Terminals
            }
        };
        var migrator = new DefaultOrchestrationArtifactMigrator();
        if (fault == "missing-plan") Assert.Throws<NotSupportedException>(() => migrator.Migrate(invalid));
        else Assert.Throws<ArgumentException>(() => migrator.Migrate(invalid));
    }

    [Fact]
    public async Task AllActiveValidatesEvenTheNonForwardedValue()
    {
        var artifact = Build(true);
        var plan = new TriggerPortPlan(artifact, artifact.TriggerEventPlans.Single());
        var join = artifact.TriggerPathGraph.Joins.Single();
        var outputs = new JsonObject();
        foreach (var id in join.Sources)
            outputs[id.ToString()] = new JsonObject { ["payload"] = id == join.PayloadSource ? "valid" : "bad" };
        var instance = new OrchestrationInstance
        {
            Id = Id.New(), OrchestrationDefinitionKey = "test", SagaId = "s", ExecutionKey = "e", CorrelationId = "c",
            SnapshotPayload = new JsonObject
            {
                ["trigger"] = new JsonObject { ["payload"] = "raw" }, ["triggerGraphOutputs"] = outputs
            }
        };
        var validator = Substitute.For<IOrchestrationSchemaSnapshotValidator>();
        validator.ValidateAsync(Schema, Arg.Any<JsonNode>(), "TriggerJoin", default).Returns(call =>
            call.Arg<JsonNode>().GetValue<string>() == "valid" ? OrchestrationValidationResult.Success()
                : OrchestrationValidationResult.Failure("invalid", "bad payload"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            plan.InputAsync(instance, join.Target.Element, validator, default));
        Assert.Contains(join.Sources[1].ToString(), error.Message, StringComparison.Ordinal);
        Assert.False(instance.SnapshotPayload.AsObject().ContainsKey("triggerGraphInputs"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GateResumesFromRecordedStartAndNeverReplacesRawTrigger(bool succeeds)
    {
        var trigger = Id.New();
        var gate = new NormalizationGateArtifact(Id.New(), "normalize", Schema,
            [new("order", Schema, new TransformationArtifact(EngineType.DSL,
                new DslTransformationConfigurationArtifact { Dsl = "mapping" }) { IsEnabled = true })]);
        var stage = Scope("end");
        var graph = new TriggerPathGraphArtifact([gate.Id, stage.Id], [new(gate.Id, stage.Id)], [new(trigger, gate.Id)])
        {
            Terminals = [new(stage.Id, TriggerPathTerminalOutcome.Success)]
        };
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage.Id], [], [gate.Id]);
        var artifact = Build(false) with
        {
            TriggerPathGraph = graph, TriggerEventPlans = [plan.Freeze()], StageDefinitions = [stage],
            NormalizationGates = [gate], TriggerBindings = [new TriggerBindingArtifact(trigger, TriggerType.Event,
                new EventTriggerChannelArtifact(Schema, "orders", Version), true)]
        };
        var runtime = new RuntimeOrchestrationArtifact
        {
            Id = Id.New(), OrchestrationDefinitionKey = artifact.Key, ArtifactType = "orchestration.deploy",
            Version = Version, ArtifactChecksum = artifact.Checksum, ArtifactPayload = JsonSerializer.SerializeToNode(artifact)!,
            Status = RuntimeOrchestrationArtifactStatus.Ready, IsActive = true
        };
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        artifacts.GetById(runtime.Id, default).Returns(runtime);
        var resolver = new DefaultRuntimeArtifactResolver(artifacts, new DefaultRuntimeArtifactSerializer());
        var payloads = new DefaultOrchestrationPayloadState();
        var instance = new OrchestrationInstance
        {
            Id = Id.New(), RuntimeOrchestrationArtifactId = runtime.Id, OrchestrationVersion = Version.ToString(),
            OrchestrationDefinitionKey = artifact.Key, SagaId = "s", ExecutionKey = "e", CorrelationId = "c",
            SnapshotPayload = payloads.CreateInitialPayload(JsonValue.Create("raw"))
        };
        TriggerEventJournalState.Initialize(instance, plan);
        TriggerPortState.Start(instance, plan.Entry, JsonSerializer.Serialize("raw"), null);
        instance = JsonSerializer.Deserialize<OrchestrationInstance>(JsonSerializer.Serialize(instance))!;
        var executor = Substitute.For<IOrchestrationNormalizationGateExecutor>();
        executor.ExecuteAsync(Arg.Is<NormalizationGateExecutionRequest>(r => r.InputPayload.GetValue<string>() == "raw"),
            default).Returns(new NormalizationGateExecutionResult
            {
                Succeeded = succeeds, InputKey = "order", OutputContract = Schema.Snapshot,
                OutputPayload = JsonValue.Create("normalized"), ErrorCode = "mapping-failed"
            });
        var instances = Substitute.For<IOrchestrationInstanceRepository>();
        var request = new DecisionRequest
        {
            ArtifactId = runtime.Id.ToString(), PreparedInstance = instance,
            MessageMetadata = new OrchestrationMessageMetadata { OrchestrationInstanceId = instance.Id.ToString() }
        };
        var control = new DecisionControl(resolver, instances, Substitute.For<IStageExecutionRepository>(),
            Substitute.For<ITaskExecutionRepository>(), Substitute.For<ITaskExecutionAttemptRepository>(),
            Substitute.For<ITaskDispatchRepository>(), payloads, gateExecutor: executor);
        for (var replay = 0; replay < 2; replay++)
        {
            var decision = Assert.Single(await control.DecideAsync(request, default));
            if (succeeds)
                Assert.Equal(JsonSerializer.Serialize("normalized"), Assert.IsType<StartStageDecision>(decision).Payload);
            else
                Assert.IsType<CompensateInstanceDecision>(decision);
        }
        await executor.Received(1).ExecuteAsync(Arg.Any<NormalizationGateExecutionRequest>(), default);
        Assert.Equal(succeeds, TriggerEventJournalState.ReadGate(instance, gate.Id) is not null);
        Assert.Equal("raw", instance.SnapshotPayload["trigger"]!["payload"]!.GetValue<string>());
    }
}
