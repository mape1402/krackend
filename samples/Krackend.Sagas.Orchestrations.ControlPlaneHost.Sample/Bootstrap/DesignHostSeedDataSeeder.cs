using Krackend.Sagas.Orchestrations.Abstractions.Distribution.Security;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Contracts.Events;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Enums;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Bootstrap;

internal sealed class DesignHostSeedDataSeeder : IDesignHostSeedDataSeeder
{
    private const string CreatedBy = "KrackendDemo.DesignHost";
    private const string DomainKey = "sales";
    private const string DomainName = "Sales";
    private const string OrchestrationKey = "sales.sale.created";
    private const string OrchestrationName = "Sale Created Happy Path";
    private const string ComplexOrchestrationKey = "demo.roadmap.complex";
    private const string ComplexOrchestrationName = "Complex Roadmap Showcase";
    private const string TriggerTopic = "events.sales.sale.created";
    private const string OwnerTeamKey = "sales-platform";
    private const string OwnerTeamName = "Sales Platform";
    private const string EnvironmentCode = "dev";
    private const string RuntimeNodeCode = "local-runtime";
    private const string DesignInboundClientId = "local-runtime-pull";
    private const string DesignInboundKeyId = "local-design-pull-key";
    private const string DesignInboundSecret = "KrackendLocalDesignInboundSecret_ChangeMe";
    private const string RuntimeInboundClientId = "local-design-push";
    private const string RuntimeInboundKeyId = "local-runtime-push-key";
    private const string RuntimeInboundSecret = "KrackendLocalRuntimeInboundSecret_ChangeMe";
    private const string DesignInboundScopes = "release:read artifact:read artifact:ack connection:validate";
    private const string DesignOutboundScopes = "artifact:push connection:validate";
    private const string NewOrchestrationVersionArtifactType = "orchestration-version.new";
    private const string SaleCompletionTransformationDsl =
        """
        target {
          SaleId: $trigger.SaleId
          CustomerId: $trigger.CustomerId
          Total: $trigger.Total
          ReservationId: $responses.inventory_reservation.inventories_reserve.ReservationId
          PaymentId: $responses.payment_capture.payments_capture.PaymentId
        }
        """;

    private static readonly Id OwnerTeamId = StableId("01K00000000000000000000040");
    private static readonly Id DomainId = StableId("01K00000000000000000000041");
    private static readonly Id DefinitionId = StableId("01K00000000000000000000042");
    private static readonly Id EnvironmentId = StableId("01K00000000000000000000050");
    private static readonly Id RuntimeNodeId = StableId("01K00000000000000000000051");
    private static readonly Id RuntimeNodePolicyId = StableId("01K00000000000000000000052");
    private static readonly Id ComplexDefinitionId = StableId("01K00000000000000000000060");
    private static readonly Id ComplexVersionId = StableId("01K00000000000000000000061");
    private static readonly Id ComplexRegistryProviderId = StableId("01K00000000000000000000062");
    private static readonly Id ComplexCreatedTriggerId = StableId("01K00000000000000000000063");
    private static readonly Id ComplexReplayedTriggerId = StableId("01K00000000000000000000064");
    private static readonly Id ComplexRecoveryTriggerId = StableId("01K00000000000000000000065");
    private static readonly Id ComplexIntakeStageId = StableId("01K00000000000000000000066");
    private static readonly Id ComplexValidateTaskId = StableId("01K00000000000000000000067");
    private static readonly Id ComplexEnrichTaskId = StableId("01K00000000000000000000068");
    private static readonly Id ComplexNormalizeTaskId = StableId("01K00000000000000000000069");
    private static readonly Id ComplexChecksStageId = StableId("01K00000000000000000000070");
    private static readonly Id ComplexChecksGroupId = StableId("01K00000000000000000000071");
    private static readonly Id ComplexLoadProfileTaskId = StableId("01K00000000000000000000072");
    private static readonly Id ComplexFraudTaskId = StableId("01K00000000000000000000073");
    private static readonly Id ComplexTaxTaskId = StableId("01K00000000000000000000074");
    private static readonly Id ComplexShippingTaskId = StableId("01K00000000000000000000075");
    private static readonly Id ComplexConsolidateTaskId = StableId("01K00000000000000000000076");
    private static readonly Id ComplexManualStageId = StableId("01K00000000000000000000080");
    private static readonly Id ComplexReviewTaskId = StableId("01K00000000000000000000081");
    private static readonly Id ComplexEscalateTaskId = StableId("01K00000000000000000000082");
    private static readonly Id ComplexFulfillmentStageId = StableId("01K00000000000000000000090");
    private static readonly Id ComplexReserveTaskId = StableId("01K00000000000000000000091");
    private static readonly Id ComplexCaptureTaskId = StableId("01K00000000000000000000092");
    private static readonly Id ComplexDispatchTaskId = StableId("01K00000000000000000000093");
    private static readonly Id ComplexManualBranchId = StableId("01K00000000000000000000094");

