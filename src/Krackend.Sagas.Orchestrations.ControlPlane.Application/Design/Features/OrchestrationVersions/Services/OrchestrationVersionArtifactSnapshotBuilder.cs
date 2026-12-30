using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Builds a complete orchestration version snapshot ready to be serialized as an artifact.
/// </summary>
public sealed class OrchestrationVersionArtifactSnapshotBuilder : IOrchestrationVersionArtifactPreparationBuilder
{
    private readonly ITriggerBindingRepository _triggerBindingRepository;
    private readonly IVariableDefinitionRepository _variableDefinitionRepository;
    private readonly IStageRepository _stageRepository;
    private readonly ITaskRepository _taskRepository;
    private readonly IParallelGroupRepository _parallelGroupRepository;
    private readonly IBranchRuleRepository _branchRuleRepository;
    private readonly IOrchestrationSchemaBindingSnapshotResolver _schemaBindingSnapshotResolver;
    private readonly IMetadataDescriptorRepository _metadataDescriptorRepository;
    private readonly ICompensationPlanRepository _compensationPlanRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationVersionArtifactSnapshotBuilder"/> class.
    /// </summary>
    public OrchestrationVersionArtifactSnapshotBuilder(
        ITriggerBindingRepository triggerBindingRepository,
        IVariableDefinitionRepository variableDefinitionRepository,
        IStageRepository stageRepository,
        ITaskRepository taskRepository,
        IParallelGroupRepository parallelGroupRepository,
        IBranchRuleRepository branchRuleRepository,
        IOrchestrationSchemaBindingSnapshotResolver schemaBindingSnapshotResolver,
        IMetadataDescriptorRepository metadataDescriptorRepository = null,
        ICompensationPlanRepository compensationPlanRepository = null)
    {
        _triggerBindingRepository = triggerBindingRepository ?? throw new ArgumentNullException(nameof(triggerBindingRepository));
        _variableDefinitionRepository = variableDefinitionRepository ?? throw new ArgumentNullException(nameof(variableDefinitionRepository));
        _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
        _taskRepository = taskRepository ?? throw new ArgumentNullException(nameof(taskRepository));
        _parallelGroupRepository = parallelGroupRepository ?? throw new ArgumentNullException(nameof(parallelGroupRepository));
        _branchRuleRepository = branchRuleRepository ?? throw new ArgumentNullException(nameof(branchRuleRepository));
        _schemaBindingSnapshotResolver = schemaBindingSnapshotResolver ?? throw new ArgumentNullException(nameof(schemaBindingSnapshotResolver));
        _metadataDescriptorRepository = metadataDescriptorRepository;
        _compensationPlanRepository = compensationPlanRepository;
    }

    /// <summary>
    /// Builds a complete snapshot of the specified orchestration version.
    /// </summary>
    /// <param name="version">Version to snapshot.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The complete orchestration version snapshot.</returns>
    public async Task<OrchestrationVersion> Build(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        await Hydrate(version, false, cancellationToken);
        new OrchestrationMessagingBindingValidationService().EnsureValid(version);
        await _schemaBindingSnapshotResolver.ResolveAsync(version, cancellationToken);
        ValidateCompensationPlan(version);
        ValidateSnapshot(version);
        return version;
    }

    /// <inheritdoc />
    public async Task<OrchestrationVersionArtifactPreparation> Prepare(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        cancellationToken.ThrowIfCancellationRequested();
        var owned = OrchestrationSnapshotSerialization.Copy(version);
        await Hydrate(owned, true, cancellationToken);
        new OrchestrationMessagingBindingValidationService().EnsureValid(owned);
        var diagnosticsAvailable = _schemaBindingSnapshotResolver is IOrchestrationSchemaBindingDiagnosticResolver;
        IReadOnlyList<BindingReferenceDiagnostic> diagnostics;
        if (_schemaBindingSnapshotResolver is IOrchestrationSchemaBindingDiagnosticResolver resolver)
        {
            diagnostics = await resolver.ResolveWithDiagnosticsAsync(owned, cancellationToken);
        }
        else
        {
            await _schemaBindingSnapshotResolver.ResolveAsync(owned, cancellationToken);
            diagnostics = [new(nameof(OrchestrationVersion), "SchemaResolutionDiagnosticsUnavailable",
                "This schema resolver does not report lookup diagnostics. Verify external schema references before activating the artifact.",
                BindingDiagnosticSeverity.Warning)];
        }
        ValidateCompensationPlan(owned);
        ValidateSnapshot(owned);
        cancellationToken.ThrowIfCancellationRequested();
        return new(owned, diagnostics, diagnosticsAvailable);
    }

    private static T Own<T>(T value, bool isolate)
        => isolate && value is not null ? OrchestrationSnapshotSerialization.Copy(value) : value;

    private async Task Hydrate(OrchestrationVersion version, bool isolate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);

