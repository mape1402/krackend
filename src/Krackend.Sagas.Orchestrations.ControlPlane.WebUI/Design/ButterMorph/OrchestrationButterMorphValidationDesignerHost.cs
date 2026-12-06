namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;

using global::ButterMorph.Abstractions;
using global::ButterMorph.Web.Razor;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

/// <summary>
/// Provides ButterMorph validation designer integration for orchestration execution conditions.
/// </summary>
public sealed class OrchestrationButterMorphValidationDesignerHost : IButterMorphValidationDesignerHost
{
    private readonly IOrchestrationSchemaContextApplicationService _schemaContextService;
    private readonly IStageApplicationService _stageApplicationService;
    private readonly ITaskApplicationService _taskApplicationService;
    private readonly ITriggerBindingApplicationService _triggerBindingApplicationService;
    private readonly IOrchestrationButterMorphDesignerContextParser _contextParser;
    private readonly IOrchestrationButterMorphSchemaImporter _schemaImporter;
    private readonly IOrchestrationButterMorphSourceMetadataFactory _sourceMetadataFactory;
    private readonly ICompensationPlanRepository _compensationPlanRepository;
    private readonly IParallelGroupApplicationService _parallelGroupApplicationService;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationButterMorphValidationDesignerHost"/> class.
    /// </summary>
    /// <param name="schemaContextService">Schema context application service.</param>
    /// <param name="stageApplicationService">Stage application service.</param>
    /// <param name="taskApplicationService">Task application service.</param>
    /// <param name="triggerBindingApplicationService">Trigger binding application service.</param>
    /// <param name="contextParser">Designer context parser.</param>
    /// <param name="schemaImporter">Schema importer.</param>
    /// <param name="sourceMetadataFactory">Source metadata factory.</param>
    public OrchestrationButterMorphValidationDesignerHost(
        IOrchestrationSchemaContextApplicationService schemaContextService,
        IStageApplicationService stageApplicationService,
        ITaskApplicationService taskApplicationService,
        ITriggerBindingApplicationService triggerBindingApplicationService,
        IOrchestrationButterMorphDesignerContextParser contextParser,
        IOrchestrationButterMorphSchemaImporter schemaImporter,
        IOrchestrationButterMorphSourceMetadataFactory sourceMetadataFactory,
        ICompensationPlanRepository compensationPlanRepository = null,
        IParallelGroupApplicationService parallelGroupApplicationService = null)
    {
        _schemaContextService = schemaContextService ?? throw new ArgumentNullException(nameof(schemaContextService));
        _stageApplicationService = stageApplicationService ?? throw new ArgumentNullException(nameof(stageApplicationService));
        _taskApplicationService = taskApplicationService ?? throw new ArgumentNullException(nameof(taskApplicationService));
        _triggerBindingApplicationService = triggerBindingApplicationService ?? throw new ArgumentNullException(nameof(triggerBindingApplicationService));
        _contextParser = contextParser ?? throw new ArgumentNullException(nameof(contextParser));
        _schemaImporter = schemaImporter ?? throw new ArgumentNullException(nameof(schemaImporter));
        _sourceMetadataFactory = sourceMetadataFactory ?? throw new ArgumentNullException(nameof(sourceMetadataFactory));
        _compensationPlanRepository = compensationPlanRepository;
        _parallelGroupApplicationService = parallelGroupApplicationService;
    }

