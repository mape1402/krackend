namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;

using global::ButterMorph.Abstractions;
using global::ButterMorph.Web.Razor;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

/// <summary>
/// Provides ButterMorph mapping designer integration for orchestration task transformations.
/// </summary>
public sealed class OrchestrationButterMorphDesignerHost : IButterMorphDesignerHost
{
    private readonly IOrchestrationSchemaContextApplicationService _schemaContextService;
    private readonly ITaskApplicationService _taskApplicationService;
    private readonly ITriggerBindingApplicationService _triggerBindingApplicationService;
    private readonly IOrchestrationButterMorphDesignerContextParser _contextParser;
    private readonly IOrchestrationButterMorphSchemaImporter _schemaImporter;
    private readonly IOrchestrationButterMorphSourceMetadataFactory _sourceMetadataFactory;
    private readonly ICompensationPlanRepository _compensationPlanRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationButterMorphDesignerHost"/> class.
    /// </summary>
    /// <param name="schemaContextService">Schema context application service.</param>
    /// <param name="taskApplicationService">Task application service.</param>
    /// <param name="triggerBindingApplicationService">Trigger binding application service.</param>
    /// <param name="contextParser">Designer context parser.</param>
    /// <param name="schemaImporter">Schema importer.</param>
    /// <param name="sourceMetadataFactory">Source metadata factory.</param>
    public OrchestrationButterMorphDesignerHost(
        IOrchestrationSchemaContextApplicationService schemaContextService,
        ITaskApplicationService taskApplicationService,
        ITriggerBindingApplicationService triggerBindingApplicationService,
        IOrchestrationButterMorphDesignerContextParser contextParser,
        IOrchestrationButterMorphSchemaImporter schemaImporter,
        IOrchestrationButterMorphSourceMetadataFactory sourceMetadataFactory,
        ICompensationPlanRepository compensationPlanRepository = null)
    {
        _schemaContextService = schemaContextService ?? throw new ArgumentNullException(nameof(schemaContextService));
        _taskApplicationService = taskApplicationService ?? throw new ArgumentNullException(nameof(taskApplicationService));
        _triggerBindingApplicationService = triggerBindingApplicationService ?? throw new ArgumentNullException(nameof(triggerBindingApplicationService));
        _contextParser = contextParser ?? throw new ArgumentNullException(nameof(contextParser));
        _schemaImporter = schemaImporter ?? throw new ArgumentNullException(nameof(schemaImporter));
        _sourceMetadataFactory = sourceMetadataFactory ?? throw new ArgumentNullException(nameof(sourceMetadataFactory));
        _compensationPlanRepository = compensationPlanRepository;
    }