        version.TriggerBindings = Own((await _triggerBindingRepository.GetAll(version.Id, cancellationToken)).ToList(), isolate)
            .OrderBy(x => x.Key)
            .ToList();
        version.VariableDefinitions = Own((await _variableDefinitionRepository.GetAll(version.Id, cancellationToken)).ToList(), isolate)
            .OrderBy(x => x.Key)
            .ToList();
        version.MetadataDescriptors = _metadataDescriptorRepository is null
            ? new List<MetadataDescriptor>()
            : Own((await _metadataDescriptorRepository.GetAllDescriptors(cancellationToken)).ToList(), isolate)
                .OrderBy(x => x.Key)
                .ToList();
        version.StageDefinitions = Own((await _stageRepository.GetAll(version.Id, cancellationToken)).ToList(), isolate)
            .OrderBy(x => x.Order)
            .ToList();
        version.CompensationPlan = _compensationPlanRepository is null
            ? null
            : Own(await _compensationPlanRepository.GetByVersionId(version.Id, cancellationToken), isolate);

        foreach (var stage in version.StageDefinitions)
        {
            stage.TaskDefinitions = Own((await _taskRepository.GetAll(stage.Id, cancellationToken)).ToList(), isolate)
                .OrderBy(x => x.Order)
                .ToList();
            stage.ParallelGroups = Own((await _parallelGroupRepository.GetAll(stage.Id, cancellationToken)).ToList(), isolate)
                .OrderBy(x => x.Name)
                .ToList();
            stage.BranchRules = Own((await _branchRuleRepository.GetAll(stage.Id, cancellationToken)).ToList(), isolate)
                .ToList();
        }
    }

    /// <inheritdoc />
    public async Task<OrchestrationVersion> BuildForGraphEditing(
        OrchestrationVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        version.TriggerBindings = (await _triggerBindingRepository.GetAll(version.Id, cancellationToken)).ToList();
        version.StageDefinitions = (await _stageRepository.GetAll(version.Id, cancellationToken)).ToList();
        foreach (var stage in version.StageDefinitions)
            stage.TaskDefinitions = (await _taskRepository.GetAll(stage.Id, cancellationToken)).ToList();
        return version;
    }

    private static void ValidateCompensationPlan(OrchestrationVersion version)
    {
        var plan = version.CompensationPlan;
        if (plan is null)
        {
            return;
        }

        var stages = plan.StageDefinitions ?? [];
        var tasks = stages.SelectMany(x => x.TaskDefinitions ?? []).ToArray();
        var taskIds = tasks.Select(x => x.Id).ToHashSet();
        var forwardTaskIds = version.StageDefinitions.SelectMany(x => x.TaskDefinitions).Select(x => x.Id).ToHashSet();
        var triggerIds = version.TriggerBindings.Select(x => x.Id).ToHashSet();

        if (stages.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != stages.Count ||
            tasks.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != tasks.Length)
        {
            throw new InvalidOperationException("The compensation graph contains duplicate stage or task keys.");
        }

        foreach (var relation in plan.Relations ?? [])
        {
            var sourceExists = relation.ForwardElementType switch
            {
                ForwardElementType.Task => forwardTaskIds.Contains(relation.ForwardElementId),
                ForwardElementType.Trigger => triggerIds.Contains(relation.ForwardElementId),
                _ => false,
            };
            if (!sourceExists || !taskIds.Contains(relation.CompensationTaskId))
            {
                throw new InvalidOperationException($"Compensation relation '{relation.Id}' contains a dangling source or target.");
            }
        }

        foreach (var task in tasks.Where(x => x.IsEnabled))
        {
            if (task.Configuration is null)
            {
                throw new InvalidOperationException($"Compensation task '{task.Key}' does not have a configuration.");
            }
        }
    }

    private void ValidateSnapshot(OrchestrationVersion version)
    {
        if (!version.TriggerBindings.Any(x => x.IsEnabled) && version.TriggerPathGraph?.CallableEntries is not { Count: > 0 })
        {
            throw new InvalidOperationException($"Orchestration version '{version.Id}' does not have an enabled trigger.");
        }

        var enabledStages = version.StageDefinitions.Where(x => x.IsEnabled).ToArray();
        if (enabledStages.Length == 0 && version.TriggerPathGraph is null)
        {
            throw new InvalidOperationException($"Orchestration version '{version.Id}' does not have enabled stages.");
        }

        foreach (var stage in enabledStages)
        {
            if (version.TriggerPathGraph is null && !stage.TaskDefinitions.Any(x => x.IsEnabled))
            {
                throw new InvalidOperationException($"Stage '{stage.Key}' does not have enabled tasks.");
            }

            foreach (var task in stage.TaskDefinitions.Where(x => x.IsEnabled))
            {
                ValidateTask(task);
            }
        }
    }

    private void ValidateTask(TaskDefinition task)
    {
        if (task.Configuration is null)
        {
            throw new InvalidOperationException($"Task '{task.Key}' does not have a configuration.");
        }
    }
}
