namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;

using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using global::ButterMorph.Web.Razor;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Provides read-only ButterMorph validation views for persisted execution conditions.
/// </summary>
public sealed class OrchestrationButterMorphValidationViewerHost : IButterMorphValidationViewerHost
{
    private readonly IStageApplicationService _stageApplicationService;
    private readonly ITaskApplicationService _taskApplicationService;
    private readonly ITriggerBindingApplicationService _triggerBindingApplicationService;
    private readonly IParallelGroupApplicationService _parallelGroupApplicationService;
    private readonly IOrchestrationButterMorphDesignerContextParser _contextParser;
    private readonly IDslParser _dslParser;
    private readonly ICompensationPlanRepository _compensationPlanRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationButterMorphValidationViewerHost"/> class.
    /// </summary>
    public OrchestrationButterMorphValidationViewerHost(
        IStageApplicationService stageApplicationService,
        ITaskApplicationService taskApplicationService,
        ITriggerBindingApplicationService triggerBindingApplicationService,
        IOrchestrationButterMorphDesignerContextParser contextParser,
        IDslParser dslParser,
        ICompensationPlanRepository compensationPlanRepository = null,
        IParallelGroupApplicationService parallelGroupApplicationService = null)
    {
        _stageApplicationService = stageApplicationService ?? throw new ArgumentNullException(nameof(stageApplicationService));
        _taskApplicationService = taskApplicationService ?? throw new ArgumentNullException(nameof(taskApplicationService));
        _triggerBindingApplicationService = triggerBindingApplicationService ?? throw new ArgumentNullException(nameof(triggerBindingApplicationService));
        _contextParser = contextParser ?? throw new ArgumentNullException(nameof(contextParser));
        _dslParser = dslParser ?? throw new ArgumentNullException(nameof(dslParser));
        _compensationPlanRepository = compensationPlanRepository;
        _parallelGroupApplicationService = parallelGroupApplicationService;
    }

    /// <inheritdoc />
    public async Task<ButterMorphValidationViewerLoadResult> Load(ButterMorphValidationViewerLoadRequest request)
    {
        try
        {
            if (_contextParser.TryParseCompensationPlanStageExecutionCondition(request.ContextKey, out var planStageContext))
            {
                var plan = await GetCompensationPlan(planStageContext.OrchestrationVersionId);
                var stage = plan.StageDefinitions.Single(candidate =>
                    candidate.Id == new Id(Ulid.Parse(planStageContext.StageDefinitionId)));
                return CreateResult(request.ContextKey, "Compensation stage execution condition", GetDsl(stage.ExecutionCondition));
            }

            if (_contextParser.TryParseCompensationPlanParallelGroupExecutionCondition(request.ContextKey, out var planGroupContext))
            {
                var plan = await GetCompensationPlan(planGroupContext.OrchestrationVersionId);
                var group = plan.StageDefinitions.SelectMany(stage => stage.ParallelGroups).Single(candidate =>
                    candidate.Id == new Id(Ulid.Parse(planGroupContext.ParallelGroupDefinitionId)));
                return CreateResult(request.ContextKey, "Compensation parallel group execution condition",
                    GetDsl(group.ExecutionCondition));
            }

            if (_contextParser.TryParseCompensationPlanTaskExecutionCondition(request.ContextKey, out var planTaskContext))
            {
                var task = await GetCompensationTask(planTaskContext);
                return CreateResult(request.ContextKey, "Compensation task execution condition", GetDsl(task.ExecutionCondition));
            }

            if (_contextParser.TryParseCompensationPlanTaskRequestValidation(request.ContextKey, out var planRequestContext))
            {
                var task = await GetCompensationTask(planRequestContext);
                var validation = (task.Configuration as MessagingTaskConfiguration)?.RequestValidation;
                return CreateResult(request.ContextKey, "Compensation request validation", GetDsl(validation));
            }

            if (_contextParser.TryParseCompensationPlanTaskResponseValidation(request.ContextKey, out var planResponseContext))
            {
                var task = await GetCompensationTask(planResponseContext);
                var validation = (task.Configuration as MessagingTaskConfiguration)?.ResponseValidation;
                return CreateResult(request.ContextKey, "Compensation result validation", GetDsl(validation));
            }

            if (_contextParser.TryParseStageExecutionCondition(request.ContextKey, out var stageContext))
            {
                var stage = await _stageApplicationService.GetById(new GetStageDefinitionByIdQuery(stageContext.StageDefinitionId));
                return CreateResult(request.ContextKey, "Stage execution condition", GetDsl(stage?.ExecutionCondition));
            }

            if (_contextParser.TryParseParallelGroupExecutionCondition(request.ContextKey, out var groupContext))
            {
                if (_parallelGroupApplicationService is null)
                    throw new InvalidOperationException("Parallel-group design services are not configured.");
                var group = await _parallelGroupApplicationService.GetById(
                    new GetParallelGroupDefinitionByIdQuery(groupContext.ParallelGroupDefinitionId));
                return CreateResult(request.ContextKey, "Parallel group execution condition",
                    GetDsl(group?.ExecutionCondition));
            }

            if (_contextParser.TryParseTaskExecutionCondition(request.ContextKey, out var taskContext))
            {
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(taskContext.TaskDefinitionId));
                return CreateResult(request.ContextKey, "Task execution condition", GetDsl(task?.ExecutionCondition));
            }

            if (_contextParser.TryParseTaskRequestValidation(request.ContextKey, out var requestValidationContext))
            {
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(requestValidationContext.TaskDefinitionId));
                return CreateResult(request.ContextKey, "Task request validation",
                    GetDsl((task?.Configuration as MessagingTaskConfiguration)?.RequestValidation));
            }

