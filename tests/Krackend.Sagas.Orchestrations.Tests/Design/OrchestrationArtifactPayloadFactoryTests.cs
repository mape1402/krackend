using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.SchemaRegistry;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class OrchestrationArtifactPayloadFactoryTests
{
    [Fact]
    public void CreatePayloadJson_IncludesValidTriggerPathAndRejectsUnknownNodes()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        var trigger = version.TriggerBindings.Single();
        var stage = version.StageDefinitions.Single();
        version.TriggerPathGraph = new TriggerPathGraphArtifact([stage.Id], [], [new(trigger.Id, stage.Id)]);
        var factory = new OrchestrationArtifactPayloadFactory();

        var payload = JsonNode.Parse(factory.CreatePayloadJson(definition, version))!;
        Assert.NotNull(payload["TriggerPathGraph"]);
        Assert.Single(payload["TriggerPathGraph"]!["Entries"]!.AsArray());
        var eventPlan = Assert.Single(payload["TriggerEventPlans"]!.AsArray());
        Assert.Contains(trigger.Id.ToString(), eventPlan!["Trigger"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        version.TriggerPathGraph = new TriggerPathGraphArtifact([Id.New()], [], [new(trigger.Id, Id.New())]);
        Assert.Throws<ArgumentException>(() => factory.CreatePayloadJson(definition, version));
    }

    [Fact]
    public void LegacyLinearPayloadDoesNotIncludeTriggerEventPlans()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        var payload = JsonNode.Parse(new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version))!.AsObject();
        Assert.False(payload.ContainsKey("TriggerEventPlans"));
    }

    [Fact]
    public void FrozenPayloadContainsNormalizationGateLifecyclePlan()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        var trigger = version.TriggerBindings.Single(); var stage = version.StageDefinitions.Single(); var gate = Id.New();
        var binding = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gate, Id.New(), "input", new SemanticVersion(1, 0, 0), Id.New(), false);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        version.NormalizationGates = [new NormalizationGateArtifact(gate, "normalize", binding, [new NormalizationInputArtifact("v1", binding, mapping)])];
        version.TriggerPathGraph = new TriggerPathGraphArtifact([gate, stage.Id], [new(gate, stage.Id)], [new(trigger.Id, gate)]);

        var payload = JsonNode.Parse(new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version))!;
        var plan = JsonSerializer.Deserialize<TriggerEventPlanArtifact>(payload["TriggerEventPlans"]![0]!.ToJsonString())!;
        Assert.Equal(new TriggerEventPort(gate, TriggerEventPortKind.GateStarted), plan.Entry);
        Assert.Contains(new TriggerEventPort(gate, TriggerEventPortKind.GateCompleted), plan.Ports);
        Assert.Equal(plan.Entry, TriggerEventGraph.Restore(plan).Entry);
    }

    [Fact]
    public void FrozenPayloadIncludesTheSwitchBeforeItsAlternatives()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        var trigger = version.TriggerBindings.Single();
        var stage = version.StageDefinitions.Single();
        var gate = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gate, Id.New(), "order",
            new SemanticVersion(1, 0, 0), Id.New(), true);
        var condition = new ExecutionConditionArtifact(EngineType.DSL,
            new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        version.SwitchGates = [new SwitchGateArtifact(gate, "route", [new(Id.New(), "first", condition, stage.Id, schema)])];
        version.TriggerPathGraph = new TriggerPathGraphArtifact([gate, stage.Id], [new(gate, stage.Id)], [new(trigger.Id, gate)]);
        var payload = JsonNode.Parse(new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version))!;
        var plan = payload["TriggerEventPlans"]![0]!.Deserialize<TriggerEventPlanArtifact>()!;
        Assert.Equal(new TriggerEventPort(gate, TriggerEventPortKind.GateStarted), plan.Entry);
        Assert.Contains(new TriggerEventDependency(new(gate, TriggerEventPortKind.GateCompleted),
            new(stage.Id, TriggerEventPortKind.StageEntered)), plan.Dependencies);
    }

    [Theory]
    [InlineData(OrchestrationVersionReviewOperation.Deprecate, "deprecate")]
    [InlineData(OrchestrationVersionReviewOperation.Archive, "archive")]
    public void LifecyclePayloadContainsOnlyTheActionTargetAndItsIntegrityChecksum(
        OrchestrationVersionReviewOperation operation,
        string expectedOperation)
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);

        var result = new OrchestrationLifecycleArtifactPayloadFactory().CreatePayload(definition, version, operation);
        var payload = JsonNode.Parse(result.Json)!.AsObject();

        Assert.Equal(OrchestrationVersionLifecycleArtifact.Kind, payload["ArtifactKind"]!.GetValue<string>());
        Assert.Equal(expectedOperation, payload["Operation"]!.GetValue<string>());
        Assert.Equal(definition.Id.ToString(), payload["OrchestrationDefinitionId"]!.GetValue<string>());
        Assert.Equal(definition.Key, payload["OrchestrationDefinitionKey"]!.GetValue<string>());
        Assert.Equal(version.Id.ToString(), payload["OrchestrationVersionId"]!.GetValue<string>());
        Assert.Equal(version.Version!.Value.ToString(), payload["Version"]!.GetValue<string>());
        Assert.Equal(version.Checksum.Value, payload["TargetArtifactChecksum"]!.GetValue<string>());
        Assert.Null(payload["TriggerBindings"]);
        Assert.Null(payload["StageDefinitions"]);
        Assert.Null(payload["MetadataDescriptors"]);
        Assert.Equal(
            $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(result.Json))).ToLowerInvariant()}",
            result.Checksum.Value);
    }

    [Fact]
    public void LifecyclePayloadRejectsNonLifecycleOperationsAndUnversionedDrafts()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        var factory = new OrchestrationLifecycleArtifactPayloadFactory();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            factory.CreatePayload(definition, version, OrchestrationVersionReviewOperation.Deploy));

        version.Version = null;
        Assert.Throws<InvalidOperationException>(() =>
            factory.CreatePayload(definition, version, OrchestrationVersionReviewOperation.Deprecate));
    }

    [Fact]
    public void CreatePayloadJson_PreservesRuntimeCriticalDesignConfiguration()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var artifact = JsonNode.Parse(payloadJson)!.AsObject();
        var trigger = artifact["TriggerBindings"]!.AsArray()[0]!["TriggerChannel"]!.AsObject();
        var stage = artifact["StageDefinitions"]!.AsArray()[0]!.AsObject();
        var task = stage["TaskDefinitions"]!.AsArray()[0]!.AsObject();
        var taskConfiguration = task["Configuration"]!.AsObject();
        var compensation = task["Compensation"]!.AsObject();

        Assert.Equal("order.fulfillment", artifact["Key"]!.GetValue<string>());
        Assert.Single(artifact["TriggerBindings"]!.AsArray());
        Assert.Equal(version.TriggerBindings[0].Key, artifact["TriggerBindings"]!.AsArray()[0]!["Key"]!.GetValue<string>());
        Assert.Single(artifact["VariableDefinitions"]!.AsArray());
        Assert.Equal("orders.created", trigger["Topic"]!.GetValue<string>());
        Assert.True(trigger["Validation"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("trigger payload validation", trigger["Validation"]!["Configuration"]!["Dsl"]!.GetValue<string>());

        Assert.Equal("reserve-inventory", stage["Key"]!.GetValue<string>());
        Assert.True(stage["ExecutionCondition"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal((int)EngineType.DSL, stage["ExecutionCondition"]!["Engine"]!.GetValue<int>());
        Assert.Equal("payload.total > 0", stage["ExecutionCondition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());
        Assert.Single(stage["ParallelGroups"]!.AsArray());
        Assert.Equal(2, stage["ParallelGroups"]![0]!["Order"]!.GetValue<int>());
        Assert.True(stage["ParallelGroups"]![0]!["ExecutionCondition"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("payload.groupReady", stage["ParallelGroups"]![0]!["ExecutionCondition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());
        Assert.Single(stage["BranchRules"]!.AsArray());
        Assert.Equal("outputs.reserveStock.reserved == true", stage["BranchRules"]!.AsArray()[0]!["Condition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());

        Assert.Equal("reserve-stock", task["Key"]!.GetValue<string>());
        Assert.Equal((int)TaskKind.Messaging, task["Kind"]!.GetValue<int>());
        Assert.Equal((int)TaskExecutionMode.Parallel, task["ExecutionMode"]!.GetValue<int>());
        Assert.Equal((int)TaskDispatchType.FireAndWaitCallback, task["DispatchType"]!.GetValue<int>());
        Assert.True(task["IsEnabled"]!.GetValue<bool>());
        Assert.Equal((int)OnErrorPolicy.StopAndCompensate, task["OnErrorPolicy"]!.GetValue<int>());
        Assert.True(task["ExecutionCondition"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("payload.items.length > 0", task["ExecutionCondition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());
        Assert.True(task["Transformation"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("inventory.reserve", taskConfiguration["Topic"]!.GetValue<string>());
        Assert.True(taskConfiguration["RequestSchemaBinding"]!["IsValidationEnabled"]!.GetValue<bool>());
        Assert.True(taskConfiguration["ResponseSchemaBinding"]!["IsValidationEnabled"]!.GetValue<bool>());
        Assert.Equal("knowl:inventory.reserve.request", taskConfiguration["RequestSchemaBinding"]!["Snapshot"]!["ContractId"]!.GetValue<string>());
        Assert.Equal("source:inventory.reserve.request", taskConfiguration["RequestSchemaBinding"]!["Snapshot"]!["SourceArtifactId"]!.GetValue<string>());
        Assert.Equal("knowl", taskConfiguration["RequestSchemaBinding"]!["Snapshot"]!["ResolvedBy"]!.GetValue<string>());
        Assert.True(taskConfiguration["RequestValidation"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("request payload validation", taskConfiguration["RequestValidation"]!["Configuration"]!["Dsl"]!.GetValue<string>());
        Assert.True(taskConfiguration["ResponseValidation"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("response payload validation", taskConfiguration["ResponseValidation"]!["Configuration"]!["Dsl"]!.GetValue<string>());
        Assert.Equal("1.0.0", taskConfiguration["Version"]!.GetValue<string>());
        Assert.Equal((int)RetryStrategyType.Fixed, task["RetryPolicy"]!["StrategyType"]!.GetValue<int>());
        Assert.Equal(3, task["RetryPolicy"]!["MaxRetries"]!.GetValue<int>());
        Assert.Equal((int)TimeoutBehavior.Reconcile, task["TimeoutPolicy"]!["TimeoutBehavior"]!.GetValue<int>());

        Assert.Equal((int)TaskKind.Messaging, compensation["CompensationTaskKind"]!.GetValue<int>());
        Assert.Equal((int)OnErrorPolicy.Continue, compensation["OnErrorPolicy"]!.GetValue<int>());
        Assert.True(compensation["ExecutionCondition"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("outputs.reserveStock.reserved == true", compensation["ExecutionCondition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());
        Assert.True(compensation["Transformation"]!["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("inventory.release", compensation["Configuration"]!["Topic"]!.GetValue<string>());
        Assert.True(compensation["Configuration"]!["SchemaBinding"]!["IsValidationEnabled"]!.GetValue<bool>());
        Assert.Equal((int)RetryStrategyType.Fixed, compensation["RetryPolicy"]!["StrategyType"]!.GetValue<int>());
    }

    [Fact]
    public void CreatePayloadJson_WhenTaskHasNoOptionalPolicies_EmitsDeployableArtifact()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var artifact = JsonNode.Parse(payloadJson)!.AsObject();
        var task = artifact["StageDefinitions"]!.AsArray()[0]!["TaskDefinitions"]!.AsArray()[0]!.AsObject();

        Assert.Equal((int)TaskKind.Messaging, task["Kind"]!.GetValue<int>());
        Assert.Equal((int)TaskDispatchType.FireAndWaitCallback, task["DispatchType"]!.GetValue<int>());
        Assert.Null(task["RetryPolicy"]);
        Assert.Null(task["TimeoutPolicy"]);
        Assert.Null(task["Compensation"]);
    }

    [Fact]
    public void CreatePayloadJson_EmitsTheIndependentCompensationGraphAndForwardRelations()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        var planId = Id.New();
        var stageId = Id.New();
        var forwardStageId = Id.New();
        var insertBeforeStageId = Id.New();
        var forwardTaskId = Id.New();
        var compensationTaskId = Id.New();
        var compensationGroupId = Id.New();
        version.CompensationPlan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = version.Id,
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = stageId,
                    CompensationPlanId = planId,
                    Key = "release",
                    Name = "Release",
                    Order = 0,
                    ForwardStageId = forwardStageId,
                    InsertBeforeForwardStageId = insertBeforeStageId,
                    IsEnabled = true,
                    ParallelGroups =
                    [
                        new CompensationParallelGroupDefinition
                        {
                            Id = compensationGroupId,
                            CompensationStageDefinitionId = stageId,
                            Name = "release-group",
                            Order = 0,
                            JoinPolicy = ParallelJoinPolicy.WaitAll,
                            HasExecutionCondition = true,
                            ExecutionCondition = DslCondition("payload.releaseGroup")
                        }
                    ],
                    TaskDefinitions =
                    [
                        new CompensationTaskDefinition
                        {
                            Id = compensationTaskId,
                            CompensationStageDefinitionId = stageId,
                            Key = "release-stock",
                            Name = "Release stock",
                            Order = 0,
                            InsertBeforeForwardTaskId = forwardTaskId,
                            Kind = TaskKind.Messaging,
                            ExecutionMode = TaskExecutionMode.Parallel,
                            ParallelGroupId = compensationGroupId,
                            Configuration = new MessagingTaskConfiguration
                            {
                                Topic = "commands.stock.release",
                                Version = new SemanticVersion(1, 0, 0)
                            },
                            DispatchType = TaskDispatchType.FireAndForget,
                            IsEnabled = true
                        }
                    ]
                }
            ],
            Relations =
            [
                new CompensationRelation
                {
                    Id = Id.New(),
                    CompensationPlanId = planId,
                    ForwardElementType = ForwardElementType.Task,
                    ForwardElementId = version.StageDefinitions[0].TaskDefinitions[0].Id,
                    CompensationTaskId = compensationTaskId,
                    ActivationPolicy = CompensationActivationPolicy.AnyCompleted
                }
            ]
        };

        var payload = JsonNode.Parse(new OrchestrationArtifactPayloadFactory()
            .CreatePayloadJson(definition, version))!.AsObject();

        Assert.Equal(OrchestrationArtifactSchemaVersions.CompensationGraphV3,
            payload["ArtifactSchemaVersion"]!.GetValue<int>());
        var plan = payload["CompensationPlan"]!.AsObject();
        Assert.Contains(planId.ToString(), plan["Id"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("release", plan["StageDefinitions"]![0]!["Key"]!.GetValue<string>());
        Assert.Contains(forwardStageId.ToString(),
            plan["StageDefinitions"]![0]!["ForwardStageId"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(insertBeforeStageId.ToString(),
            plan["StageDefinitions"]![0]!["InsertBeforeForwardStageId"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(forwardTaskId.ToString(),
            plan["StageDefinitions"]![0]!["TaskDefinitions"]![0]!["InsertBeforeForwardTaskId"]!.ToJsonString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal("payload.releaseGroup",
            plan["StageDefinitions"]![0]!["ParallelGroups"]![0]!["ExecutionCondition"]!["Configuration"]!["Expression"]!["Value"]!.GetValue<string>());
        Assert.Equal("commands.stock.release",
            plan["StageDefinitions"]![0]!["TaskDefinitions"]![0]!["Configuration"]!["Topic"]!.GetValue<string>());
        Assert.Contains(version.StageDefinitions[0].TaskDefinitions[0].Id.ToString(),
            plan["Relations"]![0]!["ForwardElementId"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(compensationTaskId.ToString(),
            plan["Relations"]![0]!["CompensationTaskId"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreatePayloadJson_RejectsUnsupportedTriggerChannels()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        version.TriggerBindings[0].TriggerChannel = new UnsupportedTriggerChannel();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version));

        Assert.Contains(nameof(UnsupportedTriggerChannel), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatePayloadJson_DoesNotEnableTriggerValidationWhenNoTriggerValidationIsConfigured()
    {
        var definition = CreateDefinition();
        var version = CreateVersion(definition.Id);
        var channel = Assert.IsType<EventTriggerChannel>(version.TriggerBindings[0].TriggerChannel);
        channel.HasValidation = false;
        channel.HasSchemaValidation = false;
        channel.Validation = null!;

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var validation = JsonNode.Parse(payloadJson)!["TriggerBindings"]!.AsArray()[0]!["TriggerChannel"]!["Validation"]!.AsObject();

        Assert.False(validation["IsEnabled"]!.GetValue<bool>());
    }

    [Fact]
    public void CreatePayloadJson_IncludesMetadataDescriptorSnapshots()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        version.MetadataDescriptors.Add(new MetadataDescriptor
        {
            Id = Id.New(),
            Key = "audit",
            SourceKey = "AuditMetadata",
            DisplayName = "Audit",
            Description = "Audit metadata.",
            SchemaJson = """{"type":"object","properties":{"userId":{"type":"string"}}}""",
            ContentHash = "audit-hash",
            CreatedOnUtc = DateTime.UtcNow
        });

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var metadata = JsonNode.Parse(payloadJson)!["MetadataDescriptors"]!.AsArray();

        var descriptor = Assert.Single(metadata)!.AsObject();
        Assert.Equal("audit", descriptor["Key"]!.GetValue<string>());
        Assert.Equal("AuditMetadata", descriptor["SourceKey"]!.GetValue<string>());
        Assert.Equal("JsonSchema", descriptor["SchemaFormat"]!.GetValue<string>());
        Assert.Equal("audit-hash", descriptor["ContentHash"]!.GetValue<string>());
        Assert.Contains("userId", descriptor["SchemaJson"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void CreatePayloadJson_UsesMetadataAndSnapshotFallbacksForSparseDesignData()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        version.MetadataDescriptors = null!;

        var payloadWithoutMetadata = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        Assert.Empty(JsonNode.Parse(payloadWithoutMetadata)!["MetadataDescriptors"]!.AsArray());

        var task = version.StageDefinitions[0].TaskDefinitions[0];
        var requestBinding = CreateSchemaBinding(ElementType.Task, task.Id, "inventory.reserve.request");
        requestBinding.Snapshot = new Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            RegistryProviderId = " ",
            RegistryProviderKey = " ",
            ContractId = " ",
            ContractKey = " ",
            ContractVersion = " ",
            SchemaJson = """{"type":"object","fallback":true}""",
            ContentHash = "request-fallback-hash"
        };
        var responseBinding = CreateSchemaBinding(ElementType.Task, task.Id, "inventory.reserve.response", SchemaContractKind.CommandResponse);
        responseBinding.Snapshot = null!;
        responseBinding.IsValidationEnabled = true;
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "inventory.reserve",
            RoutingScope = "inventory-commands",
            Version = new SemanticVersion(1, 0, 0),
            RequestSchemaBinding = requestBinding,
            ResponseSchemaBinding = responseBinding
        };
        version.MetadataDescriptors =
        [
            new MetadataDescriptor
            {
                Id = Id.New(),
                Key = "audit",
                SourceKey = " ",
                DisplayName = "Audit",
                Description = "Audit metadata.",
                SchemaJson = "{}",
                ContentHash = "audit-hash",
                CreatedOnUtc = DateTime.UtcNow
            }
        ];

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var artifact = JsonNode.Parse(payloadJson)!.AsObject();
        var metadata = artifact["MetadataDescriptors"]!.AsArray()[0]!.AsObject();
        var configuration = artifact["StageDefinitions"]!.AsArray()[0]!["TaskDefinitions"]!.AsArray()[0]!["Configuration"]!.AsObject();
        var requestSnapshot = configuration["RequestSchemaBinding"]!["Snapshot"]!.AsObject();

        Assert.Equal("audit", metadata["SourceKey"]!.GetValue<string>());
        Assert.Equal(requestBinding.RegistryProviderId.ToString(), requestSnapshot["RegistryProviderId"]!.GetValue<string>());
        Assert.Equal(requestBinding.RegistryProviderKey, requestSnapshot["RegistryProviderKey"]!.GetValue<string>());
        Assert.Equal(requestBinding.ContractId.ToString(), requestSnapshot["ContractId"]!.GetValue<string>());
        Assert.Equal(requestBinding.ContractKey, requestSnapshot["ContractKey"]!.GetValue<string>());
        Assert.Equal(requestBinding.ContractVersion.ToString(), requestSnapshot["ContractVersion"]!.GetValue<string>());
        Assert.Null(configuration["ResponseSchemaBinding"]!["Snapshot"]);
        Assert.True(configuration["ResponseValidation"]!["IsEnabled"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(SchemaContractKind.CommandRequest)]
    [InlineData(SchemaContractKind.CommandResponse)]
    public void CommandSideArtifactsRetainThePinnedInventory(SchemaContractKind role)
    {
        var command = CreateSchemaBinding(ElementType.Task, Id.New(), "inventory.reserve", SchemaContractKind.Command);
        var target = new BackendMapVersion(Guid.NewGuid(), command.ContractKey, "1.0.0", "inventory");
        var context = new BackendMapVersion(Guid.NewGuid(), "stock", "1", "warehouse");
        command.BackendMap = new BackendMapBinding("command", new BackendMapEntry(target, context, null));
        var side = InvokeFactoryPrivate<SchemaBinding>("CreateCommandSideBinding",
            [typeof(SchemaBinding), typeof(SchemaContractKind)], [command, role]);
        var artifact = InvokeFactoryPrivate<SchemaBindingArtifact>("MapSchemaBinding",
            [typeof(SchemaBinding), typeof(bool)], [side, true]);
        Assert.Equal(command.BackendMap, artifact.BackendMap);
        Assert.Equal(role, artifact.ContractKind);
        var json = System.Text.Json.JsonSerializer.Serialize(artifact with { BackendMap = null });
        Assert.DoesNotContain("BackendMap", json);
    }

    [Fact]
    public void PrivateSchemaBindingHelpersCoverNullCommandAndSnapshotBranches()
    {
        var commandRequestBinding = CreateSchemaBinding(ElementType.Task, Id.New(), "inventory.reserve", SchemaContractKind.Command);
        commandRequestBinding.Snapshot = new Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            SchemaJson = """{"type":"object","request":true}"""
        };
        var commandResponseBinding = CreateSchemaBinding(ElementType.Task, Id.New(), "inventory.reserve", SchemaContractKind.Command);
        commandResponseBinding.Snapshot = new Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandResponse,
            ContentHash = "response-hash"
        };
        var blankSnapshotBinding = CreateSchemaBinding(ElementType.Task, Id.New(), " ", SchemaContractKind.CommandRequest);
        blankSnapshotBinding.Snapshot = new Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot
        {
            SchemaJson = " ",
            ContentHash = " "
        };
        var referenceOnlyBinding = CreateSchemaBinding(ElementType.Task, Id.New(), "inventory.reserve.reference", SchemaContractKind.CommandRequest);
        referenceOnlyBinding.Snapshot = null!;
        var commandWithoutSnapshot = CreateSchemaBinding(ElementType.Task, Id.New(), "inventory.reserve", SchemaContractKind.Command);
        commandWithoutSnapshot.Snapshot = null!;

        var fallbackArtifact = InvokeFactoryPrivate<SchemaBindingArtifact>(
            "MapSchemaBinding",
            [typeof(SchemaBinding), typeof(bool)],
            [null, true]);
        var fallbackSnapshot = InvokeFactoryPrivate<SchemaContractSnapshotArtifact>(
            "MapSnapshot",
            [typeof(SchemaBinding), typeof(SchemaContractKind)],
            [null, SchemaContractKind.Unspecified]);
        var unspecifiedSnapshot = InvokeFactoryPrivate<SchemaContractSnapshotArtifact>(
            "MapSnapshot",
            [typeof(SchemaBinding), typeof(SchemaContractKind)],
            [commandRequestBinding, SchemaContractKind.Unspecified]);
        var requestBinding = InvokeFactoryPrivate<SchemaBinding>(
            "GetRequestSchemaBinding",
            [typeof(MessagingTaskConfiguration)],
            [new MessagingTaskConfiguration
            {
                Topic = "inventory.reserve",
                Version = new SemanticVersion(1, 0, 0),
                SchemaBinding = commandRequestBinding
            }]);
        var responseBinding = InvokeFactoryPrivate<SchemaBinding>(
            "GetResponseSchemaBinding",
            [typeof(MessagingTaskConfiguration)],
            [new MessagingTaskConfiguration
            {
                Topic = "inventory.reserve",
                Version = new SemanticVersion(1, 0, 0),
                SchemaBinding = commandResponseBinding
            }]);
        var requestReferenceBinding = InvokeFactoryPrivate<SchemaBinding>(
            "GetRequestSchemaBinding",
            [typeof(MessagingTaskConfiguration)],
            [new MessagingTaskConfiguration
            {
                Topic = "inventory.reserve",
                Version = new SemanticVersion(1, 0, 0),
                RequestSchemaBinding = referenceOnlyBinding
            }]);
        var commandSideWithoutSnapshot = InvokeFactoryPrivate<SchemaBinding>(
            "CreateCommandSideBinding",
            [typeof(SchemaBinding), typeof(SchemaContractKind)],
            [commandWithoutSnapshot, SchemaContractKind.CommandRequest]);
        var nullTriggerException = Assert.Throws<TargetInvocationException>(() =>
            InvokeFactoryPrivate<object>(
                "MapTriggerChannel",
                [typeof(ITriggerChannel)],
                [null]));
        var unsupportedTriggerException = Assert.Throws<TargetInvocationException>(() =>
            InvokeFactoryPrivate<object>(
                "MapTriggerChannel",
                [typeof(ITriggerChannel)],
                [new UnsupportedTriggerChannel()]));

        Assert.False(fallbackArtifact.IsValidationEnabled);
        Assert.Equal(SchemaContractKind.Unspecified, fallbackArtifact.ContractKind);
        Assert.Null(fallbackSnapshot);
        Assert.Equal(SchemaContractKind.CommandRequest, unspecifiedSnapshot.ContractKind);
        Assert.Null(InvokeFactoryPrivate<SchemaBinding>("GetRequestSchemaBinding", [typeof(MessagingTaskConfiguration)], [null]));
        Assert.Null(InvokeFactoryPrivate<SchemaBinding>("GetResponseSchemaBinding", [typeof(MessagingTaskConfiguration)], [null]));
        Assert.Null(InvokeFactoryPrivate<SchemaBinding>(
            "CreateCommandSideBinding",
            [typeof(SchemaBinding), typeof(SchemaContractKind)],
            [null, SchemaContractKind.CommandRequest]));
        Assert.False(InvokeFactoryPrivate<bool>("IsRequestValidationEnabled", [typeof(MessagingTaskConfiguration)], [null]));
        Assert.False(InvokeFactoryPrivate<bool>("IsResponseValidationEnabled", [typeof(MessagingTaskConfiguration)], [null]));
        Assert.False(InvokeFactoryPrivate<bool>("HasUsableSnapshot", [typeof(SchemaBinding)], [null]));
        Assert.False(InvokeFactoryPrivate<bool>("HasUsableSnapshot", [typeof(SchemaBinding)], [blankSnapshotBinding]));
        Assert.False(InvokeFactoryPrivate<bool>("IsUsableBindingReference", [typeof(SchemaBinding)], [blankSnapshotBinding]));
        Assert.Equal(SchemaContractKind.CommandRequest, requestBinding.ContractKind);
        Assert.Equal(SchemaContractKind.CommandRequest, requestBinding.Snapshot.ContractKind);
        Assert.Same(referenceOnlyBinding, requestReferenceBinding);
        Assert.Equal(SchemaContractKind.CommandResponse, responseBinding.ContractKind);
        Assert.Equal(SchemaContractKind.CommandResponse, responseBinding.Snapshot.ContractKind);
        Assert.Null(commandSideWithoutSnapshot.Snapshot);
        Assert.IsType<NullReferenceException>(nullTriggerException.InnerException);
        Assert.IsType<InvalidOperationException>(unsupportedTriggerException.InnerException);
    }

    [Fact]
    public void CreatePayloadJson_WhenMessagingUsesCommandBinding_NormalizesRuntimeRequestAndResponseBindings()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "inventory.reserve",
            RoutingScope = "inventory-commands",
            Version = new SemanticVersion(1, 0, 0),
            SchemaBinding = CreateSchemaBinding(
                ElementType.Task,
                task.Id,
                "inventory.reserve",
                SchemaContractKind.Command),
            HasSchemaValidation = true
        };

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var taskConfiguration = JsonNode.Parse(payloadJson)!["StageDefinitions"]!.AsArray()[0]!["TaskDefinitions"]!.AsArray()[0]!["Configuration"]!.AsObject();

        Assert.Equal((int)SchemaContractKind.CommandRequest, taskConfiguration["SchemaBinding"]!["ContractKind"]!.GetValue<int>());
        Assert.Equal((int)SchemaContractKind.CommandRequest, taskConfiguration["RequestSchemaBinding"]!["ContractKind"]!.GetValue<int>());
        Assert.Equal((int)SchemaContractKind.CommandResponse, taskConfiguration["ResponseSchemaBinding"]!["ContractKind"]!.GetValue<int>());
        Assert.Equal("inventory-commands", taskConfiguration["RoutingScope"]!.GetValue<string>());
        Assert.Equal("inventory.reserve", taskConfiguration["RequestSchemaBinding"]!["ContractKey"]!.GetValue<string>());
        Assert.Equal("inventory.reserve", taskConfiguration["ResponseSchemaBinding"]!["ContractKey"]!.GetValue<string>());
    }

    [Fact]
    public void CreatePayloadJson_MapsHttpPluginHumanAndWaitTimeoutConfigurations()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithMixedTaskConfigurations(definition.Id);

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var tasks = JsonNode.Parse(payloadJson)!["StageDefinitions"]!.AsArray()[0]!["TaskDefinitions"]!.AsArray();
        var httpTask = tasks[0]!.AsObject();
        var pluginTask = tasks[1]!.AsObject();
        var humanTask = tasks[2]!.AsObject();

        Assert.Equal("http", httpTask["Configuration"]!["$artifactType"]!.GetValue<string>());
        Assert.Equal("customer-api", httpTask["Configuration"]!["BaseUrlVariableRef"]!.GetValue<string>());
        Assert.Equal("/customers/{customerId}", httpTask["Configuration"]!["RelativePath"]!.GetValue<string>());
        Assert.Equal("POST", httpTask["Configuration"]!["Method"]!.GetValue<string>());
        Assert.Equal("Bearer ${token}", httpTask["Configuration"]!["HeadersTemplate"]!["Authorization"]!.GetValue<string>());
        Assert.Equal("full", httpTask["Configuration"]!["QueryTemplate"]!["mode"]!.GetValue<string>());
        Assert.Equal(202, httpTask["Configuration"]!["ExpectedStatusCodes"]!.AsArray()[1]!.GetValue<int>());
        Assert.True(httpTask["Configuration"]!["AllowSyncResponse"]!.GetValue<bool>());
        Assert.Equal("wait", httpTask["TimeoutPolicy"]!["TimeoutBehaviorPolicy"]!["$artifactType"]!.GetValue<string>());
        Assert.Equal((int)OrchestrationActionOnTimeout.Continue, httpTask["TimeoutPolicy"]!["TimeoutBehaviorPolicy"]!["OrchestrationAction"]!.GetValue<int>());

        Assert.Equal("plugin", pluginTask["Configuration"]!["$artifactType"]!.GetValue<string>());
        Assert.NotNull(pluginTask["Configuration"]!["PluginId"]);
        Assert.Equal("humanApproval", humanTask["Configuration"]!["$artifactType"]!.GetValue<string>());
    }

    [Fact]
    public void CreatePayloadJson_UsesFallbackValidationArtifactWhenConfigurationIsMissing()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        version.TriggerBindings.Add(new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "sale-created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "sales.sale.created",
                Version = new SemanticVersion(1, 0, 0),
                HasValidation = true,
                Validation = new ValidationDefinition
                {
                    Engine = EngineType.DSL,
                    ErrorCode = string.Empty,
                    Configuration = null!
                }
            }
        });

        var payloadJson = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version);
        var validation = JsonNode.Parse(payloadJson)!["TriggerBindings"]!.AsArray()[0]!["TriggerChannel"]!["Validation"]!.AsObject();

        Assert.True(validation["IsEnabled"]!.GetValue<bool>());
        Assert.Equal("TriggerValidationFailed", validation["ErrorCode"]!.GetValue<string>());
        Assert.Equal("dsl", validation["Configuration"]!["$artifactType"]!.GetValue<string>());
    }

    [Fact]
    public void CreatePayloadJson_ThrowsForUnsupportedDesignConfigurations()
    {
        var definition = CreateDefinition();
        var unsupportedCases = new Dictionary<string, Action<OrchestrationVersion>>(StringComparer.Ordinal)
        {
            ["Trigger channel"] = version => version.TriggerBindings.Add(new TriggerBinding
            {
                Id = Id.New(),
                OrchestrationVersionId = version.Id,
                Key = "unsupported",
                TriggerType = TriggerType.Event,
                TriggerChannel = new UnsupportedTriggerChannel()
            }),
            ["Condition configuration"] = version =>
            {
                version.StageDefinitions[0].HasExecutionCondition = true;
                version.StageDefinitions[0].ExecutionCondition = new ExecutionCondition
                {
                    Engine = EngineType.DSL,
                    Configuration = new UnsupportedConditionConfiguration()
                };
            },
            ["Transformation configuration"] = version =>
            {
                var task = version.StageDefinitions[0].TaskDefinitions[0];
                task.HasTransformation = true;
                task.Transformation = new TransformationDefinition
                {
                    Engine = EngineType.DSL,
                    Configuration = new UnsupportedTransformationConfiguration()
                };
            },
            ["Validation configuration"] = version =>
            {
                var messaging = (MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].Configuration;
                messaging.HasRequestValidation = true;
                messaging.RequestValidation = new ValidationDefinition
                {
                    Engine = EngineType.DSL,
                    Configuration = new UnsupportedValidationConfiguration()
                };
            },
            ["Task configuration"] = version => version.StageDefinitions[0].TaskDefinitions[0].Configuration = new UnsupportedTaskConfiguration(),
            ["Retry strategy"] = version => version.StageDefinitions[0].TaskDefinitions[0].RetryPolicy = new RetryPolicy
            {
                MaxRetries = 1,
                StrategyType = RetryStrategyType.Fixed,
                Strategy = new UnsupportedRetryStrategy()
            },
            ["Timeout behavior policy"] = version => version.StageDefinitions[0].TaskDefinitions[0].TimeoutPolicy = new TimeoutPolicy
            {
                Timeout = Duration.FromSeconds(1),
                TimeoutBehavior = TimeoutBehavior.Fail,
                TimeoutBehaviorPolicy = new UnsupportedTimeoutBehaviorPolicy()
            }
        };

        foreach (var unsupportedCase in unsupportedCases)
        {
            var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
            unsupportedCase.Value(version);

            var exception = Assert.Throws<InvalidOperationException>(() =>
                new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version));

            Assert.Contains(unsupportedCase.Key.Split(' ')[0], exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CreatePayloadJson_RejectsADeploymentWithoutASemanticVersion()
    {
        var definition = CreateDefinition();
        var version = CreateVersionWithoutOptionalTaskPolicies(definition.Id);
        version.Version = null;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, version));

        Assert.Contains("semantic version", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static OrchestrationDefinition CreateDefinition()
        => new()
        {
            Id = Id.New(),
            Key = "order.fulfillment",
            Name = "Order fulfillment",
            Domain = "orders",
            Description = "Coordinates order fulfillment.",
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            IsActive = true
        };

    private static OrchestrationVersion CreateVersion(Id definitionId)
    {
        var versionId = Id.New();
        var stageId = Id.New();
        var taskId = Id.New();
        var parallelGroupId = Id.New();
        var nextStageId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = definitionId,
            Version = new SemanticVersion(1, 2, 3),
            Status = OrchestrationVersionStatus.Approved,
            VersionLabel = "1.2.3",
            Description = "Runtime parity artifact.",
            Checksum = new Checksum("checksum-123"),
            Notes = "testing",
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            TriggerBindings =
            [
                new TriggerBinding
                {
                    Id = Id.New(),
                    OrchestrationVersionId = versionId,
                    Key = "order-created",
                    TriggerType = TriggerType.Event,
                    TriggerChannel = new EventTriggerChannel
                    {
                        Topic = "orders.created",
                        Version = new SemanticVersion(1, 0, 0),
                        HasSchemaValidation = true,
                        HasValidation = true,
                        Validation = DslValidation("trigger payload validation", "TriggerValidationFailed"),
                        SchemaBinding = CreateSchemaBinding(ElementType.Orchestration, definitionId, "orders.created")
                    },
                    IsEnabled = true,
                    Description = "Order created trigger."
                }
            ],
            VariableDefinitions =
            [
                new VariableDefinition
                {
                    Id = Id.New(),
                    OrchestrationVersionId = versionId,
                    Key = "inventoryTimeout",
                    DisplayName = "Inventory timeout",
                    Description = "Timeout for inventory operations.",
                    Scope = VariableScope.Environment,
                    ValueType = VariableValueType.TimeSpan,
                    DefaultValue = "00:00:30",
                    IsRequired = true,
                    IsSensitive = false
                }
            ],
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageId,
                    OrchestrationVersionId = versionId,
                    Key = "reserve-inventory",
                    Name = "Reserve inventory",
                    Description = "Reserve stock before payment.",
                    Order = 1,
                    ExecutionCondition = DslCondition("payload.total > 0"),
                    HasExecutionCondition = true,
                    ParallelGroups =
                    [
                        new ParallelGroupDefinition
                        {
                            Id = parallelGroupId,
                            StageDefinitionId = stageId,
                            Name = "inventory-group",
                            Order = 2,
                            JoinPolicy = ParallelJoinPolicy.WaitAll,
                            MaxParallelAgents = 2,
                            HasExecutionCondition = true,
                            ExecutionCondition = DslCondition("payload.groupReady")
                        }
                    ],
                    BranchRules =
                    [
                        new BranchRuleDefinition
                        {
                            Id = Id.New(),
                            FromType = ElementType.Stage,
                            FromId = stageId,
                            Condition = DslCondition("outputs.reserveStock.reserved == true"),
                            NavigateToType = ElementType.Stage,
                            NavigateToId = nextStageId
                        }
                    ],
                    TaskDefinitions =
                    [
                        new TaskDefinition
                        {
                            Id = taskId,
                            StageDefinitionId = stageId,
                            Key = "reserve-stock",
                            Name = "Reserve stock",
                            Order = 1,
                            Notes = "Reserve current order stock.",
                            Kind = TaskKind.Messaging,
                            ExecutionMode = TaskExecutionMode.Parallel,
                            ParallelGroupId = parallelGroupId,
                            ExecutionCondition = DslCondition("payload.items.length > 0"),
                            HasExecutionCondition = true,
                            Transformation = DslTransformation(),
                            HasTransformation = true,
                            Configuration = new MessagingTaskConfiguration
                            {
                                Topic = "inventory.reserve",
                                Version = new SemanticVersion(1, 0, 0),
                                HasSchemaValidation = true,
                                HasRequestValidation = true,
                                RequestValidation = DslValidation("request payload validation", "RequestValidationFailed"),
                                HasResponseValidation = true,
                                ResponseValidation = DslValidation("response payload validation", "ResponseValidationFailed"),
                                SchemaBinding = CreateSchemaBinding(ElementType.Task, taskId, "inventory.reserve"),
                                RequestSchemaBinding = CreateSchemaBinding(ElementType.Task, taskId, "inventory.reserve.request"),
                                ResponseSchemaBinding = CreateSchemaBinding(ElementType.Task, taskId, "inventory.reserve.response")
                            },
                            RetryPolicy = RetryPolicy(3),
                            TimeoutPolicy = ReconcileTimeoutPolicy(),
                            OnErrorPolicy = OnErrorPolicy.StopAndCompensate,
                            CompensationDefinition = new CompensationDefinition
                            {
                                CompensationTaskKind = TaskKind.Messaging,
                                Transformation = DslTransformation(),
                                HasTransformation = true,
                                ExecutionCondition = DslCondition("outputs.reserveStock.reserved == true"),
                                HasExecutionCondition = true,
                                Configuration = new MessagingTaskConfiguration
                                {
                                    Topic = "inventory.release",
                                    Version = new SemanticVersion(1, 0, 0),
                                    HasSchemaValidation = true,
                                    SchemaBinding = CreateSchemaBinding(ElementType.Task, taskId, "inventory.release")
                                },
                                RetryPolicy = RetryPolicy(2),
                                TimeoutPolicy = FailTimeoutPolicy(),
                                DispatchType = TaskDispatchType.FireAndWaitCallback,
                                OnErrorPolicy = OnErrorPolicy.Continue
                            },
                            DispatchType = TaskDispatchType.FireAndWaitCallback,
                            IsEnabled = true
                        }
                    ]
                }
            ]
        };
    }

    private static OrchestrationVersion CreateVersionWithoutOptionalTaskPolicies(Id definitionId)
    {
        var versionId = Id.New();
        var stageId = Id.New();
        var taskId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = definitionId,
            Version = new SemanticVersion(1, 0, 0),
            Status = OrchestrationVersionStatus.Deployed,
            VersionLabel = "1.0.0",
            Description = "Runtime parity artifact.",
            Checksum = new Checksum("checksum-without-optional-policies"),
            Notes = "testing",
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageId,
                    OrchestrationVersionId = versionId,
                    Key = "reserve-inventory",
                    Name = "Reserve inventory",
                    Description = "Reserve stock before payment.",
                    Order = 1,
                    HasExecutionCondition = false,
                    TaskDefinitions =
                    [
                        new TaskDefinition
                        {
                            Id = taskId,
                            StageDefinitionId = stageId,
                            Key = "reserve-stock",
                            Name = "Reserve stock",
                            Order = 1,
                            Notes = string.Empty,
                            Kind = TaskKind.Messaging,
                            ExecutionMode = TaskExecutionMode.Sequential,
                            HasExecutionCondition = false,
                            HasTransformation = false,
                            Configuration = new MessagingTaskConfiguration
                            {
                                Topic = "inventory.reserve",
                                Version = new SemanticVersion(1, 0, 0)
                            },
                            OnErrorPolicy = OnErrorPolicy.Stop,
                            DispatchType = TaskDispatchType.FireAndWaitCallback,
                            IsEnabled = true
                        }
                    ]
                }
            ]
        };
    }

    private static OrchestrationVersion CreateVersionWithMixedTaskConfigurations(Id definitionId)
    {
        var versionId = Id.New();
        var stageId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = definitionId,
            Version = new SemanticVersion(2, 0, 0),
            Status = OrchestrationVersionStatus.Approved,
            VersionLabel = "2.0.0",
            Checksum = new Checksum("checksum-mixed-task-configurations"),
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageId,
                    OrchestrationVersionId = versionId,
                    Key = "mixed",
                    Name = "Mixed stage",
                    Order = 1,
                    TaskDefinitions =
                    [
                        new TaskDefinition
                        {
                            Id = Id.New(),
                            StageDefinitionId = stageId,
                            Key = "http.customer",
                            Name = "HTTP customer",
                            Order = 1,
                            Kind = TaskKind.Http,
                            Configuration = new HttpTaskConfiguration
                            {
                                BaseUrlVariableRef = "customer-api",
                                RelativePath = "/customers/{customerId}",
                                Method = "POST",
                                HeadersTemplate = JsonNode.Parse("""{"Authorization":"Bearer ${token}"}"""),
                                QueryTemplate = JsonNode.Parse("""{"mode":"full"}"""),
                                ExpectedStatusCodes = [200, 202],
                                AllowSyncResponse = true,
                                HasSchemaValidation = true,
                                SchemaBinding = CreateSchemaBinding(ElementType.Task, Id.New(), "customer.command")
                            },
                            TimeoutPolicy = new TimeoutPolicy
                            {
                                Timeout = Duration.FromSeconds(10),
                                TimeoutBehavior = TimeoutBehavior.Wait,
                                TimeoutBehaviorPolicy = new WaitTimeoutBehaviorPolicy
                                {
                                    OrchestrationAction = OrchestrationActionOnTimeout.Continue,
                                    WaitingTime = Duration.FromSeconds(3)
                                }
                            },
                            OnErrorPolicy = OnErrorPolicy.Stop,
                            DispatchType = TaskDispatchType.FireAndForget,
                            IsEnabled = true
                        },
                        new TaskDefinition
                        {
                            Id = Id.New(),
                            StageDefinitionId = stageId,
                            Key = "plugin.credit",
                            Name = "Plugin credit",
                            Order = 2,
                            Kind = TaskKind.Plugin,
                            Configuration = new PluginTaskConfiguration { PluginId = Id.New() },
                            OnErrorPolicy = OnErrorPolicy.Stop,
                            DispatchType = TaskDispatchType.FireAndForget,
                            IsEnabled = true
                        },
                        new TaskDefinition
                        {
                            Id = Id.New(),
                            StageDefinitionId = stageId,
                            Key = "approval.manual",
                            Name = "Manual approval",
                            Order = 3,
                            Kind = TaskKind.HumanApproval,
                            Configuration = new HumanApprovalTaskConfiguration(),
                            OnErrorPolicy = OnErrorPolicy.Stop,
                            DispatchType = TaskDispatchType.FireAndForget,
                            IsEnabled = true
                        }
                    ]
                }
            ]
        };
    }

    private static ExecutionCondition DslCondition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(expression) }
        };

    private static TransformationDefinition DslTransformation()
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration()
        };

    private static ValidationDefinition DslValidation(string dsl, string errorCode)
        => new()
        {
            Engine = EngineType.DSL,
            ErrorCode = errorCode,
            Configuration = new DslValidationConfiguration
            {
                Dsl = dsl,
                SchemaHash = "schema-hash",
                SemanticDiagnosticsJson = "{}"
            }
        };

    private static RetryPolicy RetryPolicy(int maxRetries)
        => new()
        {
            MaxRetries = maxRetries,
            StrategyType = RetryStrategyType.Fixed,
            Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(5) },
            RetryableErrorCodes = ["TemporaryFailure", "Timeout"],
            StopOnNonRetryableError = true
        };

    private static TimeoutPolicy ReconcileTimeoutPolicy()
        => new()
        {
            Timeout = Duration.FromSeconds(30),
            TimeoutBehavior = TimeoutBehavior.Reconcile,
            TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Block,
                RetryPolicy = RetryPolicy(2)
            }
        };

    private static TimeoutPolicy FailTimeoutPolicy()
        => new()
        {
            Timeout = Duration.FromSeconds(10),
            TimeoutBehavior = TimeoutBehavior.Fail,
            TimeoutBehaviorPolicy = new FailTimeoutBehaviorPolicy { ErrorCode = "CompensationTimeout" }
        };

    private static SchemaBinding CreateSchemaBinding(
        ElementType elementType,
        Id elementId,
        string contractKey,
        SchemaContractKind contractKind = SchemaContractKind.CommandRequest)
        => new()
        {
            Id = Id.New(),
            ElementType = elementType,
            ElementId = elementId,
            ContractId = Id.New(),
            ContractKey = contractKey,
            ContractVersion = new SemanticVersion(1, 0, 0),
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "knowl",
            StrictMode = true,
            IsValidationEnabled = true,
            ContractKind = contractKind,
            Snapshot = new Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot
            {
                ContractKind = contractKind,
                RegistryProviderId = "provider-001",
                RegistryProviderKey = "knowl",
                ContractId = $"knowl:{contractKey}",
                ContractKey = contractKey,
                ContractVersion = "1.0.0",
                SchemaFormat = "ButterMorph",
                SchemaJson = """{"type":"object"}""",
                ContentHash = $"hash:{contractKey}",
                SourceArtifactId = $"source:{contractKey}",
                ResolvedBy = "knowl",
                ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
            }
        };

    private static TResult InvokeFactoryPrivate<TResult>(
        string methodName,
        Type[] parameterTypes,
        object?[] arguments)
    {
        var method = typeof(OrchestrationArtifactPayloadFactory)
            .GetMethod(
                methodName,
                BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: parameterTypes,
                modifiers: null)!;
        return (TResult)method.Invoke(null, arguments)!;
    }

    private sealed class UnsupportedTriggerChannel : ITriggerChannel
    {
        public TriggerType TriggerType => TriggerType.Event;

        public SchemaBinding SchemaBinding { get; set; } = null!;
    }

    private sealed class UnsupportedConditionConfiguration : IConditionConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class UnsupportedTransformationConfiguration : ITransformationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class UnsupportedValidationConfiguration : IValidationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class UnsupportedTaskConfiguration : ITaskConfiguration
    {
        public TaskKind Kind => TaskKind.Messaging;
    }

    private sealed class UnsupportedRetryStrategy : IRetryStrategy
    {
        public RetryStrategyType Type => RetryStrategyType.Fixed;
    }

    private sealed class UnsupportedTimeoutBehaviorPolicy : ITimeoutBehaviorPolicy
    {
        public TimeoutBehavior Behavior => TimeoutBehavior.Fail;
    }
}