    /// <inheritdoc />
    public async Task<ButterMorphValidationDesignerLoadResult> Load(ButterMorphValidationDesignerLoadRequest request)
    {
        try
        {
            if (_contextParser.TryParseCompensationPlanStageExecutionCondition(request.ContextKey, out var planStageContext))
                return await LoadCompensationPlanStageCondition(planStageContext);

            if (_contextParser.TryParseCompensationPlanParallelGroupExecutionCondition(request.ContextKey, out var planGroupContext))
                return await LoadCompensationPlanParallelGroupCondition(planGroupContext);

            if (_contextParser.TryParseCompensationPlanTaskExecutionCondition(request.ContextKey, out var planTaskContext))
                return await LoadCompensationPlanTaskCondition(planTaskContext);

            if (_contextParser.TryParseCompensationPlanTaskRequestValidation(request.ContextKey, out var planRequestContext))
                return await LoadCompensationPlanTaskValidation(planRequestContext, false);

            if (_contextParser.TryParseCompensationPlanTaskResponseValidation(request.ContextKey, out var planResponseContext))
                return await LoadCompensationPlanTaskValidation(planResponseContext, true);

            if (_contextParser.TryParseStageExecutionCondition(request.ContextKey, out var stageContext))
            {
                return await LoadStageCondition(stageContext);
            }

            if (_contextParser.TryParseParallelGroupExecutionCondition(request.ContextKey, out var groupContext))
                return await LoadParallelGroupCondition(groupContext);

            if (_contextParser.TryParseTaskExecutionCondition(request.ContextKey, out var taskContext))
            {
                return await LoadTaskCondition(taskContext);
            }

            if (_contextParser.TryParseTaskRequestValidation(request.ContextKey, out var requestValidationContext))
            {
                return await LoadTaskPayloadValidation(requestValidationContext, false);
            }

            if (_contextParser.TryParseTaskResponseValidation(request.ContextKey, out var responseValidationContext))
            {
                return await LoadTaskPayloadValidation(responseValidationContext, true);
            }

            if (_contextParser.TryParseTriggerInputValidation(request.ContextKey, out var triggerValidationContext))
            {
                return await LoadTriggerInputValidation(triggerValidationContext);
            }

            if (_contextParser.TryParseTaskCompensationExecutionCondition(request.ContextKey, out var taskCompensationContext))
            {
                return await LoadTaskCompensationCondition(taskCompensationContext);
            }

            if (_contextParser.TryParseTriggerCompensationExecutionCondition(request.ContextKey, out var triggerCompensationContext))
            {
                return await LoadTriggerCompensationCondition(triggerCompensationContext);
            }

            return CreateLoadFailure("Invalid orchestration execution condition context.");
        }
        catch (Exception exception)
        {
            return CreateLoadFailure(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ButterMorphValidationDesignerSaveResult> Save(ButterMorphValidationDesignerSaveRequest request)
    {
        try
        {
            ButterMorphValidationDesignerLoadResult current = null;
            if (OrchestrationButterMorphRevisions.HasExpectedRevisions(request.ExpectedSchemaRevision, request.ExpectedDesignRevision))
            {
                current = await Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = request.ContextKey });
                if (string.IsNullOrWhiteSpace(current.SchemaRevision))
                    return CreateSaveFailure(current.Message);
                if (!OrchestrationButterMorphRevisions.Matches(request.ExpectedSchemaRevision, request.ExpectedDesignRevision, current.SchemaRevision, current.DesignRevision))
                    return new ButterMorphValidationDesignerSaveResult
                    {
                        Succeeded = false,
                        IsConflict = true,
                        Message = "The schema or saved condition changed. Your edits have not been saved.",
                        SchemaRevision = current.SchemaRevision,
                        DesignRevision = current.DesignRevision
                    };
            }

            ButterMorphValidationDesignerSaveResult result;
            if (_contextParser.TryParseCompensationPlanStageExecutionCondition(request.ContextKey, out var planStageContext))
            {
                result = await SaveCompensationPlanStageCondition(request, planStageContext);
            }
            else if (_contextParser.TryParseCompensationPlanParallelGroupExecutionCondition(request.ContextKey, out var planGroupContext))
            {
                result = await SaveCompensationPlanParallelGroupCondition(request, planGroupContext);
            }
            else if (_contextParser.TryParseCompensationPlanTaskExecutionCondition(request.ContextKey, out var planTaskContext))
            {
                result = await SaveCompensationPlanTaskCondition(request, planTaskContext);
            }
            else if (_contextParser.TryParseCompensationPlanTaskRequestValidation(request.ContextKey, out var planRequestContext))
            {
                result = await SaveCompensationPlanTaskValidation(request, planRequestContext, false);
            }
            else if (_contextParser.TryParseCompensationPlanTaskResponseValidation(request.ContextKey, out var planResponseContext))
            {
                result = await SaveCompensationPlanTaskValidation(request, planResponseContext, true);
            }
            else if (_contextParser.TryParseStageExecutionCondition(request.ContextKey, out var stageContext))
            {
                result = await SaveStageCondition(request, stageContext);
            }
            else if (_contextParser.TryParseParallelGroupExecutionCondition(request.ContextKey, out var groupContext))
            {
                result = await SaveParallelGroupCondition(request, groupContext);
            }
            else if (_contextParser.TryParseTaskExecutionCondition(request.ContextKey, out var taskContext))
            {
                result = await SaveTaskCondition(request, taskContext);
            }
            else if (_contextParser.TryParseTaskRequestValidation(request.ContextKey, out var requestValidationContext))
            {
                result = await SaveTaskPayloadValidation(request, requestValidationContext, false);
            }
            else if (_contextParser.TryParseTaskResponseValidation(request.ContextKey, out var responseValidationContext))
            {
                result = await SaveTaskPayloadValidation(request, responseValidationContext, true);
            }
            else if (_contextParser.TryParseTriggerInputValidation(request.ContextKey, out var triggerValidationContext))
            {
                result = await SaveTriggerInputValidation(request, triggerValidationContext);
            }
            else if (_contextParser.TryParseTaskCompensationExecutionCondition(request.ContextKey, out var taskCompensationContext))
            {
                result = await SaveTaskCompensationCondition(request, taskCompensationContext);
            }
            else if (_contextParser.TryParseTriggerCompensationExecutionCondition(request.ContextKey, out var triggerCompensationContext))
            {
                result = await SaveTriggerCompensationCondition(request, triggerCompensationContext);
            }
            else
                return CreateSaveFailure("Invalid orchestration execution condition context.");

            if (result.Succeeded && current is not null)
            {
                result.SchemaRevision = current.SchemaRevision;
                result.DesignRevision = OrchestrationButterMorphRevisions.ForDesign(request.DslContent);
            }
            return result;
        }
        catch (OrchestrationDesignerConcurrencyException)
        {
            var current = await Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = request.ContextKey });
            return new ButterMorphValidationDesignerSaveResult
            {
                Succeeded = false,
                IsConflict = true,
                Message = "The condition changed while it was being saved. Your edits have not been saved.",
                SchemaRevision = current.SchemaRevision,
                DesignRevision = current.DesignRevision
            };
        }
        catch (Exception exception)
        {
            return CreateSaveFailure(exception.Message);
        }
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadCompensationPlanStageCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await _schemaContextService.GetForCompensationPlanStage(
            new GetCompensationPlanStageSchemaContextQuery(
                designerContext.OrchestrationVersionId, designerContext.StageDefinitionId));
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var stage = FindCompensationStage(plan, designerContext.StageDefinitionId);
        return LoadCondition(schemaContext,
            (stage.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadCompensationPlanParallelGroupCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var group = FindCompensationParallelGroup(plan, designerContext.ParallelGroupDefinitionId);
        var schemaContext = await _schemaContextService.GetForCompensationPlanStage(
            new GetCompensationPlanStageSchemaContextQuery(
                designerContext.OrchestrationVersionId, group.CompensationStageDefinitionId.ToString()));
        return LoadCondition(schemaContext,
            (group.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadCompensationPlanTaskCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await GetCompensationTaskSchemaContext(designerContext);
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var task = FindCompensationTask(plan, designerContext.TaskDefinitionId);
        return LoadCondition(schemaContext,
            (task.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadCompensationPlanTaskValidation(
        OrchestrationButterMorphDesignerContext designerContext,
        bool response)
    {
        var schemaContext = await GetCompensationTaskSchemaContext(designerContext);
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var task = FindCompensationTask(plan, designerContext.TaskDefinitionId);
        if (task.Configuration is not MessagingTaskConfiguration messaging)
            return CreateLoadFailure("Payload validation is available only for messaging compensation tasks.");
        var validation = response ? messaging.ResponseValidation : messaging.RequestValidation;
        return LoadCondition(schemaContext,
            (validation?.Configuration as DslValidationConfiguration)?.Dsl ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveCompensationPlanStageCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var stage = FindCompensationStage(plan, designerContext.StageDefinitionId);
        stage.ExecutionCondition = CreateCondition(request.DslContent);
        stage.HasExecutionCondition = stage.ExecutionCondition is not null;
        await _compensationPlanRepository.Upsert(plan);
        return CreateSaveSuccess("Compensation stage condition saved.");
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveCompensationPlanParallelGroupCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var group = FindCompensationParallelGroup(plan, designerContext.ParallelGroupDefinitionId);
        group.ExecutionCondition = CreateCondition(request.DslContent);
        group.HasExecutionCondition = group.ExecutionCondition is not null;
        await _compensationPlanRepository.Upsert(plan);
        return CreateSaveSuccess("Compensation parallel group condition saved.");
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveCompensationPlanTaskCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var task = FindCompensationTask(plan, designerContext.TaskDefinitionId);
        task.ExecutionCondition = CreateCondition(request.DslContent);
        task.HasExecutionCondition = task.ExecutionCondition is not null;
        await _compensationPlanRepository.Upsert(plan);
        return CreateSaveSuccess("Compensation task condition saved.");
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveCompensationPlanTaskValidation(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext,
        bool response)
    {
        var plan = await GetCompensationPlan(designerContext.OrchestrationVersionId);
        var task = FindCompensationTask(plan, designerContext.TaskDefinitionId);
        if (task.Configuration is not MessagingTaskConfiguration messaging)
            return CreateSaveFailure("Payload validation is available only for messaging compensation tasks.");
        var current = response ? messaging.ResponseValidation : messaging.RequestValidation;
        var validation = CreateValidation(request.DslContent, current?.ErrorCode ??
            (response ? "ResponseValidationFailed" : "RequestValidationFailed"));
        if (response)
        {
            messaging.ResponseValidation = validation;
            messaging.HasResponseValidation = validation is not null;
        }
        else
        {
            messaging.RequestValidation = validation;
            messaging.HasRequestValidation = validation is not null;
        }
        await _compensationPlanRepository.Upsert(plan);
        return CreateSaveSuccess($"Compensation task {(response ? "response" : "request")} validation saved.");
    }

    private Task<OrchestrationSchemaContext> GetCompensationTaskSchemaContext(
        OrchestrationButterMorphDesignerContext designerContext)
        => _schemaContextService.GetForCompensationPlanTask(new GetCompensationPlanTaskSchemaContextQuery(
            designerContext.OrchestrationVersionId, designerContext.TaskDefinitionId));

    private async Task<CompensationPlanDefinition> GetCompensationPlan(string versionId)
    {
        if (_compensationPlanRepository is null)
            throw new InvalidOperationException("Compensation-plan storage is not configured.");
        return await _compensationPlanRepository.GetByVersionId(new Id(Ulid.Parse(versionId)))
            ?? throw new InvalidOperationException("The orchestration version does not define a compensation plan.");
    }

    private static CompensationStageDefinition FindCompensationStage(CompensationPlanDefinition plan, string stageId)
        => plan.StageDefinitions.SingleOrDefault(stage => stage.Id == new Id(Ulid.Parse(stageId)))
            ?? throw new InvalidOperationException("The compensation stage was not found.");

    private static CompensationTaskDefinition FindCompensationTask(CompensationPlanDefinition plan, string taskId)
        => plan.StageDefinitions.SelectMany(stage => stage.TaskDefinitions)
            .SingleOrDefault(task => task.Id == new Id(Ulid.Parse(taskId)))
            ?? throw new InvalidOperationException("The compensation task was not found.");

    private static CompensationParallelGroupDefinition FindCompensationParallelGroup(CompensationPlanDefinition plan, string groupId)
        => plan.StageDefinitions.SelectMany(stage => stage.ParallelGroups)
            .SingleOrDefault(group => group.Id == new Id(Ulid.Parse(groupId)))
            ?? throw new InvalidOperationException("The compensation parallel group was not found.");

    private static ButterMorphValidationDesignerSaveResult CreateSaveSuccess(string message)
        => new() { Succeeded = true, Message = message };

    private async Task<ButterMorphValidationDesignerLoadResult> LoadStageCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await _schemaContextService.GetForStage(new GetStageSchemaContextQuery(
            designerContext.OrchestrationVersionId,
            designerContext.StageDefinitionId));
        var stage = await _stageApplicationService.GetById(new GetStageDefinitionByIdQuery(designerContext.StageDefinitionId));

        return LoadCondition(
            schemaContext,
            (stage?.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadParallelGroupCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        if (_parallelGroupApplicationService is null)
            throw new InvalidOperationException("Parallel-group design services are not configured.");
        var group = await _parallelGroupApplicationService.GetById(
            new GetParallelGroupDefinitionByIdQuery(designerContext.ParallelGroupDefinitionId));
        var schemaContext = await _schemaContextService.GetForStage(new GetStageSchemaContextQuery(
            designerContext.OrchestrationVersionId, group.StageDefinitionId));
        return LoadCondition(schemaContext,
            (group.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadTaskCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await _schemaContextService.GetForTask(new GetTaskSchemaContextQuery(
            designerContext.OrchestrationVersionId,
            designerContext.TaskDefinitionId));
        var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(designerContext.TaskDefinitionId));

        return LoadCondition(
            schemaContext,
            (task?.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadTaskCompensationCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await _schemaContextService.GetForTaskCompensation(new GetTaskCompensationSchemaContextQuery(
            designerContext.OrchestrationVersionId,
            designerContext.TaskDefinitionId));
        var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(designerContext.TaskDefinitionId));

        return LoadCondition(
            schemaContext,
            (task?.CompensationDefinition?.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadTaskPayloadValidation(
        OrchestrationButterMorphDesignerContext designerContext,
        bool response)
    {
        var schemaContext = await _schemaContextService.GetForTask(new GetTaskSchemaContextQuery(
            designerContext.OrchestrationVersionId,
            designerContext.TaskDefinitionId));
        var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(designerContext.TaskDefinitionId));
        var messaging = task?.Configuration as MessagingTaskConfiguration;
        var validation = response ? messaging?.ResponseValidation : messaging?.RequestValidation;
        return LoadCondition(
            schemaContext,
            (validation?.Configuration as DslValidationConfiguration)?.Dsl ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadTriggerInputValidation(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var trigger = await _triggerBindingApplicationService.GetById(
            new GetTriggerBindingByIdQuery(designerContext.TriggerBindingId));
        if (trigger?.TriggerChannel is not EventTriggerChannel channel)
            return CreateLoadFailure("Trigger input validation requires an event trigger.");

        var sources = channel.SchemaBinding is null
            ? Array.Empty<OrchestrationSchemaSource>()
            : new[]
            {
                new OrchestrationSchemaSource
                {
                    Alias = "trigger",
                    SourceKind = OrchestrationSchemaContextSourceKind.Trigger,
                    SchemaBinding = channel.SchemaBinding
                }
            };
        var schemaContext = new OrchestrationSchemaContext
        {
            OrchestrationVersionId = designerContext.OrchestrationVersionId,
            OrchestrationVersion = string.Empty,
            StageKey = string.Empty,
            TaskKey = trigger.Key,
            Signature = channel.SchemaBinding?.Snapshot?.ContentHash ?? $"trigger:{designerContext.TriggerBindingId}",
            Sources = sources
        };
        return LoadCondition(
            schemaContext,
            (channel.Validation?.Configuration as DslValidationConfiguration)?.Dsl ?? string.Empty);
    }

    private async Task<ButterMorphValidationDesignerLoadResult> LoadTriggerCompensationCondition(
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var schemaContext = await _schemaContextService.GetForTriggerCompensation(new GetTriggerCompensationSchemaContextQuery(
            designerContext.OrchestrationVersionId,
            designerContext.TriggerBindingId));
        var trigger = await _triggerBindingApplicationService.GetById(new GetTriggerBindingByIdQuery(designerContext.TriggerBindingId));

        return LoadCondition(
            schemaContext,
            (trigger?.CompensationDefinition?.ExecutionCondition?.Configuration as DslConditionConfiguration)?.Expression.ToString() ?? string.Empty);
    }

    private ButterMorphValidationDesignerLoadResult LoadCondition(
        OrchestrationSchemaContext schemaContext,
        string initialDsl)
    {
        var diagnostics = new List<string>();
        AddMissingSnapshotDiagnostics(schemaContext, diagnostics);
        var sources = ImportSources(schemaContext, diagnostics);

        return new ButterMorphValidationDesignerLoadResult
        {
            SourceSchemas = sources,
            SourceMetadata = _sourceMetadataFactory.Create(schemaContext),
            InitialDslContent = initialDsl ?? string.Empty,
            SchemaRevision = sources.Count == schemaContext.Sources.Count ? schemaContext.Signature : string.Empty,
            DesignRevision = OrchestrationButterMorphRevisions.ForDesign(initialDsl),
            Message = diagnostics.Count == 0 ? string.Empty : string.Join(Environment.NewLine, diagnostics)
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveStageCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var updated = await _stageApplicationService.SetExecutionCondition(
            new SetStageExecutionConditionCommand(
                designerContext.StageDefinitionId,
                CreateCondition(request.DslContent))
            { ExpectedDesignRevision = request.ExpectedDesignRevision });

        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Stage execution condition saved." : "Stage execution condition could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveParallelGroupCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        if (_parallelGroupApplicationService is null)
            return CreateSaveFailure("Parallel-group design services are not configured.");
        var updated = await _parallelGroupApplicationService.SetExecutionCondition(
            new SetParallelGroupExecutionConditionCommand(
                designerContext.ParallelGroupDefinitionId,
                CreateCondition(request.DslContent)));
        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Parallel group execution condition saved." : "Parallel group execution condition could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveTaskCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var updated = await _taskApplicationService.SetExecutionCondition(
            new SetTaskExecutionConditionCommand(
                designerContext.TaskDefinitionId,
                CreateCondition(request.DslContent))
            { ExpectedDesignRevision = request.ExpectedDesignRevision });

        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Task execution condition saved." : "Task execution condition could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveTaskCompensationCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var updated = await _taskApplicationService.SetCompensationExecutionCondition(
            new SetTaskCompensationExecutionConditionCommand(
                designerContext.TaskDefinitionId,
                CreateCondition(request.DslContent))
            { ExpectedDesignRevision = request.ExpectedDesignRevision });

        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Task compensation condition saved." : "Task compensation condition could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveTaskPayloadValidation(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext,
        bool response)
    {
        var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(designerContext.TaskDefinitionId));
        if (task?.Configuration is not MessagingTaskConfiguration messaging)
            return CreateSaveFailure("Payload validation is available only for messaging tasks.");

        var current = response ? messaging.ResponseValidation : messaging.RequestValidation;
        var validation = CreateValidation(request.DslContent, current?.ErrorCode ??
            (response ? "ResponseValidationFailed" : "RequestValidationFailed"));
        if (response)
        {
            messaging.ResponseValidation = validation;
            messaging.HasResponseValidation = validation is not null;
        }
        else
        {
            messaging.RequestValidation = validation;
            messaging.HasRequestValidation = validation is not null;
        }

        var updated = await _taskApplicationService.Update(new UpdateTaskDefinitionCommand(
            task.Id, task.Key, task.Name, task.Order, task.Notes ?? string.Empty,
            task.Kind, task.ExecutionMode, task.ParallelGroupId, task.ExecutionCondition,
            task.Transformation, messaging, task.RetryPolicy, task.TimeoutPolicy,
            task.OnErrorPolicy, task.CompensationDefinition, task.DispatchType, task.IsEnabled,
            task.HasExecutionCondition, task.HasTransformation));
        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated
                ? $"Task {(response ? "response" : "request")} validation saved."
                : "Task validation could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveTriggerInputValidation(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var trigger = await _triggerBindingApplicationService.GetById(
            new GetTriggerBindingByIdQuery(designerContext.TriggerBindingId));
        if (trigger?.TriggerChannel is not EventTriggerChannel channel)
            return CreateSaveFailure("Trigger input validation requires an event trigger.");

        var validation = CreateValidation(
            request.DslContent,
            trigger.TriggerChannel is EventTriggerChannel current
                ? current.Validation?.ErrorCode ?? "TriggerValidationFailed"
                : "TriggerValidationFailed");
        channel.Validation = validation;
        channel.HasValidation = validation is not null;
        var updated = await _triggerBindingApplicationService.Update(new UpdateTriggerBindingCommand(
            trigger.Id, trigger.Key, trigger.TriggerType, channel, trigger.IsEnabled,
            trigger.Description ?? string.Empty, trigger.CompensationDefinition));
        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Trigger input validation saved." : "Trigger input validation could not be saved."
        };
    }

    private async Task<ButterMorphValidationDesignerSaveResult> SaveTriggerCompensationCondition(
        ButterMorphValidationDesignerSaveRequest request,
        OrchestrationButterMorphDesignerContext designerContext)
    {
        var updated = await _triggerBindingApplicationService.SetCompensationExecutionCondition(
            new SetTriggerCompensationExecutionConditionCommand(
                designerContext.TriggerBindingId,
                CreateCondition(request.DslContent))
            { ExpectedDesignRevision = request.ExpectedDesignRevision });

        return new ButterMorphValidationDesignerSaveResult
        {
            Succeeded = updated,
            Message = updated ? "Trigger compensation condition saved." : "Trigger compensation condition could not be saved."
        };
    }

    private IReadOnlyDictionary<string, IStructureSchema> ImportSources(
        OrchestrationSchemaContext schemaContext,
        ICollection<string> diagnostics)
    {
        var sources = new Dictionary<string, IStructureSchema>(StringComparer.Ordinal);

        foreach (var source in schemaContext.Sources)
        {
            if (source.SchemaBinding?.Snapshot is null)
            {
                continue;
            }

            if (_schemaImporter.TryImport(source.SchemaBinding, out var schema, out var message))
            {
                sources[source.Alias] = schema;
                continue;
            }

            diagnostics.Add($"{source.Alias}: {message}");
        }

        return sources;
    }

    private static void AddMissingSnapshotDiagnostics(OrchestrationSchemaContext schemaContext, ICollection<string> diagnostics)
    {
        if (schemaContext?.Sources is null)
        {
            return;
        }

        foreach (var source in schemaContext.Sources.Where(source => source.SchemaBinding?.Snapshot is null))
        {
            diagnostics.Add(BuildMissingSnapshotMessage(source.Alias, source.SchemaBinding));
        }
    }

    private static ExecutionCondition CreateCondition(string dsl)
    {
        if (string.IsNullOrWhiteSpace(dsl))
        {
            return null;
        }

        return new ExecutionCondition
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration
            {
                Expression = new Expression(dsl)
            }
        };
    }

    private static ValidationDefinition CreateValidation(string dsl, string errorCode)
    {
        if (string.IsNullOrWhiteSpace(dsl)) return null;
        return new ValidationDefinition
        {
            Engine = EngineType.DSL,
            ErrorCode = errorCode,
            Configuration = new DslValidationConfiguration { Dsl = dsl }
        };
    }

    private static string BuildMissingSnapshotMessage(string alias, SchemaBinding binding)
    {
        var contract = binding is null
            ? "unknown contract"
            : $"{binding.ContractKey} v{binding.ContractVersion}";
        return $"Source '{alias}' does not have a stored schema snapshot for {contract}. Re-select the contract while the schema registry is available so Krackend can capture the snapshot.";
    }

    private static ButterMorphValidationDesignerLoadResult CreateLoadFailure(string message)
        => new()
        {
            SourceSchemas = new Dictionary<string, IStructureSchema>(StringComparer.Ordinal),
            SourceMetadata = new Dictionary<string, ButterMorphDesignerSourceMetadata>(StringComparer.Ordinal),
            InitialDslContent = string.Empty,
            Message = message
        };

    private static ButterMorphValidationDesignerSaveResult CreateSaveFailure(string message)
        => new()
        {
            Succeeded = false,
            Message = message
        };
}