            if (_contextParser.TryParseTaskResponseValidation(request.ContextKey, out var responseValidationContext))
            {
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(responseValidationContext.TaskDefinitionId));
                return CreateResult(request.ContextKey, "Task result validation",
                    GetDsl((task?.Configuration as MessagingTaskConfiguration)?.ResponseValidation));
            }

            if (_contextParser.TryParseTaskCompensationExecutionCondition(request.ContextKey, out var compensationContext))
            {
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(compensationContext.TaskDefinitionId));
                return CreateResult(request.ContextKey, "Task compensation execution condition", GetDsl(task?.CompensationDefinition?.ExecutionCondition));
            }

            if (_contextParser.TryParseTriggerCompensationExecutionCondition(request.ContextKey, out var triggerContext))
            {
                var trigger = await _triggerBindingApplicationService.GetById(new GetTriggerBindingByIdQuery(triggerContext.TriggerBindingId));
                return CreateResult(request.ContextKey, "Trigger compensation execution condition", GetDsl(trigger?.CompensationDefinition?.ExecutionCondition));
            }

            return CreateFailure(request.ContextKey, "Invalid orchestration execution condition context.");
        }
        catch (Exception exception)
        {
            return CreateFailure(request?.ContextKey, exception.Message);
        }
    }

    private async Task<CompensationPlanDefinition> GetCompensationPlan(string versionId)
    {
        if (_compensationPlanRepository is null)
            throw new InvalidOperationException("Compensation-plan storage is not configured.");
        return await _compensationPlanRepository.GetByVersionId(new Id(Ulid.Parse(versionId)))
            ?? throw new InvalidOperationException("The orchestration version does not define a compensation plan.");
    }

    private async Task<CompensationTaskDefinition> GetCompensationTask(
        OrchestrationButterMorphDesignerContext context)
    {
        var plan = await GetCompensationPlan(context.OrchestrationVersionId);
        return plan.StageDefinitions.SelectMany(stage => stage.TaskDefinitions)
            .Single(candidate => candidate.Id == new Id(Ulid.Parse(context.TaskDefinitionId)));
    }

    private ButterMorphValidationViewerLoadResult CreateResult(string contextKey, string name, string dsl)
    {
        var diagnostics = new List<string>();
        IValidationDocument document = null;

        if (!string.IsNullOrWhiteSpace(dsl))
        {
            try
            {
                document = _dslParser.Parse(new DslDefinition { Content = dsl }) as IValidationDocument;
                if (document is null)
                {
                    diagnostics.Add("The stored execution condition is an expression and does not have a visual validation document.");
                }
            }
            catch (Exception exception)
            {
                diagnostics.Add($"The stored execution condition DSL could not be parsed: {exception.Message}");
            }
        }

        return new ButterMorphValidationViewerLoadResult
        {
            Key = contextKey ?? string.Empty,
            Name = name,
            Description = "Read-only orchestration execution condition.",
            Document = document,
            DslContent = dsl ?? string.Empty,
            Message = string.Join(Environment.NewLine, diagnostics)
        };
    }

    private static string GetDsl(ExecutionCondition condition)
        => (condition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty;

    private static string GetDsl(ValidationDefinition validation)
        => (validation?.Configuration as DslValidationConfiguration)?.Dsl ?? string.Empty;

    private static ButterMorphValidationViewerLoadResult CreateFailure(string contextKey, string message)
        => new()
        {
            Key = contextKey ?? string.Empty,
            Name = "Orchestration execution condition",
            DslContent = string.Empty,
            Message = message
        };
}
