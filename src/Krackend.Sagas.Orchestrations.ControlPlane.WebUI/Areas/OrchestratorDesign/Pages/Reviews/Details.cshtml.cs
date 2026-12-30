using Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Reviews;

/// <summary>Displays and applies an independent orchestration lifecycle review.</summary>
[ServiceFilter(typeof(DesignActionAuthorizationFilter))]
public sealed class DetailsModel : PageModel
{
    [TempData(Key = ReviewOperationNotice.TempDataKey)]
    public string ReviewDiagnostics { get; set; }

    [BindProperty(SupportsGet = true)]
    public string ReturnUrl { get; set; } = string.Empty;
    private string Actor => User.GetOrchestratorActor();
    private readonly IOrchestrationVersionReviewApplicationService _reviewService;
    private readonly IOrchestrationVersionApplicationService _versionService;
    private readonly IOrchestrationApplicationService _orchestrationService;
    private readonly IStageApplicationService _stageService;
    private readonly ITaskApplicationService _taskService;
    private readonly ITriggerBindingApplicationService _triggerService;
    private readonly ReviewRoadmapBuilder _roadmapBuilder;
    private readonly ICompensationPlanRepository _compensationPlans;
    private readonly IOrchestrationArtifactPayloadFactory _artifactPayloads;
    private readonly ArtifactRoadmapSetBuilder _roadmapSets;
    private readonly KrackendAuthorizationService _authorization;
    private readonly KrackendPermissionCatalog _permissions = new();
    private bool _mayApprove = true;
    private bool _mayReject = true;
    private bool _mayDeploy = true;
    private bool _mayRetire = true;

    public DetailsModel(
        IOrchestrationVersionReviewApplicationService reviewService,
        IOrchestrationVersionApplicationService versionService,
        IOrchestrationApplicationService orchestrationService,
        IStageApplicationService stageService,
        ITaskApplicationService taskService,
        ITriggerBindingApplicationService triggerService,
        ReviewRoadmapBuilder roadmapBuilder,
        ICompensationPlanRepository compensationPlans = null,
        IOrchestrationArtifactPayloadFactory artifactPayloads = null,
        ArtifactRoadmapSetBuilder roadmapSets = null,
        KrackendAuthorizationService authorization = null)
    {
        _reviewService = reviewService ?? throw new ArgumentNullException(nameof(reviewService));
        _versionService = versionService ?? throw new ArgumentNullException(nameof(versionService));
        _orchestrationService = orchestrationService ?? throw new ArgumentNullException(nameof(orchestrationService));
        _stageService = stageService ?? throw new ArgumentNullException(nameof(stageService));
        _taskService = taskService ?? throw new ArgumentNullException(nameof(taskService));
        _triggerService = triggerService ?? throw new ArgumentNullException(nameof(triggerService));
        _roadmapBuilder = roadmapBuilder ?? throw new ArgumentNullException(nameof(roadmapBuilder));
        _compensationPlans = compensationPlans;
        _artifactPayloads = artifactPayloads;
        _roadmapSets = roadmapSets;
        _authorization = authorization;
    }

    [BindProperty(SupportsGet = true)]
    public string ReviewId { get; set; } = string.Empty;

    public OrchestrationVersionReviewModel Review { get; private set; }

    public OrchestrationVersionModel Version { get; private set; }

    public OrchestrationDefinitionModel Orchestration { get; private set; }

    public OrchestrationRoadmap Roadmap { get; private set; }

    public OrchestrationRoadmapSet Roadmaps { get; private set; }

    public string OrchestrationId { get; private set; } = string.Empty;

    public string ErrorMessage { get; private set; } = string.Empty;

    [BindProperty]
    public DeploymentInput ApplyInput { get; set; } = new();

    [BindProperty]
    public string RejectionComment { get; set; } = string.Empty;

    [BindProperty]
    public string AbortReason { get; set; } = string.Empty;

    [BindProperty]
    public bool ReturnToCatalog { get; set; }