    /// <inheritdoc />
    public async Task<ButterMorphDesignerLoadResult> Load(ButterMorphDesignerLoadRequest request)
    {
        try
        {
            if (_contextParser.TryParseCompensationPlanTaskTransformation(request.ContextKey, out var planContext))
            {
                var schemaContext = await _schemaContextService.GetForCompensationPlanTask(
                    new GetCompensationPlanTaskSchemaContextQuery(
                        planContext.OrchestrationVersionId, planContext.TaskDefinitionId));
                var plan = await GetCompensationPlan(planContext.OrchestrationVersionId);
                var task = FindCompensationTask(plan, planContext.TaskDefinitionId);
                return LoadTransformation(schemaContext,
                    (task.Transformation?.Configuration as DslTransformationConfiguration)?.Dsl ?? string.Empty);
            }

            if (_contextParser.TryParseTaskTransformation(request.ContextKey, out var taskContext))
            {
                var schemaContext = await _schemaContextService.GetForTask(new GetTaskSchemaContextQuery(
                    taskContext.OrchestrationVersionId,
                    taskContext.TaskDefinitionId));
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(taskContext.TaskDefinitionId));
                return LoadTransformation(
                    schemaContext,
                    (task?.Transformation?.Configuration as DslTransformationConfiguration)?.Dsl ?? string.Empty);
            }

            if (_contextParser.TryParseTaskCompensationTransformation(request.ContextKey, out var compensationContext))
            {
                var schemaContext = await _schemaContextService.GetForTaskCompensation(new GetTaskCompensationSchemaContextQuery(
                    compensationContext.OrchestrationVersionId,
                    compensationContext.TaskDefinitionId));
                var task = await _taskApplicationService.GetById(new GetTaskDefinitionByIdQuery(compensationContext.TaskDefinitionId));
                return LoadTransformation(
                    schemaContext,
                    (task?.CompensationDefinition?.Transformation?.Configuration as DslTransformationConfiguration)?.Dsl ?? string.Empty);
            }

            if (_contextParser.TryParseTriggerCompensationTransformation(request.ContextKey, out var triggerContext))
            {
                var schemaContext = await _schemaContextService.GetForTriggerCompensation(new GetTriggerCompensationSchemaContextQuery(
                    triggerContext.OrchestrationVersionId,
                    triggerContext.TriggerBindingId));
                var trigger = await _triggerBindingApplicationService.GetById(new GetTriggerBindingByIdQuery(triggerContext.TriggerBindingId));
                return LoadTransformation(
                    schemaContext,
                    (trigger?.CompensationDefinition?.Transformation?.Configuration as DslTransformationConfiguration)?.Dsl ?? string.Empty);
            }

            return CreateLoadFailure("Invalid orchestration transformation context.");
        }
        catch (Exception exception)
        {
            return CreateLoadFailure(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ButterMorphDesignerSaveResult> Save(ButterMorphDesignerSaveRequest request)
    {
        try
        {
            if (OrchestrationButterMorphRevisions.HasExpectedRevisions(request.ExpectedSchemaRevision, request.ExpectedDesignRevision))
            {
                var current = await Load(new ButterMorphDesignerLoadRequest { ContextKey = request.ContextKey });
                if (string.IsNullOrWhiteSpace(current.SchemaRevision))
                    return new ButterMorphDesignerSaveResult { Succeeded = false, Message = current.Message };
                if (!OrchestrationButterMorphRevisions.Matches(request.ExpectedSchemaRevision, request.ExpectedDesignRevision, current.SchemaRevision, current.DesignRevision))
                    return new ButterMorphDesignerSaveResult
                    {
                        Succeeded = false,
                        IsConflict = true,
                        Message = "The schema or saved transformation changed. Your edits have not been saved.",
                        SchemaRevision = current.SchemaRevision,
                        DesignRevision = current.DesignRevision
                    };
            }

            if (_contextParser.TryParseCompensationPlanTaskTransformation(request.ContextKey, out var planContext))
            {
                var schemaContext = await _schemaContextService.GetForCompensationPlanTask(
                    new GetCompensationPlanTaskSchemaContextQuery(
                        planContext.OrchestrationVersionId, planContext.TaskDefinitionId));
                var plan = await GetCompensationPlan(planContext.OrchestrationVersionId);
                var task = FindCompensationTask(plan, planContext.TaskDefinitionId);
                task.Transformation = CreateTransformation(
                    request.DslContent, schemaContext.Signature, GetTargetSchemaHash(schemaContext));
                task.HasTransformation = true;
                await _compensationPlanRepository.Upsert(plan);
                return CreateSaveResult(true, "Compensation transformation", schemaContext.Signature, request.DslContent);
            }

            if (_contextParser.TryParseTaskTransformation(request.ContextKey, out var taskContext))
            {
                var schemaContext = await _schemaContextService.GetForTask(new GetTaskSchemaContextQuery(
                    taskContext.OrchestrationVersionId,
                    taskContext.TaskDefinitionId));
                var updated = await _taskApplicationService.SetTransformation(
                    new SetTaskTransformationCommand(
                        taskContext.TaskDefinitionId,
                        CreateTransformation(request.DslContent, schemaContext.Signature, GetTargetSchemaHash(schemaContext)))
                    { ExpectedDesignRevision = request.ExpectedDesignRevision });
                return CreateSaveResult(updated, "Transformation", schemaContext.Signature, request.DslContent);
            }

            if (_contextParser.TryParseTaskCompensationTransformation(request.ContextKey, out var compensationContext))
            {
                var schemaContext = await _schemaContextService.GetForTaskCompensation(new GetTaskCompensationSchemaContextQuery(
                    compensationContext.OrchestrationVersionId,
                    compensationContext.TaskDefinitionId));
                var updated = await _taskApplicationService.SetCompensationTransformation(
                    new SetTaskCompensationTransformationCommand(
                        compensationContext.TaskDefinitionId,
                        CreateTransformation(request.DslContent, schemaContext.Signature, GetTargetSchemaHash(schemaContext)))
                    { ExpectedDesignRevision = request.ExpectedDesignRevision });
                return CreateSaveResult(updated, "Compensation transformation", schemaContext.Signature, request.DslContent);
            }

            if (_contextParser.TryParseTriggerCompensationTransformation(request.ContextKey, out var triggerContext))
            {
                var schemaContext = await _schemaContextService.GetForTriggerCompensation(new GetTriggerCompensationSchemaContextQuery(
                    triggerContext.OrchestrationVersionId,
                    triggerContext.TriggerBindingId));
                var updated = await _triggerBindingApplicationService.SetCompensationTransformation(
                    new SetTriggerCompensationTransformationCommand(
                        triggerContext.TriggerBindingId,
                        CreateTransformation(request.DslContent, schemaContext.Signature, GetTargetSchemaHash(schemaContext)))
                    { ExpectedDesignRevision = request.ExpectedDesignRevision });
                return CreateSaveResult(updated, "Trigger compensation transformation", schemaContext.Signature, request.DslContent);
            }

            return new ButterMorphDesignerSaveResult
            {
                Succeeded = false,
                Message = "Invalid orchestration transformation context."
            };
        }
        catch (OrchestrationDesignerConcurrencyException)
        {
            var current = await Load(new ButterMorphDesignerLoadRequest { ContextKey = request.ContextKey });
            return new ButterMorphDesignerSaveResult
            {
                Succeeded = false,
                IsConflict = true,
                Message = "The transformation changed while it was being saved. Your edits have not been saved.",
                SchemaRevision = current.SchemaRevision,
                DesignRevision = current.DesignRevision
            };
        }
        catch (Exception exception)
        {
            return new ButterMorphDesignerSaveResult
            {
                Succeeded = false,
                Message = exception.Message
            };
        }
    }

    private async Task<CompensationPlanDefinition> GetCompensationPlan(string versionId)
    {
        if (_compensationPlanRepository is null)
            throw new InvalidOperationException("Compensation-plan storage is not configured.");
        return await _compensationPlanRepository.GetByVersionId(new Id(Ulid.Parse(versionId)))
            ?? throw new InvalidOperationException("The orchestration version does not define a compensation plan.");
    }

    private static CompensationTaskDefinition FindCompensationTask(CompensationPlanDefinition plan, string taskId)
        => plan.StageDefinitions.SelectMany(stage => stage.TaskDefinitions)
            .SingleOrDefault(task => task.Id == new Id(Ulid.Parse(taskId)))
            ?? throw new InvalidOperationException("The compensation task was not found.");

    private ButterMorphDesignerLoadResult LoadTransformation(
        OrchestrationSchemaContext schemaContext,
        string initialDsl)
    {
        var diagnostics = new List<string>();
        AddMissingSnapshotDiagnostics(schemaContext, diagnostics);

        var sources = ImportSources(schemaContext, diagnostics);
        var target = ImportTarget(schemaContext, diagnostics);

        if (target is null)
        {
            diagnostics.Add("The current task does not have a usable request schema target.");
        }

        // Do not replace an existing catalog with a partial snapshot if a binding
        // could not be loaded. A deliberately absent target is still complete.
        var complete = sources.Count == schemaContext.Sources.Count &&
            (target is not null || schemaContext.Target?.SchemaBinding is null);

        return new ButterMorphDesignerLoadResult
        {
            SourceSchemas = complete ? sources : new Dictionary<string, IStructureSchema>(StringComparer.Ordinal),
            SourceMetadata = complete ? _sourceMetadataFactory.Create(schemaContext) : new Dictionary<string, ButterMorphDesignerSourceMetadata>(StringComparer.Ordinal),
            TargetSchema = complete ? target : null,
            HasSchemaSnapshot = complete,
            InitialDslContent = initialDsl ?? string.Empty,
            SchemaRevision = complete ? schemaContext.Signature : string.Empty,
            DesignRevision = OrchestrationButterMorphRevisions.ForDesign(initialDsl),
            ShowSchemaActions = false,
            Message = diagnostics.Count == 0 ? string.Empty : string.Join(Environment.NewLine, diagnostics)
        };
    }

    private static void AddMissingSnapshotDiagnostics(OrchestrationSchemaContext schemaContext, ICollection<string> diagnostics)
    {
        if (schemaContext?.Target?.SchemaBinding is null)
        {
            diagnostics.Add("The current task does not define a request schema target.");
        }
        else if (schemaContext.Target.SchemaBinding.Snapshot is null)
        {
            diagnostics.Add(BuildMissingSnapshotMessage("Target", schemaContext.Target.Alias, schemaContext.Target.SchemaBinding));
        }

        if (schemaContext?.Sources is null)
        {
            return;
        }

        foreach (var source in schemaContext.Sources.Where(source => source.SchemaBinding?.Snapshot is null))
        {
            diagnostics.Add(BuildMissingSnapshotMessage("Source", source.Alias, source.SchemaBinding));
        }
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

    private IStructureSchema ImportTarget(OrchestrationSchemaContext schemaContext, ICollection<string> diagnostics)
    {
        if (schemaContext.Target?.SchemaBinding?.Snapshot is null)
        {
            return null;
        }

        if (_schemaImporter.TryImport(schemaContext.Target.SchemaBinding, out var schema, out var message))
        {
            return schema;
        }

        diagnostics.Add($"{schemaContext.Target.Alias}: {message}");
        return null;
    }

    private static string BuildMissingSnapshotMessage(string role, string alias, SchemaBinding binding)
    {
        var contract = binding is null
            ? "unknown contract"
            : $"{binding.ContractKey} v{binding.ContractVersion}";
        return $"{role} '{alias}' does not have a stored schema snapshot for {contract}. Re-select the contract while the schema registry is available so Krackend can capture the snapshot.";
    }

    private static string BuildLoadFailureMessage(IReadOnlyCollection<string> diagnostics)
        => diagnostics is null || diagnostics.Count == 0
            ? "ButterMorph could not load the orchestration schema context."
            : string.Join(Environment.NewLine, diagnostics.Distinct(StringComparer.Ordinal));

    private static TransformationDefinition CreateTransformation(
        string dsl,
        string sourceContextHash,
        string targetSchemaHash)
    {
        if (string.IsNullOrWhiteSpace(dsl))
        {
            return null;
        }

        return new TransformationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration
            {
                Dsl = dsl,
                SourceContextHash = sourceContextHash ?? string.Empty,
                TargetSchemaHash = targetSchemaHash ?? string.Empty,
                SemanticDiagnosticsJson = "{}"
            }
        };
    }

    private static string GetTargetSchemaHash(OrchestrationSchemaContext schemaContext)
        => schemaContext.Target?.SchemaBinding?.Snapshot?.ContentHash ?? string.Empty;

    private static ButterMorphDesignerSaveResult CreateSaveResult(bool updated, string label, string schemaRevision, string dsl)
        => new()
        {
            Succeeded = updated,
            Message = updated ? $"{label} saved." : $"{label} could not be saved.",
            SchemaRevision = updated ? schemaRevision : string.Empty,
            DesignRevision = updated ? OrchestrationButterMorphRevisions.ForDesign(dsl) : string.Empty
        };

    private static ButterMorphDesignerLoadResult CreateLoadFailure(string message)
        => new()
        {
            SourceSchemas = new Dictionary<string, IStructureSchema>(StringComparer.Ordinal),
            TargetSchema = null,
            InitialDslContent = string.Empty,
            ShowSchemaActions = false,
            Message = message
        };
}
