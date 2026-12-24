using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Contracts.Events;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class ControlPlaneLifecycleCommandHandlerTests
{
    [Fact]
    public async Task LegacyDeploymentCommandCannotBypassAnApprovedReview()
    {
        var fixture = new LifecycleFixture(OrchestrationVersionStatus.Draft);
        OrchestrationVersionDeployedEvent? published = null;
        fixture.PublicationService
            .PublishDeployment(Arg.Do<OrchestrationVersionDeployedEvent>(evt => published = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var handler = new DeployOrchestrationVersionCommandHandler(
            fixture.VersionRepository,
            fixture.DefinitionRepository,
            fixture.TransitionPolicy,
            fixture.SnapshotBuilder,
            fixture.PayloadFactory,
            fixture.DslValidationService,
            fixture.PublicationService);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(
            new DeployOrchestrationVersionCommand(fixture.Version.Id.ToString(), "operator"),
            CancellationToken.None));

        fixture.DslValidationService.DidNotReceiveWithAnyArgs().Validate(default!);
        await fixture.VersionRepository.DidNotReceive().Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
        Assert.Null(published);
    }

    [Fact]
    public async Task LegacyLifecycleCommandsCannotBypassAnApprovedReview()
    {
        var archiveFixture = new LifecycleFixture(OrchestrationVersionStatus.Deprecated);
        OrchestrationVersionArchivedEvent? archived = null;
        archiveFixture.PublicationService
            .PublishArchive(Arg.Do<OrchestrationVersionArchivedEvent>(evt => archived = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var archiveHandler = new ArchiveOrchestrationVersionCommandHandler(
            archiveFixture.VersionRepository,
            archiveFixture.DefinitionRepository,
            archiveFixture.TransitionPolicy,
            archiveFixture.LifecyclePayloadFactory,
            archiveFixture.PublicationService);

        await Assert.ThrowsAsync<InvalidOperationException>(() => archiveHandler.Handle(
            new ArchiveOrchestrationVersionCommand(archiveFixture.Version.Id.ToString(), "archiver"),
            CancellationToken.None));
        Assert.Null(archived);

        var deprecateFixture = new LifecycleFixture(OrchestrationVersionStatus.Deployed);
        OrchestrationVersionDeprecatedEvent? deprecated = null;
        deprecateFixture.PublicationService
            .PublishDeprecation(Arg.Do<OrchestrationVersionDeprecatedEvent>(evt => deprecated = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var deprecateHandler = new DeprecateOrchestrationVersionCommandHandler(
            deprecateFixture.VersionRepository,
            deprecateFixture.DefinitionRepository,
            deprecateFixture.TransitionPolicy,
            deprecateFixture.LifecyclePayloadFactory,
            deprecateFixture.PublicationService);

        await Assert.ThrowsAsync<InvalidOperationException>(() => deprecateHandler.Handle(
            new DeprecateOrchestrationVersionCommand(deprecateFixture.Version.Id.ToString(), "deprecator"),
            CancellationToken.None));
        Assert.Null(deprecated);
    }

    [Fact]
    public async Task LegacyArchiveCommandCannotArchiveDrafts()
    {
        var fixture = new LifecycleFixture(OrchestrationVersionStatus.Draft);
        OrchestrationVersionArchivedEvent? archived = null;
        fixture.SnapshotBuilder
            .Build(fixture.Version, Arg.Any<CancellationToken>())
            .Returns<OrchestrationVersion>(_ => throw new InvalidOperationException("Version is incomplete."));
        fixture.PublicationService
            .PublishArchive(Arg.Do<OrchestrationVersionArchivedEvent>(evt => archived = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var handler = new ArchiveOrchestrationVersionCommandHandler(
            fixture.VersionRepository,
            fixture.DefinitionRepository,
            fixture.TransitionPolicy,
            fixture.LifecyclePayloadFactory,
            fixture.PublicationService);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(
            new ArchiveOrchestrationVersionCommand(fixture.Version.Id.ToString(), "archiver"),
            CancellationToken.None));

        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Null(archived);
        fixture.LifecyclePayloadFactory.DidNotReceiveWithAnyArgs().CreatePayload(default!, default!, default);
    }

    [Fact]
    public async Task UpsertDomainHandlerCreatesUpdatesTrimsAndRejectsDuplicateKeys()
    {
        var repository = Substitute.For<IDomainRepository>();
        Domain? upserted = null;
        repository.Upsert(Arg.Do<Domain>(domain => upserted = domain), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var handler = new UpsertDomainCommandHandler(repository);

        var createdId = await handler.Handle(new UpsertDomainCommand("", " sales ", " Sales ", "  Domain  "), CancellationToken.None);

        Assert.NotNull(upserted);
        Assert.Equal(createdId, upserted.Id.ToString());
        Assert.Equal("sales", upserted.Key);
        Assert.Equal("Sales", upserted.DisplayName);
        Assert.Equal("Domain", upserted.Description);
        Assert.True(upserted.IsActive);
        Assert.Null(upserted.UpdatedOnUtc);

        var current = new Domain
        {
            Id = Id.New(),
            Key = "payments",
            DisplayName = "Payments",
            IsActive = false,
            CreatedOnUtc = DateTime.UtcNow.AddDays(-1)
        };
        repository.GetById(current.Id, Arg.Any<CancellationToken>()).Returns(current);
        repository.GetByKey("payments", Arg.Any<CancellationToken>()).Returns(current);

        var updatedId = await handler.Handle(new UpsertDomainCommand(current.Id.ToString(), " payments ", " Payments Updated ", null!), CancellationToken.None);

        Assert.Equal(current.Id.ToString(), updatedId);
        Assert.False(upserted!.IsActive);
        Assert.Equal("Payments Updated", upserted.DisplayName);
        Assert.NotNull(upserted.UpdatedOnUtc);

        repository.GetByKey("duplicate", Arg.Any<CancellationToken>())
            .Returns(new Domain { Id = Id.New(), Key = "duplicate", DisplayName = "Duplicate", IsActive = true });
        var duplicateError = await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => handler.Handle(
            new UpsertDomainCommand(current.Id.ToString(), "duplicate", "Duplicate", ""),
            CancellationToken.None));
        var failure = Assert.Single(duplicateError.Errors);
        Assert.Equal("Key", failure.PropertyName);
        Assert.Equal("DuplicateKey", failure.ErrorCode);
    }

    [Fact]
    public async Task UpdateDefinitionAndTaskHandlersMutateCurrentModels()
    {
        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "sales.sale.created",
            Name = "Old",
            Domain = "old",
            DomainId = Id.New(),
            OwnerTeam = "old",
            OwnerTeamId = Id.New(),
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests"
        };
        var domain = new Domain { Id = Id.New(), Key = "sales", DisplayName = "Sales", IsActive = true };
        var team = new Team { Id = Id.New(), Key = "team", DisplayName = "Team", IsActive = true };
        var definitionRepository = Substitute.For<IOrchestrationDefinitionRepository>();
        definitionRepository.GetById(definition.Id, Arg.Any<CancellationToken>()).Returns(definition);
        var domainRepository = Substitute.For<IDomainRepository>();
        domainRepository.GetById(domain.Id, Arg.Any<CancellationToken>()).Returns(domain);
        var teamRepository = Substitute.For<ITeamRepository>();
        teamRepository.GetById(team.Id, Arg.Any<CancellationToken>()).Returns(team);
        var definitionHandler = new UpdateOrchestrationDefinitionCommandHandler(definitionRepository, domainRepository, teamRepository);

        Assert.True(await definitionHandler.Handle(
            new UpdateOrchestrationDefinitionCommand(
                definition.Id.ToString(),
                "Sale Created",
                domain.Id.ToString(),
                "Updated",
                team.Id.ToString(),
                ["sales", "sales", "happy-path"],
                "operator"),
            CancellationToken.None));

        Assert.Equal("Sale Created", definition.Name);
        Assert.Equal("Sales", definition.Domain);
        Assert.Equal("Team", definition.OwnerTeam);
        Assert.Equal(["sales", "happy-path"], definition.Tags);
        Assert.Equal("operator", definition.UpdatedBy);
        await definitionRepository.Received(1).Update(definition, Arg.Any<CancellationToken>());

        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = Id.New(),
            Key = "old",
            Name = "Old",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new MessagingTaskConfiguration { Topic = "old" },
            DispatchType = TaskDispatchType.FireAndForget,
            IsEnabled = true
        };
        var groupId = Id.New();
        var condition = new ExecutionCondition { Engine = EngineType.DSL, Configuration = new DslConditionConfiguration { Expression = new Expression("true") } };
        var transformation = new TransformationDefinition { Engine = EngineType.DSL, Configuration = new DslTransformationConfiguration { Dsl = "map" } };
        var taskRepository = Substitute.For<ITaskRepository>();
        taskRepository.GetById(task.Id, Arg.Any<CancellationToken>()).Returns(task);
        var taskHandler = new UpdateTaskDefinitionCommandHandler(taskRepository);

        Assert.True(await taskHandler.Handle(
            new UpdateTaskDefinitionCommand(
                task.Id.ToString(),
                "inventories.reserve",
                "Reserve inventory",
                7,
                "notes",
                TaskKind.Messaging,
                TaskExecutionMode.Parallel,
                groupId.ToString(),
                condition,
                transformation,
                new MessagingTaskConfiguration { Topic = "inventories.reserve" },
                null!,
                null!,
                OnErrorPolicy.StopAndCompensate,
                null!,
                TaskDispatchType.FireAndWaitCallback,
                false),
            CancellationToken.None));

        Assert.Equal("inventories.reserve", task.Key);
        Assert.Equal(7, task.Order);
        Assert.Equal(groupId, task.ParallelGroupId);
        Assert.True(task.HasExecutionCondition);
        Assert.True(task.HasTransformation);
        Assert.False(task.IsEnabled);
        await taskRepository.Received(1).Update(task, Arg.Any<CancellationToken>());

        var reorderedGroupId = Id.New();
        var reorderHandler = new ReorderTaskDefinitionCommandHandler(taskRepository);
        Assert.True(await reorderHandler.Handle(
            new ReorderTaskDefinitionCommand(
                task.Id.ToString(),
                2,
                TaskExecutionMode.Parallel,
                reorderedGroupId.ToString()),
            CancellationToken.None));
        Assert.Equal(2, task.Order);
        Assert.Equal(TaskExecutionMode.Parallel, task.ExecutionMode);
        Assert.Equal(reorderedGroupId, task.ParallelGroupId);

        Assert.True(await reorderHandler.Handle(
            new ReorderTaskDefinitionCommand(task.Id.ToString(), 0, TaskExecutionMode.Sequential, string.Empty),
            CancellationToken.None));
        Assert.Equal(0, task.Order);
        Assert.Equal(TaskExecutionMode.Sequential, task.ExecutionMode);
        Assert.Null(task.ParallelGroupId);
        await taskRepository.Received(3).Update(task, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ReorderTaskDefinitionHandlerRequiresRepository()
        => Assert.Throws<ArgumentNullException>(() => new ReorderTaskDefinitionCommandHandler(null!));

    [Fact]
    public async Task ReorderStageDefinitionHandlerChangesOnlyOrder()
    {
        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = Id.New(),
            Key = "legacy-key",
            Name = "Legacy stage",
            Order = 4
        };
        var repository = Substitute.For<IStageRepository>();
        repository.GetById(stage.Id, Arg.Any<CancellationToken>()).Returns(stage);
        var handler = new ReorderStageDefinitionCommandHandler(repository);

        Assert.True(await handler.Handle(
            new ReorderStageDefinitionCommand(stage.Id.ToString(), 1),
            CancellationToken.None));

        Assert.Equal(1, stage.Order);
        Assert.Equal("legacy-key", stage.Key);
        await repository.Received(1).Update(stage, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ReorderStageDefinitionHandlerRequiresRepository()
        => Assert.Throws<ArgumentNullException>(() => new ReorderStageDefinitionCommandHandler(null!));

    [Fact]
    public async Task OrchestrationVersionEditGuardAllowsDraftAndRejectsNonDraft()
    {
        var version = Version(OrchestrationVersionStatus.Draft);
        var stage = new StageDefinition { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "stage", Name = "Stage", Order = 1 };
        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "task",
            Name = "Task",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new MessagingTaskConfiguration { Topic = "topic" },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true
        };
        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "trigger",
            TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel { Topic = "events", Version = new SemanticVersion(1, 0, 0) },
            IsEnabled = true
        };
        var variable = new VariableDefinition { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "tenant" };
        var group = new ParallelGroupDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Name = "group", JoinPolicy = ParallelJoinPolicy.WaitAll };
        var branchFromTask = new BranchRuleDefinition
        {
            Id = Id.New(),
            FromType = ElementType.Task,
            FromId = task.Id,
            NavigateToType = ElementType.Stage,
            NavigateToId = stage.Id,
            Condition = Condition()
        };
        var branchFromStage = new BranchRuleDefinition
        {
            Id = Id.New(),
            FromType = ElementType.Stage,
            FromId = stage.Id,
            NavigateToType = ElementType.Task,
            NavigateToId = task.Id,
            Condition = Condition()
        };
        var versionRepository = Substitute.For<IOrchestrationVersionRepository>();
        versionRepository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        var stageRepository = Substitute.For<IStageRepository>();
        stageRepository.GetById(stage.Id, Arg.Any<CancellationToken>()).Returns(stage);
        var taskRepository = Substitute.For<ITaskRepository>();
        taskRepository.GetById(task.Id, Arg.Any<CancellationToken>()).Returns(task);
        var triggerRepository = Substitute.For<ITriggerBindingRepository>();
        triggerRepository.GetById(trigger.Id, Arg.Any<CancellationToken>()).Returns(trigger);
        var variableRepository = Substitute.For<IVariableDefinitionRepository>();
        variableRepository.GetById(variable.Id, Arg.Any<CancellationToken>()).Returns(variable);
        var parallelGroupRepository = Substitute.For<IParallelGroupRepository>();
        parallelGroupRepository.GetById(group.Id, Arg.Any<CancellationToken>()).Returns(group);
        var branchRuleRepository = Substitute.For<IBranchRuleRepository>();
        branchRuleRepository.GetById(branchFromTask.Id, Arg.Any<CancellationToken>()).Returns(branchFromTask);
        branchRuleRepository.GetById(branchFromStage.Id, Arg.Any<CancellationToken>()).Returns(branchFromStage);
        var guard = new OrchestrationVersionEditGuard(
            versionRepository,
            stageRepository,
            taskRepository,
            triggerRepository,
            variableRepository,
            parallelGroupRepository,
            branchRuleRepository);

        await guard.EnsureVersionIsDraft(version.Id.ToString());
        await guard.EnsureStageVersionIsDraft(stage.Id.ToString());
        await guard.EnsureTaskVersionIsDraft(task.Id.ToString());
        await guard.EnsureTriggerVersionIsDraft(trigger.Id.ToString());
        await guard.EnsureVariableVersionIsDraft(variable.Id.ToString());
        await guard.EnsureParallelGroupVersionIsDraft(group.Id.ToString());
        await guard.EnsureBranchRuleVersionIsDraft(branchFromTask.Id.ToString());
        await guard.EnsureBranchRuleVersionIsDraft(branchFromStage.Id.ToString());

        version.Status = OrchestrationVersionStatus.Deployed;
        await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureVersionIsDraft(version.Id.ToString()));
    }

    private static OrchestrationVersion Version(OrchestrationVersionStatus status)
        => new()
        {
            Id = Id.New(),
            OrchestrationDefinitionId = Id.New(),
            Version = new SemanticVersion(1, 0, 0),
            Status = status,
            VersionLabel = "1.0.0",
            Checksum = new Checksum("checksum"),
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
        };

    private static ExecutionCondition Condition()
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression("true") },
        };

    private sealed class LifecycleFixture
    {
        public LifecycleFixture(OrchestrationVersionStatus status)
        {
            Version = Version(status);
            Definition = new OrchestrationDefinition
            {
                Id = Version.OrchestrationDefinitionId,
                Key = "sales.sale.created",
                Name = "Sale Created",
                Domain = "sales",
                DomainId = Id.New(),
                IsActive = true,
                CreatedOnUtc = DateTime.UtcNow,
                CreatedBy = "tests"
            };
            VersionRepository.GetById(Version.Id, Arg.Any<CancellationToken>()).Returns(Version);
            DefinitionRepository.GetById(Definition.Id, Arg.Any<CancellationToken>()).Returns(Definition);
            SnapshotBuilder.Build(Version, Arg.Any<CancellationToken>()).Returns(Version);
            PayloadFactory.CreatePayloadJson(Definition, Version).Returns("""{"artifact":true}""");
            LifecyclePayloadFactory.CreatePayload(Arg.Any<OrchestrationDefinition>(), Arg.Any<OrchestrationVersion>(), Arg.Any<OrchestrationVersionReviewOperation>())
                .Returns(new OrchestrationLifecycleArtifactPayload("{}", new Checksum("sha256:lifecycle")));
            VersionRepository.Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        }

        public OrchestrationVersion Version { get; }
        public OrchestrationDefinition Definition { get; }
        public IOrchestrationVersionRepository VersionRepository { get; } = Substitute.For<IOrchestrationVersionRepository>();
        public IOrchestrationDefinitionRepository DefinitionRepository { get; } = Substitute.For<IOrchestrationDefinitionRepository>();
        public IOrchestrationVersionTransitionPolicy TransitionPolicy { get; } = new OrchestrationVersionTransitionPolicy();
        public IOrchestrationVersionArtifactSnapshotBuilder SnapshotBuilder { get; } = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        public IOrchestrationArtifactPayloadFactory PayloadFactory { get; } = Substitute.For<IOrchestrationArtifactPayloadFactory>();
        public IOrchestrationLifecycleArtifactPayloadFactory LifecyclePayloadFactory { get; } = Substitute.For<IOrchestrationLifecycleArtifactPayloadFactory>();
        public IOrchestrationArtifactDslValidationService DslValidationService { get; } = Substitute.For<IOrchestrationArtifactDslValidationService>();
        public IArtifactPublicationApplicationService PublicationService { get; } = Substitute.For<IArtifactPublicationApplicationService>();
    }
}
