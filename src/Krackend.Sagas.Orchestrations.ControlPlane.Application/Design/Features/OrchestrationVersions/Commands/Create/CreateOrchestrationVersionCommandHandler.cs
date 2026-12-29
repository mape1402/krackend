using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Handles create orchestration version command requests.
/// </summary>
public sealed class CreateOrchestrationVersionCommandHandler : IRequestHandler<CreateOrchestrationVersionCommand, string>
{
    private readonly IOrchestrationVersionRepository _repository;
    private readonly IStageRepository _stageRepository;
    private readonly ITaskRepository _taskRepository;
    private readonly IParallelGroupRepository _parallelGroupRepository;
    private readonly IBranchRuleRepository _branchRuleRepository;
    private readonly ITriggerBindingRepository _triggerBindingRepository;
    private readonly IVariableDefinitionRepository _variableDefinitionRepository;
    private readonly IOrchestrationVersionArtifactSnapshotBuilder _snapshotBuilder;
    private readonly IControlPlaneUnitOfWork _unitOfWork;
    private readonly ICompensationPlanRepository _compensationPlanRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="CreateOrchestrationVersionCommandHandler"/> class.
    /// </summary>
    /// <param name="repository">Repository dependency.</param>
    public CreateOrchestrationVersionCommandHandler(
        IOrchestrationVersionRepository repository,
        IStageRepository stageRepository,
        ITaskRepository taskRepository,
        IParallelGroupRepository parallelGroupRepository,
        IBranchRuleRepository branchRuleRepository,
        ITriggerBindingRepository triggerBindingRepository,
        IVariableDefinitionRepository variableDefinitionRepository,
        IOrchestrationVersionArtifactSnapshotBuilder snapshotBuilder,
        IControlPlaneUnitOfWork unitOfWork,
        ICompensationPlanRepository compensationPlanRepository = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
        _taskRepository = taskRepository ?? throw new ArgumentNullException(nameof(taskRepository));
        _parallelGroupRepository = parallelGroupRepository ?? throw new ArgumentNullException(nameof(parallelGroupRepository));
        _branchRuleRepository = branchRuleRepository ?? throw new ArgumentNullException(nameof(branchRuleRepository));
        _triggerBindingRepository = triggerBindingRepository ?? throw new ArgumentNullException(nameof(triggerBindingRepository));
        _variableDefinitionRepository = variableDefinitionRepository ?? throw new ArgumentNullException(nameof(variableDefinitionRepository));
        _snapshotBuilder = snapshotBuilder ?? throw new ArgumentNullException(nameof(snapshotBuilder));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _compensationPlanRepository = compensationPlanRepository;
    }

