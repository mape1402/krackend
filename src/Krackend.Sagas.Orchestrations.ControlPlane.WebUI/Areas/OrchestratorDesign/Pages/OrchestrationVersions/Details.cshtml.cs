using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Options;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Infrastructure;
using Krackend.Sagas.Orchestrations.SchemaRegistry;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions;

/// <summary>
/// Represents roadmap management for one orchestration version.
/// </summary>
public sealed class DetailsModel : PageModel
{
    [BindProperty] public string ReturnUrl { get; set; }
    public async Task<IActionResult> OnGetRoadmapElementAsync(string elementType, string elementId, string versionId,
        [FromServices] RoadmapElementPackageService service, CancellationToken cancellationToken)
    {
        try { return new JsonResult(new { package = await service.CopyAsync(elementType, elementId, versionId, cancellationToken) }); }
        catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or System.Text.Json.JsonException)
        { return BadRequest(new { message = error.Message }); }
    }

    public async Task<IActionResult> OnPostPasteRoadmapElementAsync([FromBody] RoadmapElementPasteRequest request,
        [FromServices] RoadmapElementPackageService service, CancellationToken cancellationToken)
    {
        if (request is null || request.ElementType is not ("stage" or "trigger")) return BadRequest(new { message = "Only stages or triggers can be pasted here." });
        try { return new JsonResult(new { id = await service.PasteAsync(request.Package, request.ElementType, request.VersionId, null, cancellationToken) }); }
        catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or FluentValidation.ValidationException or System.Text.Json.JsonException)
        { return BadRequest(new { message = error.Message }); }
    }

    public IActionResult OnGetButterMorphContext(string context,
        [FromServices] Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph.IOrchestrationButterMorphDesignerContextParser parser)
    {
        var stable = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph.OrchestrationButterMorphContextCompatibility.Resolve(context, parser);
        return stable is null ? BadRequest() : new JsonResult(new { context = stable });
    }

    private readonly IOrchestrationApplicationService _orchestrationService;
    private readonly IOrchestrationVersionApplicationService _versionService;
    private readonly IOrchestrationVersionReviewApplicationService _reviewService;
    private readonly IStageApplicationService _stageService;
    private readonly ITaskApplicationService _taskService;
    private readonly ITriggerBindingApplicationService _triggerBindingService;
    private readonly ISchemaContractCatalog _schemaContractCatalog;
    private readonly string _defaultSchemaRegistryProviderKey;
    private readonly ICompensationPlanRepository _compensationPlanRepository;

    public DetailsModel(
        IOrchestrationApplicationService orchestrationService,
        IOrchestrationVersionApplicationService versionService,
        IOrchestrationVersionReviewApplicationService reviewService,
        IStageApplicationService stageService,
        ITaskApplicationService taskService,
        ITriggerBindingApplicationService triggerBindingService,
        ISchemaContractCatalog schemaContractCatalog,
        IOptions<OrchestratorDesignWebUIOptions> uiOptions,
        ICompensationPlanRepository compensationPlanRepository = null)
    {
        _orchestrationService = orchestrationService ?? throw new ArgumentNullException(nameof(orchestrationService));
        _versionService = versionService ?? throw new ArgumentNullException(nameof(versionService));
        _reviewService = reviewService ?? throw new ArgumentNullException(nameof(reviewService));
        _stageService = stageService ?? throw new ArgumentNullException(nameof(stageService));
        _taskService = taskService ?? throw new ArgumentNullException(nameof(taskService));
        _triggerBindingService = triggerBindingService ?? throw new ArgumentNullException(nameof(triggerBindingService));
        _schemaContractCatalog = schemaContractCatalog ?? throw new ArgumentNullException(nameof(schemaContractCatalog));
        _defaultSchemaRegistryProviderKey = NormalizeProviderKey(uiOptions?.Value?.DefaultSchemaRegistryProviderKey);
        _compensationPlanRepository = compensationPlanRepository;
    }

    [BindProperty(SupportsGet = true)]
    public string OrchestrationId { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string VersionId { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string DesignView { get; set; } = "forward";

    public OrchestrationDefinitionModel Orchestration { get; private set; }

    public OrchestrationVersionModel SelectedVersion { get; private set; }

    public bool CanEdit => SelectedVersion?.Status == OrchestrationVersionStatus.Draft;

    /// <summary>Updates the instance lifetime policy of an editable roadmap.</summary>
    public async Task<IActionResult> OnPostInstanceDurationsAsync(
        string orchestrationId, string versionId, int? maxInstanceDurationSeconds,
        int? idleDurationSeconds, CancellationToken cancellationToken = default)
    {
        if ((ModelState.TryGetValue(nameof(maxInstanceDurationSeconds), out var maxState) && maxState.Errors.Count != 0) ||
            (ModelState.TryGetValue(nameof(idleDurationSeconds), out var idleState) && idleState.Errors.Count != 0))
            return BadRequest("Duration values must be valid whole numbers of seconds.");
        var current = await _versionService.GetById(new GetOrchestrationVersionByIdQuery(versionId), cancellationToken);
        if (current is null || !string.Equals(current.OrchestrationDefinitionId, orchestrationId, StringComparison.Ordinal))
            return NotFound();
        if (current.Status != OrchestrationVersionStatus.Draft)
            return BadRequest("Only a draft version can be edited.");
        if (maxInstanceDurationSeconds is < 0 || idleDurationSeconds is <= 0)
            return BadRequest("Maximum lifetime must be non-negative and idle duration must be positive.");

        await _versionService.Update(new UpdateOrchestrationVersionCommand(
            versionId, current.VersionLabel, current.Description, current.Checksum, current.Notes, "web-ui")
        {
            UpdateInstanceDurations = true,
            MaxInstanceDurationSeconds = maxInstanceDurationSeconds,
            IdleDurationSeconds = idleDurationSeconds
        }, cancellationToken);
        return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
    }

    public IReadOnlyCollection<StageDefinitionModel> Stages { get; private set; } = Array.Empty<StageDefinitionModel>();

    public IReadOnlyCollection<TriggerBindingModel> TriggerBindings { get; private set; } = Array.Empty<TriggerBindingModel>();

    public IReadOnlyDictionary<string, int> StageTaskCounts { get; private set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    public IReadOnlyCollection<TaskDefinitionModel> ForwardTasks { get; private set; } = Array.Empty<TaskDefinitionModel>();

    public CompensationPlanDefinition CompensationPlan { get; private set; }

    [BindProperty]
    public CreateStageInput NewStage { get; set; } = new();

    [BindProperty]
    public UpsertTriggerInput TriggerInput { get; set; } = new();

    public IEnumerable<SelectListItem> TriggerTypes =>
        new[] { TriggerType.Event }.Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public IEnumerable<SelectListItem> CompensationTaskKinds =>
        new[] { TaskKind.Messaging }.Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public IEnumerable<SelectListItem> CompensationDispatchTypes =>
        new[] { TaskDispatchType.FireAndForget }.Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public IEnumerable<SelectListItem> CompensationOnErrorPolicies =>
        new[] { OnErrorPolicy.Stop, OnErrorPolicy.Continue }.Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public static string ConditionExpression(ExecutionCondition condition)
        => (condition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty;

    public IEnumerable<SelectListItem> RetryStrategyTypes => new[] { RetryStrategyType.Fixed }.Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public IEnumerable<SelectListItem> TimeoutBehaviors => Enum.GetValues<TimeoutBehavior>().Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public IEnumerable<SelectListItem> TimeoutActions => Enum.GetValues<OrchestrationActionOnTimeout>().Select(x => new SelectListItem(x.ToString(), x.ToString()));

    public string ErrorMessage { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(string orchestrationId, string versionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orchestrationId) || string.IsNullOrWhiteSpace(versionId))
        {
            return RedirectToPage("/Orchestrations/Index", new { area = "OrchestratorDesign" });
        }

        OrchestrationId = orchestrationId;
        VersionId = versionId;

        await LoadDataAsync(cancellationToken);
        if (Orchestration is null || SelectedVersion is null)
        {
            return NotFound();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostTransitionVersionAsync(string orchestrationId, string versionId, string action, CancellationToken cancellationToken = default)
    {
        const string actor = "web-ui";
        ModelState.Clear();

        try
        {
            var current = await _versionService.GetById(
                new GetOrchestrationVersionByIdQuery(versionId),
                cancellationToken);
            if (current is null || !string.Equals(current.OrchestrationDefinitionId, orchestrationId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The selected orchestration version does not belong to this orchestration.");
            }

            switch (action)
            {
                case "RequestDeployment":
                case "RequestDeprecation":
                case "RequestArchive":
                    var reviewId = await _reviewService.Request(
                        new RequestOrchestrationVersionReviewCommand(versionId, ToReviewOperation(action), actor),
                        cancellationToken);
                    return RedirectToPage("/Reviews/Details", new { area = "OrchestratorDesign", reviewId, returnUrl = ReturnUrl });
                case "OpenReview":
                    var pendingReview = await _reviewService.GetPending(
                        new GetPendingOrchestrationVersionReviewQuery(versionId), cancellationToken);
                    if (pendingReview is not null)
                    {
                        return RedirectToPage("/Reviews/Details", new { area = "OrchestratorDesign", reviewId = pendingReview.Id, returnUrl = ReturnUrl });
                    }

                    throw new InvalidOperationException("This version does not have a review awaiting application.");
                case "Abandon":
                    await _versionService.Abandon(new AbandonOrchestrationVersionCommand(versionId, actor), cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException("The requested lifecycle action is not supported.");
            }

            return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
        }
        catch (Exception ex)
        {
            OrchestrationId = orchestrationId;
            VersionId = versionId;
            ErrorMessage = ToFriendlyErrorMessage(ex);
            await LoadDataAsync(cancellationToken);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostUpsertStageAsync(string orchestrationId, string versionId, CancellationToken cancellationToken = default)
    {
        ModelState.Clear();
        ValidateInputModel(NewStage, nameof(NewStage));

        if (!ModelState.IsValid)
        {
            OrchestrationId = orchestrationId;
            VersionId = versionId;
            await LoadDataAsync(cancellationToken);
            return Page();
        }

        if (!string.IsNullOrWhiteSpace(NewStage.StageId))
        {
            var current = await _stageService.GetById(new GetStageDefinitionByIdQuery(NewStage.StageId), cancellationToken);
            if (current is null)
            {
                return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
            }

            await _stageService.Update(
                new UpdateStageDefinitionCommand(
                    current.Id,
                    string.IsNullOrWhiteSpace(NewStage.Key) ? current.Key : NewStage.Key.Trim(),
                    string.IsNullOrWhiteSpace(NewStage.Name) ? current.Name : NewStage.Name.Trim(),
                    NewStage.Description ?? string.Empty,
                    current.Order,
                    current.ExecutionCondition,
                    NewStage.HasExecutionCondition),
                cancellationToken);

            return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
        }

        var currentStages = (await _stageService.GetAll(new GetStageDefinitionsQuery(versionId), cancellationToken)).ToArray();

        await _stageService.Create(
            new CreateStageDefinitionCommand(
                versionId,
                NewStage.Key,
                NewStage.Name,
                NewStage.Description ?? string.Empty,
                currentStages.Length,
                null),
            cancellationToken);

        return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
    }

    public async Task<IActionResult> OnGetStageForEditAsync(string stageId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stageId))
        {
            return BadRequest();
        }

        var stage = await _stageService.GetById(new GetStageDefinitionByIdQuery(stageId), cancellationToken);
        if (stage is null)
        {
            return NotFound();
        }

        return new JsonResult(new
        {
            stageId = stage.Id,
            key = stage.Key,
            name = stage.Name,
            description = stage.Description ?? string.Empty,
            hasExecutionCondition = stage.HasExecutionCondition,
        });
    }

    /// <summary>
    /// Searches schema contracts available to trigger configuration.
    /// </summary>
    public async Task<IActionResult> OnGetSchemaContractsAsync(
        string contractKind = "",
        string term = "",
        int take = 25,
        CancellationToken cancellationToken = default)
    {
        var items = await _schemaContractCatalog.SearchAsync(
            new SchemaContractCatalogSearchRequest
            {
                ProviderKey = _defaultSchemaRegistryProviderKey,
                ContractKind = ParseEnum(contractKind, SchemaContractKind.Event),
                SearchText = term ?? string.Empty,
                Take = take
            },
            cancellationToken);

        return new JsonResult(items.Select(item => new
        {
            providerKey = item.ProviderKey,
            contractId = item.ContractId,
            contractKey = item.ContractKey,
            contractVersion = item.ContractVersion,
            contractKind = item.ContractKind.ToString(),
            contentHash = item.ContentHash,
            displayName = string.IsNullOrWhiteSpace(item.DisplayName)
                ? $"{item.ContractKey} v{item.ContractVersion}"
                : item.DisplayName
        }));
    }

    public async Task<IActionResult> OnPostDeleteStageAsync(string orchestrationId, string versionId, string stageId, CancellationToken cancellationToken = default)
    {
        await _stageService.Delete(new DeleteStageDefinitionCommand(stageId), cancellationToken);
        return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
    }

    /// <summary>
    /// Sets enabled state of one stage from roadmap card toggle.
    /// </summary>
    public async Task<IActionResult> OnPostSetStageEnabledAsync([FromBody] SetStageEnabledRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.StageId))
        {
            return BadRequest();
        }

        var updated = request.IsEnabled
            ? await _stageService.Enable(new EnableStageDefinitionCommand(request.StageId), cancellationToken)
            : await _stageService.Disable(new DisableStageDefinitionCommand(request.StageId), cancellationToken);

        return new JsonResult(new { success = updated });
    }

    public async Task<IActionResult> OnPostUpsertTriggerAsync(string orchestrationId, string versionId, CancellationToken cancellationToken = default)
    {
        ModelState.Clear();

        TriggerBindingModel existingTrigger = null;
        if (!string.IsNullOrWhiteSpace(TriggerInput.TriggerId))
        {
            existingTrigger = await _triggerBindingService.GetById(new GetTriggerBindingByIdQuery(TriggerInput.TriggerId), cancellationToken);
            if (existingTrigger is null)
            {
                return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
            }
        }

        ValidateInputModel(TriggerInput, nameof(TriggerInput));

        ValidateTriggerInput();
        if (!ModelState.IsValid)
        {
            OrchestrationId = orchestrationId;
            VersionId = versionId;
            await LoadDataAsync(cancellationToken);
            return Page();
        }

        var key = TriggerInput.Key.Trim();
        var triggerType = ResolveTriggerType(ParseEnum(TriggerInput.TriggerType, TriggerType.Event));
        var triggerChannel = BuildTriggerChannel(triggerType, TriggerInput, orchestrationId, _defaultSchemaRegistryProviderKey);
        var description = TriggerInput.Description ?? string.Empty;
        var compensation = BuildTriggerCompensationDefinition(
            TriggerInput,
            orchestrationId,
            _defaultSchemaRegistryProviderKey,
            existingTrigger?.CompensationDefinition);

        if (existingTrigger is not null)
        {
            await _triggerBindingService.Update(
                new UpdateTriggerBindingCommand(
                    existingTrigger.Id,
                    key,
                    triggerType,
                    triggerChannel,
                    existingTrigger.IsEnabled,
                    description,
                    compensation),
                cancellationToken);

            return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
        }

        await _triggerBindingService.Create(
            new CreateTriggerBindingCommand(
                versionId,
                key,
                triggerType,
                triggerChannel,
                true,
                description,
                compensation),
            cancellationToken);

        return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
    }

    public async Task<IActionResult> OnPostDeleteTriggerAsync(string orchestrationId, string versionId, string triggerId, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(triggerId))
        {
            await _triggerBindingService.Delete(new DeleteTriggerBindingCommand(triggerId), cancellationToken);
        }

        return RedirectToPage("/OrchestrationVersions/Details", new { area = "OrchestratorDesign", orchestrationId, versionId });
    }

    /// <summary>
    /// Sets enabled state of one trigger from board card toggle.
    /// </summary>
    public async Task<IActionResult> OnPostSetTriggerEnabledAsync([FromBody] SetTriggerEnabledRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.TriggerId))
        {
            return BadRequest();
        }

        var updated = request.IsEnabled
            ? await _triggerBindingService.Enable(new EnableTriggerBindingCommand(request.TriggerId), cancellationToken)
            : await _triggerBindingService.Disable(new DisableTriggerBindingCommand(request.TriggerId), cancellationToken);

        return new JsonResult(new { success = updated });
    }

    public async Task<IActionResult> OnGetTriggerForEditAsync(string triggerId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(triggerId))
        {
            return BadRequest();
        }

        var trigger = await _triggerBindingService.GetById(new GetTriggerBindingByIdQuery(triggerId), cancellationToken);
        if (trigger is null)
        {
            return NotFound();
        }

        return new JsonResult(BuildTriggerEditPayload(trigger));
    }

    /// <summary>
    /// Reorders stages using drag and drop sequence.
    /// </summary>
    public async Task<IActionResult> OnPostReorderStagesAsync([FromBody] ReorderStagesRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.VersionId) || request.StageIds is null || request.StageIds.Count == 0)
        {
            return BadRequest();
        }

        var stages = (await _stageService.GetAll(new GetStageDefinitionsQuery(request.VersionId), cancellationToken))
            .ToDictionary(x => x.Id, StringComparer.Ordinal);

        var ordered = request.StageIds.Where(stages.ContainsKey).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var stage = stages[ordered[index]];

            await _stageService.Update(
                new UpdateStageDefinitionCommand(
                    stage.Id,
                    stage.Key,
                    stage.Name,
                    stage.Description,
                    index,
                    stage.ExecutionCondition,
                    stage.HasExecutionCondition),
                cancellationToken);
        }

        return new JsonResult(new { success = true });
    }

    public async Task<IActionResult> OnPostCreateCompensationStageAsync(
        string orchestrationId,
        string versionId,
        string key,
        string name,
        string description,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var normalizedKey = (key ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey) ||
            plan.StageDefinitions.Any(stage => string.Equals(stage.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest("Capture a unique compensation stage key.");
        }

        plan.StageDefinitions.Add(new CompensationStageDefinition
        {
            Id = Id.New(),
            CompensationPlanId = plan.Id,
            Key = normalizedKey,
            Name = string.IsNullOrWhiteSpace(name) ? normalizedKey : name.Trim(),
            Description = (description ?? string.Empty).Trim(),
            Order = plan.StageDefinitions.Count,
            IsEnabled = true
        });
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostUpdateCompensationStageAsync(
        string orchestrationId,
        string versionId,
        string stageId,
        string key,
        string name,
        string description,
        int order,
        bool isEnabled,
        bool hasExecutionCondition,
        string conditionExpression,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(stageId);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == id)
            ?? throw new KeyNotFoundException("The compensation stage was not found.");
        var normalizedKey = (key ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey) || plan.StageDefinitions.Any(candidate =>
                candidate.Id != id && string.Equals(candidate.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest("Capture a unique compensation stage key.");
        }

        stage.Key = normalizedKey;
        stage.Name = string.IsNullOrWhiteSpace(name) ? normalizedKey : name.Trim();
        stage.Description = (description ?? string.Empty).Trim();
        stage.Order = Math.Max(0, order);
        stage.IsEnabled = isEnabled;
        stage.HasExecutionCondition = hasExecutionCondition;
        stage.ExecutionCondition = hasExecutionCondition ? BuildExecutionCondition(conditionExpression) : null;
        NormalizeCompensationStageOrder(plan);
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationStageAsync(
        string orchestrationId,
        string versionId,
        string stageId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(stageId);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == id)
            ?? throw new KeyNotFoundException("The compensation stage was not found.");
        var taskIds = stage.TaskDefinitions.Select(task => task.Id).ToHashSet();
        plan.Relations.RemoveAll(relation => taskIds.Contains(relation.CompensationTaskId));
        foreach (var candidate in plan.StageDefinitions)
        {
            candidate.BranchRules.RemoveAll(rule =>
                rule.NavigateToType == ElementType.Stage && rule.NavigateToId == stage.Id);
        }
        plan.StageDefinitions.Remove(stage);
        NormalizeCompensationStageOrder(plan);
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostCreateCompensationTaskAsync(
        string orchestrationId,
        string versionId,
        string stageId,
        string key,
        string name,
        string topic,
        string messagingVersion,
        string executionMode,
        string parallelGroupId,
        string onErrorPolicy,
        bool isEnabled,
        bool hasExecutionCondition,
        string conditionExpression,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == ParseId(stageId))
            ?? throw new KeyNotFoundException("The compensation stage was not found.");
        var normalizedKey = (key ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey) || string.IsNullOrWhiteSpace(topic) ||
            stage.TaskDefinitions.Any(task => string.Equals(task.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest("Capture a unique task key and a messaging destination.");
        }

        var selectedGroupId = ParseOptionalId(parallelGroupId);
        if (selectedGroupId.HasValue && stage.ParallelGroups.All(group => group.Id != selectedGroupId.Value))
        {
            return BadRequest("Select a parallel group that belongs to this compensation stage.");
        }

        stage.TaskDefinitions.Add(new CompensationTaskDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stage.Id,
            Key = normalizedKey,
            Name = string.IsNullOrWhiteSpace(name) ? normalizedKey : name.Trim(),
            Order = stage.TaskDefinitions.Count,
            Kind = TaskKind.Messaging,
            ExecutionMode = selectedGroupId.HasValue ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential,
            ParallelGroupId = selectedGroupId,
            HasExecutionCondition = hasExecutionCondition,
            ExecutionCondition = hasExecutionCondition ? BuildExecutionCondition(conditionExpression) : null,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = topic.Trim(),
                Version = ParseSemanticVersion(messagingVersion, new SemanticVersion(1, 0, 0))
            },
            OnErrorPolicy = Enum.TryParse<OnErrorPolicy>(onErrorPolicy, true, out var errorPolicy)
                ? errorPolicy
                : OnErrorPolicy.Stop,
            DispatchType = TaskDispatchType.FireAndForget,
            IsEnabled = isEnabled
        });
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostUpdateCompensationTaskAsync(
        string orchestrationId,
        string versionId,
        string taskId,
        string key,
        string name,
        string topic,
        string messagingVersion,
        int order,
        string executionMode,
        string parallelGroupId,
        string onErrorPolicy,
        bool isEnabled,
        bool hasExecutionCondition,
        string conditionExpression,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(taskId);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.TaskDefinitions.Any(task => task.Id == id))
            ?? throw new KeyNotFoundException("The compensation task was not found.");
        var task = stage.TaskDefinitions.Single(candidate => candidate.Id == id);
        var normalizedKey = (key ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey) || string.IsNullOrWhiteSpace(topic) || stage.TaskDefinitions.Any(candidate =>
                candidate.Id != id && string.Equals(candidate.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest("Capture a unique task key and a messaging destination.");
        }

        task.Key = normalizedKey;
        task.Name = string.IsNullOrWhiteSpace(name) ? normalizedKey : name.Trim();
        task.Order = Math.Max(0, order);
        var selectedGroupId = ParseOptionalId(parallelGroupId);
        if (selectedGroupId.HasValue && stage.ParallelGroups.All(group => group.Id != selectedGroupId.Value))
        {
            return BadRequest("Select a parallel group that belongs to this compensation stage.");
        }
        task.ExecutionMode = selectedGroupId.HasValue ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential;
        task.ParallelGroupId = selectedGroupId;
        task.HasExecutionCondition = hasExecutionCondition;
        task.ExecutionCondition = hasExecutionCondition ? BuildExecutionCondition(conditionExpression) : null;
        task.OnErrorPolicy = Enum.TryParse<OnErrorPolicy>(onErrorPolicy, true, out var errorPolicy)
            ? errorPolicy
            : OnErrorPolicy.Stop;
        task.IsEnabled = isEnabled;
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = topic.Trim(),
            Version = ParseSemanticVersion(messagingVersion, new SemanticVersion(1, 0, 0))
        };
        NormalizeCompensationTaskOrder(stage);
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationTaskAsync(
        string orchestrationId,
        string versionId,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(taskId);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.TaskDefinitions.Any(task => task.Id == id))
            ?? throw new KeyNotFoundException("The compensation task was not found.");
        stage.TaskDefinitions.RemoveAll(task => task.Id == id);
        stage.BranchRules.RemoveAll(rule => rule.FromType == ElementType.Task && rule.FromId == id);
        plan.Relations.RemoveAll(relation => relation.CompensationTaskId == id);
        NormalizeCompensationTaskOrder(stage);
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostCreateCompensationParallelGroupAsync(
        string orchestrationId,
        string versionId,
        string stageId,
        string name,
        int? maxParallelAgents,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == ParseId(stageId))
            ?? throw new KeyNotFoundException("The compensation stage was not found.");
        if (maxParallelAgents is <= 0)
        {
            return BadRequest("The parallelism ceiling must be greater than zero when specified.");
        }

        stage.ParallelGroups.Add(new CompensationParallelGroupDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stage.Id,
            Name = string.IsNullOrWhiteSpace(name) ? $"Parallel group {stage.ParallelGroups.Count + 1}" : name.Trim(),
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = maxParallelAgents
        });
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationParallelGroupAsync(
        string orchestrationId,
        string versionId,
        string groupId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(groupId);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.ParallelGroups.Any(group => group.Id == id))
            ?? throw new KeyNotFoundException("The compensation parallel group was not found.");
        foreach (var task in stage.TaskDefinitions.Where(task => task.ParallelGroupId == id))
        {
            task.ParallelGroupId = null;
            task.ExecutionMode = TaskExecutionMode.Sequential;
        }
        stage.ParallelGroups.RemoveAll(group => group.Id == id);
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostCreateCompensationBranchAsync(
        string orchestrationId,
        string versionId,
        string stageId,
        string fromType,
        string fromId,
        string navigateToStageId,
        string conditionExpression,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var stage = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == ParseId(stageId))
            ?? throw new KeyNotFoundException("The compensation stage was not found.");
        var sourceType = Enum.TryParse<ElementType>(fromType, true, out var parsedType) ? parsedType : ElementType.Stage;
        if (sourceType is not (ElementType.Stage or ElementType.Task))
        {
            return BadRequest("A compensation branch must start at a stage or task.");
        }
        var sourceId = ParseId(fromId);
        if (sourceType == ElementType.Stage && sourceId != stage.Id ||
            sourceType == ElementType.Task && stage.TaskDefinitions.All(task => task.Id != sourceId))
        {
            return BadRequest("The branch source does not belong to this compensation stage.");
        }
        var targetId = ParseId(navigateToStageId);
        var target = plan.StageDefinitions.SingleOrDefault(candidate => candidate.Id == targetId);
        if (target is null || target.Order <= stage.Order)
        {
            return BadRequest("A compensation branch must target a later stage.");
        }

        stage.BranchRules.Add(new CompensationBranchRuleDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stage.Id,
            FromType = sourceType,
            FromId = sourceId,
            Condition = BuildExecutionCondition(conditionExpression),
            NavigateToType = ElementType.Stage,
            NavigateToId = target.Id
        });
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationBranchAsync(
        string orchestrationId,
        string versionId,
        string branchId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var id = ParseId(branchId);
        if (plan.StageDefinitions.Sum(stage => stage.BranchRules.RemoveAll(rule => rule.Id == id)) == 0)
        {
            return NotFound();
        }
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostAddCompensationRelationAsync(
        string orchestrationId,
        string versionId,
        string compensationTaskId,
        string forwardElementType,
        string forwardElementId,
        string activationPolicy,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        var taskId = ParseId(compensationTaskId);
        if (!plan.StageDefinitions.SelectMany(stage => stage.TaskDefinitions).Any(task => task.Id == taskId))
        {
            return NotFound();
        }

        var sourceType = Enum.TryParse<ForwardElementType>(forwardElementType, true, out var parsedSourceType)
            ? parsedSourceType
            : throw new InvalidOperationException("Select a valid forward element type.");
        var sourceId = ParseId(forwardElementId);
        if (!plan.Relations.Any(relation => relation.CompensationTaskId == taskId &&
                                           relation.ForwardElementType == sourceType &&
                                           relation.ForwardElementId == sourceId))
        {
            plan.Relations.Add(new CompensationRelation
            {
                Id = Id.New(),
                CompensationPlanId = plan.Id,
                CompensationTaskId = taskId,
                ForwardElementType = sourceType,
                ForwardElementId = sourceId,
                ActivationPolicy = Enum.TryParse<CompensationActivationPolicy>(activationPolicy, true, out var policy)
                    ? policy
                    : CompensationActivationPolicy.AnyCompleted
            });
            HarmonizeActivationPolicy(plan, taskId);
            await _compensationPlanRepository.Upsert(plan, cancellationToken);
        }
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationRelationAsync(
        string orchestrationId,
        string versionId,
        string relationId,
        CancellationToken cancellationToken = default)
    {
        var plan = await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        plan.Relations.RemoveAll(relation => relation.Id == ParseId(relationId));
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public async Task<IActionResult> OnPostDeleteCompensationPlanAsync(
        string orchestrationId,
        string versionId,
        CancellationToken cancellationToken = default)
    {
        await GetEditableCompensationPlanAsync(orchestrationId, versionId, cancellationToken);
        await _compensationPlanRepository.DeleteByVersionId(ParseId(versionId), cancellationToken);
        return CompensationRedirect(orchestrationId, versionId);
    }

    public IEnumerable<string> GetAllowedActions(OrchestrationVersionStatus status)
    {
        return status switch
        {
            OrchestrationVersionStatus.Draft => new[] { "RequestDeployment", "Abandon" },
            OrchestrationVersionStatus.PendingDeployment or OrchestrationVersionStatus.PendingDeprecation or OrchestrationVersionStatus.PendingArchive => new[] { "OpenReview" },
            OrchestrationVersionStatus.Deployed => new[] { "RequestDeprecation" },
            OrchestrationVersionStatus.Deprecated => new[] { "RequestArchive" },
            _ => Array.Empty<string>()
        };
    }

    private static OrchestrationVersionReviewOperation ToReviewOperation(string action)
        => action switch
        {
            "RequestDeployment" => OrchestrationVersionReviewOperation.Deploy,
            "RequestDeprecation" => OrchestrationVersionReviewOperation.Deprecate,
            "RequestArchive" => OrchestrationVersionReviewOperation.Archive,
            _ => throw new InvalidOperationException("The requested lifecycle action is not supported.")
        };

    private async Task<CompensationPlanDefinition> GetEditableCompensationPlanAsync(
        string orchestrationId,
        string versionId,
        CancellationToken cancellationToken)
    {
        if (_compensationPlanRepository is null)
        {
            throw new InvalidOperationException("Compensation graph storage is not configured.");
        }

        var version = await _versionService.GetById(
            new GetOrchestrationVersionByIdQuery(versionId),
            cancellationToken);
        if (version is null || !string.Equals(version.OrchestrationDefinitionId, orchestrationId, StringComparison.Ordinal))
        {
            throw new KeyNotFoundException("The orchestration version was not found.");
        }
        if (version.Status != OrchestrationVersionStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft version can change its compensation graph.");
        }

        return await _compensationPlanRepository.GetByVersionId(ParseId(versionId), cancellationToken)
            ?? new CompensationPlanDefinition
            {
                Id = Id.New(),
                OrchestrationVersionId = ParseId(versionId)
            };
    }

    private IActionResult CompensationRedirect(string orchestrationId, string versionId)
        => RedirectToPage(
            "/OrchestrationVersions/Details",
            pageHandler: null,
            new { area = "OrchestratorDesign", orchestrationId, versionId, designView = "compensation" },
            "compensation-designer");

    private static void NormalizeCompensationStageOrder(CompensationPlanDefinition plan)
    {
        var ordered = plan.StageDefinitions.OrderBy(stage => stage.Order).ThenBy(stage => stage.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        for (var index = 0; index < ordered.Length; index++) ordered[index].Order = index;
        plan.StageDefinitions = ordered.ToList();
    }

    private static void NormalizeCompensationTaskOrder(CompensationStageDefinition stage)
    {
        var ordered = stage.TaskDefinitions.OrderBy(task => task.Order).ThenBy(task => task.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        for (var index = 0; index < ordered.Length; index++) ordered[index].Order = index;
        stage.TaskDefinitions = ordered.ToList();
    }

    private static void HarmonizeActivationPolicy(CompensationPlanDefinition plan, Id taskId)
    {
        var relations = plan.Relations.Where(relation => relation.CompensationTaskId == taskId).ToArray();
        if (relations.Length == 0) return;
        var policy = relations[^1].ActivationPolicy;
        foreach (var relation in relations) relation.ActivationPolicy = policy;
    }

    private static Id? ParseOptionalId(string value)
        => string.IsNullOrWhiteSpace(value) ? null : ParseId(value);

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            Orchestration = await _orchestrationService.GetById(new GetOrchestrationDefinitionByIdQuery(OrchestrationId), cancellationToken);
            if (Orchestration is null)
            {
                return;
            }

            SelectedVersion = await _versionService.GetById(new GetOrchestrationVersionByIdQuery(VersionId), cancellationToken);
            if (SelectedVersion is null)
            {
                return;
            }

            Stages = (await _stageService.GetAll(new GetStageDefinitionsQuery(SelectedVersion.Id), cancellationToken))
                .OrderBy(x => x.Order)
                .ToArray();

            var stageTaskCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var forwardTasks = new List<TaskDefinitionModel>();
            foreach (var stage in Stages)
            {
                var tasks = (await _taskService.GetAll(new GetTaskDefinitionsQuery(stage.Id), cancellationToken)).ToArray();
                stageTaskCounts[stage.Id] = tasks.Length;
                forwardTasks.AddRange(tasks);
            }

            StageTaskCounts = stageTaskCounts;
            ForwardTasks = forwardTasks;

            TriggerBindings = (await _triggerBindingService.GetAll(new GetTriggerBindingsQuery(SelectedVersion.Id), cancellationToken))
                .ToArray();

            CompensationPlan = _compensationPlanRepository is null
                ? null
                : await _compensationPlanRepository.GetByVersionId(ParseId(SelectedVersion.Id), cancellationToken);

        }
        catch (Exception ex)
        {
            ErrorMessage = ToFriendlyErrorMessage(ex);
        }
    }

    private static string ToFriendlyErrorMessage(Exception exception)
        => exception switch
        {
            OrchestrationArtifactDslValidationException dslException =>
                $"The version cannot be published because the DSL configuration at '{dslException.Path}' is not valid. Review that transformation, validation, or condition and try again.",
            InvalidOperationException invalidOperation when !string.IsNullOrWhiteSpace(invalidOperation.Message) =>
                invalidOperation.Message,
            _ => "The operation could not be completed. Review the captured data and try again."
        };

    private async Task NormalizeStageOrderAsync(string versionId, CancellationToken cancellationToken)
    {
        var stages = (await _stageService.GetAll(new GetStageDefinitionsQuery(versionId), cancellationToken))
            .OrderBy(x => x.Order)
            .ToArray();

        for (var index = 0; index < stages.Length; index++)
        {
            var stage = stages[index];
            if (stage.Order == index)
            {
                continue;
            }

            await _stageService.Update(
                new UpdateStageDefinitionCommand(
                    stage.Id,
                    stage.Key,
                    stage.Name,
                    stage.Description,
                    index,
                    stage.ExecutionCondition,
                    stage.HasExecutionCondition),
                cancellationToken);
        }
    }

    private void ValidateTriggerInput()
    {
        if (string.IsNullOrWhiteSpace(TriggerInput.EventTopic))
        {
            ModelState.AddModelError(nameof(TriggerInput.EventTopic), "Capture the event topic.");
        }

        if (TriggerInput.HasEventValidation && string.IsNullOrWhiteSpace(TriggerInput.EventValidationDsl))
        {
            ModelState.AddModelError(nameof(TriggerInput.EventValidationDsl), "Capture the event validation DSL.");
        }

        if (TriggerInput.HasCompensation && string.IsNullOrWhiteSpace(TriggerInput.CompensationMessagingTopic))
        {
            ModelState.AddModelError(nameof(TriggerInput.CompensationMessagingTopic), "Capture the compensation topic.");
        }

        if (TriggerInput.HasCompensation && TriggerInput.HasCompensationRetryPolicy)
        {
            ValidateRetryPolicy(
                nameof(TriggerInput.CompensationRetryMaxRetries),
                TriggerInput.CompensationRetryMaxRetries,
                nameof(TriggerInput.CompensationRetryDelaySeconds),
                TriggerInput.CompensationRetryDelaySeconds,
                nameof(TriggerInput.CompensationRetryableErrorCodes),
                TriggerInput.CompensationRetryableErrorCodes);
        }

        if (TriggerInput.HasCompensation && TriggerInput.HasCompensationTimeoutPolicy)
        {
            ValidateTimeoutPolicy(
                nameof(TriggerInput.CompensationTimeoutSeconds),
                TriggerInput.CompensationTimeoutSeconds,
                TriggerInput.CompensationTimeoutBehavior,
                nameof(TriggerInput.CompensationTimeoutWaitSeconds),
                TriggerInput.CompensationTimeoutWaitSeconds,
                nameof(TriggerInput.CompensationTimeoutReconcileRetries),
                TriggerInput.CompensationTimeoutReconcileRetries,
                nameof(TriggerInput.CompensationTimeoutReconcileDelaySeconds),
                TriggerInput.CompensationTimeoutReconcileDelaySeconds,
                nameof(TriggerInput.CompensationTimeoutReconcileRetryableErrorCodes),
                TriggerInput.CompensationTimeoutReconcileRetryableErrorCodes);
        }

        if (!string.IsNullOrWhiteSpace(TriggerInput.EventSchemaRegistryProviderId) &&
            !Ulid.TryParse(TriggerInput.EventSchemaRegistryProviderId, out _))
        {
            ModelState.AddModelError(nameof(TriggerInput.EventSchemaRegistryProviderId), "Capture a valid schema registry provider id.");
        }

        if (!string.IsNullOrWhiteSpace(TriggerInput.CompensationSchemaRegistryProviderId) &&
            !Ulid.TryParse(TriggerInput.CompensationSchemaRegistryProviderId, out _))
        {
            ModelState.AddModelError(nameof(TriggerInput.CompensationSchemaRegistryProviderId), "Capture a valid schema registry provider id.");
        }
    }

    private void ValidateInputModel<TInput>(TInput input, string modelName)
        where TInput : class
    {
        var validationResults = new List<ValidationResult>();
        var validationContext = new ValidationContext(input);
        Validator.TryValidateObject(input, validationContext, validationResults, validateAllProperties: true);

        foreach (var validationResult in validationResults)
        {
            var memberNames = validationResult.MemberNames.Where(memberName => !string.IsNullOrWhiteSpace(memberName)).ToArray();
            if (memberNames.Length == 0)
            {
                ModelState.AddModelError(modelName, validationResult.ErrorMessage ?? "The value is invalid.");
                continue;
            }

            foreach (var memberName in memberNames)
            {
                ModelState.AddModelError($"{modelName}.{memberName}", validationResult.ErrorMessage ?? "The value is invalid.");
            }
        }
    }

    private static object BuildTriggerEditPayload(TriggerBindingModel trigger)
    {
        var eventChannel = trigger.TriggerChannel as EventTriggerChannel;
        var schema = eventChannel?.SchemaBinding;
        var compensationMessaging = trigger.CompensationDefinition?.Configuration as MessagingTaskConfiguration;
        var compensationSchema = compensationMessaging?.SchemaBinding;

        return new
        {
            TriggerId = trigger.Id,
            Key = trigger.Key ?? string.Empty,
            TriggerType = trigger.TriggerType.ToString(),
            Description = trigger.Description ?? string.Empty,
            EventTopic = eventChannel?.Topic ?? string.Empty,
            EventVersion = eventChannel?.Version.ToString() ?? "1.0.0",
            HasEventSchemaValidation = eventChannel?.HasSchemaValidation ?? false,
            EventSchemaContractKey = schema?.ContractKey ?? string.Empty,
            EventSchemaContractVersion = schema?.ContractVersion.ToString() ?? "1.0.0",
            EventSchemaRegistryProviderId = schema is null || schema.RegistryProviderId == default ? string.Empty : schema.RegistryProviderId.ToString(),
            EventSchemaStrictMode = schema?.StrictMode ?? false,
            HasEventValidation = eventChannel?.HasValidation ?? false,
            EventValidationDsl = (eventChannel?.Validation?.Configuration as DslValidationConfiguration)?.Dsl ?? string.Empty,
            EventValidationErrorCode = eventChannel?.Validation?.ErrorCode ?? "TriggerValidationFailed",
            HasCompensation = trigger.CompensationDefinition is not null,
            CompensationKind = trigger.CompensationDefinition?.CompensationTaskKind.ToString() ?? TaskKind.Messaging.ToString(),
            CompensationDispatchType = trigger.CompensationDefinition?.DispatchType.ToString() ?? TaskDispatchType.FireAndForget.ToString(),
            CompensationOnErrorPolicy = ResolveCompensationOnErrorPolicy(trigger.CompensationDefinition?.OnErrorPolicy ?? OnErrorPolicy.Stop).ToString(),
            CompensationMessagingTopic = compensationMessaging?.Topic ?? string.Empty,
            CompensationMessagingVersion = compensationMessaging?.Version.ToString() ?? "1.0.0",
            HasCompensationSchemaValidation = compensationMessaging?.HasSchemaValidation ?? false,
            CompensationSchemaContractKey = compensationSchema?.ContractKey ?? string.Empty,
            CompensationSchemaContractVersion = compensationSchema?.ContractVersion.ToString() ?? "1.0.0",
            CompensationSchemaRegistryProviderId = compensationSchema is null || compensationSchema.RegistryProviderId == default ? string.Empty : compensationSchema.RegistryProviderId.ToString(),
            CompensationSchemaStrictMode = compensationSchema?.StrictMode ?? false,
            HasCompensationExecutionCondition = trigger.CompensationDefinition?.HasExecutionCondition ?? false,
            CompensationConditionDslExpression = (trigger.CompensationDefinition?.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? "true",
            HasCompensationTransformation = trigger.CompensationDefinition?.HasTransformation ?? false,
            CompensationTransformationDsl = (trigger.CompensationDefinition?.Transformation?.Configuration as DslTransformationConfiguration)?.Dsl ?? string.Empty,
            HasCompensationRetryPolicy = trigger.CompensationDefinition?.RetryPolicy is not null,
            CompensationRetryStrategyType = trigger.CompensationDefinition?.RetryPolicy?.StrategyType.ToString() ?? RetryStrategyType.Fixed.ToString(),
            CompensationRetryMaxRetries = trigger.CompensationDefinition?.RetryPolicy?.MaxRetries ?? 0,
            CompensationRetryDelaySeconds = (trigger.CompensationDefinition?.RetryPolicy?.Strategy as FixedRetryStrategy)?.Delay.Value.TotalSeconds ?? 1d,
            CompensationRetryableErrorCodes = string.Join(',', trigger.CompensationDefinition?.RetryPolicy?.RetryableErrorCodes ?? new List<string>()),
            CompensationRetryStopOnNonRetryableError = trigger.CompensationDefinition?.RetryPolicy?.StopOnNonRetryableError ?? false,
            HasCompensationTimeoutPolicy = trigger.CompensationDefinition?.TimeoutPolicy is not null,
            CompensationTimeoutSeconds = trigger.CompensationDefinition?.TimeoutPolicy?.Timeout.Value.TotalSeconds ?? 30d,
            CompensationTimeoutBehavior = trigger.CompensationDefinition?.TimeoutPolicy?.TimeoutBehavior.ToString() ?? TimeoutBehavior.Fail.ToString(),
            CompensationTimeoutAction = ResolveTimeoutAction(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutFailErrorCode = ResolveTimeoutFailErrorCode(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutWaitSeconds = ResolveTimeoutWaitSeconds(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutReconcileRetryStrategyType = ResolveTimeoutReconcileRetryStrategyType(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutReconcileRetries = ResolveTimeoutReconcileRetries(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutReconcileDelaySeconds = ResolveTimeoutReconcileDelaySeconds(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutReconcileRetryableErrorCodes = ResolveTimeoutReconcileRetryableErrorCodes(trigger.CompensationDefinition?.TimeoutPolicy),
            CompensationTimeoutReconcileStopOnNonRetryableError = ResolveTimeoutReconcileStopOnNonRetryableError(trigger.CompensationDefinition?.TimeoutPolicy),
        };
    }

    private static ITriggerChannel BuildTriggerChannel(
        TriggerType triggerType,
        UpsertTriggerInput input,
        string orchestrationId,
        string defaultSchemaRegistryProviderKey)
    {
        var hasSchemaBinding = !string.IsNullOrWhiteSpace(input.EventSchemaContractKey);

        return triggerType switch
        {
            TriggerType.Event => new EventTriggerChannel
            {
                HasSchemaValidation = input.HasEventSchemaValidation,
                HasValidation = input.HasEventValidation,
                Validation = input.HasEventValidation
                    ? BuildValidation(input.EventValidationDsl, input.EventValidationErrorCode)
                    : null,
                Topic = input.EventTopic.Trim(),
                Version = ParseSemanticVersion(input.EventVersion, new SemanticVersion(1, 0, 0)),
                SchemaBinding = hasSchemaBinding ? CreateSchemaBinding(
                    input.EventSchemaContractKey,
                    input.EventSchemaContractVersion,
                    input.EventSchemaRegistryProviderId,
                    input.EventSchemaStrictMode,
                    input.HasEventSchemaValidation,
                    orchestrationId,
                    defaultSchemaRegistryProviderKey) : null,
            },
            _ => new EventTriggerChannel
            {
                HasSchemaValidation = false,
                HasValidation = false,
                Topic = input.EventTopic.Trim(),
                Version = new SemanticVersion(1, 0, 0),
            },
        };
    }

    private static ValidationDefinition BuildValidation(string dsl, string errorCode)
        => new()
        {
            Engine = EngineType.DSL,
            ErrorCode = string.IsNullOrWhiteSpace(errorCode) ? "TriggerValidationFailed" : errorCode.Trim(),
            Configuration = new DslValidationConfiguration
            {
                Dsl = dsl ?? string.Empty
            }
        };

    private static CompensationDefinition BuildTriggerCompensationDefinition(
        UpsertTriggerInput input,
        string orchestrationId,
        string defaultSchemaRegistryProviderKey)
        => BuildTriggerCompensationDefinition(input, orchestrationId, defaultSchemaRegistryProviderKey, null);

    private static CompensationDefinition BuildTriggerCompensationDefinition(
        UpsertTriggerInput input,
        string orchestrationId,
        string defaultSchemaRegistryProviderKey,
        CompensationDefinition existingCompensation)
    {
        if (!input.HasCompensation)
        {
            return null;
        }

        var compensationKind = ResolveCompensationTaskKind(ParseEnum(input.CompensationKind, TaskKind.Messaging));
        var compensationDispatchType = ResolveCompensationDispatchType(compensationKind, ParseEnum(input.CompensationDispatchType, TaskDispatchType.FireAndForget));
        var hasSchemaBinding = !string.IsNullOrWhiteSpace(input.CompensationSchemaContractKey);
        var compensation = DefinitionDefaults.CreateCompensationDefinition(compensationKind);
        compensation.DispatchType = compensationDispatchType;
        compensation.OnErrorPolicy = ResolveCompensationOnErrorPolicy(ParseEnum(input.CompensationOnErrorPolicy, OnErrorPolicy.Stop));
        compensation.Configuration = new MessagingTaskConfiguration
        {
            Topic = input.CompensationMessagingTopic.Trim(),
            Version = ParseSemanticVersion(input.CompensationMessagingVersion, new SemanticVersion(1, 0, 0)),
            HasSchemaValidation = input.HasCompensationSchemaValidation,
            SchemaBinding = hasSchemaBinding
                ? CreateSchemaBinding(
                    input.CompensationSchemaContractKey,
                    input.CompensationSchemaContractVersion,
                    input.CompensationSchemaRegistryProviderId,
                    input.CompensationSchemaStrictMode,
                    input.HasCompensationSchemaValidation,
                    orchestrationId,
                    defaultSchemaRegistryProviderKey,
                    SchemaContractKind.Command)
                : null,
        };
        compensation.HasExecutionCondition = input.HasCompensationExecutionCondition;
        compensation.ExecutionCondition = input.HasCompensationExecutionCondition
            ? existingCompensation?.ExecutionCondition ?? DefinitionDefaults.CreateExecutionCondition()
            : existingCompensation?.ExecutionCondition;
        compensation.HasTransformation = input.HasCompensationTransformation;
        compensation.Transformation = input.HasCompensationTransformation
            ? existingCompensation?.Transformation ?? DefinitionDefaults.CreateTransformationDefinition()
            : existingCompensation?.Transformation;
        compensation.RetryPolicy = input.HasCompensationRetryPolicy
            ? BuildRetryPolicy(
                input.CompensationRetryStrategyType,
                input.CompensationRetryMaxRetries,
                input.CompensationRetryDelaySeconds,
                input.CompensationRetryableErrorCodes,
                input.CompensationRetryStopOnNonRetryableError)
            : null;
        compensation.TimeoutPolicy = input.HasCompensationTimeoutPolicy
            ? BuildTimeoutPolicy(
                input.CompensationTimeoutSeconds,
                input.CompensationTimeoutBehavior,
                input.CompensationTimeoutFailErrorCode,
                input.CompensationTimeoutWaitSeconds,
                input.CompensationTimeoutAction,
                input.CompensationTimeoutReconcileRetryStrategyType,
                input.CompensationTimeoutReconcileRetries,
                input.CompensationTimeoutReconcileDelaySeconds,
                input.CompensationTimeoutReconcileRetryableErrorCodes,
                input.CompensationTimeoutReconcileStopOnNonRetryableError)
            : null;

        return compensation;
    }

    private static ExecutionCondition BuildExecutionCondition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration
            {
                Expression = new Expression(string.IsNullOrWhiteSpace(expression) ? "true" : expression)
            }
        };

    private static TransformationDefinition BuildTransformation(string dsl)
        => string.IsNullOrWhiteSpace(dsl)
            ? null
            : new TransformationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslTransformationConfiguration
                {
                    Dsl = dsl,
                    SourceContextHash = string.Empty,
                    TargetSchemaHash = string.Empty,
                    SemanticDiagnosticsJson = "{}"
                }
            };

    private void ValidateRetryPolicy(
        string retriesField,
        int retries,
        string delayField,
        double delaySeconds,
        string retryableErrorCodesField,
        string retryableErrorCodes)
    {
        if (retries < 0)
        {
            ModelState.AddModelError(retriesField, "Retries cannot be negative.");
        }

        if (delaySeconds < 0)
        {
            ModelState.AddModelError(delayField, "Delay cannot be negative.");
        }

        if (retries > 0 && !ParseStringList(retryableErrorCodes).Any())
        {
            ModelState.AddModelError(retryableErrorCodesField, "Capture at least one retryable error code.");
        }
    }

    private void ValidateTimeoutPolicy(
        string timeoutField,
        double timeoutSeconds,
        string timeoutBehavior,
        string waitField,
        double waitSeconds,
        string reconcileRetriesField,
        int reconcileRetries,
        string reconcileDelayField,
        double reconcileDelaySeconds,
        string reconcileRetryableErrorCodesField,
        string reconcileRetryableErrorCodes)
    {
        if (timeoutSeconds <= 0)
        {
            ModelState.AddModelError(timeoutField, "Timeout must be greater than zero.");
        }

        if (waitSeconds <= 0)
        {
            ModelState.AddModelError(waitField, "Wait time must be greater than zero.");
        }

        if (reconcileRetries < 0)
        {
            ModelState.AddModelError(reconcileRetriesField, "Reconcile retries cannot be negative.");
        }

        if (reconcileDelaySeconds < 0)
        {
            ModelState.AddModelError(reconcileDelayField, "Reconcile delay cannot be negative.");
        }

        if (ParseEnum(timeoutBehavior, TimeoutBehavior.Fail) == TimeoutBehavior.Reconcile &&
            reconcileRetries > 0 &&
            !ParseStringList(reconcileRetryableErrorCodes).Any())
        {
            ModelState.AddModelError(reconcileRetryableErrorCodesField, "Capture at least one reconcile retryable error code.");
        }
    }

    private static RetryPolicy BuildRetryPolicy(
        string strategyType,
        int maxRetries,
        double fixedDelaySeconds,
        string retryableErrorCodes,
        bool stopOnNonRetryableError)
    {
        var requestedStrategy = ParseEnum(strategyType, RetryStrategyType.Fixed);

        return new RetryPolicy
        {
            MaxRetries = Math.Max(0, maxRetries),
            StrategyType = requestedStrategy == RetryStrategyType.Fixed ? requestedStrategy : RetryStrategyType.Fixed,
            Strategy = new FixedRetryStrategy
            {
                Delay = Duration.FromSeconds(Math.Max(0, fixedDelaySeconds))
            },
            RetryableErrorCodes = ParseStringList(retryableErrorCodes),
            StopOnNonRetryableError = stopOnNonRetryableError
        };
    }

    private static TimeoutPolicy BuildTimeoutPolicy(
        double timeoutSeconds,
        string timeoutBehavior,
        string failErrorCode,
        double waitSeconds,
        string timeoutAction,
        string reconcileRetryStrategyType,
        int reconcileRetries,
        double reconcileDelaySeconds,
        string reconcileRetryableErrorCodes,
        bool reconcileStopOnNonRetryableError)
    {
        var behavior = ParseEnum(timeoutBehavior, TimeoutBehavior.Fail);
        var action = ParseEnum(timeoutAction, OrchestrationActionOnTimeout.Block);

        return behavior switch
        {
            TimeoutBehavior.Wait => new TimeoutPolicy
            {
                Timeout = Duration.FromSeconds(Math.Max(1, timeoutSeconds)),
                TimeoutBehavior = behavior,
                TimeoutBehaviorPolicy = new WaitTimeoutBehaviorPolicy
                {
                    OrchestrationAction = action,
                    WaitingTime = Duration.FromSeconds(Math.Max(1, waitSeconds))
                }
            },
            TimeoutBehavior.Reconcile => new TimeoutPolicy
            {
                Timeout = Duration.FromSeconds(Math.Max(1, timeoutSeconds)),
                TimeoutBehavior = behavior,
                TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
                {
                    OrchestrationAction = action,
                    RetryPolicy = BuildRetryPolicy(
                        reconcileRetryStrategyType,
                        reconcileRetries,
                        reconcileDelaySeconds,
                        reconcileRetryableErrorCodes,
                        reconcileStopOnNonRetryableError)
                }
            },
            _ => new TimeoutPolicy
            {
                Timeout = Duration.FromSeconds(Math.Max(1, timeoutSeconds)),
                TimeoutBehavior = TimeoutBehavior.Fail,
                TimeoutBehaviorPolicy = new FailTimeoutBehaviorPolicy
                {
                    ErrorCode = string.IsNullOrWhiteSpace(failErrorCode) ? "TIMEOUT" : failErrorCode
                }
            }
        };
    }

    private static TaskKind ResolveCompensationTaskKind(TaskKind requested)
        => requested == TaskKind.Messaging ? requested : TaskKind.Messaging;

    private static TaskDispatchType ResolveCompensationDispatchType(TaskKind kind, TaskDispatchType requested)
    {
        var allowed = kind == TaskKind.Messaging
            ? new[] { TaskDispatchType.FireAndForget }
            : new[] { TaskDispatchType.FireAndForget };

        return allowed.Contains(requested) ? requested : allowed[0];
    }

    private static OnErrorPolicy ResolveCompensationOnErrorPolicy(OnErrorPolicy requested)
        => requested == OnErrorPolicy.Continue ? OnErrorPolicy.Continue : OnErrorPolicy.Stop;

    private static string ResolveTimeoutAction(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy switch
        {
            WaitTimeoutBehaviorPolicy wait => wait.OrchestrationAction.ToString(),
            ReconcileTimeoutBehaviorPolicy reconcile => reconcile.OrchestrationAction.ToString(),
            _ => OrchestrationActionOnTimeout.Block.ToString()
        };

    private static string ResolveTimeoutFailErrorCode(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is FailTimeoutBehaviorPolicy fail && !string.IsNullOrWhiteSpace(fail.ErrorCode)
            ? fail.ErrorCode
            : "TIMEOUT";

    private static double ResolveTimeoutWaitSeconds(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is WaitTimeoutBehaviorPolicy wait
            ? wait.WaitingTime.Value.TotalSeconds
            : 15d;

    private static string ResolveTimeoutReconcileRetryStrategyType(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicy reconcile
            ? reconcile.RetryPolicy?.StrategyType.ToString() ?? RetryStrategyType.Fixed.ToString()
            : RetryStrategyType.Fixed.ToString();

    private static int ResolveTimeoutReconcileRetries(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicy reconcile
            ? reconcile.RetryPolicy?.MaxRetries ?? 0
            : 3;

    private static double ResolveTimeoutReconcileDelaySeconds(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicy reconcile
            ? (reconcile.RetryPolicy?.Strategy as FixedRetryStrategy)?.Delay.Value.TotalSeconds ?? 5d
            : 5d;

    private static string ResolveTimeoutReconcileRetryableErrorCodes(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicy reconcile
            ? string.Join(',', reconcile.RetryPolicy?.RetryableErrorCodes ?? new List<string>())
            : string.Empty;

    private static bool ResolveTimeoutReconcileStopOnNonRetryableError(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy?.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicy reconcile &&
           (reconcile.RetryPolicy?.StopOnNonRetryableError ?? false);

    private static SchemaBinding CreateSchemaBinding(
        string contractKey,
        string contractVersion,
        string registryProviderId,
        bool strictMode,
        bool isValidationEnabled,
        string orchestrationId,
        string defaultSchemaRegistryProviderKey,
        SchemaContractKind contractKind = SchemaContractKind.Event)
    {
        return new SchemaBinding
        {
            Id = Id.New(),
            ElementType = ElementType.Orchestration,
            ElementId = ParseId(orchestrationId),
            ContractId = Id.New(),
            ContractKey = contractKey.Trim(),
            ContractVersion = ParseSemanticVersion(contractVersion, new SemanticVersion(1, 0, 0)),
            RegistryProviderId = ParseId(registryProviderId),
            RegistryProviderKey = defaultSchemaRegistryProviderKey,
            ContractKind = contractKind,
            StrictMode = strictMode,
            IsValidationEnabled = isValidationEnabled,
        };
    }

    private static string NormalizeProviderKey(string providerKey)
        => string.IsNullOrWhiteSpace(providerKey) ? "knowl" : providerKey.Trim();

    private static TriggerType ResolveTriggerType(TriggerType requested)
        => requested == TriggerType.Event ? requested : TriggerType.Event;

    private static TEnum ParseEnum<TEnum>(string value, TEnum fallback)
        where TEnum : struct, Enum
    {
        return Enum.TryParse<TEnum>(value, true, out var parsed) ? parsed : fallback;
    }

    private static SemanticVersion ParseSemanticVersion(string value, SemanticVersion fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var parts = value.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3)
        {
            return fallback;
        }

        if (!int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor) || !int.TryParse(parts[2], out var patch))
        {
            return fallback;
        }

        return new SemanticVersion(Math.Max(0, major), Math.Max(0, minor), Math.Max(0, patch));
    }

    private static Id ParseId(string value)
    {
        return Ulid.TryParse(value, out var parsed)
            ? new Id(parsed)
            : Id.New();
    }

    private static List<string> ParseStringList(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    public sealed class CreateStageInput
    {
        public string StageId { get; set; } = string.Empty;

        [Required]
        [RegularExpression(@"^[A-Za-z][A-Za-z0-9]*(?:[._][A-Za-z0-9]+)*$", ErrorMessage = "Use letters or numbers separated by dot or underscore, starting with a letter.")]
        public string Key { get; set; } = string.Empty;

        [Required]
        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public bool HasExecutionCondition { get; set; }
    }

    public sealed class UpsertTriggerInput
    {
        public string TriggerId { get; set; } = string.Empty;

        [Required]
        [RegularExpression(@"^[A-Za-z][A-Za-z0-9]*(?:[._][A-Za-z0-9]+)*$", ErrorMessage = "Use letters or numbers separated by dot or underscore, starting with a letter.")]
        public string Key { get; set; } = string.Empty;

        [Required]
        public string TriggerType { get; set; } = Krackend.Sagas.Orchestrations.Abstractions.Primitives.TriggerType.Event.ToString();

        public string Description { get; set; } = string.Empty;

        [Required]
        [MaxLength(512)]
        public string EventTopic { get; set; } = string.Empty;

        [RegularExpression(@"^\d+\.\d+\.\d+$", ErrorMessage = "Use semantic version format, for example 1.0.0.")]
        public string EventVersion { get; set; } = "1.0.0";

        public bool HasEventSchemaValidation { get; set; }

        public string EventSchemaContractKey { get; set; } = string.Empty;

        [RegularExpression(@"^\d+\.\d+\.\d+$", ErrorMessage = "Use semantic version format, for example 1.0.0.")]
        public string EventSchemaContractVersion { get; set; } = "1.0.0";

        public string EventSchemaRegistryProviderId { get; set; } = string.Empty;

        public bool EventSchemaStrictMode { get; set; }

        public bool HasEventValidation { get; set; }

        public string EventValidationDsl { get; set; } = string.Empty;

        public string EventValidationErrorCode { get; set; } = "TriggerValidationFailed";

        public bool HasCompensation { get; set; }

        [Required]
        public string CompensationKind { get; set; } = TaskKind.Messaging.ToString();

        [Required]
        public string CompensationDispatchType { get; set; } = TaskDispatchType.FireAndForget.ToString();

        [Required]
        public string CompensationOnErrorPolicy { get; set; } = OnErrorPolicy.Stop.ToString();

        [MaxLength(512)]
        public string CompensationMessagingTopic { get; set; } = string.Empty;

        [RegularExpression(@"^\d+\.\d+\.\d+$", ErrorMessage = "Use semantic version format, for example 1.0.0.")]
        public string CompensationMessagingVersion { get; set; } = "1.0.0";

        public bool HasCompensationSchemaValidation { get; set; }

        public string CompensationSchemaContractKey { get; set; } = string.Empty;

        [RegularExpression(@"^\d+\.\d+\.\d+$", ErrorMessage = "Use semantic version format, for example 1.0.0.")]
        public string CompensationSchemaContractVersion { get; set; } = "1.0.0";

        public string CompensationSchemaRegistryProviderId { get; set; } = string.Empty;

        public bool CompensationSchemaStrictMode { get; set; }

        public bool HasCompensationExecutionCondition { get; set; }

        public string CompensationConditionDslExpression { get; set; } = "true";

        public bool HasCompensationTransformation { get; set; }

        public string CompensationTransformationDsl { get; set; } = string.Empty;

        public bool HasCompensationRetryPolicy { get; set; }

        [Required]
        public string CompensationRetryStrategyType { get; set; } = RetryStrategyType.Fixed.ToString();

        public int CompensationRetryMaxRetries { get; set; } = 0;

        public double CompensationRetryDelaySeconds { get; set; } = 1;

        public string CompensationRetryableErrorCodes { get; set; } = string.Empty;

        public bool CompensationRetryStopOnNonRetryableError { get; set; }

        public bool HasCompensationTimeoutPolicy { get; set; }

        public double CompensationTimeoutSeconds { get; set; } = 30;

        [Required]
        public string CompensationTimeoutBehavior { get; set; } = TimeoutBehavior.Fail.ToString();

        public string CompensationTimeoutFailErrorCode { get; set; } = "TIMEOUT";

        public double CompensationTimeoutWaitSeconds { get; set; } = 15;

        [Required]
        public string CompensationTimeoutAction { get; set; } = OrchestrationActionOnTimeout.Block.ToString();

        [Required]
        public string CompensationTimeoutReconcileRetryStrategyType { get; set; } = RetryStrategyType.Fixed.ToString();

        public int CompensationTimeoutReconcileRetries { get; set; } = 3;

        public double CompensationTimeoutReconcileDelaySeconds { get; set; } = 5;

        public string CompensationTimeoutReconcileRetryableErrorCodes { get; set; } = string.Empty;

        public bool CompensationTimeoutReconcileStopOnNonRetryableError { get; set; }
    }

    /// <summary>
    /// Represents reorder request payload for stage drag and drop.
    /// </summary>
    public sealed class ReorderStagesRequest
    {
        /// <summary>
        /// Gets or sets version identifier.
        /// </summary>
        public string VersionId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets ordered stage identifiers.
        /// </summary>
        public List<string> StageIds { get; set; } = new();
    }

    /// <summary>
    /// Represents toggle payload for trigger enabled state.
    /// </summary>
    public sealed class SetTriggerEnabledRequest
    {
        /// <summary>
        /// Gets or sets trigger identifier.
        /// </summary>
        public string TriggerId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets enabled state.
        /// </summary>
        public bool IsEnabled { get; set; }
    }

    /// <summary>
    /// Represents toggle payload for stage enabled state.
    /// </summary>
    public sealed class SetStageEnabledRequest
    {
        /// <summary>
        /// Gets or sets stage identifier.
        /// </summary>
        public string StageId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets enabled state.
        /// </summary>
        public bool IsEnabled { get; set; }
    }

}
