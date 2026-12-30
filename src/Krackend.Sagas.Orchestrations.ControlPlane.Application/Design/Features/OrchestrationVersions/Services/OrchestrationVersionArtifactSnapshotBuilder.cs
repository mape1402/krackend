using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Builds a complete orchestration version snapshot ready to be serialized as an artifact.
/// </summary>
public sealed class OrchestrationVersionArtifactSnapshotBuilder : IOrchestrationVersionArtifactSnapshotBuilder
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

        version.TriggerBindings = (await _triggerBindingRepository.GetAll(version.Id, cancellationToken))
            .OrderBy(x => x.Key)
            .ToList();
        version.VariableDefinitions = (await _variableDefinitionRepository.GetAll(version.Id, cancellationToken))
            .OrderBy(x => x.Key)
            .ToList();
        version.MetadataDescriptors = _metadataDescriptorRepository is null
            ? new List<MetadataDescriptor>()
            : (await _metadataDescriptorRepository.GetAllDescriptors(cancellationToken))
                .OrderBy(x => x.Key)
                .ToList();
        version.StageDefinitions = (await _stageRepository.GetAll(version.Id, cancellationToken))
            .OrderBy(x => x.Order)
            .ToList();
        version.CompensationPlan = _compensationPlanRepository is null
            ? null
            : await _compensationPlanRepository.GetByVersionId(version.Id, cancellationToken);

        foreach (var stage in version.StageDefinitions)
        {
            stage.TaskDefinitions = (await _taskRepository.GetAll(stage.Id, cancellationToken))
                .OrderBy(x => x.Order)
                .ToList();
            stage.ParallelGroups = (await _parallelGroupRepository.GetAll(stage.Id, cancellationToken))
                .OrderBy(x => x.Name)
                .ToList();
            stage.BranchRules = (await _branchRuleRepository.GetAll(stage.Id, cancellationToken))
                .ToList();
        }

        await _schemaBindingSnapshotResolver.ResolveAsync(version, cancellationToken);
        ValidateCompensationPlan(version);
        ValidateSnapshot(version);
        return version;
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