    public bool CanApprove => Review?.ApprovalStatus == OrchestrationVersionReviewApprovalStatus.Pending
        && Review.ApplicationStatus == OrchestrationVersionReviewApplicationStatus.Pending && _mayApprove;

    /// <summary>Gets whether the current user can reject this pending review.</summary>
    public bool CanReject => Review?.ApprovalStatus == OrchestrationVersionReviewApprovalStatus.Pending
        && Review.ApplicationStatus == OrchestrationVersionReviewApplicationStatus.Pending && _mayReject;

    public bool CanApply => Review?.ApprovalStatus == OrchestrationVersionReviewApprovalStatus.Approved
        && Review.ApplicationStatus == OrchestrationVersionReviewApplicationStatus.Pending && _mayDeploy;

    public bool CanAbort => Review?.ApplicationStatus == OrchestrationVersionReviewApplicationStatus.Pending
        && Review.ApprovalStatus != OrchestrationVersionReviewApprovalStatus.Rejected && _mayRetire;

    public async Task<IActionResult> OnGetAsync(string reviewId, CancellationToken cancellationToken = default)
    {
        if (!await MayAsync("view", cancellationToken)) return StatusCode(403);
        ReviewId = reviewId ?? string.Empty;
        await LoadAsync(cancellationToken);
        if (Review is not null && _authorization is not null)
        {
            _mayApprove = await MayAsync("approve", cancellationToken);
            _mayReject = await MayAsync("reject", cancellationToken);
            _mayDeploy = await MayAsync("deploy", cancellationToken);
            _mayRetire = await MayAsync("retire", cancellationToken);
        }
        return Review is null || Version is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostApproveAsync(string reviewId, CancellationToken cancellationToken = default)
        => !await MayAsync("approve", cancellationToken) ? StatusCode(403) : await ExecuteAsync(
            reviewId,
            token => _reviewService.Approve(new ApproveOrchestrationVersionReviewCommand(reviewId, Actor), token),
            cancellationToken);

    public async Task<IActionResult> OnPostRejectAsync(string reviewId, CancellationToken cancellationToken = default)
        => !await MayAsync("reject", cancellationToken) ? StatusCode(403) : await ExecuteAsync(
            reviewId,
            token => _reviewService.Reject(new RejectOrchestrationVersionReviewCommand(reviewId, Actor, RejectionComment ?? string.Empty), token),
            cancellationToken);

    public async Task<IActionResult> OnPostAbortAsync(string reviewId, CancellationToken cancellationToken = default)
        => !await MayAsync("retire", cancellationToken) ? StatusCode(403) : await ExecuteAsync(
            reviewId,
            token => _reviewService.Abort(new AbortOrchestrationVersionReviewCommand(reviewId, Actor, AbortReason ?? string.Empty), token),
            cancellationToken);

    public async Task<IActionResult> OnPostApplyAsync(string reviewId, CancellationToken cancellationToken = default)
    {
        if (!await MayAsync("deploy", cancellationToken)) return StatusCode(403);
        ReviewDiagnostics = null;
        ModelState.Clear();
        if (!string.IsNullOrWhiteSpace(ApplyInput.Version) &&
            !System.Text.RegularExpressions.Regex.IsMatch(ApplyInput.Version, @"^\d+\.\d+\.\d+$"))
        {
            ModelState.AddModelError(nameof(ApplyInput.Version), "Use semantic version format, for example 1.0.0.");
        }

        await LoadAsync(cancellationToken);
        if (Review?.Operation == OrchestrationVersionReviewOperation.Deploy && string.IsNullOrWhiteSpace(ApplyInput.Version))
        {
            ModelState.AddModelError(nameof(ApplyInput.Version), "A version is required to deploy a draft.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        return await ExecuteAsync(
            reviewId,
            async token =>
            {
                var outcome = await new ReviewOperationClient(_reviewService).Apply(new ApplyOrchestrationVersionReviewCommand(
                reviewId,
                Actor,
                ApplyInput.Version ?? string.Empty,
                ApplyInput.VersionLabel ?? string.Empty,
                ApplyInput.Description ?? string.Empty,
                ApplyInput.Notes ?? string.Empty), token);
                ReviewDiagnostics = ReviewOperationNotice.Encode(reviewId, outcome,
                    Review?.Operation == OrchestrationVersionReviewOperation.Deploy, applied: true, toCatalog: ReturnToCatalog);
                return outcome.Value;
            },
            cancellationToken);
    }

    private async ValueTask<bool> MayAsync(string action, CancellationToken cancellationToken)
        => _authorization is null || await _authorization.CanAsync(
            new KrackendAuthorizationRequest(User, _permissions.ForAction(action)), cancellationToken);

    private async Task<IActionResult> ExecuteAsync(
        string reviewId,
        Func<CancellationToken, Task<bool>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await operation(cancellationToken);
            return ReturnToCatalog
                ? RedirectToPage("/Reviews/Index", new { area = "OrchestratorDesign" })
                : RedirectToPage("/Reviews/Details", new { area = "OrchestratorDesign", reviewId, returnUrl = ReturnUrl });
        }
        catch (Exception exception)
        {
            ReviewId = reviewId;
            ErrorMessage = exception is InvalidOperationException && !string.IsNullOrWhiteSpace(exception.Message)
                ? exception.Message
                : "The lifecycle review could not be updated. Review the data and try again.";
            await LoadAsync(cancellationToken);
            return Page();
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            Review = await _reviewService.GetById(new GetOrchestrationVersionReviewByIdQuery(ReviewId), cancellationToken);
            if (Review is null)
            {
                return;
            }

            Version = await _versionService.GetById(
                new GetOrchestrationVersionByIdQuery(Review.OrchestrationVersionId),
                cancellationToken);
            OrchestrationId = Version?.OrchestrationDefinitionId ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(OrchestrationId))
            {
                Orchestration = await _orchestrationService.GetById(
                    new GetOrchestrationDefinitionByIdQuery(OrchestrationId),
                    cancellationToken);
            }

            if (Version is not null)
            {
                var stages = (await _stageService.GetAll(new GetStageDefinitionsQuery(Version.Id), cancellationToken))
                    .OrderBy(stage => stage.Order)
                    .ToArray();
                // The page services share the request-scoped EF DbContext. Load each stage's
                // tasks in sequence so the read model never starts concurrent operations on
                // that context (the runtime execution pipeline is not involved here).
                var tasksByStage = new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>(StringComparer.Ordinal);
                foreach (var stage in stages)
                {
                    tasksByStage[stage.Id] = (await _taskService.GetAll(
                        new GetTaskDefinitionsQuery(stage.Id), cancellationToken))
                        .OrderBy(task => task.Order)
                        .ToArray();
                }
                var triggers = (await _triggerService.GetAll(new GetTriggerBindingsQuery(Version.Id), cancellationToken)).ToArray();
                Roadmap = _roadmapBuilder.Build(Version.Version, Orchestration?.Name ?? "Lifecycle review",
                    triggers, stages, tasksByStage);
                if (_compensationPlans is not null && _artifactPayloads is not null && _roadmapSets is not null)
                {
                    var plan = await _compensationPlans.GetByVersionId(
                        new Krackend.Sagas.Orchestrations.Abstractions.Primitives.Id(Ulid.Parse(Version.Id)),
                        cancellationToken);
                    Roadmaps = _roadmapSets.Build(
                        Roadmap,
                        _artifactPayloads.CreateCompensationPlanArtifact(plan),
                        Version.Version,
                        Orchestration?.Name ?? "Lifecycle review");
                    Roadmap = Roadmaps.Forward;
                }
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = exception is KeyNotFoundException
                ? "The requested lifecycle review no longer exists."
                : "The lifecycle review could not be loaded.";
        }
    }

    public sealed class DeploymentInput
    {
        [MaxLength(64)]
        public string Version { get; set; } = string.Empty;

        [MaxLength(128)]
        public string VersionLabel { get; set; } = string.Empty;

        [MaxLength(2000)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(2000)]
        public string Notes { get; set; } = string.Empty;
    }
}
