using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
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

/// <summary>Qualifies orchestration review lifecycle guards and immutable candidate application.</summary>
public sealed class OrchestrationVersionReviewCommandHandlerTests
{
    /// <summary>A duplicate deployment version identifies the field without changing the approved candidate.</summary>
    [Fact]
    public async Task DuplicateDeploymentVersionIsAFieldFailureBeforeMutation()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        fixture.Version.VersionLabel = "Original label";
        fixture.VersionRepository.Exists(Arg.Any<Id>(), Arg.Any<SemanticVersion>(), Arg.Any<CancellationToken>()).Returns(true);

        var error = await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "actor", "1.4.0", "Changed", "Changed", "Changed"), default));

        Assert.Equal("Version", Assert.Single(error.Errors).PropertyName);
        Assert.Null(fixture.Version.Version);
        Assert.Equal("Original label", fixture.Version.VersionLabel);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, fixture.Version.Status);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Pending, review.ApplicationStatus);
        await fixture.UnitOfWork.DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!, default);
        await fixture.ArtifactPublicationService.DidNotReceiveWithAnyArgs().PublishDeployment(default!, default);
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

    /// <summary>Malformed or unrepresentable versions fail before duplicate lookup or candidate mutation.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("1.x.0")]
    [InlineData("2147483648.0.0")]
    public async Task InvalidDeploymentVersionIsAFieldFailureBeforeLookup(string version)
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var error = await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "actor", version, "Captured", "Captured", "Captured"), default));

        var field = Assert.Single(error.Errors);
        Assert.Equal("Version", field.PropertyName);
        Assert.Equal("SemanticVersion", field.ErrorCode);
        Assert.Null(fixture.Version.Version);
        await fixture.VersionRepository.DidNotReceiveWithAnyArgs().Exists(default, default, default);
        await fixture.UnitOfWork.DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!, default);
    }

    /// <summary>Repository failures and cancellation retain their identity instead of becoming duplicate input.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeploymentVersionLookupPreservesTechnicalFailure(bool cancelled)
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        Exception failure = cancelled ? new OperationCanceledException() : new InvalidOperationException("Version already exists.");
        fixture.VersionRepository.Exists(Arg.Any<Id>(), Arg.Any<SemanticVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(failure));

        var observed = await Assert.ThrowsAnyAsync<Exception>(() => fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "actor", "1.4.0", "", "", ""), default));

        Assert.Same(failure, observed);
        Assert.Null(fixture.Version.Version);
        await fixture.UnitOfWork.DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!, default);
    }

    /// <summary>Malformed input cannot bypass an approved candidate's checksum boundary.</summary>
    [Fact]
    public async Task DeploymentVersionValidationPreservesApprovedSnapshotBoundary()
    {
        var fixture = new Fixture(OrchestrationVersionStatus.PendingDeployment);
        var review = fixture.CreateReview();
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        review.ExpectedChecksum = "other-snapshot";
        fixture.ReviewRepository.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Apply.Handle(
            new ApplyOrchestrationVersionReviewCommand(review.Id.ToString(), "actor", "malformed", "", "", ""), default));

        Assert.Contains("snapshot", error.Message);
        await fixture.VersionRepository.DidNotReceiveWithAnyArgs().Exists(default, default, default);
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