    /// <summary>
    /// Handles the request.
    /// </summary>
    /// <param name="request">Request to process.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>Identifier or textual result of the operation.</returns>
    public async Task<string> Handle(CreateOrchestrationVersionCommand request, CancellationToken cancellationToken)
    {
        Id id = Id.New();
        var orchestrationDefinitionId = PrimitiveParser.ParseId(request.OrchestrationDefinitionId);
        OrchestrationVersion model = new()
        {
            Id = id,
            OrchestrationDefinitionId = orchestrationDefinitionId,
            Version = null,
            Status = OrchestrationVersionStatus.Draft,
            VersionLabel = string.Empty,
            Description = string.Empty,
            Checksum = new Checksum($"draft:{id}"),
            DraftSlot = $"open:{orchestrationDefinitionId}",
            Notes = string.Empty,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = request.CreatedBy,
            ApprovedOnUtc = default,
            ApprovedBy = string.Empty,
            UpdatedOnUtc = default,
            UpdatedBy = string.Empty,
        };

        await _unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            await _repository.Create(model, token);
            await ClonePreviousVersionRoadmap(model, token);
        }, cancellationToken);

        return id.ToString();
    }

    private async Task ClonePreviousVersionRoadmap(OrchestrationVersion targetVersion, CancellationToken cancellationToken)
    {
        var source = await GetSourceVersionSnapshot(targetVersion, cancellationToken);
        if (source is null)
        {
            return;
        }

        if (source.SwitchGates is { Count: > 0 })
            throw new InvalidOperationException("Versions with switch gates cannot be cloned until switch identity remapping is supported.");

        targetVersion.MaxInstanceDurationSeconds = source.MaxInstanceDurationSeconds;
        targetVersion.IdleDurationSeconds = source.IdleDurationSeconds;
        await _repository.Update(targetVersion, cancellationToken);

        var triggerIdMap = await CloneTriggers(targetVersion.Id, source, cancellationToken);
        await CloneVariables(targetVersion.Id, source, cancellationToken);
        var idMaps = await CloneStagesGroupsAndTasks(targetVersion.Id, source, cancellationToken);
        var localIds = new Dictionary<Id, Id> { [source.Id] = targetVersion.Id };
        foreach (var pair in triggerIdMap) localIds[pair.Key] = pair.Value;
        foreach (var pair in idMaps.StageIds) localIds[pair.Key] = pair.Value;
        foreach (var pair in idMaps.TaskIds) localIds[pair.Key] = pair.Value;
        var (gates, gateIds) = NormalizationGateRemapper.Copy(source.NormalizationGates, localIds);
        if (source.NormalizationGates is not null) targetVersion.NormalizationGates = gates;
        if (source.TriggerPathGraph is not null)
        {
            Id RemapNode(Id id) => idMaps.StageIds.TryGetValue(id, out var stage) ? stage
                : idMaps.TaskIds.TryGetValue(id, out var task) ? task
                : gateIds.TryGetValue(id, out var gate) ? gate
                : throw new InvalidOperationException("Trigger graph references an unknown stage, task or gate.");
            Id RemapTrigger(Id id) => triggerIdMap.TryGetValue(id, out var trigger) ? trigger
                : throw new InvalidOperationException("Trigger graph references an unknown trigger.");
            var graph = source.TriggerPathGraph;
            targetVersion.TriggerPathGraph = new TriggerPathGraphArtifact(
                graph.Nodes.Select(RemapNode).ToArray(),
                graph.Edges.Select(edge => new TriggerPathEdgeArtifact(RemapNode(edge.From), RemapNode(edge.To))).ToArray(),
                graph.Entries.Select(entry => new TriggerPathEntryArtifact(RemapTrigger(entry.Trigger), RemapNode(entry.Entry))).ToArray())
            {
                Terminals = graph.Terminals?.Select(terminal => new TriggerPathTerminalArtifact(RemapNode(terminal.Node), terminal.Outcome)).ToArray()
            };
        }
        if (source.TriggerPathGraph is not null || source.NormalizationGates is not null)
            await _repository.Update(targetVersion, cancellationToken);
        await CloneBranchRules(source, idMaps, cancellationToken);
        await CloneCompensationPlan(targetVersion.Id, source, triggerIdMap, idMaps, cancellationToken);
    }

    private async Task<OrchestrationVersion> GetSourceVersionSnapshot(OrchestrationVersion targetVersion, CancellationToken cancellationToken)
    {
        var previousVersion = await _repository.GetLatestByOrchestrationDefinitionId(
            targetVersion.OrchestrationDefinitionId,
            targetVersion.Id,
            cancellationToken);

        return previousVersion is null
            ? null
            : await _snapshotBuilder.Build(previousVersion, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<Id, Id>> CloneTriggers(
        Id targetVersionId,
        OrchestrationVersion source,
        CancellationToken cancellationToken)
    {
        var triggerIdMap = new Dictionary<Id, Id>();
        foreach (var trigger in source.TriggerBindings ?? Enumerable.Empty<TriggerBinding>())
        {
            var triggerId = Id.New();
            triggerIdMap[trigger.Id] = triggerId;
            await _triggerBindingRepository.Create(new TriggerBinding
            {
                Id = triggerId,
                OrchestrationVersionId = targetVersionId,
                Key = trigger.Key,
                TriggerType = trigger.TriggerType,
                TriggerChannel = trigger.TriggerChannel,
                IsEnabled = trigger.IsEnabled,
                Description = trigger.Description,
                CompensationDefinition = trigger.CompensationDefinition,
            }, cancellationToken);
        }

        return triggerIdMap;
    }

    private async Task CloneVariables(Id targetVersionId, OrchestrationVersion source, CancellationToken cancellationToken)
    {
        foreach (var variable in source.VariableDefinitions ?? Enumerable.Empty<VariableDefinition>())
        {
            await _variableDefinitionRepository.Create(new VariableDefinition
            {
                Id = Id.New(),
                OrchestrationVersionId = targetVersionId,
                Key = variable.Key,
                DisplayName = variable.DisplayName,
                Description = variable.Description,
                Scope = variable.Scope,
                ValueType = variable.ValueType,
                DefaultValue = variable.DefaultValue,
                IsRequired = variable.IsRequired,
                IsSensitive = variable.IsSensitive,
            }, cancellationToken);
        }
    }

    private async Task<IdMaps> CloneStagesGroupsAndTasks(Id targetVersionId, OrchestrationVersion source, CancellationToken cancellationToken)
    {
        var stageIdMap = new Dictionary<Id, Id>();
        var taskIdMap = new Dictionary<Id, Id>();
        var groupIdMap = new Dictionary<Id, Id>();

        foreach (var stage in source.StageDefinitions.OrderBy(x => x.Order))
        {
            var newStageId = Id.New();
            stageIdMap[stage.Id] = newStageId;

            await _stageRepository.Create(new StageDefinition
            {
                Id = newStageId,
                OrchestrationVersionId = targetVersionId,
                Key = stage.Key,
                Name = stage.Name,
                Description = stage.Description,
                Order = stage.Order,
                IsEnabled = stage.IsEnabled,
                ExecutionCondition = stage.ExecutionCondition,
                HasExecutionCondition = stage.HasExecutionCondition,
            }, cancellationToken);

            await CloneParallelGroups(stage, newStageId, groupIdMap, cancellationToken);
            await CloneTasks(stage, newStageId, taskIdMap, groupIdMap, cancellationToken);
        }

        return new IdMaps(stageIdMap, taskIdMap, groupIdMap);
    }

    private async Task CloneParallelGroups(
        StageDefinition sourceStage,
        Id targetStageId,
        IDictionary<Id, Id> groupIdMap,
        CancellationToken cancellationToken)
    {
        foreach (var group in sourceStage.ParallelGroups ?? Enumerable.Empty<ParallelGroupDefinition>())
        {
            var newGroupId = Id.New();
            groupIdMap[group.Id] = newGroupId;

            await _parallelGroupRepository.Create(new ParallelGroupDefinition
            {
                Id = newGroupId,
                StageDefinitionId = targetStageId,
                Name = group.Name,
                Order = group.Order,
                JoinPolicy = group.JoinPolicy,
                MaxParallelAgents = group.MaxParallelAgents,
                ExecutionCondition = group.ExecutionCondition,
                HasExecutionCondition = group.HasExecutionCondition,
            }, cancellationToken);
        }
    }

    private async Task CloneTasks(
        StageDefinition sourceStage,
        Id targetStageId,
        IDictionary<Id, Id> taskIdMap,
        IReadOnlyDictionary<Id, Id> groupIdMap,
        CancellationToken cancellationToken)
    {
        foreach (var task in (sourceStage.TaskDefinitions ?? new List<TaskDefinition>()).OrderBy(x => x.Order))
        {
            var newTaskId = Id.New();
            taskIdMap[task.Id] = newTaskId;

            await _taskRepository.Create(new TaskDefinition
            {
                Id = newTaskId,
                StageDefinitionId = targetStageId,
                Key = task.Key,
                Name = task.Name,
                Order = task.Order,
                Notes = task.Notes,
                Kind = task.Kind,
                ExecutionMode = task.ExecutionMode,
                ParallelGroupId = task.ParallelGroupId.HasValue && groupIdMap.TryGetValue(task.ParallelGroupId.Value, out var mappedGroupId)
                    ? mappedGroupId
                    : null,
                ExecutionCondition = task.ExecutionCondition,
                HasExecutionCondition = task.HasExecutionCondition,
                Transformation = task.Transformation,
                HasTransformation = task.HasTransformation,
                Configuration = task.Configuration,
                RetryPolicy = task.RetryPolicy,
                TimeoutPolicy = task.TimeoutPolicy,
                OnErrorPolicy = task.OnErrorPolicy,
                CompensationDefinition = task.CompensationDefinition,
                DispatchType = task.DispatchType,
                IsEnabled = task.IsEnabled,
            }, cancellationToken);
        }
    }

    private async Task CloneBranchRules(OrchestrationVersion source, IdMaps idMaps, CancellationToken cancellationToken)
    {
        foreach (var stage in source.StageDefinitions.OrderBy(x => x.Order))
        {
            foreach (var rule in stage.BranchRules ?? Enumerable.Empty<BranchRuleDefinition>())
            {
                await _branchRuleRepository.Create(new BranchRuleDefinition
                {
                    Id = Id.New(),
                    FromType = rule.FromType,
                    FromId = RemapElementId(rule.FromType, rule.FromId, idMaps.StageIds, idMaps.TaskIds),
                    Condition = rule.Condition,
                    NavigateToType = rule.NavigateToType,
                    NavigateToId = RemapElementId(rule.NavigateToType, rule.NavigateToId, idMaps.StageIds, idMaps.TaskIds),
                }, cancellationToken);
            }
        }
    }

    private async Task CloneCompensationPlan(
        Id targetVersionId,
        OrchestrationVersion source,
        IReadOnlyDictionary<Id, Id> triggerIdMap,
        IdMaps forwardIdMaps,
        CancellationToken cancellationToken)
    {
        if (_compensationPlanRepository is null || source.CompensationPlan is null)
        {
            return;
        }

        var sourcePlan = source.CompensationPlan;
        var planId = Id.New();
        var stageIdMap = sourcePlan.StageDefinitions.ToDictionary(stage => stage.Id, _ => Id.New());
        var taskIdMap = sourcePlan.StageDefinitions
            .SelectMany(stage => stage.TaskDefinitions)
            .ToDictionary(task => task.Id, _ => Id.New());
        var groupIdMap = sourcePlan.StageDefinitions
            .SelectMany(stage => stage.ParallelGroups)
            .ToDictionary(group => group.Id, _ => Id.New());
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = targetVersionId,
            StageDefinitions = sourcePlan.StageDefinitions.Select(stage => new CompensationStageDefinition
            {
                Id = stageIdMap[stage.Id],
                CompensationPlanId = planId,
                ForwardStageId = stage.ForwardStageId.HasValue
                    ? forwardIdMaps.StageIds.GetValueOrDefault(stage.ForwardStageId.Value)
                    : null,
                InsertBeforeForwardStageId = stage.InsertBeforeForwardStageId.HasValue
                    ? forwardIdMaps.StageIds.GetValueOrDefault(stage.InsertBeforeForwardStageId.Value)
                    : null,
                Key = stage.Key,
                Name = stage.Name,
                Description = stage.Description,
                Order = stage.Order,
                IsEnabled = stage.IsEnabled,
                ExecutionCondition = stage.ExecutionCondition,
                HasExecutionCondition = stage.HasExecutionCondition,
                ParallelGroups = stage.ParallelGroups.Select(group => new CompensationParallelGroupDefinition
                {
                    Id = groupIdMap[group.Id],
                    CompensationStageDefinitionId = stageIdMap[stage.Id],
                    Order = group.Order,
                    ForwardParallelGroupId = group.ForwardParallelGroupId.HasValue
                        ? forwardIdMaps.GroupIds.GetValueOrDefault(group.ForwardParallelGroupId.Value)
                        : null,
                    InsertBeforeForwardTaskId = group.InsertBeforeForwardTaskId.HasValue
                        ? forwardIdMaps.TaskIds.GetValueOrDefault(group.InsertBeforeForwardTaskId.Value)
                        : null,
                    Name = group.Name,
                    JoinPolicy = group.JoinPolicy,
                    MaxParallelAgents = group.MaxParallelAgents,
                    ExecutionCondition = group.ExecutionCondition,
                    HasExecutionCondition = group.HasExecutionCondition
                }).ToList(),
                TaskDefinitions = stage.TaskDefinitions.Select(task => new CompensationTaskDefinition
                {
                    Id = taskIdMap[task.Id],
                    CompensationStageDefinitionId = stageIdMap[stage.Id],
                    Key = task.Key,
                    Name = task.Name,
                    Order = task.Order,
                    Notes = task.Notes,
                    Kind = task.Kind,
                    ExecutionMode = task.ExecutionMode,
                    ParallelGroupId = task.ParallelGroupId.HasValue
                        ? groupIdMap.GetValueOrDefault(task.ParallelGroupId.Value)
                        : null,
                    InsertBeforeForwardTaskId = task.InsertBeforeForwardTaskId.HasValue
                        ? forwardIdMaps.TaskIds.GetValueOrDefault(task.InsertBeforeForwardTaskId.Value)
                        : null,
                    ExecutionCondition = task.ExecutionCondition,
                    HasExecutionCondition = task.HasExecutionCondition,
                    Transformation = task.Transformation,
                    HasTransformation = task.HasTransformation,
                    Configuration = task.Configuration,
                    RetryPolicy = task.RetryPolicy,
                    TimeoutPolicy = task.TimeoutPolicy,
                    OnErrorPolicy = task.OnErrorPolicy,
                    DispatchType = task.DispatchType,
                    IsEnabled = task.IsEnabled
                }).ToList(),
                BranchRules = stage.BranchRules.Select(rule => new CompensationBranchRuleDefinition
                {
                    Id = Id.New(),
                    CompensationStageDefinitionId = stageIdMap[stage.Id],
                    FromType = rule.FromType,
                    FromId = RemapElementId(rule.FromType, rule.FromId, stageIdMap, taskIdMap),
                    Condition = rule.Condition,
                    NavigateToType = rule.NavigateToType,
                    NavigateToId = RemapElementId(rule.NavigateToType, rule.NavigateToId, stageIdMap, taskIdMap)
                }).ToList()
            }).ToList(),
            Relations = sourcePlan.Relations.Select(relation => new CompensationRelation
            {
                Id = Id.New(),
                CompensationPlanId = planId,
                ForwardElementType = relation.ForwardElementType,
                ForwardElementId = relation.ForwardElementType == ForwardElementType.Trigger
                    ? triggerIdMap.GetValueOrDefault(relation.ForwardElementId)
                    : forwardIdMaps.TaskIds.GetValueOrDefault(relation.ForwardElementId),
                CompensationTaskId = taskIdMap[relation.CompensationTaskId],
                ActivationPolicy = relation.ActivationPolicy
            }).ToList()
        };
        await _compensationPlanRepository.Upsert(plan, cancellationToken);
    }

    private static Id RemapElementId(
        ElementType elementType,
        Id sourceId,
        IReadOnlyDictionary<Id, Id> stageIdMap,
        IReadOnlyDictionary<Id, Id> taskIdMap)
    {
        return elementType switch
        {
            ElementType.Stage when stageIdMap.TryGetValue(sourceId, out var newStageId) => newStageId,
            ElementType.Task when taskIdMap.TryGetValue(sourceId, out var newTaskId) => newTaskId,
            _ => sourceId,
        };
    }

    private sealed record IdMaps(
        IReadOnlyDictionary<Id, Id> StageIds,
        IReadOnlyDictionary<Id, Id> TaskIds,
        IReadOnlyDictionary<Id, Id> GroupIds);
}


