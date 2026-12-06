namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching.Messaging;
using Krackend.Sagas.Orchestrations.Runtime.Extensions;
using Krackend.Sagas.Orchestrations.Runtime.Storage.InMemory;
using Krackend.Sagas.Orchestrations.SchemaRegistry;

public sealed class MessagingRuntimeArtifactCompatibilityValidatorTests
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private static readonly SemanticVersion Version = new(1, 0, 0);

    [Fact]
    public async Task ValidateAsync_WhenPayloadIsNull_ReturnsPayloadMissing()
    {
        var result = await new MessagingRuntimeArtifactCompatibilityValidator().ValidateAsync(null!);

        Assert.False(result.Succeeded);
        Assert.Equal("ArtifactPayloadMissing", result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenPayloadCannotBeDeserialized_ReturnsNotDeserializable()
    {
        var result = await new MessagingRuntimeArtifactCompatibilityValidator()
            .ValidateAsync(JsonNode.Parse("""{"version":"not-semver"}""")!);

        Assert.False(result.Succeeded);
        Assert.Equal("ArtifactPayloadNotDeserializable", result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenPayloadIsJsonNull_ReturnsPayloadMissing()
    {
        using var document = JsonDocument.Parse("null");
        var payload = JsonValue.Create(document.RootElement.Clone())!;

        var result = await new MessagingRuntimeArtifactCompatibilityValidator().ValidateAsync(payload);

        Assert.False(result.Succeeded);
        Assert.Equal("ArtifactPayloadMissing", result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenArtifactUsesSupportedMessagingShape_ReturnsSuccess()
    {
        var result = await ValidateAsync(CreateArtifact());

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Theory]
    [InlineData(-1, 1200)]
    [InlineData(86400, 0)]
    public async Task ValidateAsync_RejectsInvalidInstanceLifetimePolicies(int maximumSeconds, int idleSeconds)
    {
        var artifact = CreateArtifact() with { MaxInstanceDurationSeconds = maximumSeconds, IdleDurationSeconds = idleSeconds };
        var result = await ValidateAsync(artifact);
        Assert.False(result.Succeeded);
        Assert.Equal("InvalidInstanceLifetimePolicy", result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenConstructedWithAdapterRegistryOverload_ReturnsSuccess()
    {
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]));

        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(CreateArtifact(), SerializerOptions)!);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public void ConstructorGuardsRequiredCollaborators()
    {
        var adapterRegistry = new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]);
        var migrator = new DefaultOrchestrationArtifactMigrator();

        Assert.Throws<ArgumentNullException>(() => new MessagingRuntimeArtifactCompatibilityValidator(null!, migrator));
        Assert.Throws<ArgumentNullException>(() => new MessagingRuntimeArtifactCompatibilityValidator(adapterRegistry, null!));
        Assert.Throws<ArgumentNullException>(() => new MessagingRuntimeArtifactCompatibilityValidator(null!, migrator, null));
        Assert.Throws<ArgumentNullException>(() => new MessagingRuntimeArtifactCompatibilityValidator(adapterRegistry, null!, null));
    }

    [Fact]
    public async Task ValidateAsync_WhenLegacyArtifactOmitsExtensionMetadata_ReturnsSuccess()
    {
        var payload = JsonSerializer.SerializeToNode(CreateArtifact(), SerializerOptions)!;
        payload.AsObject().Remove("artifactSchemaVersion");
        payload.AsObject().Remove("requiredCapabilities");
        var task = payload["stageDefinitions"]![0]!["taskDefinitions"]![0]!.AsObject();
        task.Remove("extensionKey");
        task.Remove("capabilityKey");
        task.Remove("capabilityVersion");
        task.Remove("runtimeRequirements");
        task.Remove("executionPolicy");

        var result = await new MessagingRuntimeArtifactCompatibilityValidator().ValidateAsync(payload);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalCapabilityIsRequired_ReturnsExtensionCapabilityNotConfigured()
    {
        var task = MessagingTask("task-one") with
        {
            ExtensionKey = "contoso.billing",
            CapabilityKey = "task.send-invoice",
            CapabilityVersion = "2.1.0"
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]) with
        {
            RequiredCapabilities =
            [
                new RequiredCapabilityArtifact(
                    "contoso.billing",
                    "task.send-invoice",
                    new SemanticVersion(2, 1, 0),
                    "Task")
            ]
        };

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ExtensionCapabilityNotConfigured");
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalCapabilityPackageIsActivated_ReturnsSuccess()
    {
        var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
        await repository.UpsertAsync(ExternalPackage("contoso.billing", "task.send-invoice", new SemanticVersion(2, 1, 0)));
        var task = MessagingTask("task-one") with
        {
            ExtensionKey = "contoso.billing",
            CapabilityKey = "task.send-invoice",
            CapabilityVersion = "2.1.0"
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]) with
        {
            RequiredCapabilities =
            [
                new RequiredCapabilityArtifact(
                    "contoso.billing",
                    "task.send-invoice",
                    new SemanticVersion(2, 1, 0),
                    "Task")
            ]
        };
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
            new DefaultOrchestrationArtifactMigrator(),
            repository);

        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifact, SerializerOptions)!);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenRequiredCapabilitiesAreBlankOrBuiltIn_ReturnsSuccess()
    {
        var artifact = CreateArtifact() with
        {
            RequiredCapabilities =
            [
                new RequiredCapabilityArtifact(string.Empty, "ignored", Version, "Task"),
                new RequiredCapabilityArtifact(ExtensionConstants.BuiltInExtensionKey, "messaging", Version, "Task")
            ]
        };

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenEnabledDslPipelinesAndPoliciesAreSupported_ReturnsSuccess()
    {
        var requestBinding = SchemaBinding(validationEnabled: true);
        var responseBinding = SchemaBinding(validationEnabled: true);
        var task = MessagingTask("inventories.reserve") with
        {
            ExecutionCondition = EnabledCondition("$trigger.Total > 0"),
            Transformation = EnabledTransformation("map reserve request"),
            Configuration = MessagingConfiguration(
                "commands.inventories.reserve",
                requestBinding,
                responseBinding) with
            {
                RequestValidation = DslValidation("validate request"),
                ResponseValidation = DslValidation("validate response")
            },
            RetryPolicy = new RetryPolicyArtifact(
                3,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                ["InventoryTransient"],
                true),
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(30),
                TimeoutBehavior.Fail,
                new FailTimeoutBehaviorPolicyArtifact("InventoryTimeout"))
        };
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            TriggerChannel = EventTriggerChannel("events.sales.sale.created") with
            {
                SchemaBinding = SchemaBinding(validationEnabled: true),
                Validation = DslValidation("validate trigger")
            }
        };
        var artifact = CreateArtifact(
            triggers: [trigger],
            stages:
            [
                Stage(
                    "stage-one",
                    1,
                    condition: EnabledCondition("$trigger.Valid == true"),
                    tasks: [task])
            ]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenWaitTimeoutPolicyIsValid_ReturnsSuccess()
    {
        var task = MessagingTask("task-one") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(30),
                TimeoutBehavior.Wait,
                new WaitTimeoutBehaviorPolicyArtifact(
                    OrchestrationActionOnTimeout.Block,
                    Duration.FromSeconds(10)))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public void ValidateTimeoutPolicy_WhenBehaviorPayloadIsUnsupported_ReturnsFailure()
    {
        var method = typeof(MessagingRuntimeArtifactCompatibilityValidator).GetMethod(
            "ValidateTimeoutPolicy",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var result = (RuntimeArtifactCompatibilityValidationResult)method.Invoke(
            null,
            [
                new TimeoutPolicyArtifact(
                    Duration.FromSeconds(30),
                    TimeoutBehavior.Fail,
                    new UnsupportedTimeoutBehaviorPolicyArtifact()),
                "task 'unsupported'"
            ])!;

        AssertFailure(result, "TimeoutBehaviorNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerIsNotEvent_ReturnsTriggerTransportNotSupported()
    {
        var artifact = CreateArtifact(triggers:
        [
            new TriggerBindingArtifact(Id.New(), TriggerType.Manual, EventTriggerChannel("events.sales.sale.created"), true)
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TriggerTransportNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerTopicIsMissing_ReturnsTriggerTopicMissing()
    {
        var artifact = CreateArtifact(triggers: [EventTrigger(string.Empty)]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TriggerTopicMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerSchemaValidationHasNoDsl_ReturnsValidationDslMissing()
    {
        var channel = EventTriggerChannel("events.sales.sale.created") with
        {
            SchemaBinding = SchemaBinding(validationEnabled: true)
        };
        var artifact = CreateArtifact(triggers: [new TriggerBindingArtifact(Id.New(), TriggerType.Event, channel, true)]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ValidationDslMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerValidationUsesUnsupportedEngine_ReturnsValidationEngineNotSupported()
    {
        var channel = EventTriggerChannel("events.sales.sale.created") with
        {
            Validation = new ValidationArtifact(
                EngineType.Plugin,
                new DslValidationConfigurationArtifact { Dsl = "source {}" })
            {
                IsEnabled = true
            }
        };
        var artifact = CreateArtifact(triggers: [new TriggerBindingArtifact(Id.New(), TriggerType.Event, channel, true)]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ValidationEngineNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationIsValid_ReturnsSuccess()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Description = "Reverse the trigger side effects",
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalCapabilityIsNotDeclaredByPackage_ReturnsExtensionCapabilityNotConfigured()
    {
        var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
        await repository.UpsertAsync(ExternalPackage("contoso.billing", "task.other", new SemanticVersion(2, 1, 0)));
        var task = MessagingTask("task-one") with
        {
            ExtensionKey = "contoso.billing",
            CapabilityKey = "task.send-invoice",
            CapabilityVersion = "2.1.0"
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]) with
        {
            RequiredCapabilities =
            [
                new RequiredCapabilityArtifact(
                    "contoso.billing",
                    "task.send-invoice",
                    new SemanticVersion(2, 1, 0),
                    "Task")
            ]
        };
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
            new DefaultOrchestrationArtifactMigrator(),
            repository);

        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifact, SerializerOptions)!);

        AssertFailure(result, "ExtensionCapabilityNotConfigured");
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalCapabilityKindIsLooseOrDescriptorKindIsBlank_ReturnsSuccess()
    {
        foreach (var artifactAndPackage in new[]
                 {
                     CreateExternalCapabilityScenario(requiredKind: string.Empty, descriptorKind: "Task"),
                     CreateExternalCapabilityScenario(requiredKind: "Task", descriptorKind: string.Empty)
                 })
        {
            var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
            await repository.UpsertAsync(artifactAndPackage.Package);
            var validator = new MessagingRuntimeArtifactCompatibilityValidator(
                new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
                new DefaultOrchestrationArtifactMigrator(),
                repository);

            var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifactAndPackage.Artifact, SerializerOptions)!);

            Assert.True(result.Succeeded, result.ErrorMessage);
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalCapabilityPackageIsInactiveOrManifestIsSparse_ReturnsExtensionCapabilityNotConfigured()
    {
        var inactive = CreateExternalCapabilityScenario(requiredKind: "Task", descriptorKind: "Task");
        inactive.Package.Status = RuntimeExtensionPackageStatus.Disabled;
        var missingManifest = CreateExternalCapabilityScenario(requiredKind: "Task", descriptorKind: "Task");
        missingManifest.Package.Manifest = null!;
        var missingCapabilities = CreateExternalCapabilityScenario(requiredKind: "Task", descriptorKind: "Task");
        missingCapabilities.Package.Manifest = ExternalManifest(
            "contoso.billing",
            new SemanticVersion(2, 1, 0),
            capabilities: null);
        var scenarios = new[] { inactive, missingManifest, missingCapabilities };

        foreach (var scenario in scenarios)
        {
            var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
            await repository.UpsertAsync(scenario.Package);
            var validator = new MessagingRuntimeArtifactCompatibilityValidator(
                new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
                new DefaultOrchestrationArtifactMigrator(),
                repository);

            var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(scenario.Artifact, SerializerOptions)!);

            AssertFailure(result, "ExtensionCapabilityNotConfigured");
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalBundleIsRequiredButNotActivated_ReturnsExtensionBundleNotActivated()
    {
        var artifact = CreateArtifact() with
        {
            RequiredBundles =
            [
                new RequiredExtensionBundleArtifact(
                    "bundle-contoso-billing-2.1.0",
                    "contoso.billing",
                    new SemanticVersion(2, 1, 0),
                    "bundle-sha")
            ]
        };

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ExtensionBundleNotActivated");
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalBundleReferenceIsInvalid_ReturnsExtensionBundleReferenceInvalid()
    {
        var artifact = CreateArtifact() with
        {
            RequiredBundles =
            [
                new RequiredExtensionBundleArtifact(
                    string.Empty,
                    "contoso.billing",
                    new SemanticVersion(2, 1, 0),
                    "bundle-sha")
            ]
        };

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ExtensionBundleReferenceInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenRequiredBundlesAreBlankOrBuiltIn_ReturnsSuccess()
    {
        var artifact = CreateArtifact() with
        {
            RequiredBundles =
            [
                new RequiredExtensionBundleArtifact(string.Empty, string.Empty, Version, string.Empty),
                new RequiredExtensionBundleArtifact(string.Empty, ExtensionConstants.BuiltInExtensionKey, Version, string.Empty)
            ]
        };

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalBundleIsActivated_ReturnsSuccess()
    {
        var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
        await repository.UpsertAsync(ExternalPackage("contoso.billing", "task.send-invoice", new SemanticVersion(2, 1, 0)));
        var artifact = CreateArtifact() with
        {
            RequiredBundles =
            [
                new RequiredExtensionBundleArtifact(
                    "bundle-contoso.billing-2.1.0",
                    "contoso.billing",
                    new SemanticVersion(2, 1, 0),
                    "bundle-sha")
            ]
        };
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
            new DefaultOrchestrationArtifactMigrator(),
            repository);

        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifact, SerializerOptions)!);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenExternalBundleRepositoryHasNoActiveMatch_ReturnsExtensionBundleNotActivated()
    {
        var repository = new InMemoryRuntimeExtensionPackageRepository(new InMemoryRuntimeStore());
        var package = ExternalPackage("contoso.billing", "task.send-invoice", new SemanticVersion(2, 1, 0));
        package.BundleId = "different-bundle";
        await repository.UpsertAsync(package);
        var artifact = CreateArtifact() with
        {
            RequiredBundles =
            [
                new RequiredExtensionBundleArtifact(
                    "bundle-contoso.billing-2.1.0",
                    "contoso.billing",
                    new SemanticVersion(2, 1, 0),
                    "bundle-sha")
            ]
        };
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
            new DefaultOrchestrationArtifactMigrator(),
            repository);

        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifact, SerializerOptions)!);

        AssertFailure(result, "ExtensionBundleNotActivated");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationTopicIsMissing_ReturnsCompensationMessagingTopicMissing()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation(string.Empty, TaskKind.Messaging, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationMessagingTopicMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationConfigurationIsMissing_ReturnsSuccess()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
            {
                Configuration = null!
            }
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationDescriptionIsNull_ReturnsSuccess()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Description = null!,
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationKindIsUnsupported_ReturnsCompensationAdapterNotConfigured()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Http, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationTaskRuntimeAdapterNotConfigured");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationRetryPolicyIsInvalid_ReturnsRetryMaxRetriesInvalid()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
            {
                RetryPolicy = new RetryPolicyArtifact(
                    -1,
                    RetryStrategyType.Fixed,
                    new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                    [],
                    true)
            }
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryMaxRetriesInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationTimeoutPolicyIsInvalid_ReturnsTimeoutDurationInvalid()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
            {
                TimeoutPolicy = new TimeoutPolicyArtifact(
                    Duration.FromSeconds(0),
                    TimeoutBehavior.Fail,
                    new FailTimeoutBehaviorPolicyArtifact("TIMEOUT"))
            }
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TimeoutDurationInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenTriggerCompensationConditionExpressionIsMissing_ReturnsConditionExpressionMissing()
    {
        var trigger = EventTrigger("events.sales.sale.created") with
        {
            Compensation = Compensation("commands.sales.trigger.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
            {
                ExecutionCondition = EnabledCondition(string.Empty)
            }
        };
        var artifact = CreateArtifact(triggers: [trigger]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenStageConditionUsesUnsupportedEngine_ReturnsConditionEngineNotSupported()
    {
        var artifact = CreateArtifact(stages:
        [
            Stage("stage-one", 1, condition: EnabledCondition("true", EngineType.Plugin), tasks: [MessagingTask("task-one")])
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ConditionEngineNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenParallelGroupConditionExpressionIsMissing_ReturnsConditionExpressionMissing()
    {
        var group = new ParallelGroupArtifact(
            Id.New(),
            ParallelJoinPolicy.WaitAll,
            null,
            "fulfillment",
            ExecutionCondition: EnabledCondition(string.Empty));
        var artifact = CreateArtifact(stages:
        [
            Stage("stage-one", 1, parallelGroups: [group])
        ]);

        AssertFailure(await ValidateAsync(artifact), "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationParallelGroupConditionIsUnsupported_ReturnsConditionEngineNotSupported()
    {
        var group = new ParallelGroupArtifact(
            Id.New(),
            ParallelJoinPolicy.WaitAll,
            null,
            "rollback",
            ExecutionCondition: EnabledCondition("true", EngineType.Plugin));

        AssertFailure(
            await ValidateAsync(WithCompensation([CompensationStage("rollback", 1, groups: [group])])),
            "ConditionEngineNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenTaskKindIsNotMessaging_ReturnsTaskKindNotSupported()
    {
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [HttpTask("task-http")])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TaskRuntimeAdapterNotConfigured");
    }

    [Fact]
    public async Task ValidateAsync_WhenTaskConfigurationIsNotMessaging_ReturnsTaskConfigurationNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            Configuration = new HumanApprovalTaskConfigurationArtifact()
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TaskConfigurationNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenMessagingTopicIsMissing_ReturnsMessagingTopicMissing()
    {
        var task = MessagingTask("task-one") with
        {
            Configuration = MessagingConfiguration(string.Empty)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "MessagingTopicMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenMessagingDispatchIsSynchronous_ReturnsDispatchNotSupported()
    {
        var task = MessagingTask("task-one") with { DispatchType = TaskDispatchType.FireAndWait };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "MessagingDispatchTypeNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryCountIsNegative_ReturnsRetryMaxRetriesInvalid()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                -1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryMaxRetriesInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryDelayIsNegative_ReturnsRetryStrategyNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(new Duration(TimeSpan.FromSeconds(-1))),
                [],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryStrategyNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryPolicyHasRetriesWithoutErrorCodes_ReturnsRetryableErrorCodesMissing()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryableErrorCodesMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryPolicyHasZeroRetriesWithoutErrorCodes_ReturnsSuccess()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                0,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryPolicyHasRetriesAndExplicitErrorCodes_ReturnsSuccess()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                ["TransientMessagingError"],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryPolicyHasOnlyBlankErrorCodes_ReturnsRetryableErrorCodesMissing()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [" ", "\t"],
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryableErrorCodesMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenRetryPolicyHasNullErrorCodes_ReturnsRetryableErrorCodesMissing()
    {
        var task = MessagingTask("task-one") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                null!,
                true)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryableErrorCodesMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenTimeoutIsZero_ReturnsTimeoutDurationInvalid()
    {
        var task = MessagingTask("task-one") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(0),
                TimeoutBehavior.Fail,
                new FailTimeoutBehaviorPolicyArtifact("TIMEOUT"))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TimeoutDurationInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenTimeoutBehaviorPolicyIsMissing_ReturnsTimeoutBehaviorMismatch()
    {
        var task = MessagingTask("task-one") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(Duration.FromSeconds(30), TimeoutBehavior.Fail, null!)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TimeoutBehaviorMismatch");
    }

    [Fact]
    public async Task ValidateAsync_WhenWaitTimeoutDurationIsInvalid_ReturnsTimeoutWaitDurationInvalid()
    {
        var task = MessagingTask("task-one") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(30),
                TimeoutBehavior.Wait,
                new WaitTimeoutBehaviorPolicyArtifact(
                    OrchestrationActionOnTimeout.Block,
                    Duration.FromSeconds(0)))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TimeoutWaitDurationInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenReconcileRetryStrategyIsUnsupported_ReturnsRetryStrategyNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(30),
                TimeoutBehavior.Reconcile,
                new ReconcileTimeoutBehaviorPolicyArtifact(
                    OrchestrationActionOnTimeout.Block,
                    new RetryPolicyArtifact(
                        1,
                        RetryStrategyType.Exponential,
                        new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                        [],
                        true)))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryStrategyNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenTaskConditionExpressionIsMissing_ReturnsConditionExpressionMissing()
    {
        var task = MessagingTask("task-one") with
        {
            ExecutionCondition = EnabledCondition(string.Empty)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenTaskTransformationUsesUnsupportedEngine_ReturnsTransformationEngineNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            Transformation = EnabledTransformation("target {}", EngineType.Plugin)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TransformationEngineNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenResponseSchemaValidationHasNoDsl_ReturnsValidationDslMissing()
    {
        var task = MessagingTask("task-one") with
        {
            Configuration = MessagingConfiguration(
                "commands.sales.sale.reserve",
                responseBinding: SchemaBinding(validationEnabled: true))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ValidationDslMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenRequestSchemaValidationHasNoDsl_ReturnsValidationDslMissing()
    {
        var task = MessagingTask("task-one") with
        {
            Configuration = MessagingConfiguration(
                "commands.sales.sale.reserve",
                requestBinding: SchemaBinding(validationEnabled: true))
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ValidationDslMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationKindIsUnsupported_ReturnsCompensationTaskKindNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            Compensation = Compensation("commands.sales.undo", TaskKind.Http, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationTaskRuntimeAdapterNotConfigured");
    }

    [Fact]
    public async Task ValidateAsync_WhenTaskCompensationConfigurationIsMissing_ReturnsSuccess()
    {
        var task = MessagingTask("task-one") with
        {
            Compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
            {
                Configuration = null!
            }
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationConfigurationIsNotMessaging_ReturnsCompensationConfigurationNotSupported()
    {
        var compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
        {
            Configuration = new HumanApprovalTaskConfigurationArtifact()
        };
        var task = MessagingTask("task-one") with { Compensation = compensation };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationConfigurationNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationTopicIsMissing_ReturnsCompensationMessagingTopicMissing()
    {
        var task = MessagingTask("task-one") with
        {
            Compensation = Compensation(string.Empty, TaskKind.Messaging, TaskDispatchType.FireAndForget)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationMessagingTopicMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationUsesCallback_ReturnsCompensationDispatchTypeNotSupported()
    {
        var task = MessagingTask("task-one") with
        {
            Compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndWaitCallback)
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "CompensationDispatchTypeNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationRetryPolicyIsInvalid_ReturnsRetryMaxRetriesInvalid()
    {
        var compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
        {
            RetryPolicy = new RetryPolicyArtifact(
                -1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [],
                true)
        };
        var task = MessagingTask("task-one") with { Compensation = compensation };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "RetryMaxRetriesInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationTimeoutPolicyIsInvalid_ReturnsTimeoutDurationInvalid()
    {
        var compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(0),
                TimeoutBehavior.Fail,
                new FailTimeoutBehaviorPolicyArtifact("TIMEOUT"))
        };
        var task = MessagingTask("task-one") with { Compensation = compensation };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TimeoutDurationInvalid");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationConditionExpressionIsMissing_ReturnsConditionExpressionMissing()
    {
        var compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
        {
            ExecutionCondition = EnabledCondition(string.Empty)
        };
        var task = MessagingTask("task-one") with { Compensation = compensation };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenCompensationTransformationDslIsMissing_ReturnsTransformationDslMissing()
    {
        var compensation = Compensation("commands.sales.undo", TaskKind.Messaging, TaskDispatchType.FireAndForget) with
        {
            Transformation = EnabledTransformation(string.Empty)
        };
        var task = MessagingTask("task-one") with { Compensation = compensation };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "TransformationDslMissing");
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchSourceIsNotStage_ReturnsBranchSourceTypeNotSupported()
    {
        var stageOne = Stage("stage-one", 1, branchRules:
        [
            BranchRule(ElementType.Task, Id.New(), ElementType.Stage, Id.New())
        ]);
        var artifact = CreateArtifact(stages: [stageOne, Stage("stage-two", 2)]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "BranchSourceTypeNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchTargetIsNotStage_ReturnsBranchTargetTypeNotSupported()
    {
        var stageOne = Stage("stage-one", 1);
        var artifact = CreateArtifact(stages:
        [
            stageOne with
            {
                BranchRules = [BranchRule(ElementType.Stage, stageOne.Id, ElementType.Task, Id.New())]
            },
            Stage("stage-two", 2)
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "BranchTargetTypeNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchTargetIsMissing_ReturnsBranchTargetNotFound()
    {
        var stageOne = Stage("stage-one", 1);
        var artifact = CreateArtifact(stages:
        [
            stageOne with
            {
                BranchRules = [BranchRule(ElementType.Stage, stageOne.Id, ElementType.Stage, Id.New())]
            }
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "BranchTargetNotFound");
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchNavigatesBackwards_ReturnsBranchTargetOrderNotSupported()
    {
        var stageOne = Stage("stage-one", 1);
        var stageTwo = Stage("stage-two", 2);
        var artifact = CreateArtifact(stages:
        [
            stageOne,
            stageTwo with
            {
                BranchRules = [BranchRule(ElementType.Stage, stageTwo.Id, ElementType.Stage, stageOne.Id)]
            }
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "BranchTargetOrderNotSupported");
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchNavigatesForwardWithCondition_ReturnsSuccess()
    {
        var stageOne = Stage("stage-one", 1);
        var stageTwo = Stage("stage-two", 2);
        var artifact = CreateArtifact(stages:
        [
            stageOne with
            {
                BranchRules = [BranchRule(ElementType.Stage, stageOne.Id, ElementType.Stage, stageTwo.Id)]
            },
            stageTwo
        ]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenStageBranchesAreNull_ReturnsSuccess()
    {
        var artifact = CreateArtifact(stages:
        [
            Stage("stage-one", 1) with { BranchRules = null! }
        ]);

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenBranchConditionExpressionIsMissing_ReturnsConditionExpressionMissing()
    {
        var stageOne = Stage("stage-one", 1);
        var stageTwo = Stage("stage-two", 2);
        var artifact = CreateArtifact(stages:
        [
            stageOne with
            {
                BranchRules =
                [
                    new BranchRuleArtifact(
                        Id.New(),
                        ElementType.Stage,
                        stageOne.Id,
                        EnabledCondition(string.Empty),
                        ElementType.Stage,
                        stageTwo.Id)
                ]
            },
            stageTwo
        ]);

        var result = await ValidateAsync(artifact);

        AssertFailure(result, "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_AcceptsAStandaloneExplicitCompensationTask()
    {
        var compensationTask = CompensationTask("release");
        var artifact = CreateArtifact() with
        {
            CompensationPlan = new CompensationPlanArtifact(
                Id.New(),
                [new CompensationStageArtifact(
                    Id.New(), "rollback", "Rollback", 0, true, DisabledCondition(),
                    [compensationTask], [], [])],
                [])
        };

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_RejectsAParallelCompensationTaskWithoutAGroup()
    {
        var compensationTask = CompensationTask("release") with { ExecutionMode = TaskExecutionMode.Parallel };
        var artifact = CreateArtifact() with
        {
            CompensationPlan = new CompensationPlanArtifact(
                Id.New(),
                [new CompensationStageArtifact(
                    Id.New(), "rollback", "Rollback", 0, true, DisabledCondition(),
                    [compensationTask], [], [])],
                [])
        };

        AssertFailure(await ValidateAsync(artifact), "CompensationParallelModeInvalid");
    }

    [Fact]
    public async Task ValidateAsync_RejectsANonPositiveCompensationParallelismCeiling()
    {
        var groupId = Id.New();
        var compensationTask = CompensationTask("release") with
        {
            ExecutionMode = TaskExecutionMode.Parallel,
            ParallelGroupId = groupId
        };
        var artifact = CreateArtifact() with
        {
            CompensationPlan = new CompensationPlanArtifact(
                Id.New(),
                [new CompensationStageArtifact(
                    Id.New(), "rollback", "Rollback", 0, true, DisabledCondition(),
                    [compensationTask], [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 0)], [])],
                [])
        };

        AssertFailure(await ValidateAsync(artifact), "CompensationParallelismInvalid");
    }

    [Fact]
    public async Task ValidateAsync_RejectsEveryExplicitCompensationIdentityConflict()
    {
        var task = CompensationTask("undo");
        var stage = CompensationStage("rollback", 1, [task]);

        var duplicateStageId = stage with { Key = "other" };
        AssertFailure(await ValidateAsync(WithCompensation([stage, duplicateStageId])),
            "CompensationGraphIdentityConflict");

        var duplicateStageKey = CompensationStage("ROLLBACK", 2, [CompensationTask("other")]);
        AssertFailure(await ValidateAsync(WithCompensation([stage, duplicateStageKey])),
            "CompensationGraphIdentityConflict");

        var duplicateTask = CompensationTask("other") with { Id = task.Id };
        AssertFailure(await ValidateAsync(WithCompensation([
            stage,
            CompensationStage("cleanup", 2, [duplicateTask])
        ])), "CompensationGraphIdentityConflict");
    }

    [Fact]
    public async Task ValidateAsync_RejectsDanglingAndUnsupportedCompensationRelations()
    {
        var trigger = EventTrigger("events.sales.created");
        var forwardTask = MessagingTask("forward");
        var compensationTask = CompensationTask("undo");
        var stage = CompensationStage("rollback", 1, [compensationTask]);
        var artifact = CreateArtifact(
            stages: [Stage("forward", 1, tasks: [forwardTask])],
            triggers: [trigger]);

        async Task AssertRelationFailure(CompensationRelationArtifact relation)
        {
            var candidate = artifact with
            {
                CompensationPlan = CompensationPlan([stage], [relation])
            };
            AssertFailure(await ValidateAsync(candidate), "CompensationRelationTargetNotFound");
        }

        await AssertRelationFailure(new CompensationRelationArtifact(
            Id.New(), ForwardElementType.Task, forwardTask.Id, Id.New()));
        await AssertRelationFailure(new CompensationRelationArtifact(
            Id.New(), ForwardElementType.Task, Id.New(), compensationTask.Id));
        await AssertRelationFailure(new CompensationRelationArtifact(
            Id.New(), ForwardElementType.Trigger, Id.New(), compensationTask.Id));
        await AssertRelationFailure(new CompensationRelationArtifact(
            Id.New(), (ForwardElementType)int.MaxValue, trigger.Id, compensationTask.Id));
    }

    [Fact]
    public async Task ValidateAsync_RejectsMixedActivationPoliciesForTheSameCompensationTask()
    {
        var trigger = EventTrigger("events.sales.created");
        var forwardTask = MessagingTask("forward");
        var compensationTask = CompensationTask("undo");
        var artifact = CreateArtifact(
            stages: [Stage("forward", 1, tasks: [forwardTask])],
            triggers: [trigger]) with
        {
            CompensationPlan = CompensationPlan(
                [CompensationStage("rollback", 1, [compensationTask])],
                [
                    new CompensationRelationArtifact(
                        Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id,
                        CompensationActivationPolicy.AnyCompleted),
                    new CompensationRelationArtifact(
                        Id.New(), ForwardElementType.Trigger, trigger.Id, compensationTask.Id,
                        CompensationActivationPolicy.AllCompleted)
                ])
        };

        AssertFailure(await ValidateAsync(artifact), "CompensationActivationPolicyConflict");
    }

    [Fact]
    public async Task ValidateAsync_RejectsInvalidCompensationStageAndBranchConditions()
    {
        var invalidStage = CompensationStage("rollback", 1, [CompensationTask("undo")]) with
        {
            ExecutionCondition = EnabledCondition(string.Empty)
        };
        AssertFailure(await ValidateAsync(WithCompensation([invalidStage])), "ConditionExpressionMissing");

        var first = CompensationStage("rollback", 1, [CompensationTask("undo")]);
        var second = CompensationStage("cleanup", 2, [CompensationTask("cleanup")]);
        first = first with
        {
            BranchRules =
            [
                new BranchRuleArtifact(
                    Id.New(), ElementType.Stage, first.Id, EnabledCondition(string.Empty),
                    ElementType.Stage, second.Id)
            ]
        };
        AssertFailure(await ValidateAsync(WithCompensation([first, second])), "ConditionExpressionMissing");
    }

    [Fact]
    public async Task ValidateAsync_RejectsInvalidCompensationBranchSourcesAndTargets()
    {
        var task = CompensationTask("undo");
        var first = CompensationStage("rollback", 1, [task]);
        var second = CompensationStage("cleanup", 2, [CompensationTask("cleanup")]);

        async Task AssertBranchFailure(BranchRuleArtifact branch, string code, bool reverseStages = false)
        {
            var source = first with { BranchRules = [branch] };
            var stages = reverseStages ? new[] { second, source } : new[] { source, second };
            AssertFailure(await ValidateAsync(WithCompensation(stages)), code);
        }

        await AssertBranchFailure(
            BranchRule(ElementType.Stage, Id.New(), ElementType.Stage, second.Id),
            "CompensationBranchSourceNotFound");
        await AssertBranchFailure(
            BranchRule(ElementType.Orchestration, first.Id, ElementType.Stage, second.Id),
            "CompensationBranchSourceNotFound");
        await AssertBranchFailure(
            BranchRule(ElementType.Task, task.Id, ElementType.Task, second.Id),
            "CompensationBranchTargetInvalid");
        await AssertBranchFailure(
            BranchRule(ElementType.Task, task.Id, ElementType.Stage, Id.New()),
            "CompensationBranchTargetInvalid");

        var backwards = second with
        {
            BranchRules = [BranchRule(ElementType.Stage, second.Id, ElementType.Stage, first.Id)]
        };
        AssertFailure(await ValidateAsync(WithCompensation([first, backwards])),
            "CompensationBranchTargetInvalid");
    }

    [Fact]
    public async Task ValidateAsync_RejectsInvalidCompensationGroupAssignmentsAndAdapters()
    {
        var groupId = Id.New();
        var parallel = CompensationTask("undo") with
        {
            ExecutionMode = TaskExecutionMode.Parallel,
            ParallelGroupId = groupId
        };
        var group = new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2);
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [parallel], [group, group])
        ])), "CompensationParallelGroupIdentityConflict");

        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [parallel])
        ])), "CompensationParallelGroupNotFound");

        var sequentialInGroup = CompensationTask("undo") with { ParallelGroupId = groupId };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [sequentialInGroup], [group])
        ])), "CompensationParallelModeInvalid");

        var unsupported = CompensationTask("undo") with { Kind = TaskKind.Http };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [unsupported])
        ])), "CompensationTaskRuntimeAdapterNotConfigured");

        var invalidAdapterPayload = CompensationTask("undo") with
        {
            Configuration = MessagingConfiguration(string.Empty)
        };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [invalidAdapterPayload])
        ])), "CompensationMessagingTopicMissing");
    }

    [Fact]
    public async Task ValidateAsync_AppliesPoliciesConditionsAndTransformationsToCompensationTasks()
    {
        var retry = CompensationTask("retry") with
        {
            RetryPolicy = new RetryPolicyArtifact(
                -1,
                RetryStrategyType.Fixed,
                new FixedRetryStrategyArtifact(Duration.FromSeconds(1)),
                [],
                true)
        };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [retry])
        ])), "RetryMaxRetriesInvalid");

        var timeout = CompensationTask("timeout") with
        {
            TimeoutPolicy = new TimeoutPolicyArtifact(
                Duration.FromSeconds(0),
                TimeoutBehavior.Fail,
                new FailTimeoutBehaviorPolicyArtifact("TIMEOUT"))
        };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [timeout])
        ])), "TimeoutDurationInvalid");

        var condition = CompensationTask("condition") with
        {
            ExecutionCondition = EnabledCondition(string.Empty)
        };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [condition])
        ])), "ConditionExpressionMissing");

        var transformation = CompensationTask("transform") with
        {
            Transformation = EnabledTransformation(string.Empty)
        };
        AssertFailure(await ValidateAsync(WithCompensation([
            CompensationStage("rollback", 1, [transformation])
        ])), "TransformationDslMissing");
    }

    [Fact]
    public async Task ValidateAsync_AcceptsACompleteParallelBranchedCompensationGraph()
    {
        var groupId = Id.New();
        var parallel = CompensationTask("undo") with
        {
            ExecutionMode = TaskExecutionMode.Parallel,
            ParallelGroupId = groupId
        };
        var first = CompensationStage(
            "rollback",
            1,
            [parallel],
            [new ParallelGroupArtifact(groupId, ParallelJoinPolicy.WaitAll, 2)]);
        var second = CompensationStage("cleanup", 2, [CompensationTask("cleanup")]);
        first = first with
        {
            BranchRules = [BranchRule(ElementType.Task, parallel.Id, ElementType.Stage, second.Id)]
        };

        var result = await ValidateAsync(WithCompensation([first, second]));

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_AcceptsNullOptionalCompensationCollectionsAndConsistentRelations()
    {
        var empty = CreateArtifact() with
        {
            TriggerBindings = null!,
            StageDefinitions = null!,
            CompensationPlan = new CompensationPlanArtifact(Id.New(), null!, null!)
        };
        Assert.True((await ValidateAsync(empty)).Succeeded);

        var sparseStage = CompensationStage("rollback", 1) with
        {
            TaskDefinitions = null!,
            ParallelGroups = null!,
            BranchRules = null!,
        };
        Assert.True((await ValidateAsync(WithCompensation([sparseStage]))).Succeeded);

        var standalone = WithCompensation([
            CompensationStage("standalone", 1, tasks: [CompensationTask("undo-standalone")])
        ]) with
        {
            StageDefinitions = null!
        };
        Assert.True((await ValidateAsync(standalone)).Succeeded);

        var trigger = EventTrigger("events.sales.created");
        var forwardTask = MessagingTask("forward");
        var compensationTask = CompensationTask("undo") with { OnErrorPolicy = OnErrorPolicy.Continue };
        var disabledTask = CompensationTask("disabled") with { IsEnabled = false };
        var artifact = CreateArtifact(
            stages: [Stage("forward", 1, tasks: [forwardTask])],
            triggers: [trigger]) with
        {
            CompensationPlan = CompensationPlan(
                [CompensationStage("rollback", 1, [compensationTask, disabledTask])],
                [
                    new CompensationRelationArtifact(
                        Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id),
                    new CompensationRelationArtifact(
                        Id.New(), ForwardElementType.Trigger, trigger.Id, compensationTask.Id)
                ])
        };

        var result = await ValidateAsync(artifact);

        Assert.True(result.Succeeded, result.ErrorMessage);
    }

    [Fact]
    public void PrivateValidationHelpersCoverNonMessagingAndNullOptionalBranches()
    {
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateRequestValidation",
            new HumanApprovalTaskConfigurationArtifact(),
            "task 'approval' request").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateResponseValidation",
            new HumanApprovalTaskConfigurationArtifact(),
            "task 'approval' response").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateCondition",
            null!,
            "owner").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateTransformation",
            null!,
            "owner").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateValidation",
            new ValidationArtifact(EngineType.DSL, new DslValidationConfigurationArtifact { Dsl = "ignored" })
            {
                IsEnabled = false
            },
            null!,
            "owner").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateValidation",
            null!,
            SchemaBinding(validationEnabled: false),
            "owner").Succeeded);
        Assert.True(InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
            "ValidateValidation",
            DslValidation("validate"),
            SchemaBinding(validationEnabled: false),
            "owner").Succeeded);
        AssertFailure(
            InvokePrivate<RuntimeArtifactCompatibilityValidationResult>(
                "ValidateValidation",
                DslValidation(string.Empty),
                SchemaBinding(validationEnabled: false),
                "owner"),
            "ValidationDslMissing");
    }

    private static async Task<RuntimeArtifactCompatibilityValidationResult> ValidateAsync(OrchestrationArtifact artifact)
    {
        var payload = JsonSerializer.SerializeToNode(artifact, SerializerOptions)!;
        return await new MessagingRuntimeArtifactCompatibilityValidator().ValidateAsync(payload);
    }

    private static RuntimeExtensionPackage ExternalPackage(
        string extensionKey,
        string capabilityKey,
        SemanticVersion version)
        => new()
        {
            Id = Id.New(),
            BundleId = $"bundle-{extensionKey}-{version}",
            ExtensionKey = extensionKey,
            Version = version,
            Sha256 = "bundle-sha",
            SizeBytes = 1024,
            Status = RuntimeExtensionPackageStatus.Activated,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow,
            ActivatedOnUtc = DateTime.UtcNow,
            Manifest = ExternalManifest(
                extensionKey,
                version,
                [
                    new ExtensionCapabilityDescriptor(
                        new CapabilityKey(capabilityKey),
                        version,
                        "Task",
                        capabilityKey)
                ])
        };

    private static (OrchestrationArtifact Artifact, RuntimeExtensionPackage Package) CreateExternalCapabilityScenario(
        string requiredKind,
        string descriptorKind)
    {
        var version = new SemanticVersion(2, 1, 0);
        var task = MessagingTask("task-one") with
        {
            ExtensionKey = "contoso.billing",
            CapabilityKey = "task.send-invoice",
            CapabilityVersion = "2.1.0"
        };
        var artifact = CreateArtifact(stages: [Stage("stage-one", 1, tasks: [task])]) with
        {
            RequiredCapabilities =
            [
                new RequiredCapabilityArtifact(
                    "contoso.billing",
                    "task.send-invoice",
                    version,
                    requiredKind)
            ]
        };
        var package = ExternalPackage("contoso.billing", "task.send-invoice", version);
        package.Manifest = ExternalManifest(
            "contoso.billing",
            version,
            [
                new ExtensionCapabilityDescriptor(
                    new CapabilityKey("task.send-invoice"),
                    version,
                    descriptorKind,
                    "task.send-invoice")
            ]);

        return (artifact, package);
    }

    private static KrackendExtensionManifest ExternalManifest(
        string extensionKey,
        SemanticVersion version,
        IReadOnlyCollection<ExtensionCapabilityDescriptor>? capabilities)
        => new(
            new ExtensionKey(extensionKey),
            version,
            extensionKey,
            "Contoso",
            ExtensionLoadMode.ExternalAssembly,
            ExtensionTrustLevel.PublisherTrusted)
        {
            Capabilities = capabilities?.ToArray()!
        };

    private static void AssertFailure(RuntimeArtifactCompatibilityValidationResult result, string errorCode)
    {
        Assert.False(result.Succeeded);
        Assert.Equal(errorCode, result.ErrorCode);
    }

    private static TResult InvokePrivate<TResult>(string methodName, params object?[] arguments)
    {
        var method = typeof(MessagingRuntimeArtifactCompatibilityValidator).GetMethod(
            methodName,
            BindingFlags.Static | BindingFlags.NonPublic)!;
        return (TResult)method.Invoke(null, arguments)!;
    }

    private static OrchestrationArtifact CreateArtifact(
        IReadOnlyList<StageArtifact>? stages = null,
        IReadOnlyList<TriggerBindingArtifact>? triggers = null)
        => new(
            Id.New(),
            Id.New(),
            "sales.sale.created",
            "Sale Created",
            "sales",
            Version,
            new Checksum("checksum"),
            triggers ?? [EventTrigger("events.sales.sale.created")],
            [],
            stages ?? [Stage("stage-one", 1, tasks: [MessagingTask("task-one")])]);

    private static StageArtifact Stage(
        string key,
        int order,
        ExecutionConditionArtifact? condition = null,
        IReadOnlyList<TaskArtifact>? tasks = null,
        IReadOnlyList<BranchRuleArtifact>? branchRules = null,
        IReadOnlyList<ParallelGroupArtifact>? parallelGroups = null)
        => new(
            Id.New(),
            key,
            key,
            order,
            true,
            condition ?? DisabledCondition(),
            tasks ?? [],
            parallelGroups ?? [],
            branchRules ?? []);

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
            DisabledCondition(),
            DisabledTransformation(),
            MessagingConfiguration($"commands.{key}"),
            null,
            null,
            OnErrorPolicy.Stop,
            null,
            TaskDispatchType.FireAndWaitCallback,
            true);

    private static CompensationTaskArtifact CompensationTask(string key)
        => new(
            Id.New(), key, key, 0, string.Empty, TaskKind.Messaging,
            TaskExecutionMode.Sequential, null, DisabledCondition(), DisabledTransformation(),
            MessagingConfiguration($"commands.{key}"), null, null, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);

    private static CompensationStageArtifact CompensationStage(
        string key,
        int order,
        IReadOnlyList<CompensationTaskArtifact>? tasks = null,
        IReadOnlyList<ParallelGroupArtifact>? groups = null)
        => new(
            Id.New(), key, key, order, true, DisabledCondition(),
            tasks ?? [], groups ?? [], []);

    private static CompensationPlanArtifact CompensationPlan(
        IReadOnlyList<CompensationStageArtifact> stages,
        IReadOnlyList<CompensationRelationArtifact>? relations = null)
        => new(Id.New(), stages, relations ?? []);

    private static OrchestrationArtifact WithCompensation(
        IReadOnlyList<CompensationStageArtifact> stages,
        IReadOnlyList<CompensationRelationArtifact>? relations = null)
        => CreateArtifact() with { CompensationPlan = CompensationPlan(stages, relations) };

    private static TaskArtifact HttpTask(string key)
        => MessagingTask(key) with
        {
            Kind = TaskKind.Http,
            Configuration = new HttpTaskConfigurationArtifact(
                null!,
                "Services:Demo",
                "/demo",
                "POST",
                JsonNode.Parse("{}"),
                JsonNode.Parse("{}"),
                [200],
                true),
            DispatchType = TaskDispatchType.FireAndWait
        };

    private static MessagingTaskConfigurationArtifact MessagingConfiguration(
        string topic,
        SchemaBindingArtifact? requestBinding = null,
        SchemaBindingArtifact? responseBinding = null)
        => new(topic, Version, requestBinding)
        {
            RequestSchemaBinding = requestBinding,
            ResponseSchemaBinding = responseBinding
        };

    private static CompensationArtifact Compensation(
        string topic,
        TaskKind kind,
        TaskDispatchType dispatchType)
        => new(
            kind,
            DisabledTransformation(),
            DisabledCondition(),
            MessagingConfiguration(topic),
            null,
            null,
            dispatchType);

    private static BranchRuleArtifact BranchRule(
        ElementType fromType,
        Id fromId,
        ElementType toType,
        Id toId)
        => new(Id.New(), fromType, fromId, EnabledCondition("true"), toType, toId);

    private static TriggerBindingArtifact EventTrigger(string topic)
        => new(Id.New(), TriggerType.Event, EventTriggerChannel(topic), true);

    private static EventTriggerChannelArtifact EventTriggerChannel(string topic)
        => new(SchemaBinding(validationEnabled: false), topic, Version);

    private static SchemaBindingArtifact SchemaBinding(bool validationEnabled)
        => new(
            Id.New(),
            ElementType.Task,
            Id.New(),
            Id.New(),
            "sales.sale.created",
            Version,
            Id.New(),
            false)
        {
            IsValidationEnabled = validationEnabled,
            ContractKind = SchemaContractKind.CommandRequest
        };

    private static ExecutionConditionArtifact DisabledCondition()
        => new(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression(string.Empty)))
        {
            IsEnabled = false
        };

    private static ExecutionConditionArtifact EnabledCondition(
        string expression,
        EngineType engine = EngineType.DSL)
        => new(engine, new DslConditionConfigurationArtifact(new Expression(expression)))
        {
            IsEnabled = true
        };

    private static TransformationArtifact DisabledTransformation()
        => new(EngineType.DSL, new DslTransformationConfigurationArtifact())
        {
            IsEnabled = false
        };

    private static TransformationArtifact EnabledTransformation(
        string dsl,
        EngineType engine = EngineType.DSL)
        => new(engine, new DslTransformationConfigurationArtifact { Dsl = dsl })
        {
            IsEnabled = true
        };

    private static ValidationArtifact DslValidation(string dsl)
        => new(EngineType.DSL, new DslValidationConfigurationArtifact { Dsl = dsl })
        {
            IsEnabled = true
        };

    private sealed class UnsupportedTimeoutBehaviorPolicyArtifact : ITimeoutBehaviorPolicyArtifact
    {
        public TimeoutBehavior Behavior => TimeoutBehavior.Fail;
    }
}
