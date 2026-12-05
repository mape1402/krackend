using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;
using ControlPlaneSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class OrchestrationSchemaContextBuilderTests
{
    private const string TriggerMetadataAlias = "trigger_metadata";

    [Fact]
    public async Task BuildForTask_ExposesOnlyTriggerForFirstTask()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[0].Id);

        var source = Assert.Single(context.Sources, x => x.Alias == "trigger");
        Assert.Equal("trigger", source.Alias);
        Assert.Equal(SchemaContractKind.Event, source.SchemaBinding.ContractKind);
        var triggerMetadata = Assert.Single(context.Sources, x => x.Alias == TriggerMetadataAlias);
        Assert.Equal(OrchestrationSchemaContextSourceKind.TriggerMetadata, triggerMetadata.SourceKind);
        Assert.Equal(OrchestrationMetadataConstants.TriggerMetadataKey, triggerMetadata.SchemaBinding.ContractKey);
        Assert.NotNull(triggerMetadata.SchemaBinding.Snapshot);
        Assert.Equal("reserve_inventory", context.Target.Alias);
        Assert.Equal(SchemaContractKind.CommandRequest, context.Target.SchemaBinding.ContractKind);
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task BuildForTask_ExposesMetadataDescriptorsAsSeparateSources()
    {
        var version = CreateVersion();
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        var audit = MetadataDescriptor("audit_metadata", "AuditMetadata");
        var security = MetadataDescriptor("security_metadata", "SecurityMetadata");
        repository.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns([audit, security]);
        var builder = new OrchestrationSchemaContextBuilder(repository);

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[0].Id);

        var auditSource = Assert.Single(context.Sources, x => x.Alias == "audit_metadata");
        Assert.Equal(OrchestrationSchemaContextSourceKind.Metadata, auditSource.SourceKind);
        Assert.Equal("audit_metadata", auditSource.SchemaBinding.ContractKey);
        Assert.Equal("JsonSchema", auditSource.SchemaBinding.Snapshot!.SchemaFormat);
        Assert.Equal(audit.SchemaJson, auditSource.SchemaBinding.Snapshot.SchemaJson);
        Assert.Equal(audit.ContentHash, auditSource.SchemaBinding.Snapshot.ContentHash);

        var securitySource = Assert.Single(context.Sources, x => x.Alias == "security_metadata");
        Assert.Equal(OrchestrationSchemaContextSourceKind.Metadata, securitySource.SourceKind);
        Assert.Equal("security_metadata", securitySource.SchemaBinding.ContractKey);
        Assert.Equal(security.SchemaJson, securitySource.SchemaBinding.Snapshot!.SchemaJson);
        Assert.Equal(security.ContentHash, securitySource.SchemaBinding.Snapshot.ContentHash);

        Assert.DoesNotContain(context.Sources, x => x.Alias == "metadata");
        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == TriggerMetadataAlias);
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task BuildForTask_AddsStableAliasesForDuplicateAndSymbolOnlyMetadataDescriptors()
    {
        var version = CreateVersion();
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        repository.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns(
        [
            MetadataDescriptor("audit-metadata"),
            MetadataDescriptor("audit.metadata"),
            MetadataDescriptor("!!!")
        ]);
        var builder = new OrchestrationSchemaContextBuilder(repository);

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[0].Id);

        Assert.Contains(context.Sources, x => x.Alias == "audit_metadata");
        Assert.Contains(context.Sources, x => x.Alias == "audit_metadata_2");
        Assert.Contains(context.Sources, x => x.Alias == "payload");
    }

    [Fact]
    public async Task BuildForTask_ThrowsWhenMetadataDescriptorHasNoSchemaJson()
    {
        var version = CreateVersion();
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        var descriptor = MetadataDescriptor("audit_metadata");
        descriptor.SchemaJson = " ";
        repository.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns(
        [
            descriptor
        ]);
        var builder = new OrchestrationSchemaContextBuilder(repository);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[0].Id));

        Assert.Contains("does not contain a valid schema snapshot", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildForTask_ExposesPreviousSequentialTaskRequestsAndResponses()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[1].Id);

        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory_reply");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "authorize_payment");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "authorize_payment_reply");
    }

    [Fact]
    public async Task BuildForTask_DoesNotExposeParallelSiblingRequestsOrResponses()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[2].Id);

        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory_reply");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment_reply");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "notify_customer");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "notify_customer_reply");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "audit_sale");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "audit_sale_reply");
    }

    [Fact]
    public async Task BuildForTask_ExposesPreviousStageAndJoinedParallelRequestsAndResponses()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[1].TaskDefinitions[0].Id);

        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory_reply");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment_reply");
        Assert.Contains(context.Sources, x => x.Alias == "notify_customer");
        Assert.Contains(context.Sources, x => x.Alias == "notify_customer_reply");
        Assert.Contains(context.Sources, x => x.Alias == "audit_sale");
        Assert.Contains(context.Sources, x => x.Alias == "audit_sale_reply");
        Assert.Equal("close_sale", context.Target.Alias);
    }

    [Fact]
    public async Task BuildForTask_UsesDslSafeAliases()
    {
        var version = CreateVersionWithRepeatedTaskKey();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[2].TaskDefinitions[0].Id);

        Assert.Contains(context.Sources, x => x.Alias == "audit");
        Assert.Contains(context.Sources, x => x.Alias == "audit_reply");
        Assert.Contains(context.Sources, x => x.Alias == "enrichment_audit");
        Assert.Contains(context.Sources, x => x.Alias == "enrichment_audit_reply");
        Assert.Equal("close_sale", context.Target.Alias);
        Assert.All(context.Sources.Append(new OrchestrationSchemaSource { Alias = context.Target.Alias }), source =>
        {
            Assert.DoesNotContain(".", source.Alias, StringComparison.Ordinal);
            Assert.DoesNotContain("-", source.Alias, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task BuildForStage_ExposesTriggerAndPreviousStageTaskRequestsAndResponses()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForStage(version, version.StageDefinitions[1].Id);

        Assert.Null(context.Target);
        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == TriggerMetadataAlias);
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory_reply");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment_reply");
        Assert.Contains(context.Sources, x => x.Alias == "notify_customer");
        Assert.Contains(context.Sources, x => x.Alias == "notify_customer_reply");
        Assert.Contains(context.Sources, x => x.Alias == "audit_sale");
        Assert.Contains(context.Sources, x => x.Alias == "audit_sale_reply");
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task BuildForTask_ThrowsWhenTaskDoesNotExist()
    {
        var version = CreateVersion();
        var builder = new OrchestrationSchemaContextBuilder();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            builder.BuildForTask(version, Id.New()));

        Assert.Contains("was not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildForTask_AllowsMissingTriggerAndMissingBindings()
    {
        var version = CreateVersion();
        version.TriggerBindings = null!;
        version.StageDefinitions[0].TaskDefinitions[0].Configuration = new PluginTaskConfiguration { PluginId = Id.New() };
        var target = version.StageDefinitions[0].TaskDefinitions[1];
        var targetConfiguration = (MessagingTaskConfiguration)target.Configuration;
        targetConfiguration.RequestSchemaBinding = null;
        targetConfiguration.SchemaBinding = null;

        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        var source = Assert.Single(context.Sources);
        Assert.Equal(TriggerMetadataAlias, source.Alias);
        Assert.Equal(OrchestrationSchemaContextSourceKind.TriggerMetadata, source.SourceKind);
        Assert.Equal(OrchestrationMetadataConstants.TriggerMetadataKey, source.SchemaBinding.ContractKey);
        Assert.Null(context.Target.SchemaBinding);
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task BuildForStage_AllowsNullTaskCollectionsOnPreviousStages()
    {
        var version = CreateVersion();
        version.StageDefinitions[0].TaskDefinitions = null!;
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForStage(version, version.StageDefinitions[1].Id);

        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.DoesNotContain(context.Sources, x => x.SourceKind is OrchestrationSchemaContextSourceKind.TaskRequest);
    }

    [Fact]
    public async Task BuildForTaskCompensation_AllowsMissingCompensationBindingAndPreviousStages()
    {
        var version = CreateVersion();
        var secondStageTask = version.StageDefinitions[1].TaskDefinitions[0];
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTaskCompensation(version, secondStageTask.Id);

        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Equal("close_sale_compensation_request", context.Target.Alias);
        Assert.Null(context.Target.SchemaBinding);
    }

    [Fact]
    public async Task BuildForTriggerCompensation_AllowsMissingCompensationBinding()
    {
        var version = CreateVersion();
        var trigger = version.TriggerBindings.Single();
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTriggerCompensation(version, trigger.Id);

        Assert.Equal("sale_created_compensation_request", context.Target.Alias);
        Assert.Null(context.Target.SchemaBinding);
    }

    [Fact]
    public async Task BuildForTask_UsesReferenceOnlyRequestBindingWhenNoSnapshotFallbackExists()
    {
        var version = CreateVersion();
        var target = version.StageDefinitions[0].TaskDefinitions[0];
        var messaging = (MessagingTaskConfiguration)target.Configuration;
        messaging.RequestSchemaBinding = BindingWithoutSnapshot(
            "commands.reserve_inventory.reference-only",
            SchemaContractKind.CommandRequest);
        messaging.SchemaBinding = null;
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        Assert.Equal("commands.reserve_inventory.reference-only", context.Target.SchemaBinding.ContractKey);
    }

    [Fact]
    public async Task BuildForTask_UsesDigitSafeAliases()
    {
        var version = CreateVersion();
        version.StageDefinitions[0].TaskDefinitions[0].Key = "123-reserve";
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, version.StageDefinitions[0].TaskDefinitions[1].Id);

        Assert.Contains(context.Sources, x => x.Alias == "p_123_reserve");
    }

    [Fact]
    public async Task BuildForTaskCompensation_ThrowsWhenStagesAreMissing()
    {
        var version = CreateVersion();
        version.StageDefinitions = null!;
        var builder = new OrchestrationSchemaContextBuilder();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            builder.BuildForTaskCompensation(version, Id.New()));

        Assert.Contains("was not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PrivateTaskSourceHelperAllowsTargetStageOutsideRoadmap()
    {
        var version = CreateVersion();
        var sources = new List<OrchestrationSchemaSource>();

        InvokePrivateStaticVoid(
            "AddTaskSourcesThroughTarget",
            version.StageDefinitions,
            new StageDefinition { Id = Id.New(), Key = "external", Name = "External", IsEnabled = true },
            Task(Id.New(), "external-task", 1),
            sources);

        Assert.NotEmpty(sources);
    }

    [Fact]
    public async Task BuildForTask_UsesSchemaBindingSnapshotWhenRequestBindingHasNoSnapshot()
    {
        var version = CreateVersion();
        var target = version.StageDefinitions[0].TaskDefinitions[0];
        var messaging = (MessagingTaskConfiguration)target.Configuration;
        messaging.SchemaBinding = Binding("commands.reserve_inventory", SchemaContractKind.CommandRequest);
        messaging.RequestSchemaBinding = BindingWithoutSnapshot("commands.reserve_inventory", SchemaContractKind.CommandRequest);

        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        Assert.Equal("commands.reserve_inventory.hash", context.Target.SchemaBinding.Snapshot!.ContentHash);
    }

    [Fact]
    public async Task BuildForTask_TreatsContentHashOnlySnapshotsAsUsable()
    {
        var version = CreateVersion();
        var target = version.StageDefinitions[0].TaskDefinitions[0];
        var messaging = (MessagingTaskConfiguration)target.Configuration;
        messaging.RequestSchemaBinding = BindingWithContentHashOnlySnapshot(
            "commands.reserve_inventory.hash-only",
            SchemaContractKind.CommandRequest);
        messaging.SchemaBinding = BindingWithoutSnapshot(
            "commands.reserve_inventory.fallback",
            SchemaContractKind.CommandRequest);

        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        Assert.Equal("commands.reserve_inventory.hash-only", context.Target.SchemaBinding.ContractKey);
        Assert.Equal("commands.reserve_inventory.hash-only.hash", context.Target.SchemaBinding.Snapshot!.ContentHash);
    }

    [Fact]
    public async Task BuildForTask_DoesNotExposeEmptyResponseBindingsAsSources()
    {
        var version = CreateVersion();
        var firstTask = version.StageDefinitions[0].TaskDefinitions[0];
        var firstTaskMessaging = (MessagingTaskConfiguration)firstTask.Configuration;
        firstTaskMessaging.ResponseSchemaBinding = new SchemaBinding
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = firstTask.Id,
            ContractId = Id.New(),
            ContractKey = string.Empty,
            ContractVersion = new SemanticVersion(0, 0, 0),
            RegistryProviderId = Id.New(),
            ContractKind = SchemaContractKind.CommandResponse
        };

        var target = version.StageDefinitions[0].TaskDefinitions[1];
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "reserve_inventory_reply");
    }

    [Fact]
    public async Task BuildForTask_DoesNotExposeResponseBindingReferencesWithoutSnapshotsAsSources()
    {
        var version = CreateVersion();
        var firstTask = version.StageDefinitions[0].TaskDefinitions[0];
        var firstTaskMessaging = (MessagingTaskConfiguration)firstTask.Configuration;
        firstTaskMessaging.ResponseSchemaBinding = BindingWithoutSnapshot(
            "commands.inventories.stock.discount",
            SchemaContractKind.CommandResponse);

        var target = version.StageDefinitions[0].TaskDefinitions[1];
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTask(version, target.Id);

        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "reserve_inventory_reply");
    }

    [Fact]
    public async Task BuildForTaskCompensation_ExposesForwardSourcesThroughOwningTask()
    {
        var version = CreateVersion();
        var target = version.StageDefinitions[0].TaskDefinitions[1];
        target.CompensationDefinition = Compensation("authorize-payment.undo");
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForTaskCompensation(version, target.Id);

        Assert.Contains(context.Sources, x => x.Alias == "trigger");
        Assert.Contains(context.Sources, x => x.Alias == TriggerMetadataAlias);
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, x => x.Alias == "reserve_inventory_reply");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment");
        Assert.Contains(context.Sources, x => x.Alias == "authorize_payment_reply");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "notify_customer");
        Assert.Equal("authorize_payment_compensation_request", context.Target.Alias);
        Assert.Equal("authorize-payment.undo.request", context.Target.SchemaBinding.ContractKey);
    }

    [Fact]
    public async Task BuildForTriggerCompensation_ExposesOnlyRuntimeGuaranteedSources()
    {
        var version = CreateVersion();
        version.TriggerBindings.Insert(0, new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "account-created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.accounts.account.created",
                Version = new SemanticVersion(1, 0, 0),
                HasSchemaValidation = true,
                SchemaBinding = Binding("accounts.account.created", SchemaContractKind.Event)
            }
        });
        var trigger = version.TriggerBindings.Single(x => x.Key == "sale-created");
        trigger.CompensationDefinition = Compensation("sale-created.undo");
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        repository.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns([MetadataDescriptor("support_metadata")]);
        var builder = new OrchestrationSchemaContextBuilder(repository);

        var context = await builder.BuildForTriggerCompensation(version, trigger.Id);

        var triggerSource = Assert.Single(context.Sources, x => x.Alias == "trigger");
        Assert.Equal("sales.sale.created", triggerSource.SchemaBinding.ContractKey);
        Assert.Contains(context.Sources, x => x.Alias == TriggerMetadataAlias);
        Assert.Contains(context.Sources, x => x.Alias == "support_metadata");
        Assert.DoesNotContain(context.Sources, x => x.SourceKind == OrchestrationSchemaContextSourceKind.TaskRequest);
        Assert.DoesNotContain(context.Sources, x => x.SourceKind == OrchestrationSchemaContextSourceKind.TaskResponse);
        Assert.DoesNotContain(context.Sources, x => x.Alias == "reserve_inventory");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "audit_sale_reply");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "close_sale");
        Assert.DoesNotContain(context.Sources, x => x.Alias == "close_sale_reply");
        Assert.Equal("sale_created_compensation_request", context.Target.Alias);
        Assert.Equal("sale-created.undo.request", context.Target.SchemaBinding.ContractKey);
    }

    [Fact]
    public async Task BuildForCompensationPlanTask_ExposesForwardAndEarlierCompensationSnapshots()
    {
        var version = CreateVersion();
        var planId = Id.New();
        var firstStageId = Id.New();
        var targetStageId = Id.New();
        var release = CompensationPlanTask(firstStageId, "release-stock", 0);
        var noSnapshot = CompensationPlanTask(firstStageId, "reference-only", 1);
        ((MessagingTaskConfiguration)noSnapshot.Configuration).ResponseSchemaBinding = BindingWithoutSnapshot(
            "reference-only.response",
            SchemaContractKind.CommandResponse);
        var disabled = CompensationPlanTask(firstStageId, "disabled-cleanup", 2, isEnabled: false);
        var audit = CompensationPlanTask(targetStageId, "audit-rollback", 0);
        var target = CompensationPlanTask(targetStageId, "refund-payment", 1);
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = version.Id,
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = firstStageId,
                    CompensationPlanId = planId,
                    Key = "inventory-rollback",
                    Name = "Inventory rollback",
                    Order = 0,
                    TaskDefinitions = [release, noSnapshot, disabled]
                },
                new CompensationStageDefinition
                {
                    Id = targetStageId,
                    CompensationPlanId = planId,
                    Key = "payment-rollback",
                    Name = "Payment rollback",
                    Order = 1,
                    TaskDefinitions = [audit, target]
                }
            ]
        };
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForCompensationPlanTask(version, plan, target.Id);

        Assert.Equal("payment-rollback", context.StageKey);
        Assert.Equal("refund-payment", context.TaskKey);
        Assert.Equal("refund_payment_compensation_request", context.Target.Alias);
        Assert.Equal("refund-payment.request", context.Target.SchemaBinding.ContractKey);
        Assert.Contains(context.Sources, source => source.Alias == "trigger");
        Assert.Contains(context.Sources, source => source.Alias == TriggerMetadataAlias);
        Assert.Contains(context.Sources, source => source.Alias == "reserve_inventory");
        Assert.Contains(context.Sources, source => source.Alias == "close_sale_reply");
        Assert.Contains(context.Sources, source => source.Alias == "compensation_release_stock_reply");
        Assert.Contains(context.Sources, source => source.Alias == "compensation_audit_rollback_reply");
        Assert.DoesNotContain(context.Sources, source => source.Alias == "compensation_reference_only_reply");
        Assert.DoesNotContain(context.Sources, source => source.Alias == "compensation_disabled_cleanup_reply");
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task BuildForCompensationPlanStage_ExposesOnlyEarlierCompensationStages()
    {
        var version = CreateVersion();
        var planId = Id.New();
        var firstStageId = Id.New();
        var targetStageId = Id.New();
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = version.Id,
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = firstStageId,
                    CompensationPlanId = planId,
                    Key = "inventory-rollback",
                    Name = "Inventory rollback",
                    Order = 0,
                    TaskDefinitions = [CompensationPlanTask(firstStageId, "release-stock", 0)]
                },
                new CompensationStageDefinition
                {
                    Id = targetStageId,
                    CompensationPlanId = planId,
                    Key = "payment-rollback",
                    Name = "Payment rollback",
                    Order = 1,
                    TaskDefinitions = [CompensationPlanTask(targetStageId, "refund-payment", 0)]
                }
            ]
        };
        var builder = new OrchestrationSchemaContextBuilder();

        var context = await builder.BuildForCompensationPlanStage(version, plan, targetStageId);

        Assert.Equal("payment-rollback", context.StageKey);
        Assert.Equal(string.Empty, context.TaskKey);
        Assert.Null(context.Target);
        Assert.Contains(context.Sources, source => source.Alias == "compensation_release_stock_reply");
        Assert.DoesNotContain(context.Sources, source => source.Alias == "compensation_refund_payment_reply");
        Assert.False(string.IsNullOrWhiteSpace(context.Signature));
    }

    [Fact]
    public async Task CompensationPlanContexts_RejectNullMissingDisabledAndCancelledTargets()
    {
        var version = CreateVersion();
        var planId = Id.New();
        var stageId = Id.New();
        var disabledTask = CompensationPlanTask(stageId, "disabled", 0, isEnabled: false);
        var disabledStage = new CompensationStageDefinition
        {
            Id = stageId,
            CompensationPlanId = planId,
            Key = "disabled-stage",
            Name = "Disabled stage",
            Order = 0,
            IsEnabled = false,
            TaskDefinitions = [disabledTask]
        };
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = version.Id,
            StageDefinitions = [disabledStage]
        };
        var builder = new OrchestrationSchemaContextBuilder();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            builder.BuildForCompensationPlanTask(null!, plan, disabledTask.Id));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            builder.BuildForCompensationPlanTask(version, null!, disabledTask.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            builder.BuildForCompensationPlanTask(version, plan, disabledTask.Id));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            builder.BuildForCompensationPlanStage(null!, plan, stageId));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            builder.BuildForCompensationPlanStage(version, null!, stageId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            builder.BuildForCompensationPlanStage(version, plan, stageId));

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            builder.BuildForCompensationPlanTask(version, plan, disabledTask.Id, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            builder.BuildForCompensationPlanStage(version, plan, stageId, cancellation.Token));
    }

    private static OrchestrationVersion CreateVersion()
    {
        var versionId = Id.New();
        var stageOneId = Id.New();
        var stageTwoId = Id.New();
        var parallelGroupId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = Id.New(),
            Version = new SemanticVersion(1, 2, 0),
            Status = OrchestrationVersionStatus.Draft,
            Checksum = new Checksum("schema-context-fixture"),
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            TriggerBindings =
            [
                new TriggerBinding
                {
                    Id = Id.New(),
                    OrchestrationVersionId = versionId,
                    Key = "sale-created",
                    TriggerType = TriggerType.Event,
                    IsEnabled = true,
                    TriggerChannel = new EventTriggerChannel
                    {
                        Topic = "events.sales.sale.created",
                        Version = new SemanticVersion(1, 2, 0),
                        HasSchemaValidation = true,
                        SchemaBinding = Binding("sales.sale.created", SchemaContractKind.Event)
                    }
                }
            ],
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageOneId,
                    OrchestrationVersionId = versionId,
                    Key = "intake",
                    Name = "Intake",
                    Order = 1,
                    ParallelGroups =
                    [
                        new ParallelGroupDefinition
                        {
                            Id = parallelGroupId,
                            StageDefinitionId = stageOneId,
                            Name = "post-sale",
                            JoinPolicy = ParallelJoinPolicy.WaitAll
                        }
                    ],
                    TaskDefinitions =
                    [
                        Task(stageOneId, "reserve-inventory", 1),
                        Task(stageOneId, "authorize-payment", 2),
                        Task(stageOneId, "notify-customer", 3, parallelGroupId),
                        Task(stageOneId, "audit-sale", 4, parallelGroupId)
                    ]
                },
                new StageDefinition
                {
                    Id = stageTwoId,
                    OrchestrationVersionId = versionId,
                    Key = "fulfillment",
                    Name = "Fulfillment",
                    Order = 2,
                    TaskDefinitions =
                    [
                        Task(stageTwoId, "close-sale", 1)
                    ]
                }
            ]
        };
    }

    private static TaskDefinition Task(Id stageId, string key, int order, Id? parallelGroupId = null)
        => new()
        {
            Id = Id.New(),
            StageDefinitionId = stageId,
            Key = key,
            Name = key,
            Order = order,
            Kind = TaskKind.Messaging,
            ExecutionMode = parallelGroupId.HasValue ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential,
            ParallelGroupId = parallelGroupId,
            IsEnabled = true,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = $"commands.{key}",
                Version = new SemanticVersion(1, 0, 0),
                RequestSchemaBinding = Binding($"{key}.request", SchemaContractKind.CommandRequest),
                ResponseSchemaBinding = Binding($"{key}.response", SchemaContractKind.CommandResponse)
            }
        };

    private static CompensationDefinition Compensation(string topic)
        => new()
        {
            CompensationTaskKind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndForget,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = topic,
                Version = new SemanticVersion(1, 0, 0),
                RequestSchemaBinding = Binding($"{topic}.request", SchemaContractKind.CommandRequest)
            }
        };

    private static CompensationTaskDefinition CompensationPlanTask(
        Id stageId,
        string key,
        int order,
        bool isEnabled = true)
        => new()
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stageId,
            Key = key,
            Name = key,
            Order = order,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            IsEnabled = isEnabled,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = $"compensations.{key}",
                Version = new SemanticVersion(1, 0, 0),
                RequestSchemaBinding = Binding($"{key}.request", SchemaContractKind.CommandRequest),
                ResponseSchemaBinding = Binding($"{key}.response", SchemaContractKind.CommandResponse)
            }
        };

    private static OrchestrationVersion CreateVersionWithRepeatedTaskKey()
    {
        var versionId = Id.New();
        var stageOneId = Id.New();
        var stageTwoId = Id.New();
        var stageThreeId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = Id.New(),
            Version = new SemanticVersion(1, 2, 0),
            Status = OrchestrationVersionStatus.Draft,
            Checksum = new Checksum("schema-context-ambiguous-fixture"),
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            TriggerBindings =
            [
                new TriggerBinding
                {
                    Id = Id.New(),
                    OrchestrationVersionId = versionId,
                    Key = "sale-created",
                    TriggerType = TriggerType.Event,
                    IsEnabled = true,
                    TriggerChannel = new EventTriggerChannel
                    {
                        Topic = "events.sales.sale.created",
                        Version = new SemanticVersion(1, 2, 0),
                        SchemaBinding = Binding("sales.sale.created", SchemaContractKind.Event)
                    }
                }
            ],
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageOneId,
                    OrchestrationVersionId = versionId,
                    Key = "intake",
                    Name = "Intake",
                    Order = 1,
                    TaskDefinitions = [Task(stageOneId, "audit", 1)]
                },
                new StageDefinition
                {
                    Id = stageTwoId,
                    OrchestrationVersionId = versionId,
                    Key = "enrichment",
                    Name = "Enrichment",
                    Order = 2,
                    TaskDefinitions = [Task(stageTwoId, "audit", 1)]
                },
                new StageDefinition
                {
                    Id = stageThreeId,
                    OrchestrationVersionId = versionId,
                    Key = "fulfillment",
                    Name = "Fulfillment",
                    Order = 3,
                    TaskDefinitions = [Task(stageThreeId, "close-sale", 1)]
                }
            ]
        };
    }

    private static SchemaBinding Binding(string key, SchemaContractKind kind)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = key,
            ContractVersion = new SemanticVersion(1, 0, 0),
            ContractKind = kind,
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "atlas",
            IsValidationEnabled = true,
            Snapshot = new ControlPlaneSchemaContractSnapshot
            {
                ContractKind = kind,
                ContentHash = $"{key}.hash",
                SchemaJson = "{}",
                ResolvedAtUtc = DateTimeOffset.UtcNow
            }
        };

    private static SchemaBinding BindingWithoutSnapshot(string key, SchemaContractKind kind)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = key,
            ContractVersion = new SemanticVersion(1, 0, 0),
            ContractKind = kind,
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "atlas",
            IsValidationEnabled = false
        };

    private static SchemaBinding BindingWithContentHashOnlySnapshot(string key, SchemaContractKind kind)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = key,
            ContractVersion = new SemanticVersion(1, 0, 0),
            ContractKind = kind,
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "atlas",
            IsValidationEnabled = true,
            Snapshot = new ControlPlaneSchemaContractSnapshot
            {
                ContractKind = kind,
                ContentHash = $"{key}.hash",
                SchemaJson = string.Empty,
                ResolvedAtUtc = DateTimeOffset.UtcNow
            }
        };

    private static MetadataDescriptor MetadataDescriptor(string key, string? sourceKey = null)
        => new()
        {
            Id = Id.New(),
            Key = key,
            SourceKey = sourceKey ?? key,
            DisplayName = key,
            SchemaJson = $"{{\"type\":\"object\",\"properties\":{{\"{key}Id\":{{\"type\":\"string\"}}}}}}",
            ContentHash = $"{key}-hash",
            CreatedOnUtc = DateTime.UtcNow
        };

    private static void InvokePrivateStaticVoid(string methodName, params object[] arguments)
    {
        var method = typeof(OrchestrationSchemaContextBuilder).GetMethod(
            methodName,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        method.Invoke(null, arguments);
    }
}
