namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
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

public sealed class PromoterPersistenceTests
{
    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("stale")]
    [InlineData("unknown")]
    public async Task PromotionFreezesOnlyTheMatchingValidatedTriggerPlan(string scenario)
    {
        var triggerId = Id.New(); var stageId = Id.New();
        var trigger = new TriggerBindingArtifact(triggerId, TriggerType.Event, null!, true);
        var stage = new StageArtifact(stageId, "stage", "Stage", 0, true, null!, [], [], []);
        var graph = new TriggerPathGraphArtifact([stageId], [], [new(triggerId, stageId)]);
        var plan = TriggerEventGraph.Expand(graph, triggerId, [stageId], []).Freeze();
        var plans = scenario switch
        {
            "missing" => Array.Empty<TriggerEventPlanArtifact>(),
            "stale" => [plan with { Dependencies = [] }],
            _ => new[] { plan }
        };
        var fixture = new PromotionFixture(triggerBindings: [trigger], graph: graph, stages: [stage], plans: plans);
        var selected = scenario == "unknown" ? Id.New() : triggerId;
        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(),
            IngressConfigurationKey = $"trigger:{selected}", Payload = JsonNode.Parse("{\"raw\":true}")
        });
        if (scenario == "valid")
        {
            Assert.True(result.Success);
            var instance = Assert.Single(fixture.Instances);
            Assert.Equal(triggerId, TriggerEventJournalState.Read(instance)!.Freeze().Plan.Trigger);
            Assert.Single(fixture.Transitions);
            Assert.Equal(1, fixture.StateTransaction.ExecutionCount);
        }
        else
        {
            Assert.False(result.Success);
            Assert.Contains("Trigger event plan is invalid", result.ErrorMessage);
            Assert.Empty(fixture.Instances);
            Assert.Empty(fixture.Transitions);
            Assert.Equal(0, fixture.StateTransaction.ExecutionCount);
        }
    }

    [Fact]
    public async Task PromotionRecordsKeyAndSchemaVersionOnlyForResolvedEnabledTrigger()
    {
        var id = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, id, Id.New(), "payload", new SemanticVersion(2, 3, 4), Id.New(), false);
        var trigger = new TriggerBindingArtifact(id, TriggerType.Event, new EventTriggerChannelArtifact(schema, "event", new SemanticVersion(1, 0, 0)), true) { Key = "orders.created" };
        var fixture = new PromotionFixture(triggerBindings: [trigger]);
        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest { ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(), IngressConfigurationKey = $"trigger:{id}", Payload = JsonNode.Parse("{}") });
        Assert.True(result.Success);
        var instance = Assert.Single(fixture.Instances);
        Assert.Equal("orders.created", instance.Metadata["TriggerBindingKey"]!.GetValue<string>());
        Assert.Equal("2.3.4", instance.Metadata["TriggerSchemaVersion"]!.GetValue<string>());
        var unknown = new PromotionFixture(triggerBindings: [trigger]);
        await unknown.Promoter.PromoteToInstanceAsync(new PromotionRequest { ArtifactId = unknown.ResolvedArtifact.RuntimeArtifact.Id.ToString(), IngressConfigurationKey = $"trigger:{Id.New()}", Payload = JsonNode.Parse("{}") });
        Assert.False(Assert.Single(unknown.Instances).Metadata.ContainsKey("TriggerSchemaVersion"));
        Assert.False(unknown.Instances[0].Metadata.ContainsKey("TriggerBindingKey"));
    }

    [Fact]
    public async Task TriggerValidationUsesIngressBindingAndRejectsUnknownGraphIngress()
    {
        var source = CreateResolvedArtifact(); var firstId = Id.New(); var secondId = Id.New();
        SchemaBindingArtifact Schema(Id id) => new(Id.New(), ElementType.Orchestration, id, Id.New(), "schema", new SemanticVersion(1, 0, 0), Id.New(), false) { IsValidationEnabled = true };
        var first = new TriggerBindingArtifact(firstId, TriggerType.Event, new EventTriggerChannelArtifact(Schema(firstId), "first", new SemanticVersion(1, 0, 0)), true);
        var second = new TriggerBindingArtifact(secondId, TriggerType.Event, new EventTriggerChannelArtifact(Schema(secondId), "second", new SemanticVersion(1, 0, 0)), true);
        var graph = new TriggerPathGraphArtifact([], [], []);
        var artifact = new ResolvedOrchestrationArtifact { RuntimeArtifact = source.RuntimeArtifact, Artifact = source.Artifact with { TriggerBindings = [first, second], TriggerPathGraph = graph } };
        var executor = Substitute.For<IOrchestrationValidationExecutor>();
        executor.ValidateAsync(Arg.Any<OrchestrationValidationRequest>(), Arg.Any<CancellationToken>()).Returns(OrchestrationValidationResult.Success());
        var validator = new DefaultTriggerPayloadValidator(executor);
        var result = await validator.ValidateAsync(artifact, JsonNode.Parse("{}"), $"trigger:{secondId}");
        Assert.True(result.Succeeded);
        await executor.Received(1).ValidateAsync(Arg.Is<OrchestrationValidationRequest>(request => request.Trigger.Id == secondId), Arg.Any<CancellationToken>());
        var missing = await validator.ValidateAsync(artifact, JsonNode.Parse("{}"), $"trigger:{Id.New()}");
        Assert.False(missing.Succeeded);
        Assert.Equal("TriggerBindingNotResolved", missing.ErrorCode);
        await executor.Received(1).ValidateAsync(Arg.Any<OrchestrationValidationRequest>(), Arg.Any<CancellationToken>());
        var legacy = new ResolvedOrchestrationArtifact { RuntimeArtifact = source.RuntimeArtifact, Artifact = artifact.Artifact with { TriggerPathGraph = null } };
        Assert.True((await validator.ValidateAsync(legacy, JsonNode.Parse("{}"), null!)).Succeeded);
        await executor.Received(1).ValidateAsync(Arg.Is<OrchestrationValidationRequest>(request => request.Trigger.Id == firstId), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(RuntimeOrchestrationLifecycleStatus.Archived, RuntimeOrchestrationArtifactStatus.Ready, true)]
    [InlineData(RuntimeOrchestrationLifecycleStatus.Deprecated, RuntimeOrchestrationArtifactStatus.Ready, true)]
    [InlineData(RuntimeOrchestrationLifecycleStatus.Active, RuntimeOrchestrationArtifactStatus.Pending, true)]
    [InlineData(RuntimeOrchestrationLifecycleStatus.Active, RuntimeOrchestrationArtifactStatus.Ready, false)]
    public async Task PromoteRejectsNewInstancesWhenVersionCannotReceiveTriggers(
        RuntimeOrchestrationLifecycleStatus lifecycle, RuntimeOrchestrationArtifactStatus status, bool active)
    {
        var fixture = new PromotionFixture();
        fixture.ResolvedArtifact.RuntimeArtifact.LifecycleStatus = lifecycle;
        fixture.ResolvedArtifact.RuntimeArtifact.Status = status;
        fixture.ResolvedArtifact.RuntimeArtifact.IsActive = active;

        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(),
            Payload = JsonNode.Parse("{\"orderId\":\"order-1\"}")
        });

        Assert.False(result.Success);
        Assert.Contains("not active and ready", result.ErrorMessage);
        Assert.Empty(fixture.Instances);
        Assert.Empty(fixture.Transitions);
        Assert.Equal(0, fixture.StateTransaction.ExecutionCount);
        await fixture.TriggerPayloadValidator.DidNotReceiveWithAnyArgs().ValidateAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task DuplicateTriggerStillFindsItsExistingInstanceAfterVersionIsArchived()
    {
        var fixture = new PromotionFixture();
        fixture.ResolvedArtifact.RuntimeArtifact.LifecycleStatus = RuntimeOrchestrationLifecycleStatus.Archived;
        var instance = new OrchestrationInstance
        {
            Id = Id.New(), RuntimeOrchestrationArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id,
            OrchestrationDefinitionKey = "orders_created", CorrelationId = "corr", SagaId = "saga", ExecutionKey = "orders:existing"
        };
        fixture.InstanceRepository.TryGetByStartIdempotencyKey("existing", Arg.Any<CancellationToken>()).Returns(Task.FromResult(instance));

        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(), StartIdempotencyKey = "existing"
        });

        Assert.True(result.Success);
        Assert.True(result.AlreadyPromoted);
        Assert.Equal(instance.Id.ToString(), result.InstanceId);
        await fixture.ArtifactResolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
        Assert.Empty(fixture.Instances);
    }

    [Fact]
    public async Task AtomicRepositoryStillRecognizesAnExistingStartBeforeTheBatchedSave()
    {
        var fixture = new PromotionFixture(atomicStartIdempotency: true);
        var instance = new OrchestrationInstance
        {
            Id = Id.New(), RuntimeOrchestrationArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id,
            OrchestrationDefinitionKey = "orders_created", CorrelationId = "corr", SagaId = "saga", ExecutionKey = "orders:existing"
        };
        fixture.InstanceRepository.TryGetByStartIdempotencyKey("existing", Arg.Any<CancellationToken>()).Returns(Task.FromResult(instance));

        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(), StartIdempotencyKey = "existing"
        });

        Assert.True(result.Success);
        Assert.True(result.AlreadyPromoted);
        Assert.Equal(instance.Id.ToString(), result.InstanceId);
        await fixture.InstanceRepository.DidNotReceiveWithAnyArgs().Create(default!, default);
        Assert.Empty(fixture.Transitions);
    }

    [Fact]
    public async Task PromoteToInstancePersistsTheInstanceAndPromotionTransitionInOneStateTransaction()
    {
        var fixture = new PromotionFixture();

        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(),
            Payload = JsonNode.Parse("{\"orderId\":\"order-1\"}"),
            MessageMetadata = new OrchestrationMessageMetadata { CorrelationId = "corr-1" },
            StartIdempotencyKey = "ingress-1"
        });

        Assert.True(result.Success);
        Assert.Equal(1, fixture.StateTransaction.ExecutionCount);
        var instance = Assert.Single(fixture.Instances);
        Assert.Equal(OrchestrationInstanceStatus.Created, instance.Status);
        Assert.Equal("corr-1", instance.CorrelationId);
        Assert.Equal("1.0.0", instance.OrchestrationVersion);
        Assert.Equal(0, instance.TotalTaskCount);
        Assert.Equal(0, instance.CompletedTaskCount);
        Assert.Equal(86400, instance.MaxInstanceDurationSeconds);
        Assert.Equal(1200, instance.IdleDurationSeconds);
        Assert.Equal(instance.StartedOnUtc.AddHours(24), instance.ExpiresOnUtc);
        var transition = Assert.Single(fixture.Transitions);
        Assert.Equal(instance.Id, transition.OrchestrationInstanceId);
        Assert.Equal("InstancePromoted", transition.TransitionType);
    }

    [Theory]
    [InlineData("trigger:binding-1", "binding-1")]
    [InlineData("backchannel:binding-1", null)]
    public async Task PromotionPersistsTriggerIdentityOnlyForTriggerIngressKeys(
        string ingressConfigurationKey,
        string? expectedTriggerBindingId)
    {
        var fixture = new PromotionFixture();

        var result = await fixture.Promoter.PromoteToInstanceAsync(new PromotionRequest
        {
            ArtifactId = fixture.ResolvedArtifact.RuntimeArtifact.Id.ToString(),
            IngressConfigurationKey = ingressConfigurationKey,
            Payload = JsonNode.Parse("{\"orderId\":\"order-1\"}")
        });

        Assert.True(result.Success);
        var instance = Assert.Single(fixture.Instances);
        if (expectedTriggerBindingId is null)
        {
            Assert.False(instance.Metadata.ContainsKey("TriggerBindingId"));
        }
        else
        {
            Assert.Equal(
                expectedTriggerBindingId,
                instance.Metadata["TriggerBindingId"]!.GetValue<string>());
        }
    }

    private sealed class PromotionFixture
    {
        public PromotionFixture(bool atomicStartIdempotency = false, IReadOnlyList<TriggerBindingArtifact> triggerBindings = null,
            TriggerPathGraphArtifact graph = null, IReadOnlyList<StageArtifact> stages = null,
            IReadOnlyList<TriggerEventPlanArtifact> plans = null)
        {
            if (triggerBindings is not null)
                ResolvedArtifact = new ResolvedOrchestrationArtifact { RuntimeArtifact = ResolvedArtifact.RuntimeArtifact, Artifact = ResolvedArtifact.Artifact with { TriggerBindings = triggerBindings } };
            if (graph is not null)
                ResolvedArtifact = new ResolvedOrchestrationArtifact { RuntimeArtifact = ResolvedArtifact.RuntimeArtifact, Artifact = ResolvedArtifact.Artifact with { TriggerPathGraph = graph, StageDefinitions = stages, TriggerEventPlans = plans } };
            InstanceRepository = atomicStartIdempotency
                ? Substitute.For<IOrchestrationInstanceRepository, IAtomicStartIdempotencyRepository>()
                : Substitute.For<IOrchestrationInstanceRepository>();
            ArtifactResolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(ResolvedArtifact));
            InstanceRepository.TryGetByStartIdempotencyKey(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<OrchestrationInstance>(null!));
            InstanceRepository
                .Create(Arg.Do<OrchestrationInstance>(instance => Instances.Add(instance)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            TransitionRepository
                .Create(Arg.Do<ExecutionTransition>(transition => Transitions.Add(transition)), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            PayloadState.CreateInitialPayload(Arg.Any<JsonNode>()).Returns(JsonNode.Parse("{\"trigger\":{}}"));
            TriggerPayloadValidator.ValidateAsync(Arg.Any<ResolvedOrchestrationArtifact>(), Arg.Any<JsonNode>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OrchestrationValidationResult.Success()));
            Promoter = new Promoter(
                ArtifactResolver,
                InstanceRepository,
                TransitionRepository,
                ArtifactAccessor,
                PayloadState,
                TriggerPayloadValidator,
                stateTransaction: StateTransaction);
        }

        public IRuntimeArtifactResolver ArtifactResolver { get; } = Substitute.For<IRuntimeArtifactResolver>();

        public IOrchestrationInstanceRepository InstanceRepository { get; }

        public IExecutionTransitionRepository TransitionRepository { get; } = Substitute.For<IExecutionTransitionRepository>();

        public IResolvedOrchestrationArtifactAccessor ArtifactAccessor { get; } = Substitute.For<IResolvedOrchestrationArtifactAccessor>();

        public IOrchestrationPayloadState PayloadState { get; } = Substitute.For<IOrchestrationPayloadState>();

        public ITriggerPayloadValidator TriggerPayloadValidator { get; } = Substitute.For<ITriggerPayloadValidator>();

        public RecordingStateTransaction StateTransaction { get; } = new();

        public List<OrchestrationInstance> Instances { get; } = [];

        public List<ExecutionTransition> Transitions { get; } = [];

        public ResolvedOrchestrationArtifact ResolvedArtifact { get; } = CreateResolvedArtifact();

        public Promoter Promoter { get; }
    }

    private static ResolvedOrchestrationArtifact CreateResolvedArtifact()
    {
        var artifact = new OrchestrationArtifact(
            Id.New(),
            Id.New(),
            "orders_created",
            "Orders created",
            "orders",
            new SemanticVersion(1, 0, 0),
            new Checksum("promotion-test"),
            [],
            [],
            []);
        return new ResolvedOrchestrationArtifact
        {
            RuntimeArtifact = new RuntimeOrchestrationArtifact
            {
                Id = Id.New(),
                OrchestrationDefinitionKey = artifact.Key,
                ArtifactType = "orchestration.deploy",
                Version = artifact.Version,
                ArtifactChecksum = artifact.Checksum,
                ArtifactPayload = JsonNode.Parse("{}")!,
                Status = RuntimeOrchestrationArtifactStatus.Ready,
                IsActive = true
            },
            Artifact = artifact
        };
    }

    private sealed class RecordingStateTransaction : IRuntimeStateTransaction
    {
        public int ExecutionCount { get; private set; }

        public async Task ExecuteAsync(Func<CancellationToken, Task> mutation, CancellationToken cancellationToken = default)
        {
            ExecutionCount++;
            await mutation(cancellationToken);
        }
    }
}
