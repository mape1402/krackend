namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Tests.Runtime.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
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
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using NSubstitute;
using Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Instances;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Branching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

public sealed partial class TriggerPortRuntimeTests
{
    [Fact]
    public void ProductionMigrationValidatesAndRetainsTheFrozenGraph()
    {
        var artifact = Build(true);
        var migrated = new DefaultOrchestrationArtifactMigrator().Migrate(artifact);
        Assert.Equal(artifact.TriggerPathGraph, migrated.TriggerPathGraph);
        Assert.Equal(artifact.TriggerEventPlans, migrated.TriggerEventPlans);
        Assert.Contains(migrated.RequiredCapabilities, TriggerGraphRequirements.Matches);
    }

    private static readonly SemanticVersion Version = new(1, 0, 0);
    private static readonly SchemaBindingArtifact Schema = new(Id.New(), ElementType.Orchestration, Id.New(),
        Id.New(), "order", Version, Id.New(), true)
    {
        RegistryProviderKey = "registry",
        Snapshot = new SchemaContractSnapshotArtifact
        {
            RegistryProviderKey = "registry", ContractKey = "order", ContractVersion = "1.0.0", ContentHash = "v1",
            SchemaFormat = "JsonSchema",
            SchemaJson = """{"type":"object","properties":{"value":{"type":"string"}},"required":["value"]}"""
        }
    };

