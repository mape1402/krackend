using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Contracts.Events;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class OrchestrationVersionReviewCommandHandlerTests
{
    [Fact]
    public async Task RequestDeploymentReportsSwitchOptionWithoutGraphConnection()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var target = new StageDefinition { Id = Id.New(), Key = "target", Name = "Target" };
        var trigger = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        var gateId = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false);
        var condition = new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        var option = new SwitchOptionArtifact(Id.New(), "option", condition, target.Id, schema);
        fixture.Version.StageDefinitions = [target]; fixture.Version.TriggerBindings = [trigger];
        fixture.Version.SwitchGates = [new SwitchGateArtifact(gateId, "switch", [option])];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([gateId, target.Id], [], [new(trigger.Id, gateId)]);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains(option.Id.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
    }

    [Fact]
    public async Task RequestDeploymentRejectsUnreachableGraphNodeBeforeFreezingDraft()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var entry = new StageDefinition { Id = Id.New(), Key = "entry", Name = "Entry" };
        var orphan = new StageDefinition { Id = Id.New(), Key = "orphan", Name = "Orphan" };
        var trigger = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        fixture.Version.StageDefinitions = [entry, orphan];
        fixture.Version.TriggerBindings = [trigger];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([entry.Id, orphan.Id], [], [new(trigger.Id, entry.Id)]);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains(orphan.Id.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
        await fixture.VersionRepository.DidNotReceive().Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RequestDeploymentKeepsConvergingPathsBlockedUntilCompatibilityIsValidated()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var a = new StageDefinition { Id = Id.New(), Key = "a", Name = "A" };
        var b = new StageDefinition { Id = Id.New(), Key = "b", Name = "B" };
        var join = new StageDefinition { Id = Id.New(), Key = "join", Name = "Join" };
        var t1 = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        var t2 = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        fixture.Version.StageDefinitions = [a, b, join]; fixture.Version.TriggerBindings = [t1, t2];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([a.Id, b.Id, join.Id], [new(a.Id, join.Id), new(b.Id, join.Id)], [new(t1.Id, a.Id), new(t2.Id, b.Id)])
        {
            Terminals = [new(join.Id, TriggerPathTerminalOutcome.Success)]
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains("compatibility validation", error.Message, StringComparison.Ordinal);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
    }

    [Fact]
    public async Task RequestDeploymentRejectsAnUndeclaredLeafBeforeFreezingDraft()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var stage = new StageDefinition { Id = Id.New(), Key = "stage", Name = "Stage" };
        var next = new StageDefinition { Id = Id.New(), Key = "next", Name = "Next" };
        var trigger = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        fixture.Version.StageDefinitions = [stage, next]; fixture.Version.TriggerBindings = [trigger];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([stage.Id, next.Id], [new(stage.Id, next.Id)], [new(trigger.Id, stage.Id)]);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains(next.Id.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
    }

    [Fact]
    public async Task RequestDeploymentRejectsATerminalWithAnOutgoingEdgeBeforeFreezingDraft()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var stage = new StageDefinition { Id = Id.New(), Key = "stage", Name = "Stage" };
        var next = new StageDefinition { Id = Id.New(), Key = "next", Name = "Next" };
        var trigger = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        fixture.Version.StageDefinitions = [stage, next]; fixture.Version.TriggerBindings = [trigger];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([stage.Id, next.Id], [new(stage.Id, next.Id)], [new(trigger.Id, stage.Id)])
        {
            Terminals = [new(stage.Id, TriggerPathTerminalOutcome.Success)]
        };
        var error = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains("terminal", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
    }

    [Fact]
    public async Task RequestDeploymentRejectsAnExpandedStageEntryCycle()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        var stage = new StageDefinition { Id = Id.New(), Key = "stage", Name = "Stage" };
        var task = new TaskDefinition { Id = Id.New(), Key = "task", Name = "Task", StageDefinitionId = stage.Id };
        stage.TaskDefinitions = [task];
        var trigger = new TriggerBinding { Id = Id.New(), IsEnabled = true, TriggerChannel = null! };
        fixture.Version.StageDefinitions = [stage]; fixture.Version.TriggerBindings = [trigger];
        fixture.Version.TriggerPathGraph = new TriggerPathGraphArtifact([stage.Id, task.Id], [new(task.Id, stage.Id)], [new(trigger.Id, task.Id)]);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(fixture.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), CancellationToken.None));
        Assert.Contains("prerequisites", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
    }

    [Fact]
    public async Task RequestFreezesDraftAndCreatesPendingDeploymentReview()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);

        var reviewId = await fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(
                fixture.Version.Id.ToString(),
                OrchestrationVersionReviewOperation.Deploy,
                "designer"),
            CancellationToken.None);

        var review = Assert.Single(fixture.CreatedReviews);
        Assert.Equal(review.Id.ToString(), reviewId);
        Assert.Equal(OrchestrationVersionReviewApprovalStatus.Pending, review.ApprovalStatus);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Pending, review.ApplicationStatus);
        Assert.Equal(OrchestrationVersionStatus.Draft, review.FromStatus);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, review.PendingStatus);
        Assert.Equal(OrchestrationVersionStatus.Deployed, review.TargetStatus);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, fixture.Version.Status);
        Assert.Equal($"open:{fixture.Version.OrchestrationDefinitionId}", fixture.Version.DraftSlot);
        await fixture.SnapshotBuilder.Received(1).Build(fixture.Version, Arg.Any<CancellationToken>());
        fixture.DslValidationService.Received(1).Validate(fixture.Version);
    }

    [Fact]
    public async Task RequestDeploymentRejectsInvalidSnapshotBeforeCreatingReviewOrFreezingDraft()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        fixture.SnapshotBuilder.Build(fixture.Version, Arg.Any<CancellationToken>())
            .Returns<Task<OrchestrationVersion>>(_ => throw new InvalidOperationException("Stage 'empty' does not have enabled tasks."));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(
                fixture.Version.Id.ToString(),
                OrchestrationVersionReviewOperation.Deploy,
                "designer"),
            CancellationToken.None));

        Assert.Contains("enabled tasks", exception.Message, StringComparison.Ordinal);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.Version.Status);
        Assert.Empty(fixture.CreatedReviews);
        await fixture.VersionRepository.DidNotReceive().Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RequestLifecycleReviewDoesNotRevalidateImmutableDeployedArtifact()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Deployed);

        await fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(
                fixture.Version.Id.ToString(),
                OrchestrationVersionReviewOperation.Deprecate,
                "designer"),
            CancellationToken.None);

        await fixture.SnapshotBuilder.DidNotReceiveWithAnyArgs().Build(default!, default);
        fixture.DslValidationService.DidNotReceiveWithAnyArgs().Validate(default!);
    }

    [Fact]
    public async Task RequestRejectsLifecycleOperationThatDoesNotMatchTheCurrentVersionState()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Deployed);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(
                fixture.Version.Id.ToString(),
                OrchestrationVersionReviewOperation.Archive,
                "designer"),
            CancellationToken.None));

        Assert.Contains("Cannot request", exception.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.CreatedReviews);
        await fixture.VersionRepository.DidNotReceive().Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApproveMarksReviewEligibleWithoutChangingTheFrozenVersion()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var result = await fixture.Approve.Handle(
            new ApproveOrchestrationVersionReviewCommand(review.Id.ToString(), "approver"),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionReviewApprovalStatus.Approved, review.ApprovalStatus);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Pending, review.ApplicationStatus);
        Assert.Equal("approver", review.DecidedBy);
        Assert.Null(fixture.Version.Version);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, fixture.Version.Status);
        await fixture.VersionRepository.DidNotReceive().Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApprovedDeploymentPublishesItsArtifactOnlyWhenManuallyApplied()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Draft);
        await fixture.Request.Handle(
            new RequestOrchestrationVersionReviewCommand(
                fixture.Version.Id.ToString(),
                OrchestrationVersionReviewOperation.Deploy,
                "designer"),
            CancellationToken.None);
        var review = Assert.Single(fixture.CreatedReviews);
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        await fixture.Approve.Handle(
            new ApproveOrchestrationVersionReviewCommand(review.Id.ToString(), "approver"),
            CancellationToken.None);

        Assert.Equal(OrchestrationVersionReviewApprovalStatus.Approved, review.ApprovalStatus);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Pending, review.ApplicationStatus);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, fixture.Version.Status);
        Assert.Null(fixture.Version.Version);
        await fixture.ArtifactPublicationService.DidNotReceive().PublishDeployment(
            Arg.Any<OrchestrationVersionDeployedEvent>(),
            Arg.Any<CancellationToken>());

        var result = await fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(
                review.Id.ToString(),
                "deployer",
                "1.4.0",
                "Autumn release",
                "Adds the delivery branch.",
                "Approved after rehearsal."),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Applied, review.ApplicationStatus);
        Assert.Equal(OrchestrationVersionStatus.Deployed, fixture.Version.Status);
        Assert.Equal("1.4.0", fixture.Version.Version!.Value.ToString());
        Assert.Equal("Autumn release", fixture.Version.VersionLabel);
        await fixture.ArtifactPublicationService.Received(1).PublishDeployment(
            Arg.Is<OrchestrationVersionDeployedEvent>(x =>
                x.VersionNumber == "1.4.0" &&
                x.VersionLabel == "Autumn release" &&
                x.Actor == "deployer"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApprovedDeprecationPublishesACompactLifecycleArtifactWithoutRebuildingTheSnapshot()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeprecation);
        var review = fixture.CreateReview(
            OrchestrationVersionReviewOperation.Deprecate,
            OrchestrationVersionStatus.Deployed,
            OrchestrationVersionStatus.PendingDeprecation,
            OrchestrationVersionStatus.Deprecated);
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        fixture.LifecyclePayloadFactory.CreatePayload(
                Arg.Any<OrchestrationDefinition>(),
                Arg.Any<OrchestrationVersion>(),
                OrchestrationVersionReviewOperation.Deprecate)
            .Returns(new OrchestrationLifecycleArtifactPayload(
                """{"artifactKind":"orchestration-version-lifecycle","operation":"deprecate"}""",
                new Checksum("sha256:lifecycle")));
        OrchestrationVersionDeprecatedEvent? published = null;
        fixture.ArtifactPublicationService
            .PublishDeprecation(Arg.Do<OrchestrationVersionDeprecatedEvent>(evt => published = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var originalChecksum = fixture.Version.Checksum;

        var result = await fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "deployer", string.Empty, string.Empty, string.Empty, string.Empty),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionStatus.Deprecated, fixture.Version.Status);
        Assert.Equal(originalChecksum, fixture.Version.Checksum);
        Assert.NotNull(published);
        Assert.Equal("sha256:lifecycle", published!.Checksum);
        Assert.Contains("orchestration-version-lifecycle", published.ArtifactPayloadJson, StringComparison.Ordinal);
        await fixture.SnapshotBuilder.DidNotReceiveWithAnyArgs().Build(default!, default);
        fixture.PayloadFactory.DidNotReceiveWithAnyArgs().CreatePayloadJson(default!, default!);
        fixture.DslValidationService.DidNotReceiveWithAnyArgs().Validate(default!);
    }

    [Fact]
    public async Task ApprovedArchivePublishesACompactLifecycleArtifactWithoutRebuildingTheSnapshot()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingArchive);
        var review = fixture.CreateReview(
            OrchestrationVersionReviewOperation.Archive,
            OrchestrationVersionStatus.Deprecated,
            OrchestrationVersionStatus.PendingArchive,
            OrchestrationVersionStatus.Archived);
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        fixture.LifecyclePayloadFactory.CreatePayload(
                Arg.Any<OrchestrationDefinition>(),
                Arg.Any<OrchestrationVersion>(),
                OrchestrationVersionReviewOperation.Archive)
            .Returns(new OrchestrationLifecycleArtifactPayload(
                """{"artifactKind":"orchestration-version-lifecycle","operation":"archive"}""",
                new Checksum("sha256:lifecycle-archive")));
        OrchestrationVersionArchivedEvent? published = null;
        fixture.ArtifactPublicationService
            .PublishArchive(Arg.Do<OrchestrationVersionArchivedEvent>(evt => published = evt), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var originalChecksum = fixture.Version.Checksum;

        var result = await fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "archiver", string.Empty, string.Empty, string.Empty, string.Empty),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionStatus.Archived, fixture.Version.Status);
        Assert.Equal(originalChecksum, fixture.Version.Checksum);
        Assert.NotNull(published);
        Assert.Equal("sha256:lifecycle-archive", published!.Checksum);
        Assert.Contains("orchestration-version-lifecycle", published.ArtifactPayloadJson, StringComparison.Ordinal);
        await fixture.SnapshotBuilder.DidNotReceiveWithAnyArgs().Build(default!, default);
        fixture.PayloadFactory.DidNotReceiveWithAnyArgs().CreatePayloadJson(default!, default!);
        fixture.DslValidationService.DidNotReceiveWithAnyArgs().Validate(default!);
    }

    [Fact]
    public async Task RejectRestoresVersionAndRecordsOptionalComment()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeprecation);
        var review = fixture.CreateReview(
            OrchestrationVersionReviewOperation.Deprecate,
            OrchestrationVersionStatus.Deployed,
            OrchestrationVersionStatus.PendingDeprecation,
            OrchestrationVersionStatus.Deprecated);
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var result = await fixture.Reject.Handle(
            new RejectOrchestrationVersionReviewCommand(review.Id.ToString(), "reviewer", "Needs a rollout plan."),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionReviewApprovalStatus.Rejected, review.ApprovalStatus);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Aborted, review.ApplicationStatus);
        Assert.Equal("Needs a rollout plan.", review.RejectionComment);
        Assert.Equal(OrchestrationVersionStatus.Deployed, fixture.Version.Status);
        Assert.Equal("reviewer", fixture.Version.UpdatedBy);
    }

    [Fact]
    public async Task AbortApprovedReviewRestoresVersionWithoutChangingTheApprovalDecision()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingArchive);
        var review = fixture.CreateReview(
            OrchestrationVersionReviewOperation.Archive,
            OrchestrationVersionStatus.Deprecated,
            OrchestrationVersionStatus.PendingArchive,
            OrchestrationVersionStatus.Archived);
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var result = await fixture.Abort.Handle(
            new AbortOrchestrationVersionReviewCommand(review.Id.ToString(), "designer", "Release window closed."),
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal(OrchestrationVersionReviewApprovalStatus.Approved, review.ApprovalStatus);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Aborted, review.ApplicationStatus);
        Assert.Equal("Release window closed.", review.AbortReason);
        Assert.Equal(OrchestrationVersionStatus.Deprecated, fixture.Version.Status);
    }

    [Fact]
    public async Task ApplyRejectsAReviewThatHasNotBeenApproved()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "deployer", "1.0.0", string.Empty, string.Empty, string.Empty),
            CancellationToken.None));

        Assert.Contains("approved", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetAllMapsTheImmutableReviewHistoryForTheRequestedVersion()
    {
        var repository = Substitute.For<IOrchestrationVersionReviewRepository>();
        var versionId = Id.New();
        var newest = new OrchestrationVersionReview
        {
            Id = Id.New(),
            OrchestrationVersionId = versionId,
            Operation = OrchestrationVersionReviewOperation.Deprecate,
            FromStatus = OrchestrationVersionStatus.Deployed,
            PendingStatus = OrchestrationVersionStatus.PendingDeprecation,
            TargetStatus = OrchestrationVersionStatus.Deprecated,
            ExpectedChecksum = "sha256:newest",
            RequestedBy = "designer",
            RequestedOnUtc = DateTime.UtcNow,
            ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved,
            ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Applied,
        };
        var previous = new OrchestrationVersionReview
        {
            Id = Id.New(),
            OrchestrationVersionId = versionId,
            Operation = OrchestrationVersionReviewOperation.Deploy,
            FromStatus = OrchestrationVersionStatus.Draft,
            PendingStatus = OrchestrationVersionStatus.PendingDeployment,
            TargetStatus = OrchestrationVersionStatus.Deployed,
            ExpectedChecksum = "sha256:previous",
            RequestedBy = "designer",
            RequestedOnUtc = DateTime.UtcNow.AddMinutes(-1),
            ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Rejected,
            ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Aborted,
            RejectionComment = "Needs changes.",
        };
        repository.GetAllForVersion(versionId, Arg.Any<CancellationToken>())
            .Returns([newest, previous]);
        var handler = new GetOrchestrationVersionReviewsQueryHandler(repository);

        var results = await handler.Handle(
            new GetOrchestrationVersionReviewsQuery(versionId.ToString()),
            CancellationToken.None);

        Assert.Equal([newest.Id.ToString(), previous.Id.ToString()], results.Select(x => x.Id));
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Applied, results.First().ApplicationStatus);
        Assert.Equal("Needs changes.", results.Last().RejectionComment);
        await repository.Received(1).GetAllForVersion(versionId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAllAcrossVersionsMapsThePagedReviewQueue()
    {
        var repository = Substitute.For<IOrchestrationVersionReviewRepository>();
        var review = new OrchestrationVersionReview
        {
            Id = Id.New(),
            OrchestrationVersionId = Id.New(),
            Operation = OrchestrationVersionReviewOperation.Archive,
            FromStatus = OrchestrationVersionStatus.Deprecated,
            PendingStatus = OrchestrationVersionStatus.PendingArchive,
            TargetStatus = OrchestrationVersionStatus.Archived,
            ExpectedChecksum = "sha256:archive",
            RequestedBy = "designer",
            RequestedOnUtc = DateTime.UtcNow,
        };
        repository.GetAll(Arg.Any<PagedSettings>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<OrchestrationVersionReview>(2, 3, 51, 25, [review]));
        var handler = new GetAllOrchestrationVersionReviewsQueryHandler(repository);

        var result = await handler.Handle(
            new GetAllOrchestrationVersionReviewsQuery(new Krackend.Sagas.Orchestrations.ControlPlane.Application.Design.ApplicationPagedSettings { PageNumber = 2, PageSize = 25 }),
            CancellationToken.None);

        Assert.Equal(2, result.PageNumber);
        Assert.Equal(3, result.TotalPages);
        Assert.Equal(51, result.TotalRows);
        Assert.Equal(review.Id.ToString(), Assert.Single(result.Rows).Id);
        await repository.Received(1).GetAll(
            Arg.Is<PagedSettings>(x => x.PageNumber == 2 && x.PageSize == 25),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void LifecycleArtifactTypeRejectsAnUnknownReviewOperation()
    {
        var method = typeof(ApplyOrchestrationVersionReviewCommandHandler).GetMethod(
            "GetArtifactType",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        var exception = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            method!.Invoke(null, [(OrchestrationVersionReviewOperation)999]));

        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
    }

    [Fact]
    public void RequestLifecycleTransitionRejectsAnUnknownReviewOperation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RequestOrchestrationVersionReviewCommandHandler.ResolveTransition((OrchestrationVersionReviewOperation)999));
    }

    [Fact]
    public void LifecyclePublicationRejectsAnUnknownReviewOperation()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.Deployed);
        var method = typeof(ApplyOrchestrationVersionReviewCommandHandler).GetMethod(
            "Publish",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        var exception = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            method!.Invoke(fixture.Apply,
            [
                (OrchestrationVersionReviewOperation)999,
                new OrchestrationDefinition
                {
                    Id = fixture.Version.OrchestrationDefinitionId,
                    Key = "orders.fulfillment",
                    Name = "Order fulfillment",
                    CreatedBy = "tests"
                },
                fixture.Version,
                "{}",
                new Checksum("sha256:test"),
                "deployer",
                CancellationToken.None
            ]));

        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
    }

    private sealed class Fixture
    {
        public Fixture(OrchestrationVersionStatus status)
        {
            Version = new OrchestrationVersion
            {
                Id = Id.New(),
                OrchestrationDefinitionId = Id.New(),
                Version = status == OrchestrationVersionStatus.Draft || status == OrchestrationVersionStatus.PendingDeployment
                    ? null
                    : new SemanticVersion(1, 0, 0),
                Status = status,
                Checksum = new Checksum("draft:test"),
                CreatedBy = "designer",
            };
            Version.DraftSlot = $"open:{Version.OrchestrationDefinitionId}";

            VersionRepository.GetById(Version.Id, Arg.Any<CancellationToken>()).Returns(Version);
            VersionRepository.Update(Arg.Do<OrchestrationVersion>(updated =>
            {
                Version.Status = updated.Status;
                Version.UpdatedBy = updated.UpdatedBy;
                Version.UpdatedOnUtc = updated.UpdatedOnUtc;
                Version.DraftSlot = updated.DraftSlot;
            }), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            ReviewRepository.Create(Arg.Do<OrchestrationVersionReview>(CreatedReviews.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            ReviewRepository.Update(Arg.Any<OrchestrationVersionReview>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            VersionRepository.Exists(Arg.Any<Id>(), Arg.Any<SemanticVersion>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
            DefinitionRepository.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new OrchestrationDefinition
            {
                Id = Version.OrchestrationDefinitionId,
                Key = "orders_fulfillment",
                Name = "Order fulfillment",
                CreatedBy = "tests",
            }));
            SnapshotBuilder.Build(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(call.ArgAt<OrchestrationVersion>(0)));
            PayloadFactory.CreatePayloadJson(Arg.Any<OrchestrationDefinition>(), Arg.Any<OrchestrationVersion>()).Returns("{}");
            LifecyclePayloadFactory.CreatePayload(
                    Arg.Any<OrchestrationDefinition>(),
                    Arg.Any<OrchestrationVersion>(),
                    Arg.Any<OrchestrationVersionReviewOperation>())
                .Returns(new OrchestrationLifecycleArtifactPayload("{}", new Checksum("sha256:lifecycle")));
            ArtifactPublicationService.PublishDeployment(Arg.Any<OrchestrationVersionDeployedEvent>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            ArtifactRepository.GetLatestForOrchestrationVersion(Arg.Any<Id>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new Artifact { Id = Id.New() }));
            UnitOfWork.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.ArgAt<Func<CancellationToken, Task>>(0)(call.ArgAt<CancellationToken>(1)));

            Request = new RequestOrchestrationVersionReviewCommandHandler(
                VersionRepository,
                ReviewRepository,
                Policy,
                SnapshotBuilder,
                DslValidationService,
                UnitOfWork);
            Approve = new ApproveOrchestrationVersionReviewCommandHandler(ReviewRepository);
            Reject = new RejectOrchestrationVersionReviewCommandHandler(ReviewRepository, VersionRepository, UnitOfWork);
            Abort = new AbortOrchestrationVersionReviewCommandHandler(ReviewRepository, VersionRepository, UnitOfWork);
            Apply = new ApplyOrchestrationVersionReviewCommandHandler(
                ReviewRepository,
                VersionRepository,
                DefinitionRepository,
                Policy,
                SnapshotBuilder,
                PayloadFactory,
                LifecyclePayloadFactory,
                DslValidationService,
                ArtifactPublicationService,
                ArtifactRepository,
                UnitOfWork);
        }

        public OrchestrationVersion Version { get; }
        public IOrchestrationVersionRepository VersionRepository { get; } = Substitute.For<IOrchestrationVersionRepository>();
        public IOrchestrationVersionReviewRepository ReviewRepository { get; } = Substitute.For<IOrchestrationVersionReviewRepository>();
        public IOrchestrationDefinitionRepository DefinitionRepository { get; } = Substitute.For<IOrchestrationDefinitionRepository>();
        public IOrchestrationVersionArtifactSnapshotBuilder SnapshotBuilder { get; } = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        public IOrchestrationArtifactPayloadFactory PayloadFactory { get; } = Substitute.For<IOrchestrationArtifactPayloadFactory>();
        public IOrchestrationLifecycleArtifactPayloadFactory LifecyclePayloadFactory { get; } = Substitute.For<IOrchestrationLifecycleArtifactPayloadFactory>();
        public IOrchestrationArtifactDslValidationService DslValidationService { get; } = Substitute.For<IOrchestrationArtifactDslValidationService>();
        public IArtifactPublicationApplicationService ArtifactPublicationService { get; } = Substitute.For<IArtifactPublicationApplicationService>();
        public IArtifactRepository ArtifactRepository { get; } = Substitute.For<IArtifactRepository>();
        public IControlPlaneUnitOfWork UnitOfWork { get; } = Substitute.For<IControlPlaneUnitOfWork>();
        public IOrchestrationVersionTransitionPolicy Policy { get; } = new OrchestrationVersionTransitionPolicy();
        public List<OrchestrationVersionReview> CreatedReviews { get; } = new();
        public RequestOrchestrationVersionReviewCommandHandler Request { get; }
        public ApproveOrchestrationVersionReviewCommandHandler Approve { get; }
        public RejectOrchestrationVersionReviewCommandHandler Reject { get; }
        public AbortOrchestrationVersionReviewCommandHandler Abort { get; }
        public ApplyOrchestrationVersionReviewCommandHandler Apply { get; }

        public OrchestrationVersionReview CreateReview(
            OrchestrationVersionReviewOperation operation = OrchestrationVersionReviewOperation.Deploy,
            OrchestrationVersionStatus from = OrchestrationVersionStatus.Draft,
            OrchestrationVersionStatus pending = OrchestrationVersionStatus.PendingDeployment,
            OrchestrationVersionStatus target = OrchestrationVersionStatus.Deployed)
            => new()
            {
                Id = Id.New(),
                OrchestrationVersionId = Version.Id,
                Operation = operation,
                FromStatus = from,
                PendingStatus = pending,
                TargetStatus = target,
                ExpectedChecksum = Version.Checksum.Value,
                RequestedBy = "designer",
            };
    }
}
