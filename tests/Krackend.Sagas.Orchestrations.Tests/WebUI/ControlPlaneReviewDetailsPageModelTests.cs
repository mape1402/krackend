using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NSubstitute;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using ReviewDetailsModel = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Reviews.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class ControlPlaneReviewDetailsPageModelTests
{
    [Theory]
    [InlineData("Approve", true)]
    [InlineData("Approve", false)]
    [InlineData("Reject", true)]
    [InlineData("Reject", false)]
    [InlineData("Abort", true)]
    [InlineData("Abort", false)]
    [InlineData("Apply", true)]
    [InlineData("Apply", false)]
    public async Task ReviewFeedbackRequiresAConfirmedSuccessfulMutation(string action, bool succeeded)
    {
        var context = CreateContext();
        context.Page.ApplyInput.Version = "1.4.0";
        context.ReviewService.Approve(Arg.Any<ApproveOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(succeeded));
        context.ReviewService.Reject(Arg.Any<RejectOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(succeeded));
        context.ReviewService.Abort(Arg.Any<AbortOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(succeeded));
        context.ReviewService.Apply(Arg.Any<ApplyOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(succeeded));

        var result = action switch
        {
            "Approve" => await context.Page.OnPostApproveAsync("review-1"),
            "Reject" => await context.Page.OnPostRejectAsync("review-1"),
            "Abort" => await context.Page.OnPostAbortAsync("review-1"),
            _ => await context.Page.OnPostApplyAsync("review-1")
        };

        Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(succeeded ? "success" : null, context.Page.TempData.Peek("OrchestratorMessage.Type"));
        Assert.Equal(succeeded ? "Review updated" : null, context.Page.TempData.Peek("OrchestratorMessage.Title"));
        Assert.Equal(succeeded ? "The lifecycle review was updated." : null, context.Page.TempData.Peek("OrchestratorMessage.Body"));
    }

    [Theory]
    [InlineData("Approve")]
    [InlineData("Reject")]
    [InlineData("Abort")]
    [InlineData("Apply")]
    public async Task ReviewActionsUseTheAuthenticatedHostActor(string action)
    {
        var context = CreateContext();
        context.Page.PageContext = new PageContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "hydra-admin")], "host"))
            }
        };
        context.Page.ApplyInput.Version = "1.4.0";

        var result = action switch
        {
            "Approve" => await context.Page.OnPostApproveAsync("review-1"),
            "Reject" => await context.Page.OnPostRejectAsync("review-1"),
            "Abort" => await context.Page.OnPostAbortAsync("review-1"),
            _ => await context.Page.OnPostApplyAsync("review-1")
        };

        Assert.IsType<RedirectToPageResult>(result);
        switch (action)
        {
            case "Approve":
                await context.ReviewService.Received(1).Approve(Arg.Is<ApproveOrchestrationVersionReviewCommand>(x => x.ApprovedBy == "hydra-admin"), Arg.Any<CancellationToken>());
                break;
            case "Reject":
                await context.ReviewService.Received(1).Reject(Arg.Is<RejectOrchestrationVersionReviewCommand>(x => x.RejectedBy == "hydra-admin"), Arg.Any<CancellationToken>());
                break;
            case "Abort":
                await context.ReviewService.Received(1).Abort(Arg.Is<AbortOrchestrationVersionReviewCommand>(x => x.AbortedBy == "hydra-admin"), Arg.Any<CancellationToken>());
                break;
            default:
                await context.ReviewService.Received(1).Apply(Arg.Is<ApplyOrchestrationVersionReviewCommand>(x => x.AppliedBy == "hydra-admin"), Arg.Any<CancellationToken>());
                break;
        }
    }

    [Fact]
    public async Task InvalidAuthenticatedActorCannotApproveAReview()
    {
        var context = CreateContext();
        context.Page.PageContext = new PageContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "host")) }
        };

        Assert.IsType<PageResult>(await context.Page.OnPostApproveAsync("review-1"));

        await context.ReviewService.DidNotReceive().Approve(Arg.Any<ApproveOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnGetLoadsTheReviewAndItsRoadmapVersion()
    {
        var context = CreateContext();

        var result = await context.Page.OnGetAsync("review-1");

        Assert.IsType<PageResult>(result);
        Assert.Equal("review-1", context.Page.ReviewId);
        Assert.Equal("version-1", context.Page.Review.OrchestrationVersionId);
        Assert.Equal("orchestration-1", context.Page.OrchestrationId);
        Assert.Equal("Sales sale created", context.Page.Orchestration.Name);
        Assert.Equal("sales_sale_created", context.Page.Orchestration.Key);
        Assert.True(context.Page.CanApprove);
        Assert.False(context.Page.CanApply);
        Assert.True(context.Page.CanAbort);
        Assert.NotNull(context.Page.Roadmap.Document);
        Assert.Equal(0, context.Page.Roadmap.TriggerCount);
    }

    [Fact]
    public async Task OnGetLoadsStageTasksSequentiallyForRequestScopedPersistence()
    {
        var context = CreateContext();
        context.StageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>(
            [
                new() { Id = "stage-1", Key = "first", Name = "First", Order = 1, IsEnabled = true },
                new() { Id = "stage-2", Key = "second", Name = "Second", Order = 2, IsEnabled = true }
            ]));
        var activeLoads = 0;
        var maximumConcurrentLoads = 0;
        var concurrencyLock = new object();
        context.TaskService.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns((NSubstitute.Core.CallInfo _) => LoadTasksAsync());

        async Task<IEnumerable<TaskDefinitionModel>> LoadTasksAsync()
        {
            lock (concurrencyLock)
            {
                activeLoads++;
                maximumConcurrentLoads = Math.Max(maximumConcurrentLoads, activeLoads);
            }

            await Task.Delay(10);

            lock (concurrencyLock)
            {
                activeLoads--;
            }

            return
            [
                new TaskDefinitionModel { Id = "task-2", Key = "second", Name = "Second", Order = 2, IsEnabled = true },
                new TaskDefinitionModel { Id = "task-1", Key = "first", Name = "First", Order = 1, IsEnabled = true }
            ];
        }

        var result = await context.Page.OnGetAsync("review-1");

        Assert.IsType<PageResult>(result);
        Assert.Equal(2, context.Page.Roadmap.StageCount);
        Assert.Equal(4, context.Page.Roadmap.TaskCount);
        Assert.Equal(1, maximumConcurrentLoads);
        await context.TaskService.Received(2).GetAll(
            Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReviewActionAvailabilityFollowsApprovalAndApplicationState()
    {
        var context = CreateContext();
        var review = context.Review;

        Assert.False(context.Page.CanApprove);
        Assert.False(context.Page.CanApply);
        Assert.False(context.Page.CanAbort);

        await context.Page.OnGetAsync("review-1");
        Assert.True(context.Page.CanApprove);
        Assert.False(context.Page.CanApply);
        Assert.True(context.Page.CanAbort);

        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved;
        await context.Page.OnGetAsync("review-1");
        Assert.False(context.Page.CanApprove);
        Assert.True(context.Page.CanApply);
        Assert.True(context.Page.CanAbort);

        review.ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Applied;
        await context.Page.OnGetAsync("review-1");
        Assert.False(context.Page.CanApprove);
        Assert.False(context.Page.CanApply);
        Assert.False(context.Page.CanAbort);

        review.ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Pending;
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Rejected;
        await context.Page.OnGetAsync("review-1");
        Assert.False(context.Page.CanApprove);
        Assert.False(context.Page.CanApply);
        Assert.False(context.Page.CanAbort);
    }

    [Fact]
    public async Task OnGetReturnsNotFoundWhenTheReviewDoesNotExist()
    {
        var context = CreateContext();
        context.ReviewService.GetById(Arg.Any<GetOrchestrationVersionReviewByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<OrchestrationVersionReviewModel>(null!));

        var result = await context.Page.OnGetAsync("missing");

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnGetReturnsNotFoundWhenTheRoadmapVersionDoesNotExist()
    {
        var context = CreateContext();
        context.VersionService.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<OrchestrationVersionModel>(null!));

        var result = await context.Page.OnGetAsync("review-1");

        Assert.IsType<NotFoundResult>(result);
        Assert.Equal(string.Empty, context.Page.OrchestrationId);
    }

    [Fact]
    public async Task OnGetUsesFriendlyMessagesWhenReviewLoadingFails()
    {
        var missing = CreateContext();
        missing.ReviewService.GetById(Arg.Any<GetOrchestrationVersionReviewByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OrchestrationVersionReviewModel>(new KeyNotFoundException()));

        var missingResult = await missing.Page.OnGetAsync("review-1");

        var unavailable = CreateContext();
        unavailable.ReviewService.GetById(Arg.Any<GetOrchestrationVersionReviewByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OrchestrationVersionReviewModel>(new InvalidOperationException()));

        var unavailableResult = await unavailable.Page.OnGetAsync("review-1");

        Assert.IsType<NotFoundResult>(missingResult);
        Assert.Equal("The requested lifecycle review no longer exists.", missing.Page.ErrorMessage);
        Assert.IsType<NotFoundResult>(unavailableResult);
        Assert.Equal("The lifecycle review could not be loaded.", unavailable.Page.ErrorMessage);
    }

    [Fact]
    public async Task ApprovePostsTheReviewDecisionAndRedirectsBackToTheReview()
    {
        var context = CreateContext();
        context.Page.ReturnUrl = "/admin/design/orchestrations/orchestration-1";

        var result = await context.Page.OnPostApproveAsync("review-1");

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/Reviews/Details", redirect.PageName);
        Assert.Equal(context.Page.ReturnUrl, redirect.RouteValues!["returnUrl"]);
        await context.ReviewService.Received(1).Approve(
            Arg.Is<ApproveOrchestrationVersionReviewCommand>(x => x.ReviewId == "review-1" && x.ApprovedBy == "web-ui"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RejectPostsTheOptionalCommentAndRedirectsBackToTheReview()
    {
        var context = CreateContext();
        context.Page.RejectionComment = "Needs more rollout evidence.";

        var result = await context.Page.OnPostRejectAsync("review-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.ReviewService.Received(1).Reject(
            Arg.Is<RejectOrchestrationVersionReviewCommand>(x =>
                x.ReviewId == "review-1" &&
                x.RejectedBy == "web-ui" &&
                x.Comment == "Needs more rollout evidence."),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AbortPostsTheOptionalReasonAndRedirectsBackToTheReview()
    {
        var context = CreateContext();
        context.Page.AbortReason = "Superseded by a newer draft.";

        var result = await context.Page.OnPostAbortAsync("review-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.ReviewService.Received(1).Abort(
            Arg.Is<AbortOrchestrationVersionReviewCommand>(x =>
                x.ReviewId == "review-1" &&
                x.AbortedBy == "web-ui" &&
                x.Reason == "Superseded by a newer draft."),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyRejectsAnInvalidSemanticVersionBeforeChangingTheReview()
    {
        var context = CreateContext();
        context.Page.ApplyInput = new ReviewDetailsModel.DeploymentInput { Version = "1.x.0" };

        var result = await context.Page.OnPostApplyAsync("review-1");

        Assert.IsType<PageResult>(result);
        Assert.Equal("Use semantic version format, for example 1.0.0.", context.Page.ModelState[nameof(ReviewDetailsModel.DeploymentInput.Version)]!.Errors.Single().ErrorMessage);
        await context.ReviewService.DidNotReceive().Apply(Arg.Any<ApplyOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyRequiresAVersionWhenDeployingADraft()
    {
        var context = CreateContext();
        context.Page.ApplyInput = new ReviewDetailsModel.DeploymentInput();

        var result = await context.Page.OnPostApplyAsync("review-1");

        Assert.IsType<PageResult>(result);
        Assert.Equal("A version is required to deploy a draft.", context.Page.ModelState[nameof(ReviewDetailsModel.DeploymentInput.Version)]!.Errors.Single().ErrorMessage);
        await context.ReviewService.DidNotReceive().Apply(Arg.Any<ApplyOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyDeploysAnApprovedDraftWithItsReleaseDetails()
    {
        var context = CreateContext();
        context.Page.ApplyInput = new ReviewDetailsModel.DeploymentInput
        {
            Version = "1.4.0",
            VersionLabel = "Autumn release",
            Description = "Adds the delivery branch.",
            Notes = "Approved after a production rehearsal."
        };

        var result = await context.Page.OnPostApplyAsync("review-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.ReviewService.Received(1).Apply(
            Arg.Is<ApplyOrchestrationVersionReviewCommand>(x =>
                x.ReviewId == "review-1" &&
                x.AppliedBy == "web-ui" &&
                x.Version == "1.4.0" &&
                x.VersionLabel == "Autumn release" &&
                x.Description == "Adds the delivery branch." &&
                x.Notes == "Approved after a production rehearsal."),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyDoesNotRequireAVersionForDeprecationOrArchivalActions()
    {
        var context = CreateContext(operation: OrchestrationVersionReviewOperation.Deprecate);
        context.Page.ApplyInput = new ReviewDetailsModel.DeploymentInput();

        var result = await context.Page.OnPostApplyAsync("review-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.ReviewService.Received(1).Apply(
            Arg.Is<ApplyOrchestrationVersionReviewCommand>(x => x.Version == string.Empty),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MutationsKeepInvalidOperationMessagesAndHideUnexpectedFailures()
    {
        var invalid = CreateContext();
        invalid.ReviewService.Approve(Arg.Any<ApproveOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new InvalidOperationException("The review was already decided.")));

        var invalidResult = await invalid.Page.OnPostApproveAsync("review-1");

        var unexpected = CreateContext();
        unexpected.ReviewService.Abort(Arg.Any<AbortOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new Exception("hidden")));

        var unexpectedResult = await unexpected.Page.OnPostAbortAsync("review-1");

        Assert.IsType<PageResult>(invalidResult);
        Assert.Equal("The review was already decided.", invalid.Page.ErrorMessage);
        Assert.IsType<PageResult>(unexpectedResult);
        Assert.Equal("The lifecycle review could not be updated. Review the data and try again.", unexpected.Page.ErrorMessage);
        Assert.Empty(invalid.Page.TempData);
        Assert.Empty(unexpected.Page.TempData);
    }

    [Fact]
    public void ConstructorRejectsMissingServices()
    {
        var reviews = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        var versions = Substitute.For<IOrchestrationVersionApplicationService>();
        var orchestrations = Substitute.For<IOrchestrationApplicationService>();
        var stages = Substitute.For<IStageApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var roadmap = new ReviewRoadmapBuilder();

        Assert.Equal("reviewService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(null!, versions, orchestrations, stages, tasks, triggers, roadmap)).ParamName);
        Assert.Equal("versionService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, null!, orchestrations, stages, tasks, triggers, roadmap)).ParamName);
        Assert.Equal("orchestrationService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, versions, null!, stages, tasks, triggers, roadmap)).ParamName);
        Assert.Equal("stageService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, versions, orchestrations, null!, tasks, triggers, roadmap)).ParamName);
        Assert.Equal("taskService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, versions, orchestrations, stages, null!, triggers, roadmap)).ParamName);
        Assert.Equal("triggerService", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, versions, orchestrations, stages, tasks, null!, roadmap)).ParamName);
        Assert.Equal("roadmapBuilder", Assert.Throws<ArgumentNullException>(() => new ReviewDetailsModel(reviews, versions, orchestrations, stages, tasks, triggers, null!)).ParamName);
    }

    private static TestContext CreateContext(OrchestrationVersionReviewOperation operation = OrchestrationVersionReviewOperation.Deploy)
    {
        var reviewService = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        var versionService = Substitute.For<IOrchestrationVersionApplicationService>();
        var orchestrationService = Substitute.For<IOrchestrationApplicationService>();
        var stageService = Substitute.For<IStageApplicationService>();
        var taskService = Substitute.For<ITaskApplicationService>();
        var triggerService = Substitute.For<ITriggerBindingApplicationService>();
        var review = new OrchestrationVersionReviewModel
        {
            Id = "review-1",
            OrchestrationVersionId = "version-1",
            Operation = operation,
            ApprovalStatus = operation == OrchestrationVersionReviewOperation.Deploy
                ? OrchestrationVersionReviewApprovalStatus.Pending
                : OrchestrationVersionReviewApprovalStatus.Approved,
            ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Pending,
            RequestedBy = "designer",
            RequestedOnUtc = DateTime.UtcNow
        };

        reviewService.GetById(Arg.Any<GetOrchestrationVersionReviewByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(review));
        reviewService.Approve(Arg.Any<ApproveOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        reviewService.Reject(Arg.Any<RejectOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        reviewService.Abort(Arg.Any<AbortOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        reviewService.Apply(Arg.Any<ApplyOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new OrchestrationVersionModel
            {
                Id = "version-1",
                OrchestrationDefinitionId = "orchestration-1",
                Version = "1.3.0",
                Status = OrchestrationVersionStatus.Draft
            }));
        orchestrationService.GetById(Arg.Any<GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new OrchestrationDefinitionModel
            {
                Id = "orchestration-1",
                Key = "sales_sale_created",
                Name = "Sales sale created",
            }));
        stageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>([]));
        taskService.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TaskDefinitionModel>>([]));
        triggerService.GetAll(Arg.Any<GetTriggerBindingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TriggerBindingModel>>([]));

        return new TestContext(new ReviewDetailsModel(reviewService, versionService, orchestrationService,
            stageService, taskService, triggerService, new ReviewRoadmapBuilder()).WithTempData(), reviewService, versionService,
            stageService, taskService, review);
    }

    private sealed record TestContext(
        ReviewDetailsModel Page,
        IOrchestrationVersionReviewApplicationService ReviewService,
        IOrchestrationVersionApplicationService VersionService,
        IStageApplicationService StageService,
        ITaskApplicationService TaskService,
        OrchestrationVersionReviewModel Review);
}