    private static TaskArtifact Work(string key) => new(Id.New(), key, key, 0, "", TaskKind.Messaging,
        default, null, null!, null!, new MessagingTaskConfigurationArtifact(key, Version, Schema) { ResponseSchemaBinding = Schema },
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
    [InlineData(true, false, "left", true)]
    [InlineData(true, true, "left", true)]
    public async Task PromotionThroughCompletionSurvivesRestartAndCallbackReplay(bool parallel, bool reverse, string expected,
        bool invalidJoin = false)
    {
        var artifact = Build(parallel);
        var trigger = artifact.TriggerBindings[!parallel && reverse ? 1 : 0];
        var runtime = new RuntimeOrchestrationArtifact
        {
            Id = Id.New(), OrchestrationDefinitionKey = artifact.Key, ArtifactType = "orchestration.deploy",
            Version = Version, ArtifactChecksum = artifact.Checksum, ArtifactPayload = JsonSerializer.SerializeToNode(artifact)!,
            Status = RuntimeOrchestrationArtifactStatus.Ready, IsActive = true
        };
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var provider = new ServiceCollection().AddLogging()
            .AddSingleton<IRuntimeHotStateStore, Krackend.Sagas.Orchestrations.Runtime.Storage.NoopRuntimeHotStateStore>()
            .AddOrchestratorRuntimeStorageEntityFramework(options => options.UseSqlite(connection))
            .BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<RuntimeDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.RuntimeOrchestrationArtifacts.Add(runtime);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var resolver = new DefaultRuntimeArtifactResolver(services.GetRequiredService<IRuntimeArtifactRepository>(),
            new DefaultRuntimeArtifactSerializer(new DefaultOrchestrationArtifactMigrator()));
        var instances = services.GetRequiredService<IOrchestrationInstanceRepository>();
        var stages = services.GetRequiredService<IStageExecutionRepository>();
        var tasks = services.GetRequiredService<ITaskExecutionRepository>();
        var attempts = services.GetRequiredService<ITaskExecutionAttemptRepository>();
        var dispatches = services.GetRequiredService<ITaskDispatchRepository>();
        var transitions = services.GetRequiredService<IExecutionTransitionRepository>();
        var transaction = new RuntimeStateTransaction(services.GetRequiredService<IRuntimeStorageUnitOfWork>());
        var validator = Substitute.For<ITriggerPayloadValidator>();
        validator.ValidateAsync(Arg.Any<ResolvedOrchestrationArtifact>(), Arg.Any<JsonNode>(), Arg.Any<string>(), default)
            .Returns(OrchestrationValidationResult.Success());
        var payloads = new DefaultOrchestrationPayloadState();
        var promoter = new Promoter(resolver, instances, transitions, Substitute.For<IResolvedOrchestrationArtifactAccessor>(),
            payloads, validator, stateTransaction: transaction);
        var promotion = await promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = runtime.Id.ToString(), IngressConfigurationKey = $"trigger:{trigger.Id}", Payload = JsonValue.Create("raw")
        });
        Assert.True(promotion.Success, promotion.ErrorMessage);
        var instance = promotion.Instance;
        Assert.Equal(parallel ? 2 : 1, instance.TotalTaskCount);
        var dispatched = new List<TaskExecution>();
        var conditions = Substitute.For<IOrchestrationConditionEvaluator>();
        conditions.EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), default)
            .Returns(OrchestrationConditionEvaluationResult.Success(true));
        var context = new DefaultOrchestrationPayloadContextFactory();
        var start = new StartStageDecisionHandler(instances, stages, transitions, conditions, context, transaction);
        var finish = new CompleteStageDecisionHandler(instances, stages, transitions, Substitute.For<IOrchestrationBranchNavigator>(), transaction);
        var transport = Substitute.For<ITaskAttemptDispatcher>();
        transport.DispatchAsync(Arg.Any<TaskAttemptDispatchRequest>(), default).Returns(call =>
        {
            var request = call.Arg<TaskAttemptDispatchRequest>();
            var task = new TaskExecution
            {
                Id = Id.New(), OrchestrationInstanceId = instance.Id, StageExecutionId = request.StageExecutionId,
                TaskKey = request.Task.Key, Status = TaskExecutionStatus.WaitingResponse
            };
            TriggerPortState.Track(instance, task, request.Task.Id);
            dispatched.Add(task);
            return transaction.ExecuteAsync(async token =>
            {
                await tasks.Create(task, token);
                await instances.Update(request.Instance, token);
            });
        });
        var dispatch = new DispatchTaskDecisionHandler(instances, tasks, transitions, context, conditions, transport);
        var callback = new CompleteCallbackDecisionHandler(instances, stages, tasks, attempts, dispatches, transitions,
            payloads, resolver, Substitute.For<IOrchestrationValidationExecutor>(), transaction);
        var check = Substitute.For<IOrchestrationSchemaSnapshotValidator>();
        check.ValidateAsync(Arg.Any<SchemaBindingArtifact>(), Arg.Any<JsonNode>(), "TriggerJoin", default)
            .Returns(call => invalidJoin && call.Arg<JsonNode>().GetValue<string>() == "right"
                ? OrchestrationValidationResult.Failure("invalid", "invalid")
                : OrchestrationValidationResult.Success());

        async Task Drain()
        {
            for (var cycle = 0; cycle < 20; cycle++)
            {
                db.ChangeTracker.Clear();
                instance = await instances.GetById(instance.Id);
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
                        case CompensateInstanceDecision when invalidJoin: return;
                        case StartStageDecision enter:
                            if (enter.Stage.Key == "end") Assert.Equal(JsonSerializer.Serialize(expected), enter.Payload);
                            await start.HandleAsync(enter);
                            break;
                        case CompleteStageDecision exit: await finish.HandleAsync(exit); break;
                        case DispatchTaskDecision send: await dispatch.HandleAsync(send); break;
                        case CompleteInstanceDecision done:
                            await new CompleteInstanceDecisionHandler(instances, transitions, transaction).HandleAsync(done);
                            break;
                        default: throw new InvalidOperationException(decision.Kind);
                    }
            }
            Assert.Fail("Graph did not settle.");
        }

        await Drain();
        Assert.Equal(parallel ? 2 : 1, dispatched.Count);
        Assert.DoesNotContain(dispatched, t => t.TaskKey == "unselected");
        var opened = await stages.GetByInstanceId(instance.Id);
        Assert.All(opened.Where(s => s.StageKey is "a" or "b"), s => Assert.Equal(StageExecutionStatus.Running, s.Status));
        foreach (var task in dispatched.OrderBy(t => t.TaskKey == "right" ^ reverse).ToArray())
        {
            opened = await stages.GetByInstanceId(instance.Id);
            Assert.DoesNotContain(opened, stage => stage.StageKey == "end");
            var attempt = new TaskExecutionAttempt { Id = Id.New(), TaskExecutionId = task.Id, Status = TaskExecutionStatus.WaitingResponse };
            var delivery = new TaskDispatch { Id = Id.New(), TaskExecutionAttemptId = attempt.Id, DispatchStatus = "WaitingResponse", DispatchType = "test" };
            attempt.DispatchId = delivery.Id;
            await attempts.Create(attempt);
            await dispatches.Create(delivery);
            var signal = new DecisionRequest
            {
                ArtifactId = runtime.Id.ToString(), Payload = JsonValue.Create(task.TaskKey),
                MessageMetadata = new OrchestrationMessageMetadata
                {
                    OrchestrationInstanceId = instance.Id.ToString(), TaskExecutionId = task.Id.ToString(),
                    DispatchId = delivery.Id.ToString()
                },
                ExecutionResultMetadata = new OrchestrationExecutionResultMetadata { Succeeded = true }
            };
            for (var duplicate = 0; duplicate < 2; duplicate++)
            {
                db.ChangeTracker.Clear();
                var controller = new DecisionControl(resolver, instances, stages, tasks, attempts, dispatches, payloads,
                    graphValidator: check);
                var response = await controller.DecideAsync(signal, default);
                if (duplicate == 1 && response.Count == 0) continue;
                var decision = Assert.IsType<CompleteCallbackDecision>(Assert.Single(response));
                Assert.Equal(duplicate == 1, decision.ResumeOnly);
                await callback.HandleAsync(decision);
            }
            await Drain();
        }
        if (invalidJoin)
        {
            db.ChangeTracker.Clear();
            instance = await instances.GetById(instance.Id);
            Assert.Equal(OrchestrationInstanceStatus.Compensating, instance.Status);
            Assert.Contains(artifact.TriggerPathGraph.Joins.Single().Sources[1].ToString(), instance.ErrorSummary);
            Assert.NotNull(instance.FailedOnUtc);
            await Drain();
            Assert.DoesNotContain(await stages.GetByInstanceId(instance.Id), stage => stage.StageKey == "end");
            Assert.Equal(2, dispatched.Count);
            var resolved = await resolver.ResolveAsync(runtime.Id.ToString(), default);
            var rows = (await tasks.GetByInstanceId(instance.Id)).ToArray();
            var scopes = await stages.GetByInstanceId(instance.Id);
            foreach (var row in rows) row.CompletedOnUtc = DateTime.UnixEpoch;
            var path = TriggerCompensationPath.Restore(instance, resolved, rows, scopes);
            Assert.Equal(reverse ? new[] { "left", "right" } : new[] { "right", "left" },
                path.Tasks.Select(t => t.TaskKey).ToArray());
            Assert.Throws<InvalidOperationException>(() => TriggerCompensationPath.Restore(instance, resolved, rows.Skip(1), scopes));
            Assert.Throws<InvalidOperationException>(() => TriggerCompensationPath.Restore(instance, resolved, rows.Append(rows[0]), scopes));
            Assert.Throws<InvalidOperationException>(() => TriggerCompensationPath.Restore(instance, resolved, rows, []));
            instance.Metadata["TriggerBindingId"] = JsonValue.Create(Id.New().ToString());
            Assert.Throws<InvalidOperationException>(() => TriggerCompensationPath.Restore(instance, resolved, rows, scopes));
            return;
        }
        Assert.Equal(OrchestrationInstanceStatus.Completed, instance.Status);
        Assert.Single(await stages.GetByInstanceId(instance.Id), stage => stage.StageKey == "end");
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
        var error = await Assert.ThrowsAsync<InvalidJoinPayloadException>(() =>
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
        var resolver = new DefaultRuntimeArtifactResolver(artifacts, new DefaultRuntimeArtifactSerializer(new DefaultOrchestrationArtifactMigrator()));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EngineDispatchesOneCanonicalSuccessorOnlyAfterBothCallbacks(bool reverse)
    {
        var artifact = Build(true);
        var graph = artifact.TriggerPathGraph;
        var final = Work("publish");
        var end = artifact.StageDefinitions.Single(s => s.Key == "end");
        var stages = artifact.StageDefinitions.Select(s => s == end ? s with { TaskDefinitions = [final] } : s).ToArray();
        graph = graph with
        {
            Nodes = [.. graph.Nodes, final.Id],
            Edges = [.. graph.Edges, new(end.Id, final.Id)],
            Terminals = [new(final.Id, TriggerPathTerminalOutcome.Success)]
        };
        var trigger = artifact.TriggerBindings.Single().Id;
        artifact = artifact with
        {
            TriggerPathGraph = graph, StageDefinitions = stages,
            TriggerEventPlans = [TriggerEventGraph.Expand(graph, trigger, stages.Select(s => s.Id),
                stages.SelectMany(s => s.TaskDefinitions.Select(t => (t.Id, s.Id)))).Freeze()]
        };
        using var harness = await MessagingEngineHarness.CreateAsync(artifact,
            services => services.AddKrackendOrchestrationsRuntimeButterMorph()
                .AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = JsonValue.Create("raw")
        });
        var commands = harness.Dispatcher.Commands;
        Assert.Equal(2, commands.Count);
        var first = commands.Single(c => c.TaskKey == (reverse ? "right" : "left"));
        var second = commands.Single(c => c.TaskKey != first.TaskKey);
        await harness.ForwardAsync(first, new JsonObject { ["value"] = first.TaskKey }, new() { Succeeded = true });
        Assert.Equal(2, commands.Count);
        await harness.ForwardAsync(second, new JsonObject { ["value"] = second.TaskKey }, new() { Succeeded = true });
        var publish = Assert.Single(commands, c => c.TaskKey == "publish");
        Assert.Equal("left", JsonNode.Parse(publish.Payload)!["value"]!.GetValue<string>());
        await harness.ForwardAsync(second, JsonValue.Create("duplicate"), new() { Succeeded = true });
        Assert.Equal(3, commands.Count);
        await harness.ForwardAsync(publish, JsonValue.Create("ok"), new() { Succeeded = true });
        var instance = await harness.GetInstanceAsync(publish);
        Assert.Equal(OrchestrationInstanceStatus.Completed, instance.Status);
        Assert.Equal(3, instance.CompletedTaskCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwitchPersistsOneChoiceAndExcludesTheOtherBeforeTheJoin(bool takeLeft)
    {
        var artifact = Build(true);
        var stages = artifact.StageDefinitions;
        var graph = artifact.TriggerPathGraph;
        var trigger = artifact.TriggerBindings.Single().Id;
        var gate = Id.New();
        SwitchOptionArtifact Option(string name, bool enabled) => new(Id.New(), name,
            new ExecutionConditionArtifact(EngineType.DSL,
                new DslConditionConfigurationArtifact(new Expression(enabled.ToString()))) { IsEnabled = true },
            stages.Single(s => s.Key == name).Id, Schema);
        var branch = new SwitchGateArtifact(gate, "route", [Option("a", takeLeft), Option("b", !takeLeft)]);
        var start = stages.Single(s => s.Key == "start");
        graph = graph with
        {
            Nodes = [.. graph.Nodes, gate],
            Edges = [new(start.Id, gate), .. graph.Edges.Select(edge => edge.From == start.Id ? edge with { From = gate } : edge)],
            Joins = [graph.Joins.Single() with { Mode = TriggerJoinMode.Exclusive, PayloadSource = null }]
        };
        artifact = artifact with
        {
            SwitchGates = [branch], TriggerPathGraph = graph,
            TriggerEventPlans = [TriggerEventGraph.Expand(graph, trigger, stages.Select(s => s.Id),
                stages.SelectMany(s => s.TaskDefinitions.Select(t => (t.Id, s.Id))), [gate]).Freeze()]
        };
        var unsafeJoin = graph.Joins.Single() with
        {
            Mode = TriggerJoinMode.AllActive, PayloadSource = graph.Joins.Single().Sources[0]
        };
        var error = Assert.Throws<ArgumentException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(artifact with
        {
            TriggerPathGraph = graph with { Joins = [unsafeJoin] }
        }));
        Assert.Contains("can exclude its payload source", error.Message);
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "raw" }
        });
        var command = Assert.Single(harness.Dispatcher.Commands);
        Assert.Equal(takeLeft ? "left" : "right", command.TaskKey);
        var instance = await harness.GetInstanceAsync(command);
        Assert.Equal(1, instance.TotalTaskCount);
        var restored = JsonSerializer.Deserialize<OrchestrationInstance>(JsonSerializer.Serialize(instance))!;
        var journal = TriggerEventJournalState.Read(restored).Freeze();
        var choice = Assert.Single(restored.Metadata["TriggerGraph.Switches"].AsArray())!;
        Assert.Equal(4, choice["Excluded"]!.AsArray().Count);
        Assert.Single(journal.Events, e => e.Port.Kind == TriggerEventPortKind.GateCompleted);
        _ = TriggerSwitchPath.Restore(artifact, restored, journal);
        var trace = TriggerExecutionTrace.Read(JsonSerializer.Serialize(restored.Metadata));
        Assert.Equal(trigger, trace.Trigger);
        Assert.Equal(4, Assert.Single(trace.Switches).Excluded.Count);
        Assert.Contains(trace.Remaining, p => p.Kind == TriggerEventPortKind.TaskCompleted);
        Assert.Null(TriggerExecutionTrace.Read("{}"));
        Assert.Null(TriggerExecutionTrace.Read("{\"TriggerGraph.EventJournal\":"));
        choice["Excluded"] = new JsonArray();
        Assert.Throws<InvalidOperationException>(() => TriggerSwitchPath.Restore(artifact, restored, journal));
        await harness.ForwardAsync(command, new JsonObject { ["value"] = "done" }, new() { Succeeded = true });
        var completed = await harness.GetInstanceAsync(command);
        Assert.Equal(OrchestrationInstanceStatus.Completed, completed.Status);
        Assert.Single(harness.Dispatcher.Commands);
        Assert.DoesNotContain(await harness.GetStagesAsync(command), s => s.StageKey == (takeLeft ? "b" : "a"));
    }

    [Fact]
    public void AnUnrelatedSwitchCannotMakeParallelInputsExclusive()
    {
        var artifact = Build(true);
        var graph = artifact.TriggerPathGraph;
        var trigger = graph.Entries.Single().Trigger;
        var branch = Id.New();
        var exit = Id.New();
        var entry = graph.Entries.Single().Entry;
        graph = graph with
        {
            Nodes = [.. graph.Nodes, branch, exit],
            Edges = [.. graph.Edges, new(entry, branch), new(branch, exit)],
            Joins = [graph.Joins.Single() with { Mode = TriggerJoinMode.Exclusive, PayloadSource = null }],
            Terminals = [.. graph.Terminals, new(exit, TriggerPathTerminalOutcome.Success)]
        };
        var plan = TriggerEventGraph.Expand(graph, trigger, artifact.StageDefinitions.Select(s => s.Id).Append(exit),
            artifact.StageDefinitions.SelectMany(s => s.TaskDefinitions.Select(t => (t.Id, s.Id))), [branch]).Freeze();
        Assert.Throws<ArgumentException>(() => TriggerJoinArtifact.Validate(graph, plan, _ => Schema.Snapshot,
            graph, new HashSet<Id> { branch }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MigrationRejectsMissingResponseAndIncompatibleRequest(bool missingResponse)
    {
        var artifact = Build(true);
        var stage = artifact.StageDefinitions.Single(s => s.Key == "a");
        var task = stage.TaskDefinitions.Single(t => t.Key == "left");
        var configuration = (MessagingTaskConfigurationArtifact)task.Configuration;
        var invalid = missingResponse ? configuration with { ResponseSchemaBinding = null! } :
            configuration with { RequestSchemaBinding = Schema with { Snapshot = Schema.Snapshot with { ContentHash = "different" } } };
        var updated = stage with
        {
            TaskDefinitions = stage.TaskDefinitions.Select(t => t == task ? t with { Configuration = invalid } : t).ToArray()
        };
        var error = Assert.Throws<ArgumentException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(artifact with
        {
            StageDefinitions = artifact.StageDefinitions.Select(s => s == stage ? updated : s).ToArray()
        }));
        Assert.Contains(task.Id.ToString(), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealMappingFeedsCommandAndPreservesOriginalEventThroughCompletion()
    {
        var source = Schema with
        {
            ContractKey = "source",
            Snapshot = Schema.Snapshot with
            {
                ContractKey = "source", ContentHash = "v0",
                SchemaJson = """{"type":"object","properties":{"Name":{"type":"string"}},"required":["Name"]}"""
            }
        };
        var trigger = Id.New();
        var gate = new NormalizationGateArtifact(Id.New(), "normalize", Schema,
            [new("source", source, new TransformationArtifact(EngineType.DSL,
                new DslTransformationConfigurationArtifact { Dsl = "target { value: $input.Name }" }) { IsEnabled = true })]);
        var publish = Work("publish");
        var stage = Scope("publish-stage", publish);
        var graph = new TriggerPathGraphArtifact([gate.Id, stage.Id, publish.Id],
            [new(gate.Id, stage.Id), new(stage.Id, publish.Id)], [new(trigger, gate.Id)])
        {
            Terminals = [new(publish.Id, TriggerPathTerminalOutcome.Success)]
        };
        var artifact = Build(false) with
        {
            TriggerPathGraph = graph, StageDefinitions = [stage], NormalizationGates = [gate],
            TriggerEventPlans = [TriggerEventGraph.Expand(graph, trigger, [stage.Id], [(publish.Id, stage.Id)], [gate.Id]).Freeze()],
            TriggerBindings = [new TriggerBindingArtifact(trigger, TriggerType.Event,
                new EventTriggerChannelArtifact(source, "orders", Version), true)]
        };
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["Name"] = "Ada" }
        });
        var command = Assert.Single(harness.Dispatcher.Commands);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["value"] = "Ada" }, JsonNode.Parse(command.Payload)));
        await harness.ForwardAsync(command, new JsonObject { ["value"] = "ack" }, new() { Succeeded = true });
        var completed = await harness.GetInstanceAsync(command);
        Assert.Equal(OrchestrationInstanceStatus.Completed, completed.Status);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["Name"] = "Ada" }, completed.SnapshotPayload["trigger"]!["payload"]));
        Assert.Single(TriggerEventJournalState.Read(completed).Freeze().Events, e => e.Port.Kind == TriggerEventPortKind.GateCompleted);
    }

    [Fact]
    public void ParallelSourceIsGuaranteedEvenWhenAnotherBranchSwitches()
    {
        var artifact = Build(true);
        var graph = artifact.TriggerPathGraph;
        var entry = graph.Entries.Single();
        var gate = Id.New();
        var alternate = Id.New();
        var right = artifact.StageDefinitions.Single(s => s.Key == "b").Id;
        var join = graph.Joins.Single();
        graph = graph with
        {
            Nodes = [.. graph.Nodes, gate, alternate],
            Edges = [.. graph.Edges.Where(e => e.To != right), new(entry.Entry, gate),
                new(gate, right), new(gate, alternate), new(alternate, join.Target.Element)],
            Joins = [join with { Sources = [.. join.Sources, alternate] }]
        };
        var stages = artifact.StageDefinitions;
        var plan = TriggerEventGraph.Expand(graph, entry.Trigger, stages.Select(s => s.Id).Append(alternate),
            stages.SelectMany(s => s.TaskDefinitions.Select(t => (t.Id, s.Id))), [gate]).Freeze();
        TriggerJoinArtifact.Validate(graph, plan, _ => Schema.Snapshot, graph, new HashSet<Id> { gate });
    }

    private static CompensationArtifact Undo(string key) => new(TaskKind.Messaging, null!, null!,
        new MessagingTaskConfigurationArtifact("undo-" + key, Version, Schema), null!, null!,
        TaskDispatchType.FireAndForget);

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task FailureUndoesOnlyReceiptedTasksThenOriginalBinding(bool parallel, bool reverse)
    {
        var artifact = Build(parallel);
        var graph = artifact.TriggerPathGraph;
        var trigger = artifact.TriggerBindings.Last().Id;
        artifact = artifact with
        {
            TriggerBindings = artifact.TriggerBindings.Select(t => t with { Compensation = Undo(t.Id.ToString()) }).ToArray(),
            StageDefinitions = artifact.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { Compensation = Undo(t.Key) }).ToArray()
            }).ToArray(),
            TriggerPathGraph = graph with
            {
                Terminals = [new(graph.Terminals.Single().Node, TriggerPathTerminalOutcome.Failure)]
            }
        };
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "original" }
        });
        var commands = harness.Dispatcher.Commands;
        var forward = commands.OrderBy(c => c.TaskKey == "right" ^ reverse).ToArray();
        Assert.Equal(parallel ? 2 : 1, forward.Length);
        foreach (var command in forward)
            await harness.ForwardAsync(command, new JsonObject { ["value"] = command.TaskKey }, new() { Succeeded = true });
        var instance = await harness.GetInstanceAsync(forward[0]);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        var undo = commands.Skip(forward.Length).ToArray();
        Assert.Equal(forward.Reverse().Select(c => c.TaskKey).Append($"trigger:{trigger}"), undo.Select(c => c.TaskKey));
        foreach (var command in undo.SkipLast(1))
            Assert.Equal(command.TaskKey, JsonNode.Parse(command.Payload)!["value"]!.GetValue<string>());
        Assert.Equal("original", JsonNode.Parse(undo.Last().Payload)!["value"]!.GetValue<string>());
        Assert.Equal(undo.Length, (await harness.GetCompensationsAsync(forward[0])).Count);
        await harness.ForwardAsync(forward.Last(), new JsonObject { ["value"] = "duplicate" }, new() { Succeeded = true });
        Assert.Equal(forward.Length + undo.Length, commands.Count);
    }

    [Fact]
    public async Task FailedNormalizationCompensatesOnlyTheInitiatingTriggerBeforeAnyTask()
    {
        var trigger = Id.New();
        var gate = new NormalizationGateArtifact(Id.New(), "normalize", Schema,
            [new("order", Schema, new TransformationArtifact(EngineType.DSL,
                new DslTransformationConfigurationArtifact { Dsl = "target { value: 42 }" }) { IsEnabled = true })]);
        var stage = Scope("end");
        var graph = new TriggerPathGraphArtifact([gate.Id, stage.Id], [new(gate.Id, stage.Id)], [new(trigger, gate.Id)])
        {
            Terminals = [new(stage.Id, TriggerPathTerminalOutcome.Success)]
        };
        var artifact = Build(false) with
        {
            TriggerPathGraph = graph, StageDefinitions = [stage], NormalizationGates = [gate],
            TriggerEventPlans = [TriggerEventGraph.Expand(graph, trigger, [stage.Id], [], [gate.Id]).Freeze()],
            TriggerBindings = [new TriggerBindingArtifact(trigger, TriggerType.Event,
                new EventTriggerChannelArtifact(Schema, "orders", Version), true, Compensation: Undo("entry"))]
        };
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "original" }
        });
        var undo = Assert.Single(harness.Dispatcher.Commands);
        Assert.Equal($"trigger:{trigger}", undo.TaskKey);
        Assert.Equal("original", JsonNode.Parse(undo.Payload)!["value"]!.GetValue<string>());
        var instance = await harness.GetInstanceAsync(undo);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.NotNull(instance.FailedOnUtc);
        Assert.NotNull(instance.CompensationStartedOnUtc);
        Assert.Empty(await harness.GetTasksAsync(undo));
        Assert.Empty(await harness.GetStagesAsync(undo));
    }

    [Fact]
    public async Task PinnedCallWaitsForCallbackAndCompensatesTheSameChildBeforeTheTrigger()
    {
        var artifact = Build(false);
        var graph = artifact.TriggerPathGraph;
        var trigger = artifact.TriggerBindings.Last().Id;
        var task = artifact.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var call = new OrchestrationCallArtifact(task.Id, Id.New(), Id.New(), Version, "pin", Id.New());
        artifact = artifact with
        {
            TriggerBindings = artifact.TriggerBindings.Select(t => t with { Compensation = Undo("entry") }).ToArray(),
            TriggerPathGraph = graph with
            {
                Calls = [call], Terminals = [new(graph.Terminals.Single().Node, TriggerPathTerminalOutcome.Failure)]
            }
        };
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "initial" }
        });
        var commands = harness.Dispatcher.Commands;
        var forward = Assert.Single(commands);
        var start = LinkedOrchestrationCommand.Read(forward);
        Assert.Equal(call, start.Call);
        Assert.False(start.Compensate);
        Assert.Equal(harness.ArtifactId, start.ParentArtifact);
        Assert.Equal(call.StartKey((await harness.GetInstanceAsync(forward)).Id), start.StartKey);
        var row = await harness.Services.GetRequiredService<ITaskDispatchRepository>().GetById(new Id(Ulid.Parse(forward.DispatchId)));
        var replay = row.Metadata["Runtime.Delivery.Command"].Deserialize<RemoteCommand>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(start, LinkedOrchestrationCommand.Read(replay));
        replay.OrchestrationInstanceId = Id.New().ToString();
        Assert.Throws<InvalidOperationException>(() => LinkedOrchestrationCommand.Read(replay));
        await harness.ForwardAsync(forward, new JsonObject { ["value"] = "result" }, new() { Succeeded = true });
        Assert.Equal(3, commands.Count);
        var cascade = LinkedOrchestrationCommand.Read(commands[1]);
        Assert.Equal(start with { Compensate = true }, cascade);
        Assert.Equal($"trigger:{trigger}", commands[2].TaskKey);
        await harness.ForwardAsync(forward, new JsonObject { ["value"] = "late" }, new() { Succeeded = true });
        Assert.Equal(3, commands.Count);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, (await harness.GetInstanceAsync(forward)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutstandingChildIsCancelledBeforeUndoingTheTriggerOnParallelFailure(bool defer)
    {
        var artifact = Build(true);
        var graph = artifact.TriggerPathGraph;
        var trigger = artifact.TriggerBindings.Single().Id;
        var child = artifact.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var call = new OrchestrationCallArtifact(child.Id, Id.New(), Id.New(), Version, "pin", Id.New());
        artifact = artifact with
        {
            TriggerBindings = [artifact.TriggerBindings.Single() with { Compensation = Undo("entry") }],
            StageDefinitions = artifact.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { OnErrorPolicy = OnErrorPolicy.StopAndCompensate }).ToArray()
            }).ToArray(),
            TriggerPathGraph = graph with { Calls = [call] }
        };
        var endpoint = Substitute.For<ILinkedOrchestrationEndpoint>();
        var settled = !defer;
        endpoint.ExecuteAsync(Arg.Any<LinkedOrchestrationCommand>(), Arg.Any<RemoteCommand>(), Arg.Any<CancellationToken>())
            .Returns(args => new ChildOperationReceipt(args.Arg<LinkedOrchestrationCommand>().StartKey, true, settled));
        using var harness = await MessagingEngineHarness.CreateAsync(artifact, services =>
            services.AddSingleton(endpoint).AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        harness.Dispatcher.LinkedExecutor = harness.Services.GetRequiredKeyedService<IRemoteCommandExecutor>(
            RemoteCommandTransport.LinkedOrchestration);
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "initial" }
        });
        var commands = harness.Dispatcher.Commands;
        var running = commands.Single(c => c.TaskKey == "right");
        var start = LinkedOrchestrationCommand.Read(running);
        await harness.ForwardAsync(commands.Single(c => c.TaskKey == "left"), null, new() { Succeeded = false });
        if (defer)
        {
            Assert.Equal(3, commands.Count);
            Assert.Equal(OrchestrationInstanceStatus.Compensating, (await harness.GetInstanceAsync(running)).Status);
            var pending = Assert.Single(await harness.GetCompensationsAsync(running));
            Assert.Equal("Pending", pending.Status);
            settled = true;
            await harness.Services.GetRequiredService<IOrchestrationCompensationRecoveryCoordinator>()
                .RecoverCompensationAsync(pending.Id);
            Assert.Equal(commands[2].MessageMetadata.CompensationExecutionId, commands[3].MessageMetadata.CompensationExecutionId);
        }
        Assert.Equal(defer ? 5 : 4, commands.Count);
        Assert.Equal(start with { Compensate = true }, LinkedOrchestrationCommand.Read(commands[2]));
        Assert.Equal($"trigger:{trigger}", commands.Last().TaskKey);
        await harness.ForwardAsync(running, new JsonObject { ["value"] = "late" }, new() { Succeeded = true });
        Assert.Equal(defer ? 5 : 4, commands.Count);
        Assert.Equal(OrchestrationInstanceStatus.Compensated, (await harness.GetInstanceAsync(running)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(true, "unauthorized")]
    [InlineData(true, "cancelled")]
    [InlineData(true, "wrong-payload")]
    public async Task LocalCommandPromotesRealChildAndReturnsResultOrParentOwnedFailure(bool success, string fault = "")
    {
        var parent = Build(false);
        var trigger = parent.TriggerBindings.Last().Id;
        var task = parent.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var stage = Scope("child-end");
        var gate = new NormalizationGateArtifact(Id.New(), "normalize", Schema,
            [new("order", Schema, new TransformationArtifact(EngineType.DSL,
                new DslTransformationConfigurationArtifact
                {
                    Dsl = success ? "target { value: $input.value }" : "target { value: 42 }"
                }) { IsEnabled = true })]);
        var entry = new CallableEntryArtifact(Id.New(), gate.Id, Schema, Schema, [fault == "unauthorized" ? Id.New() : parent.OrchestrationDefinitionId]);
        var graph = new TriggerPathGraphArtifact([gate.Id, stage.Id], [new(gate.Id, stage.Id)], [])
        {
            CallableEntries = [entry],
            Terminals = [new(stage.Id, TriggerPathTerminalOutcome.Success)]
        };
        var child = Build(false) with
        {
            Key = "child", TriggerBindings = [], TriggerPathGraph = graph, StageDefinitions = [stage],
            NormalizationGates = [gate],
            TriggerEventPlans = [TriggerEventGraph.Expand(graph.WithCommandPaths(), entry.Id, [stage.Id], [], [gate.Id]).Freeze()]
        };
        var call = new OrchestrationCallArtifact(task.Id, child.OrchestrationDefinitionId, child.OrchestrationVersionId,
            child.Version, child.Checksum.Value, entry.Id);
        parent = parent with
        {
            TriggerPathGraph = parent.TriggerPathGraph with { Calls = [call] },
            StageDefinitions = parent.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { OnErrorPolicy = OnErrorPolicy.StopAndCompensate }).ToArray()
            }).ToArray()
        };
        using var harness = await MessagingEngineHarness.CreateAsync(parent, services =>
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator()));
        var childId = await MessagingEngineHarness.SeedArtifactAsync(harness.Services, child);
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            IngressTransport = IngressTransport.Messaging, MessageMetadata = new OrchestrationMessageMetadata(),
            Payload = new JsonObject { ["value"] = "real" }
        });
        var forward = Assert.Single(harness.Dispatcher.Commands);
        var executor = harness.Services.GetRequiredKeyedService<IRemoteCommandExecutor>(RemoteCommandTransport.LinkedOrchestration);
        harness.Dispatcher.LinkedExecutor = executor;
        var instances = harness.Services.GetRequiredService<IOrchestrationInstanceRepository>();
        var settings = LinkedOrchestrationCommand.Read(forward);
        if (fault.Length > 0)
        {
            if (fault == "unauthorized")
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executor.ExecuteAsync(forward));
            else if (fault == "cancelled")
            {
                var owner = await harness.GetInstanceAsync(forward);
                owner.Status = OrchestrationInstanceStatus.Compensating;
                await instances.Update(owner);
                var endpoint = harness.Services.GetRequiredService<ILinkedOrchestrationEndpoint>();
                var fence = await endpoint.ExecuteAsync(settings with { Compensate = true }, forward, default);
                Assert.True(fence.CompensationComplete);
                await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.ExecuteAsync(settings, forward, default));
            }
            else
            {
                forward.Payload = """{"value":"changed"}""";
                await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(forward));
            }
            Assert.Null(await instances.TryGetByStartIdempotencyKey(settings.StartKey));
            return;
        }
        await executor.ExecuteAsync(forward);
        var instance = await harness.GetInstanceAsync(forward);
        var linked = await instances.TryGetByStartIdempotencyKey(call.StartKey(instance.Id));
        Assert.Equal(childId, linked.RuntimeOrchestrationArtifactId);
        Assert.Equal(instance.Id, TriggerExecutionTrace.Read(JsonSerializer.Serialize(linked.Metadata)).Parent);
        Assert.Equal(success ? 1 : 0, (await harness.GetStagesAsync(new RemoteCommand { OrchestrationInstanceId = linked.Id.ToString() })).Count);
        Assert.Equal(success ? OrchestrationInstanceStatus.Completed : OrchestrationInstanceStatus.Compensated, instance.Status);
        Assert.Equal(instance.Status, linked.Status);
        if (success) Assert.Equal("real", TriggerPortState.Payload(instance, task.Id, false)["value"]!.GetValue<string>());
        else Assert.True(linked.Metadata.ContainsKey("TriggerGraph.CascadeAuthorized"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(forward));
    }
}