    private static readonly IReadOnlyList<DesignHostSeedDefinition> SeedDefinitions =
    [
        new(
            new SemanticVersion(1, 0, 0),
            StableId("01K00000000000000000000003"),
            StableId("01K00000000000000000000005"),
            StableId("01K00000000000000000000008"),
            [
                new DesignHostSeedStageDefinition(
                    StableId("01K00000000000000000000004"),
                    "sale-fulfillment",
                    "Sale fulfillment",
                    1,
                    "Runs the sample inventory and payment services.",
                    [
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000006"),
                            "inventories.reserve",
                            "Reserve inventory",
                            1,
                            "tasks.inventories.reserve.requested"),
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000007"),
                            "payments.capture",
                            "Capture payment",
                            2,
                            "tasks.payments.capture.requested")
                    ])
            ]),
        new(
            new SemanticVersion(1, 1, 0),
            StableId("01K00000000000000000000013"),
            StableId("01K00000000000000000000015"),
            StableId("01K00000000000000000000018"),
            [
                new DesignHostSeedStageDefinition(
                    StableId("01K00000000000000000000014"),
                    "sale-fulfillment",
                    "Sale fulfillment",
                    1,
                    "Runs the sample inventory and payment services using the command queues.",
                    [
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000016"),
                            "inventories.reserve",
                            "Reserve inventory",
                            1,
                            "commands.inventories.stock.reserve"),
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000017"),
                            "payments.capture",
                            "Capture payment",
                            2,
                            "commands.payments.payment.capture.")
                    ])
            ]),
        new(
            new SemanticVersion(1, 2, 0),
            StableId("01K00000000000000000000023"),
            StableId("01K00000000000000000000025"),
            StableId("01K00000000000000000000028"),
            [
                new DesignHostSeedStageDefinition(
                    StableId("01K00000000000000000000024"),
                    "inventory-reservation",
                    "Inventory reservation",
                    1,
                    "Reserves inventory for the accepted sale.",
                    [
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000026"),
                            "inventories.reserve",
                            "Reserve inventory",
                            1,
                            "commands.inventories.stock.reserve")
                    ]),
                new DesignHostSeedStageDefinition(
                    StableId("01K00000000000000000000029"),
                    "payment-capture",
                    "Payment capture",
                    2,
                    "Captures payment after inventory is reserved.",
                    [
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000027"),
                            "payments.capture",
                            "Capture payment",
                            1,
                            "commands.payments.payment.capture.")
                    ]),
                new DesignHostSeedStageDefinition(
                    StableId("01K00000000000000000000030"),
                    "sale-completion",
                    "Sale completion",
                    3,
                    "Completes the sale after reservation and payment succeed.",
                    [
                        new DesignHostSeedTaskDefinition(
                            StableId("01K00000000000000000000031"),
                            "sales.complete",
                            "Complete sale",
                            1,
                            "commands.sales.sale.complete",
                            SaleCompletionTransformationDsl)
                    ])
            ])
    ];

    private readonly ControlPlaneDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly IOrchestrationVersionRepository _versionRepository;
    private readonly IOrchestrationDefinitionRepository _definitionRepository;
    private readonly IOrchestrationVersionArtifactSnapshotBuilder _artifactSnapshotBuilder;
    private readonly IOrchestrationArtifactPayloadFactory _artifactPayloadFactory;
    private readonly IArtifactPublicationApplicationService _artifactPublicationService;
    private readonly IArtifactRepository _artifactRepository;
    private readonly IConnectionSecretHasher _secretHasher;
    private readonly IControlPlaneRuntimeNodeSecretProtector _secretProtector;

    public DesignHostSeedDataSeeder(
        ControlPlaneDbContext dbContext,
        IConfiguration configuration,
        IOrchestrationVersionRepository versionRepository,
        IOrchestrationDefinitionRepository definitionRepository,
        IOrchestrationVersionArtifactSnapshotBuilder artifactSnapshotBuilder,
        IOrchestrationArtifactPayloadFactory artifactPayloadFactory,
        IArtifactPublicationApplicationService artifactPublicationService,
        IArtifactRepository artifactRepository,
        IConnectionSecretHasher secretHasher,
        IControlPlaneRuntimeNodeSecretProtector secretProtector)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _versionRepository = versionRepository ?? throw new ArgumentNullException(nameof(versionRepository));
        _definitionRepository = definitionRepository ?? throw new ArgumentNullException(nameof(definitionRepository));
        _artifactSnapshotBuilder = artifactSnapshotBuilder ?? throw new ArgumentNullException(nameof(artifactSnapshotBuilder));
        _artifactPayloadFactory = artifactPayloadFactory ?? throw new ArgumentNullException(nameof(artifactPayloadFactory));
        _artifactPublicationService = artifactPublicationService ?? throw new ArgumentNullException(nameof(artifactPublicationService));
        _artifactRepository = artifactRepository ?? throw new ArgumentNullException(nameof(artifactRepository));
        _secretHasher = secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
        _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var ownerTeamId = await UpsertSecurityTeamAsync(now, cancellationToken);
        var domainId = await UpsertDomainAsync(now, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var definition = await UpsertOrchestrationDefinitionAsync(domainId, ownerTeamId, now, cancellationToken);

        var seededVersionIds = new List<Id>(SeedDefinitions.Count);
        foreach (var seedDefinition in SeedDefinitions)
        {
            seededVersionIds.Add(await UpsertOrchestrationVersionAsync(definition.Id, seedDefinition, now, cancellationToken));
        }

        seededVersionIds.Add(await UpsertComplexRoadmapAsync(domainId, ownerTeamId, now, cancellationToken));

        await UpsertDistributionAsync(definition.Id, now, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        foreach (var versionId in seededVersionIds)
        {
            await EnsureArtifactPublishedAsync(versionId, now, cancellationToken);
        }
    }

    private async Task<Id> UpsertSecurityTeamAsync(DateTime now, CancellationToken cancellationToken)
    {
        var team = await _dbContext.Teams.FirstOrDefaultAsync(x => x.Key == OwnerTeamKey, cancellationToken);

        if (team is null)
        {
            _dbContext.Teams.Add(new TeamEntity
            {
                Id = OwnerTeamId,
                Key = OwnerTeamKey,
                DisplayName = OwnerTeamName,
                Description = "Owns the sales demo orchestrations.",
                IsActive = true,
                CreatedOnUtc = now
            });

            return OwnerTeamId;
        }

        team.DisplayName = OwnerTeamName;
        team.Description = "Owns the sales demo orchestrations.";
        team.IsActive = true;
        team.UpdatedOnUtc = now;

        return team.Id;
    }

    private async Task<Id> UpsertDomainAsync(DateTime now, CancellationToken cancellationToken)
    {
        var domain = await _dbContext.Domains.FirstOrDefaultAsync(x => x.Key == DomainKey, cancellationToken);

        if (domain is null)
        {
            _dbContext.Domains.Add(new DomainEntity
            {
                Id = DomainId,
                Key = DomainKey,
                DisplayName = DomainName,
                Description = "Sales demo bounded context.",
                IsActive = true,
                CreatedOnUtc = now
            });

            return DomainId;
        }

        domain.DisplayName = DomainName;
        domain.Description = "Sales demo bounded context.";
        domain.IsActive = true;
        domain.UpdatedOnUtc = now;

        return domain.Id;
    }

    private async Task<OrchestrationDefinitionEntity> UpsertOrchestrationDefinitionAsync(
        Id domainId,
        Id ownerTeamId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var definition = await _dbContext.OrchestrationDefinitions.FirstOrDefaultAsync(
            x => x.Key == OrchestrationKey,
            cancellationToken);

        if (definition is null)
        {
            definition = new OrchestrationDefinitionEntity
            {
                Id = DefinitionId,
                Key = OrchestrationKey,
                Name = OrchestrationName,
                Domain = DomainKey,
                DomainId = domainId,
                IsActive = true,
                CreatedOnUtc = now,
                CreatedBy = CreatedBy,
                Description = "Sample orchestration used to exercise the runtime happy path.",
                OwnerTeam = OwnerTeamKey,
                OwnerTeamId = ownerTeamId,
                Tags = ["demo", "sales", "happy-path"]
            };

            _dbContext.OrchestrationDefinitions.Add(definition);
            return definition;
        }

        definition.Name = OrchestrationName;
        definition.Domain = DomainKey;
        definition.DomainId = domainId;
        definition.IsActive = true;
        definition.UpdatedOnUtc = now;
        definition.UpdatedBy = CreatedBy;
        definition.Description = "Sample orchestration used to exercise the runtime happy path.";
        definition.OwnerTeam = OwnerTeamKey;
        definition.OwnerTeamId = ownerTeamId;
        definition.Tags = ["demo", "sales", "happy-path"];

        return definition;
    }

    private async Task<Id> UpsertOrchestrationVersionAsync(
        Id definitionId,
        DesignHostSeedDefinition seedDefinition,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var version = seedDefinition.Version.ToString();
        var versionEntity = await _dbContext.OrchestrationVersions.FirstOrDefaultAsync(
            x => x.OrchestrationDefinitionId == definitionId && x.Version == version,
            cancellationToken);

        if (versionEntity is null)
        {
            versionEntity = new OrchestrationVersionEntity
            {
                Id = seedDefinition.VersionId,
                OrchestrationDefinitionId = definitionId,
                Version = version,
                DraftSlot = $"closed:{seedDefinition.VersionId}",
                Status = OrchestrationVersionStatus.Deployed,
                VersionLabel = version,
                Description = $"Runtime demo artifact for {OrchestrationKey} v{version}.",
                Checksum = $"seeded-{OrchestrationKey}-{version}",
                Notes = "Registered idempotently by the control plane host sample.",
                CreatedOnUtc = now,
                CreatedBy = CreatedBy,
                ApprovedOnUtc = now,
                ApprovedBy = CreatedBy
            };

            _dbContext.OrchestrationVersions.Add(versionEntity);
        }
        else
        {
            versionEntity.Status = OrchestrationVersionStatus.Deployed;
            versionEntity.DraftSlot = $"closed:{versionEntity.Id}";
            versionEntity.VersionLabel = version;
            versionEntity.Description = $"Runtime demo artifact for {OrchestrationKey} v{version}.";
            versionEntity.Checksum = $"seeded-{OrchestrationKey}-{version}";
            versionEntity.Notes = "Registered idempotently by the control plane host sample.";
            versionEntity.ApprovedOnUtc ??= now;
            versionEntity.ApprovedBy ??= CreatedBy;
            versionEntity.UpdatedOnUtc = now;
            versionEntity.UpdatedBy = CreatedBy;
        }

        await UpsertTriggerAsync(definitionId, versionEntity.Id, seedDefinition, cancellationToken);

        foreach (var stage in seedDefinition.Stages)
        {
            await UpsertStageAsync(versionEntity.Id, seedDefinition, stage, cancellationToken);
        }

        return versionEntity.Id;
    }

    private async Task UpsertTriggerAsync(
        Id definitionId,
        Id versionId,
        DesignHostSeedDefinition seedDefinition,
        CancellationToken cancellationToken)
    {
        var trigger = await _dbContext.TriggerBindings.FirstOrDefaultAsync(
            x => x.OrchestrationVersionId == versionId && x.Key == "sale-created",
            cancellationToken);

        var triggerChannel = new TriggerChannelEnvelopeJsonModel
        {
            Type = "event",
            Event = new EventTriggerChannelJsonModel
            {
                Topic = TriggerTopic,
                Version = seedDefinition.Version.ToString(),
                SchemaBinding = CreateSchemaBinding(
                    seedDefinition.TriggerId,
                    ElementType.Orchestration,
                    definitionId,
                    seedDefinition.RegistryProviderId,
                    TriggerTopic,
                    seedDefinition.Version)
            }
        };

        if (trigger is null)
        {
            _dbContext.TriggerBindings.Add(new TriggerBindingEntity
            {
                Id = seedDefinition.TriggerId,
                OrchestrationVersionId = versionId,
                Key = "sale-created",
                TriggerType = TriggerType.Event,
                IsEnabled = true,
                Description = "Starts the sales happy path from the sales service event.",
                TriggerChannel = triggerChannel
            });

            return;
        }

        trigger.TriggerType = TriggerType.Event;
        trigger.IsEnabled = true;
        trigger.Description = "Starts the sales happy path from the sales service event.";
        trigger.TriggerChannel = triggerChannel;
    }

    private async Task UpsertStageAsync(
        Id versionId,
        DesignHostSeedDefinition seedDefinition,
        DesignHostSeedStageDefinition seedStage,
        CancellationToken cancellationToken)
    {
        var stage = await _dbContext.StageDefinitions.FirstOrDefaultAsync(
            x => x.OrchestrationVersionId == versionId && x.Key == seedStage.Key,
            cancellationToken);

        if (stage is null)
        {
            stage = new StageDefinitionEntity
            {
                Id = seedStage.Id,
                OrchestrationVersionId = versionId,
                Key = seedStage.Key,
                Name = seedStage.Name,
                Order = seedStage.Order,
                Description = seedStage.Description,
                ExecutionCondition = DisabledCondition()
            };

            _dbContext.StageDefinitions.Add(stage);
        }
        else
        {
            stage.Name = seedStage.Name;
            stage.Order = seedStage.Order;
            stage.Description = seedStage.Description;
            stage.ExecutionCondition = DisabledCondition();
        }

        foreach (var task in seedStage.Tasks)
        {
            await UpsertTaskAsync(stage.Id, seedDefinition, task, cancellationToken);
        }
    }

    private async Task UpsertTaskAsync(
        Id stageId,
        DesignHostSeedDefinition seedDefinition,
        DesignHostSeedTaskDefinition seedTask,
        CancellationToken cancellationToken)
    {
        var task = await _dbContext.TaskDefinitions.FirstOrDefaultAsync(
            x => x.StageDefinitionId == stageId && x.Key == seedTask.Key,
            cancellationToken);

        var configuration = CreateMessagingConfiguration(
            seedTask.Id,
            ElementType.Task,
            stageId,
            seedDefinition.RegistryProviderId,
            seedTask.Topic,
            seedDefinition.Version);

        if (task is null)
        {
            _dbContext.TaskDefinitions.Add(new TaskDefinitionEntity
            {
                Id = seedTask.Id,
                StageDefinitionId = stageId,
                Key = seedTask.Key,
                Name = seedTask.Name,
                Order = seedTask.Order,
                Kind = TaskKind.Messaging,
                ExecutionMode = TaskExecutionMode.Sequential,
                ParallelGroupId = null,
                OnErrorPolicy = OnErrorPolicy.Stop,
                DispatchType = TaskDispatchType.FireAndWaitCallback,
                IsEnabled = true,
                Notes = "Seeded from the runtime happy path.",
                ExecutionCondition = DisabledCondition(),
                Transformation = CreateTransformation(seedTask),
                Configuration = configuration,
                RetryPolicy = DefaultRetryPolicy(),
                TimeoutPolicy = DefaultTimeoutPolicy(),
                CompensationDefinition = DefaultCompensation(
                    seedTask.Id,
                    stageId,
                    seedDefinition.RegistryProviderId,
                    seedTask.Topic,
                    seedDefinition.Version)
            });

            return;
        }

        task.Name = seedTask.Name;
        task.Order = seedTask.Order;
        task.Kind = TaskKind.Messaging;
        task.ExecutionMode = TaskExecutionMode.Sequential;
        task.ParallelGroupId = null;
        task.OnErrorPolicy = OnErrorPolicy.Stop;
        task.DispatchType = TaskDispatchType.FireAndWaitCallback;
        task.IsEnabled = true;
        task.Notes = "Seeded from the runtime happy path.";
        task.ExecutionCondition = DisabledCondition();
        task.Transformation = CreateTransformation(seedTask);
        task.Configuration = configuration;
        task.RetryPolicy = DefaultRetryPolicy();
        task.TimeoutPolicy = DefaultTimeoutPolicy();
        task.CompensationDefinition = DefaultCompensation(
            seedTask.Id,
            stageId,
            seedDefinition.RegistryProviderId,
            seedTask.Topic,
            seedDefinition.Version);
    }

    private async Task<Id> UpsertComplexRoadmapAsync(
        Id domainId,
        Id ownerTeamId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var definition = await _dbContext.OrchestrationDefinitions.FirstOrDefaultAsync(
            x => x.Key == ComplexOrchestrationKey,
            cancellationToken);

        if (definition is null)
        {
            definition = new OrchestrationDefinitionEntity
            {
                Id = ComplexDefinitionId,
                Key = ComplexOrchestrationKey,
                Name = ComplexOrchestrationName,
                Domain = DomainKey,
                DomainId = domainId,
                OwnerTeam = OwnerTeamKey,
                OwnerTeamId = ownerTeamId,
                Description = "Visual roadmap sample with multiple triggers, sequential work, parallel lanes and execution guards.",
                Tags = ["demo", "roadmap", "parallel", "conditions"],
                IsActive = true,
                CreatedOnUtc = now,
                CreatedBy = CreatedBy
            };
            _dbContext.OrchestrationDefinitions.Add(definition);
        }
        else
        {
            definition.Name = ComplexOrchestrationName;
            definition.Domain = DomainKey;
            definition.DomainId = domainId;
            definition.OwnerTeam = OwnerTeamKey;
            definition.OwnerTeamId = ownerTeamId;
            definition.Description = "Visual roadmap sample with multiple triggers, sequential work, parallel lanes and execution guards.";
            definition.Tags = ["demo", "roadmap", "parallel", "conditions"];
            definition.IsActive = true;
            definition.UpdatedOnUtc = now;
            definition.UpdatedBy = CreatedBy;
        }

        const string versionValue = "1.0.0";
        var version = await _dbContext.OrchestrationVersions.FirstOrDefaultAsync(
            x => x.OrchestrationDefinitionId == definition.Id && x.Version == versionValue,
            cancellationToken);
        if (version is null)
        {
            version = new OrchestrationVersionEntity
            {
                Id = ComplexVersionId,
                OrchestrationDefinitionId = definition.Id,
                Version = versionValue,
                VersionLabel = versionValue,
                DraftSlot = $"closed:{ComplexVersionId}",
                Status = OrchestrationVersionStatus.Deployed,
                Description = "Complex read-only roadmap used to validate every visual topology.",
                Notes = "Idempotent sample containing three triggers, thirteen tasks, one parallel group and execution guards.",
                Checksum = "seeded-demo-roadmap-complex-1-0-0-v2",
                CreatedOnUtc = now,
                CreatedBy = CreatedBy,
                ApprovedOnUtc = now,
                ApprovedBy = CreatedBy
            };
            _dbContext.OrchestrationVersions.Add(version);
        }
        else
        {
            version.VersionLabel = versionValue;
            version.DraftSlot = $"closed:{version.Id}";
            version.Status = OrchestrationVersionStatus.Deployed;
            version.Description = "Complex read-only roadmap used to validate every visual topology.";
            version.Notes = "Idempotent sample containing three triggers, thirteen tasks, one parallel group and execution guards.";
            version.Checksum = "seeded-demo-roadmap-complex-1-0-0-v2";
            version.ApprovedOnUtc ??= now;
            version.ApprovedBy ??= CreatedBy;
            version.UpdatedOnUtc = now;
            version.UpdatedBy = CreatedBy;
        }

        var semanticVersion = new SemanticVersion(1, 0, 0);
        await UpsertComplexTriggerAsync(definition.Id, version.Id, ComplexCreatedTriggerId,
            "order-created", "events.orders.created", "Starts the normal order flow.", semanticVersion, cancellationToken);
        await UpsertComplexTriggerAsync(definition.Id, version.Id, ComplexReplayedTriggerId,
            "order-replayed", "events.orders.replayed", "Replays a previously accepted order.", semanticVersion, cancellationToken);
        await UpsertComplexTriggerAsync(definition.Id, version.Id, ComplexRecoveryTriggerId,
            "order-recovery-requested", "commands.orders.recover", "Starts operator-requested recovery.", semanticVersion, cancellationToken);

        await UpsertComplexStageAsync(version.Id, ComplexIntakeStageId, "intake-validation", "Intake & validation", 1,
            "Validates and normalizes every incoming order.", DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexIntakeStageId, ComplexValidateTaskId, "validate-order", "Validate order", 1,
            "commands.orders.validate", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexIntakeStageId, ComplexEnrichTaskId, "enrich-customer", "Enrich customer", 2,
            "commands.customers.enrich", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexIntakeStageId, ComplexNormalizeTaskId, "normalize-payload", "Normalize payload", 3,
            "commands.orders.normalize", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);

        await UpsertComplexStageAsync(version.Id, ComplexChecksStageId, "automated-checks", "Automated checks", 2,
            "Loads context, fans out independent checks and consolidates their results.", DisabledCondition(), cancellationToken);
        await UpsertComplexParallelGroupAsync(cancellationToken);
        await UpsertComplexTaskAsync(ComplexChecksStageId, ComplexLoadProfileTaskId, "load-customer-profile", "Load customer profile", 1,
            "queries.customers.profile", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexChecksStageId, ComplexFraudTaskId, "fraud-screen", "Fraud screen", 2,
            "commands.risk.fraud-screen", semanticVersion, ComplexChecksGroupId, TaskExecutionMode.Parallel, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexChecksStageId, ComplexTaxTaskId, "calculate-tax", "Calculate tax", 3,
            "commands.billing.calculate-tax", semanticVersion, ComplexChecksGroupId, TaskExecutionMode.Parallel, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexChecksStageId, ComplexShippingTaskId, "quote-shipping", "Quote shipping", 4,
            "commands.shipping.quote", semanticVersion, ComplexChecksGroupId, TaskExecutionMode.Parallel, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexChecksStageId, ComplexConsolidateTaskId, "consolidate-checks", "Consolidate checks", 5,
            "commands.orders.consolidate-checks", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);

        await UpsertComplexStageAsync(version.Id, ComplexManualStageId, "manual-review", "Manual review", 3,
            "Only runs when the order is explicitly routed to an operator.",
            EnabledCondition("trigger.requiresManualReview == true"), cancellationToken);
        await UpsertComplexTaskAsync(ComplexManualStageId, ComplexReviewTaskId, "review-order", "Review order", 1,
            "commands.orders.manual-review", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexManualStageId, ComplexEscalateTaskId, "escalate-order", "Escalate order", 2,
            "commands.orders.escalate", semanticVersion, null, TaskExecutionMode.Sequential,
            EnabledCondition("outputs.reviewOrder.approved == false"), cancellationToken);

        await UpsertComplexStageAsync(version.Id, ComplexFulfillmentStageId, "fulfillment", "Fulfillment", 4,
            "Reserves stock, captures payment and schedules dispatch.", DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexFulfillmentStageId, ComplexReserveTaskId, "reserve-stock", "Reserve stock", 1,
            "commands.inventory.reserve", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);
        await UpsertComplexTaskAsync(ComplexFulfillmentStageId, ComplexCaptureTaskId, "capture-payment", "Capture payment", 2,
            "commands.payments.capture", semanticVersion, null, TaskExecutionMode.Sequential,
            EnabledCondition("outputs.reserveStock.reserved == true"), cancellationToken);
        await UpsertComplexTaskAsync(ComplexFulfillmentStageId, ComplexDispatchTaskId, "schedule-dispatch", "Schedule dispatch", 3,
            "commands.shipping.schedule", semanticVersion, null, TaskExecutionMode.Sequential, DisabledCondition(), cancellationToken);

        await RemoveInvalidComplexBranchAsync(cancellationToken);
        return version.Id;
    }

    private async Task UpsertComplexTriggerAsync(
        Id definitionId,
        Id versionId,
        Id triggerId,
        string key,
        string topic,
        string description,
        SemanticVersion version,
        CancellationToken cancellationToken)
    {
        var trigger = await _dbContext.TriggerBindings.FirstOrDefaultAsync(
            x => x.OrchestrationVersionId == versionId && x.Key == key,
            cancellationToken);
        var channel = new TriggerChannelEnvelopeJsonModel
        {
            Type = "event",
            Event = new EventTriggerChannelJsonModel
            {
                Topic = topic,
                Version = version.ToString(),
                SchemaBinding = CreateSchemaBinding(triggerId, ElementType.Orchestration, definitionId,
                    ComplexRegistryProviderId, topic, version)
            }
        };
        if (trigger is null)
        {
            _dbContext.TriggerBindings.Add(new TriggerBindingEntity
            {
                Id = triggerId,
                OrchestrationVersionId = versionId,
                Key = key,
                TriggerType = TriggerType.Event,
                IsEnabled = true,
                Description = description,
                TriggerChannel = channel
            });
            return;
        }

        trigger.TriggerType = TriggerType.Event;
        trigger.IsEnabled = true;
        trigger.Description = description;
        trigger.TriggerChannel = channel;
    }

    private async Task UpsertComplexStageAsync(
        Id versionId,
        Id stageId,
        string key,
        string name,
        int order,
        string description,
        ExecutionConditionJsonModel condition,
        CancellationToken cancellationToken)
    {
        var stage = await _dbContext.StageDefinitions.FirstOrDefaultAsync(
            x => x.OrchestrationVersionId == versionId && x.Key == key,
            cancellationToken);
        if (stage is null)
        {
            _dbContext.StageDefinitions.Add(new StageDefinitionEntity
            {
                Id = stageId,
                OrchestrationVersionId = versionId,
                Key = key,
                Name = name,
                Order = order,
                Description = description,
                IsEnabled = true,
                ExecutionCondition = condition
            });
            return;
        }

        stage.Name = name;
        stage.Order = order;
        stage.Description = description;
        stage.IsEnabled = true;
        stage.ExecutionCondition = condition;
    }

    private async Task UpsertComplexTaskAsync(
        Id stageId,
        Id taskId,
        string key,
        string name,
        int order,
        string topic,
        SemanticVersion version,
        Id? parallelGroupId,
        TaskExecutionMode executionMode,
        ExecutionConditionJsonModel condition,
        CancellationToken cancellationToken)
    {
        var task = await _dbContext.TaskDefinitions.FirstOrDefaultAsync(
            x => x.StageDefinitionId == stageId && x.Key == key,
            cancellationToken);
        var configuration = CreateMessagingConfiguration(taskId, ElementType.Task, stageId,
            ComplexRegistryProviderId, topic, version);
        if (task is null)
        {
            task = new TaskDefinitionEntity
            {
                Id = taskId,
                StageDefinitionId = stageId,
                Key = key
            };
            _dbContext.TaskDefinitions.Add(task);
        }

        task.Name = name;
        task.Order = order;
        task.Kind = TaskKind.Messaging;
        task.ExecutionMode = executionMode;
        task.ParallelGroupId = parallelGroupId;
        task.OnErrorPolicy = OnErrorPolicy.Stop;
        task.DispatchType = TaskDispatchType.FireAndWaitCallback;
        task.IsEnabled = true;
        task.Notes = parallelGroupId.HasValue ? "Independent parallel check." : "Sequential demo task.";
        task.ExecutionCondition = condition;
        task.Transformation = DisabledTransformation();
        task.Configuration = configuration;
        task.RetryPolicy = DefaultRetryPolicy();
        task.TimeoutPolicy = DefaultTimeoutPolicy();
        task.CompensationDefinition = DefaultCompensation(taskId, stageId, ComplexRegistryProviderId, topic, version);
    }

    private async Task UpsertComplexParallelGroupAsync(CancellationToken cancellationToken)
    {
        var group = await _dbContext.ParallelGroupDefinitions.FirstOrDefaultAsync(
            x => x.Id == ComplexChecksGroupId,
            cancellationToken);
        if (group is null)
        {
            group = new ParallelGroupDefinitionEntity { Id = ComplexChecksGroupId };
            _dbContext.ParallelGroupDefinitions.Add(group);
        }

        group.StageDefinitionId = ComplexChecksStageId;
        group.Name = "Independent risk, tax and shipping checks";
        group.JoinPolicy = ParallelJoinPolicy.WaitAll;
        group.MaxParallelAgents = 3;
    }

    private async Task RemoveInvalidComplexBranchAsync(CancellationToken cancellationToken)
    {
        var branch = await _dbContext.BranchRuleDefinitions.FirstOrDefaultAsync(
            x => x.Id == ComplexManualBranchId,
            cancellationToken);
        if (branch is not null) _dbContext.BranchRuleDefinitions.Remove(branch);
    }

    private static TaskConfigurationEnvelopeJsonModel CreateMessagingConfiguration(
        Id id,
        ElementType elementType,
        Id elementId,
        Id registryProviderId,
        string topic,
        SemanticVersion version)
        => new()
        {
            Type = "messaging",
            Messaging = new MessagingTaskConfigurationJsonModel
            {
                Topic = topic,
                Version = version.ToString(),
                SchemaBinding = CreateSchemaBinding(id, elementType, elementId, registryProviderId, topic, version)
            }
        };

    private static SchemaBindingJsonModel CreateSchemaBinding(
        Id id,
        ElementType elementType,
        Id elementId,
        Id registryProviderId,
        string contractKey,
        SemanticVersion version)
        => new()
        {
            Id = id.ToString(),
            ElementType = elementType,
            ElementId = elementId.ToString(),
            ContractId = id.ToString(),
            ContractKey = contractKey,
            ContractVersion = version.ToString(),
            RegistryProviderId = registryProviderId.ToString(),
            StrictMode = false,
            IsValidationEnabled = false
        };

    private static ExecutionConditionJsonModel DisabledCondition()
        => new()
        {
            IsEnabled = false,
            Engine = EngineType.DSL,
            Configuration = new ConditionConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslConditionConfigurationJsonModel { Expression = "true" }
            }
        };

    private static ExecutionConditionJsonModel EnabledCondition(string expression)
        => new()
        {
            IsEnabled = true,
            Engine = EngineType.DSL,
            Configuration = new ConditionConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslConditionConfigurationJsonModel { Expression = expression }
            }
        };

    private static TransformationDefinitionJsonModel DisabledTransformation()
        => new()
        {
            IsEnabled = false,
            Engine = EngineType.DSL,
            Configuration = new TransformationConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslTransformationConfigurationJsonModel()
            }
        };

    private static TransformationDefinitionJsonModel CreateTransformation(DesignHostSeedTaskDefinition seedTask)
        => string.IsNullOrWhiteSpace(seedTask.TransformationDsl)
            ? DisabledTransformation()
            : new TransformationDefinitionJsonModel
            {
                IsEnabled = true,
                Engine = EngineType.DSL,
                Configuration = new TransformationConfigurationEnvelopeJsonModel
                {
                    Type = "dsl",
                    Dsl = new DslTransformationConfigurationJsonModel
                    {
                        Dsl = seedTask.TransformationDsl
                    }
                }
            };

    private static RetryPolicyJsonModel DefaultRetryPolicy()
        => new()
        {
            MaxRetries = 0,
            StrategyType = RetryStrategyType.Fixed,
            Strategy = new RetryStrategyEnvelopeJsonModel
            {
                Type = "fixed",
                Fixed = new FixedRetryStrategyJsonModel { Delay = TimeSpan.FromSeconds(1) }
            },
            RetryableErrorCodes = [],
            StopOnNonRetryableError = true
        };

    private static TimeoutPolicyJsonModel DefaultTimeoutPolicy()
        => new()
        {
            Timeout = TimeSpan.FromMinutes(5),
            TimeoutBehavior = TimeoutBehavior.Fail,
            TimeoutBehaviorPolicy = new TimeoutBehaviorPolicyEnvelopeJsonModel
            {
                Type = "fail",
                Fail = new FailTimeoutBehaviorPolicyJsonModel { ErrorCode = "TASK_TIMEOUT" }
            }
        };

    private static CompensationDefinitionJsonModel DefaultCompensation(
        Id taskId,
        Id stageId,
        Id registryProviderId,
        string topic,
        SemanticVersion version)
        => new()
        {
            HasExecutionCondition = false,
            HasTransformation = false,
            CompensationTaskKind = TaskKind.Messaging,
            Transformation = DisabledTransformation(),
            ExecutionCondition = DisabledCondition(),
            Configuration = CreateMessagingConfiguration(taskId, ElementType.Task, stageId, registryProviderId, topic, version),
            RetryPolicy = DefaultRetryPolicy(),
            TimeoutPolicy = DefaultTimeoutPolicy(),
            DispatchType = TaskDispatchType.FireAndForget
        };

    private async Task UpsertDistributionAsync(Id definitionId, DateTime now, CancellationToken cancellationToken)
    {
        var environment = await _dbContext.DistributionEnvironments.FirstOrDefaultAsync(x => x.Code == EnvironmentCode, cancellationToken);
        if (environment is null)
        {
            environment = new DistributionEnvironmentEntity
            {
                Id = EnvironmentId,
                Name = "Dev",
                Code = EnvironmentCode,
                Description = "Local development environment seeded for demos.",
                IsEnabled = true,
                CreatedAtUtc = now
            };

            _dbContext.DistributionEnvironments.Add(environment);
        }
        else
        {
            environment.Name = "Dev";
            environment.Description = "Local development environment seeded for demos.";
            environment.IsEnabled = true;
            environment.UpdatedAtUtc = now;
        }

        var runtimeNode = await _dbContext.RuntimeNodes.FirstOrDefaultAsync(x => x.Code == RuntimeNodeCode, cancellationToken);
        if (runtimeNode is null)
        {
            runtimeNode = new RuntimeNodeEntity
            {
                Id = RuntimeNodeId,
                Name = "Local Runtime",
                Code = RuntimeNodeCode,
                EnvironmentId = environment.Id,
                DistributionMode = DistributionMode.HybridSync,
                EndpointBaseUri = _configuration["SeedData:RuntimeNode:EndpointBaseUri"] ?? "http://localhost:5227",
                EndpointApiPath = "runtime/artifacts/deploy",
                Status = RuntimeNodeStatus.Enabled,
                IsEnabled = true,
                IsDeleted = false,
                DeletedAtUtc = null,
                Description = "Local runtime node seeded for push and manual pull demos.",
                AccessTokenTtlSeconds = 86_400,
                TokenRefreshSkewSeconds = 300,
                TokenValidationCacheTtlSeconds = 300,
                InboundClientId = DesignInboundClientId,
                InboundKeyId = DesignInboundKeyId,
                InboundSecretHash = _secretHasher.HashSecret(DesignInboundSecret),
                InboundAllowedScopes = DesignInboundScopes,
                InboundCredentialStatus = ConnectionCredentialStatus.Active,
                InboundCredentialCreatedAtUtc = now,
                InboundCredentialRotatedAtUtc = now,
                InboundLastFailureReason = string.Empty,
                OutboundClientId = RuntimeInboundClientId,
                OutboundKeyId = RuntimeInboundKeyId,
                ProtectedOutboundSecret = _secretProtector.Protect(RuntimeInboundSecret),
                OutboundRequestedScopes = DesignOutboundScopes,
                OutboundCredentialStatus = ConnectionCredentialStatus.Active,
                OutboundCredentialImportedAtUtc = now,
                RegisteredAtUtc = now
            };

            _dbContext.RuntimeNodes.Add(runtimeNode);
        }
        else
        {
            runtimeNode.Name = "Local Runtime";
            runtimeNode.EnvironmentId = environment.Id;
            runtimeNode.DistributionMode = DistributionMode.HybridSync;
            runtimeNode.EndpointBaseUri = _configuration["SeedData:RuntimeNode:EndpointBaseUri"] ?? "http://localhost:5227";
            runtimeNode.EndpointApiPath = "runtime/artifacts/deploy";
            runtimeNode.Status = RuntimeNodeStatus.Enabled;
            runtimeNode.IsEnabled = true;
            runtimeNode.IsDeleted = false;
            runtimeNode.DeletedAtUtc = null;
            runtimeNode.Description = "Local runtime node seeded for push and manual pull demos.";
            runtimeNode.AccessTokenTtlSeconds = 86_400;
            runtimeNode.TokenRefreshSkewSeconds = 300;
            runtimeNode.TokenValidationCacheTtlSeconds = 300;
            runtimeNode.InboundClientId = DesignInboundClientId;
            runtimeNode.InboundKeyId = DesignInboundKeyId;
            runtimeNode.InboundSecretHash = _secretHasher.HashSecret(DesignInboundSecret);
            runtimeNode.InboundAllowedScopes = DesignInboundScopes;
            runtimeNode.InboundCredentialStatus = ConnectionCredentialStatus.Active;
            runtimeNode.InboundCredentialCreatedAtUtc ??= now;
            runtimeNode.InboundCredentialRotatedAtUtc = now;
            runtimeNode.InboundCredentialRevokedAtUtc = null;
            runtimeNode.InboundLastFailureReason = string.Empty;
            runtimeNode.OutboundClientId = RuntimeInboundClientId;
            runtimeNode.OutboundKeyId = RuntimeInboundKeyId;
            runtimeNode.ProtectedOutboundSecret = _secretProtector.Protect(RuntimeInboundSecret);
            runtimeNode.OutboundRequestedScopes = DesignOutboundScopes;
            runtimeNode.OutboundCredentialStatus = ConnectionCredentialStatus.Active;
            runtimeNode.OutboundCredentialImportedAtUtc ??= now;
            runtimeNode.LastUpdatedAtUtc = now;
        }

        var policy = await _dbContext.OrchestrationAllowedRuntimeNodes.FirstOrDefaultAsync(
            x => x.OrchestrationDefinitionId == definitionId.ToString() && x.RuntimeNodeId == runtimeNode.Id,
            cancellationToken);
        if (policy is null)
        {
            _dbContext.OrchestrationAllowedRuntimeNodes.Add(new OrchestrationAllowedRuntimeNodeEntity
            {
                Id = RuntimeNodePolicyId,
                OrchestrationDefinitionId = definitionId.ToString(),
                RuntimeNodeId = runtimeNode.Id,
                CreatedAtUtc = now,
                CreatedBy = CreatedBy
            });
        }
    }

    private async Task EnsureArtifactPublishedAsync(
        Id versionId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var version = await _versionRepository.GetById(versionId, cancellationToken);
        var existing = await _artifactRepository.GetLatestForOrchestrationVersion(
            version.Id,
            NewOrchestrationVersionArtifactType,
            cancellationToken);

        // Published artifacts are immutable. The complex roadmap is the only seeded
        // visualization fixture that may be refreshed in place while its topology is
        // being evolved; every other existing artifact keeps its original payload.
        if (existing is not null && version.Id != ComplexVersionId)
        {
            return;
        }

        var definition = await _definitionRepository.GetById(version.OrchestrationDefinitionId, cancellationToken);
        var snapshot = await _artifactSnapshotBuilder.Build(version, cancellationToken);
        var payloadJson = _artifactPayloadFactory.CreatePayloadJson(definition, snapshot);

        if (existing is not null)
        {
            var artifact = await _dbContext.Artifacts.FirstAsync(x => x.Id == existing.Id, cancellationToken);
            artifact.OrchestrationDisplayName = definition.Name;
            artifact.VersionLabel = version.VersionLabel;
            artifact.VersionNumber = version.Version.ToString();
            artifact.Payload = payloadJson;
            artifact.Checksum = version.Checksum.Value;
            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        await _artifactPublicationService.PublishDeployment(new OrchestrationVersionDeployedEvent(
            version.Id.ToString(),
            version.OrchestrationDefinitionId.ToString(),
            definition.Name,
            version.VersionLabel,
            version.Version.ToString(),
            payloadJson,
            version.Checksum.Value,
            CreatedBy,
            version.Id.ToString(),
            now), cancellationToken);
    }

    private static Id StableId(string value)
        => new(Ulid.Parse(value));
}
