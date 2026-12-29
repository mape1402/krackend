using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Runtime.Metadata;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers
{
    internal sealed class CompensateInstanceDecisionHandler : IDecisionHandler<CompensateInstanceDecision>
    {
        private const string CompensationTerminalFailureMetadataKey = "Compensation.TerminalFailure";
        private const string CompensationDeliveryCommandMetadataKey = "Runtime.Compensation.Delivery.Command";
        private const string CompensationDeliveryTerminalFailureMetadataKey = "Runtime.Compensation.Delivery.TerminalFailure";
        private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

        private readonly IRuntimeArtifactResolver _artifactResolver;
        private readonly IOrchestrationInstanceRepository _instanceRepository;
        private readonly IStageExecutionRepository _stageRepository;
        private readonly ITaskExecutionRepository _taskRepository;
        private readonly ICompensationExecutionRepository _compensationRepository;
        private readonly IExecutionTransitionRepository _transitionRepository;
        private readonly IRemoteCommandDispatcher _dispatcher;
        private readonly ITaskRuntimeAdapterRegistry _adapterRegistry;
        private readonly IOrchestrationConditionEvaluator _conditionEvaluator;
        private readonly IOrchestrationPayloadContextFactory _payloadContextFactory;
        private readonly IOrchestrationTransformationExecutor _transformationExecutor;
        private readonly IOrchestrationPropagationMetadataStore _propagationMetadataStore;
        private readonly IRuntimeStateTransaction _stateTransaction;
        private readonly IOrchestrationDispatchCancellationCoordinator _dispatchCancellationCoordinator;
        private readonly IOrchestrationInstanceCoordinator _instanceCoordinator;
        private readonly ICompensationPlanExecutionRepository _compensationPlanRepository;

        public CompensateInstanceDecisionHandler(
            IRuntimeArtifactResolver artifactResolver,
            IOrchestrationInstanceRepository instanceRepository,
            IStageExecutionRepository stageRepository,
            ITaskExecutionRepository taskRepository,
            ICompensationExecutionRepository compensationRepository,
            IExecutionTransitionRepository transitionRepository,
            IRemoteCommandDispatcher dispatcher,
            ITaskRuntimeAdapterRegistry adapterRegistry,
            IOrchestrationConditionEvaluator conditionEvaluator,
            IOrchestrationPayloadContextFactory payloadContextFactory,
            IOrchestrationTransformationExecutor transformationExecutor,
            IOrchestrationPropagationMetadataStore propagationMetadataStore = null,
            IRuntimeStateTransaction stateTransaction = null,
            IOrchestrationDispatchCancellationCoordinator dispatchCancellationCoordinator = null,
            IOrchestrationInstanceCoordinator instanceCoordinator = null,
            ICompensationPlanExecutionRepository compensationPlanRepository = null)
        {
            _artifactResolver = artifactResolver ?? throw new ArgumentNullException(nameof(artifactResolver));
            _instanceRepository = instanceRepository ?? throw new ArgumentNullException(nameof(instanceRepository));
            _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
            _taskRepository = taskRepository ?? throw new ArgumentNullException(nameof(taskRepository));
            _compensationRepository = compensationRepository ?? throw new ArgumentNullException(nameof(compensationRepository));
            _transitionRepository = transitionRepository ?? throw new ArgumentNullException(nameof(transitionRepository));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _adapterRegistry = adapterRegistry ?? throw new ArgumentNullException(nameof(adapterRegistry));
            _conditionEvaluator = conditionEvaluator ?? throw new ArgumentNullException(nameof(conditionEvaluator));
            _payloadContextFactory = payloadContextFactory ?? throw new ArgumentNullException(nameof(payloadContextFactory));
            _transformationExecutor = transformationExecutor ?? throw new ArgumentNullException(nameof(transformationExecutor));
            _propagationMetadataStore = propagationMetadataStore ?? new DefaultOrchestrationPropagationMetadataStore();
            _stateTransaction = stateTransaction;
            _dispatchCancellationCoordinator = dispatchCancellationCoordinator;
            _instanceCoordinator = instanceCoordinator;
            _compensationPlanRepository = compensationPlanRepository;
        }

        public async Task HandleAsync(CompensateInstanceDecision decision, CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var instance = await _instanceRepository.GetById(decision.InstanceId, cancellationToken);
            if (instance.Metadata.ContainsKey("TriggerGraph.Parent") &&
                !instance.Metadata.ContainsKey("TriggerGraph.CascadeAuthorized") &&
                !IsCompensationTerminal(instance.Status))
            {
                instance.Status = OrchestrationInstanceStatus.Failed;
                instance.FailedOnUtc ??= now;
                instance.DispatchCancellationPending = true;
                await PersistStateAsync(token => _instanceRepository.Update(instance, token), cancellationToken);
                return;
            }
            if (IsCompensationTerminal(instance.Status) ||
                HasCompensationTerminalFailure(instance))
            {
                return;
            }

            var executions = await _taskRepository.GetByInstanceId(decision.InstanceId, cancellationToken);
            TaskExecution[] completedTasks;
            var resolvedArtifact = await _artifactResolver.ResolveAsync(decision.ArtifactId, cancellationToken);
            TriggerCompensationPath path = null;
            if (resolvedArtifact.Artifact.TriggerPathGraph is not null)
            {
                path = TriggerCompensationPath.Restore(instance, resolvedArtifact, executions,
                    await _stageRepository.GetByInstanceId(instance.Id, cancellationToken));
                completedTasks = path.Tasks;
            }
            else
            {
                if (TriggerEventJournalState.Read(instance) is not null)
                    throw new InvalidOperationException("A graph instance cannot compensate on a linear artifact.");
                completedTasks = executions.Where(x => x.Status == TaskExecutionStatus.Completed)
                    .OrderByDescending(x => x.CompletedOnUtc).ToArray();
            }
            var stageArtifacts = resolvedArtifact.Artifact.StageDefinitions
                .ToDictionary(x => x.Key, path is null ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

            if (instance.Status != OrchestrationInstanceStatus.Compensating ||
                (path is not null && instance.CompensationStartedOnUtc is null))
            {
                instance.Status = OrchestrationInstanceStatus.Compensating;
                instance.DispatchCancellationPending = true;
                instance.CompensationStartedOnUtc = now;
                instance.LastUpdatedOnUtc = now;
                await PersistStateAsync(
                    token => _instanceRepository.Update(instance, token),
                    cancellationToken);
            }

            if (_dispatchCancellationCoordinator is not null)
            {
                await _dispatchCancellationCoordinator.CancelPendingAsync(
                    instance,
                    "Orchestration instance entered compensation before this durable dispatch was published.",
                    cancellationToken);
            }

            if (resolvedArtifact.Artifact.CompensationPlan is not null)
            {
                await ExecuteExplicitCompensationPlanAsync(
                    instance,
                    resolvedArtifact,
                    completedTasks,
                    decision.Payload,
                    cancellationToken);
                return;
            }

            foreach (var task in completedTasks)
            {
                var stage = await _stageRepository.GetById(task.StageExecutionId, cancellationToken);
                if (!stageArtifacts.TryGetValue(stage.StageKey, out var stageArtifact))
                {
                    continue;
                }

                var taskArtifact = stageArtifact.TaskDefinitions.FirstOrDefault(candidate =>
                    string.Equals(candidate.Key, task.TaskKey, path is null ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

                if (taskArtifact?.LinkedCall is not null)
                {
                    taskArtifact = taskArtifact with
                    {
                        Compensation = new CompensationArtifact(TaskKind.Messaging, null, null,
                            taskArtifact.Configuration, null, null, TaskDispatchType.FireAndForget)
                    };
                }
                if (taskArtifact?.Compensation is null || taskArtifact.Compensation.Configuration is null)
                {
                    continue;
                }

                var dispatched = await ExecuteCompensationAsync(
                    instance,
                    resolvedArtifact,
                    stage.StageKey,
                    task.StageExecutionId,
                    task.TaskKey,
                    task.Id,
                    task,
                    taskArtifact with
                    {
                        Kind = taskArtifact.Compensation.CompensationTaskKind,
                        Transformation = taskArtifact.Compensation.Transformation,
                        Configuration = taskArtifact.Compensation.Configuration,
                        DispatchType = taskArtifact.Compensation.DispatchType,
                        OnErrorPolicy = ResolveCompensationOnErrorPolicy(taskArtifact.Compensation.OnErrorPolicy)
                    },
                    taskArtifact.Compensation,
                    "Task",
                    path is null ? decision.Payload : taskArtifact.LinkedCall is not null ? null :
                        TriggerPortState.Payload(instance, taskArtifact.Id, false)?.ToJsonString(),
                    cancellationToken);
                if (!dispatched)
                {
                    return;
                }
            }

            var trigger = path is not null ? path.Trigger : resolvedArtifact.Artifact.TriggerBindings?
                .FirstOrDefault(x =>
                    x.IsEnabled &&
                    x.TriggerChannel is EventTriggerChannelArtifact &&
                    x.Compensation?.Configuration is not null);
            if (trigger?.Compensation?.Configuration is not null)
            {
                var triggerKey = $"trigger:{trigger.Id}";
                var dispatched = await ExecuteCompensationAsync(
                    instance,
                    resolvedArtifact,
                    "trigger",
                    null,
                    triggerKey,
                    instance.Id,
                    null,
                    CreateTriggerCompensationTask(trigger, triggerKey),
                    trigger.Compensation,
                    "Trigger",
                    path is null ? decision.Payload : path.RawPayload,
                    cancellationToken);
                if (!dispatched)
                {
                    return;
                }
            }

            await CompleteInstanceCompensationAsync(
                instance,
                "Compensation executed in reverse order for completed tasks.",
                cancellationToken);
        }

        private async Task ExecuteExplicitCompensationPlanAsync(
            OrchestrationInstance instance,
            ResolvedOrchestrationArtifact resolvedArtifact,
            IReadOnlyCollection<TaskExecution> completedTasks,
            string fallbackPayload,
            CancellationToken cancellationToken)
        {
            var plan = resolvedArtifact.Artifact.CompensationPlan;
            if (_compensationPlanRepository is null)
            {
                await FailExplicitPlanAsync(
                    instance,
                    null,
                    "CompensationPlanRepositoryNotConfigured",
                    "The artifact contains an explicit compensation graph, but the runtime has no compensation-plan repository.",
                    cancellationToken);
                return;
            }

            var execution = await _compensationPlanRepository.TryGetByInstanceId(instance.Id, cancellationToken);
            if (execution is not null && string.Equals(execution.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                await CompleteInstanceCompensationAsync(
                    instance,
                    "The explicit compensation graph was already completed.",
                    cancellationToken);
                return;
            }

            if (execution is not null && string.Equals(execution.Status, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (execution is null)
            {
                var now = DateTime.UtcNow;
                execution = new CompensationPlanExecution
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    RuntimeArtifactId = resolvedArtifact.RuntimeArtifact.Id,
                    CompensationPlanId = plan.Id,
                    Status = "Running",
                    StartedOnUtc = now,
                    LastUpdatedOnUtc = now
                };
                await PersistStateAsync(async token =>
                {
                    await _compensationPlanRepository.Create(execution, token);
                    await _transitionRepository.Create(new ExecutionTransition
                    {
                        Id = Id.NewDistributed(),
                        OrchestrationInstanceId = instance.Id,
                        TransitionType = "CompensationPlanStarted",
                        FromStatus = string.Empty,
                        ToStatus = "Running",
                        OccurredOnUtc = now,
                        Message = $"Explicit compensation plan '{plan.Id}' started.",
                        ProducedBy = nameof(CompensateInstanceDecisionHandler)
                    }, token);
                }, cancellationToken);
            }

            var forwardState = await BuildForwardExecutionStateAsync(
                resolvedArtifact.Artifact,
                completedTasks,
                instance,
                cancellationToken);
            var stages = (plan.StageDefinitions ?? [])
                .Where(stage => stage.IsEnabled)
                .OrderBy(stage => stage.Order)
                .ThenBy(stage => stage.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var stageIndex = 0;
            var visitedStages = new HashSet<Id>();

            while (stageIndex < stages.Length)
            {
                var stage = stages[stageIndex];
                if (!visitedStages.Add(stage.Id))
                {
                    await FailExplicitPlanAsync(
                        instance,
                        execution,
                        "CompensationBranchCycleDetected",
                        $"The compensation graph revisited stage '{stage.Key}'. Cyclic compensation branches are not supported.",
                        cancellationToken);
                    return;
                }

                var stageCondition = await EvaluateExplicitConditionAsync(
                    instance,
                    resolvedArtifact.Artifact,
                    stage.ExecutionCondition,
                    stage.Key,
                    stage.Key,
                    "CompensationStage",
                    cancellationToken);
                if (!stageCondition.Succeeded)
                {
                    await FailExplicitPlanAsync(
                        instance,
                        execution,
                        stageCondition.ErrorCode,
                        stageCondition.ErrorMessage,
                        cancellationToken);
                    return;
                }

                var nextStageIndex = stageIndex + 1;
                var branchSelected = false;
                if (stageCondition.ShouldExecute)
                {
                    var orderedTasks = (stage.TaskDefinitions ?? [])
                        .Where(task => task.IsEnabled)
                        .OrderBy(task => task.Order)
                        .ThenBy(task => task.Key, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    var processedGroups = new HashSet<Id>();
                    foreach (var task in orderedTasks)
                    {
                        ParallelGroupArtifact parallelGroup = null;
                        IReadOnlyCollection<CompensationTaskArtifact> taskBatch = [task];
                        if (task.ParallelGroupId.HasValue)
                        {
                            if (!processedGroups.Add(task.ParallelGroupId.Value))
                            {
                                continue;
                            }

                            parallelGroup = (stage.ParallelGroups ?? [])
                                .FirstOrDefault(group => group.Id == task.ParallelGroupId.Value);
                            if (parallelGroup is null)
                            {
                                await FailExplicitPlanAsync(
                                    instance,
                                    execution,
                                    "CompensationParallelGroupMissing",
                                    $"Compensation task '{task.Key}' references a parallel group that does not exist in stage '{stage.Key}'.",
                                    cancellationToken);
                                return;
                            }

                            taskBatch = orderedTasks
                                .Where(candidate => candidate.ParallelGroupId == parallelGroup.Id)
                                .ToArray();
                        }

                        if (parallelGroup?.ExecutionCondition?.IsEnabled == true)
                        {
                            var groupKey = string.IsNullOrWhiteSpace(parallelGroup.Name)
                                ? parallelGroup.Id.ToString()
                                : parallelGroup.Name;
                            var groupCondition = await EvaluateExplicitConditionAsync(
                                instance,
                                resolvedArtifact.Artifact,
                                parallelGroup.ExecutionCondition,
                                stage.Key,
                                groupKey,
                                "CompensationParallelGroup",
                                cancellationToken);
                            if (!groupCondition.Succeeded)
                            {
                                await FailExplicitPlanAsync(
                                    instance,
                                    execution,
                                    groupCondition.ErrorCode,
                                    groupCondition.ErrorMessage,
                                    cancellationToken);
                                return;
                            }

                            if (!groupCondition.ShouldExecute)
                            {
                                await _transitionRepository.Create(new ExecutionTransition
                                {
                                    Id = Id.NewDistributed(),
                                    OrchestrationInstanceId = instance.Id,
                                    TransitionType = "CompensationParallelGroupSkipped",
                                    FromStatus = "Pending",
                                    ToStatus = "Skipped",
                                    OccurredOnUtc = DateTime.UtcNow,
                                    Message = $"Compensation parallel group '{groupKey}' was skipped because its execution condition evaluated to false.",
                                    ProducedBy = nameof(CompensateInstanceDecisionHandler),
                                    Payload = new JsonObject { ["ParallelGroupId"] = parallelGroup.Id.ToString() }
                                }, cancellationToken);
                                continue;
                            }
                        }

                        var preparedBatch = parallelGroup is null ? null : new List<PreparedCompensationDispatch>();
                        var executedTasks = new List<CompensationTaskArtifact>();
                        foreach (var batchTask in taskBatch)
                        {
                            if (!IsExplicitTaskEligible(plan, batchTask, forwardState))
                            {
                                continue;
                            }

                            executedTasks.Add(batchTask);
                            var sourceTask = ResolveRelatedForwardTask(plan, batchTask, forwardState);
                            var compensation = CreateExplicitCompensationArtifact(batchTask);
                            var dispatched = await ExecuteCompensationAsync(
                                instance,
                                resolvedArtifact,
                                stage.Key,
                                null,
                                batchTask.Key,
                                sourceTask?.Id,
                                sourceTask,
                                CreateExplicitTransformationTask(batchTask),
                                compensation,
                                "CompensationTask",
                                fallbackPayload,
                                cancellationToken,
                                execution.Id,
                                batchTask.Id,
                                preparedBatch);
                            if (!dispatched)
                            {
                                await PersistIncompleteExplicitPlanAsync(instance, execution, cancellationToken);
                                return;
                            }
                        }

                        if (preparedBatch is not null &&
                            !await DispatchPreparedCompensationBatchAsync(
                                preparedBatch,
                                parallelGroup.MaxParallelAgents,
                                cancellationToken))
                        {
                            await PersistIncompleteExplicitPlanAsync(instance, execution, cancellationToken);
                            return;
                        }

                        foreach (var executedTask in executedTasks)
                        {
                            var branch = await ResolveExplicitBranchAsync(
                                instance,
                                resolvedArtifact.Artifact,
                                stages,
                                stage,
                                ElementType.Task,
                                executedTask.Id,
                                executedTask.Key,
                                cancellationToken);
                            if (!branch.Succeeded)
                            {
                                await FailExplicitPlanAsync(
                                    instance,
                                    execution,
                                    branch.ErrorCode,
                                    branch.ErrorMessage,
                                    cancellationToken);
                                return;
                            }

                            if (branch.TargetStageIndex.HasValue)
                            {
                                nextStageIndex = branch.TargetStageIndex.Value;
                                branchSelected = true;
                                break;
                            }
                        }

                        if (branchSelected) break;
                    }
                }

                if (!branchSelected)
                {
                    var branch = await ResolveExplicitBranchAsync(
                        instance,
                        resolvedArtifact.Artifact,
                        stages,
                        stage,
                        ElementType.Stage,
                        stage.Id,
                        stage.Key,
                        cancellationToken);
                    if (!branch.Succeeded)
                    {
                        await FailExplicitPlanAsync(
                            instance,
                            execution,
                            branch.ErrorCode,
                            branch.ErrorMessage,
                            cancellationToken);
                        return;
                    }

                    if (branch.TargetStageIndex.HasValue)
                    {
                        nextStageIndex = branch.TargetStageIndex.Value;
                    }
                }

                stageIndex = nextStageIndex;
            }

            var completedOnUtc = DateTime.UtcNow;
            execution.Status = "Completed";
            execution.CompletedOnUtc = completedOnUtc;
            execution.LastUpdatedOnUtc = completedOnUtc;
            await PersistStateAsync(async token =>
            {
                await _compensationPlanRepository.Update(execution, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    TransitionType = "CompensationPlanCompleted",
                    FromStatus = "Running",
                    ToStatus = "Completed",
                    OccurredOnUtc = completedOnUtc,
                    Message = $"Explicit compensation plan '{plan.Id}' completed.",
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
            await CompleteInstanceCompensationAsync(
                instance,
                "The explicit compensation graph completed.",
                cancellationToken);
        }

        private async Task PersistIncompleteExplicitPlanAsync(
            OrchestrationInstance instance,
            CompensationPlanExecution execution,
            CancellationToken cancellationToken)
        {
            execution.LastUpdatedOnUtc = DateTime.UtcNow;
            if (HasCompensationTerminalFailure(instance))
            {
                execution.Status = "Failed";
                execution.ErrorMessage = instance.ErrorSummary;
            }
            await _compensationPlanRepository.Update(execution, cancellationToken);
        }

        private async Task<ForwardExecutionState> BuildForwardExecutionStateAsync(
            OrchestrationArtifact artifact,
            IReadOnlyCollection<TaskExecution> completedTasks,
            OrchestrationInstance instance,
            CancellationToken cancellationToken)
        {
            var completedIds = new HashSet<Id>();
            var executions = new Dictionary<Id, TaskExecution>();
            var stages = (artifact.StageDefinitions ?? [])
                .ToDictionary(stage => stage.Key, StringComparer.OrdinalIgnoreCase);
            foreach (var taskExecution in completedTasks)
            {
                var stageExecution = await _stageRepository.GetById(taskExecution.StageExecutionId, cancellationToken);
                if (!stages.TryGetValue(stageExecution.StageKey, out var stage))
                {
                    continue;
                }

                var definition = (stage.TaskDefinitions ?? []).FirstOrDefault(task =>
                    string.Equals(task.Key, taskExecution.TaskKey, StringComparison.OrdinalIgnoreCase));
                if (definition is null)
                {
                    continue;
                }

                completedIds.Add(definition.Id);
                executions[definition.Id] = taskExecution;
            }

            Id? triggerId = null;
            if (instance.Metadata.TryGetValue("TriggerBindingId", out var triggerNode) && triggerNode is not null &&
                Ulid.TryParse(triggerNode.ToString().Trim('"'), out var parsedTriggerId))
            {
                triggerId = new Id(parsedTriggerId);
            }
            else
            {
                var enabledTriggers = (artifact.TriggerBindings ?? []).Where(trigger => trigger.IsEnabled).ToArray();
                if (enabledTriggers.Length == 1)
                {
                    triggerId = enabledTriggers[0].Id;
                }
            }

            return new ForwardExecutionState(completedIds, executions, triggerId);
        }

        private static bool IsExplicitTaskEligible(
            CompensationPlanArtifact plan,
            CompensationTaskArtifact task,
            ForwardExecutionState forwardState)
        {
            var relations = (plan.Relations ?? [])
                .Where(relation => relation.CompensationTaskId == task.Id)
                .ToArray();
            if (relations.Length == 0)
            {
                return true;
            }

            bool IsSatisfied(CompensationRelationArtifact relation)
                => relation.ForwardElementType switch
                {
                    ForwardElementType.Task => forwardState.CompletedTaskDefinitionIds.Contains(relation.ForwardElementId),
                    ForwardElementType.Trigger => forwardState.TriggerBindingId == relation.ForwardElementId,
                    _ => false
                };

            return relations.Any(relation => relation.ActivationPolicy == CompensationActivationPolicy.AllCompleted)
                ? relations.All(IsSatisfied)
                : relations.Any(IsSatisfied);
        }

        private static TaskExecution ResolveRelatedForwardTask(
            CompensationPlanArtifact plan,
            CompensationTaskArtifact task,
            ForwardExecutionState forwardState)
            => (plan.Relations ?? [])
                .Where(relation => relation.CompensationTaskId == task.Id &&
                                   relation.ForwardElementType == ForwardElementType.Task)
                .Select(relation => forwardState.TaskExecutions.GetValueOrDefault(relation.ForwardElementId))
                .Where(execution => execution is not null)
                .OrderByDescending(execution => execution.CompletedOnUtc)
                .FirstOrDefault();

        private async Task<ExplicitBranchResult> ResolveExplicitBranchAsync(
            OrchestrationInstance instance,
            OrchestrationArtifact artifact,
            IReadOnlyList<CompensationStageArtifact> stages,
            CompensationStageArtifact sourceStage,
            ElementType sourceType,
            Id sourceId,
            string sourceKey,
            CancellationToken cancellationToken)
        {
            foreach (var rule in (sourceStage.BranchRules ?? [])
                         .Where(rule => rule.FromType == sourceType && rule.FromId == sourceId))
            {
                if (rule.NavigateToType != ElementType.Stage)
                {
                    return ExplicitBranchResult.Failure(
                        "CompensationBranchTargetTypeNotSupported",
                        $"Compensation branch '{rule.Id}' targets '{rule.NavigateToType}', but only stage targets are supported.");
                }

                var targetIndex = -1;
                for (var index = 0; index < stages.Count; index++)
                {
                    if (stages[index].Id == rule.NavigateToId)
                    {
                        targetIndex = index;
                        break;
                    }
                }

                if (targetIndex < 0 || stages[targetIndex].Order <= sourceStage.Order)
                {
                    return ExplicitBranchResult.Failure(
                        "CompensationBranchTargetInvalid",
                        $"Compensation branch '{rule.Id}' must target an existing later stage.");
                }

                var condition = await EvaluateExplicitConditionAsync(
                    instance,
                    artifact,
                    rule.Condition,
                    sourceStage.Key,
                    sourceKey,
                    "CompensationBranch",
                    cancellationToken);
                if (!condition.Succeeded)
                {
                    return ExplicitBranchResult.Failure(condition.ErrorCode, condition.ErrorMessage);
                }

                if (condition.ShouldExecute)
                {
                    return ExplicitBranchResult.Navigate(targetIndex);
                }
            }

            return ExplicitBranchResult.None();
        }

        private Task<OrchestrationConditionEvaluationResult> EvaluateExplicitConditionAsync(
            OrchestrationInstance instance,
            OrchestrationArtifact artifact,
            ExecutionConditionArtifact condition,
            string stageKey,
            string elementKey,
            string phase,
            CancellationToken cancellationToken)
            => _conditionEvaluator.EvaluateAsync(
                new OrchestrationConditionEvaluationRequest
                {
                    Condition = condition,
                    PayloadContext = _payloadContextFactory.Create(
                        instance,
                        stageKey,
                        elementKey,
                        artifact.MetadataDescriptors),
                    ElementKey = elementKey,
                    Phase = phase
                },
                cancellationToken);

        private async Task FailExplicitPlanAsync(
            OrchestrationInstance instance,
            CompensationPlanExecution execution,
            string errorCode,
            string errorMessage,
            CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            instance.Status = OrchestrationInstanceStatus.Failed;
            instance.FailedOnUtc = now;
            instance.ErrorSummary = errorMessage;
            instance.LastUpdatedOnUtc = now;
            instance.Metadata[CompensationTerminalFailureMetadataKey] = JsonValue.Create(true);
            if (execution is not null)
            {
                execution.Status = "Failed";
                execution.ErrorMessage = errorMessage;
                execution.LastUpdatedOnUtc = now;
            }

            await PersistStateAsync(async token =>
            {
                if (execution is not null)
                {
                    await _compensationPlanRepository.Update(execution, token);
                }
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    TransitionType = "CompensationPlanFailed",
                    FromStatus = "Running",
                    ToStatus = "Failed",
                    OccurredOnUtc = now,
                    Message = $"{errorCode}: {errorMessage}",
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task CompleteInstanceCompensationAsync(
            OrchestrationInstance instance,
            string message,
            CancellationToken cancellationToken)
        {
            if (instance.Status == OrchestrationInstanceStatus.Compensated)
            {
                return;
            }

            instance.Status = OrchestrationInstanceStatus.Compensated;
            instance.CompensatedOnUtc = DateTime.UtcNow;
            instance.LastUpdatedOnUtc = instance.CompensatedOnUtc.Value;
            await PersistStateAsync(async token =>
            {
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    TransitionType = "InstanceCompensated",
                    FromStatus = OrchestrationInstanceStatus.Compensating.ToString(),
                    ToStatus = OrchestrationInstanceStatus.Compensated.ToString(),
                    OccurredOnUtc = instance.CompensatedOnUtc.Value,
                    Message = message,
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private static CompensationArtifact CreateExplicitCompensationArtifact(CompensationTaskArtifact task)
            => new(
                task.Kind,
                task.Transformation,
                task.ExecutionCondition,
                task.Configuration,
                task.RetryPolicy,
                task.TimeoutPolicy,
                task.DispatchType,
                task.OnErrorPolicy);

        private static TaskArtifact CreateExplicitTransformationTask(CompensationTaskArtifact task)
            => new(
                task.Id,
                task.Key,
                task.Name,
                task.Order,
                task.Notes,
                task.Kind,
                task.ExecutionMode,
                task.ParallelGroupId,
                task.ExecutionCondition,
                task.Transformation,
                task.Configuration,
                task.RetryPolicy,
                task.TimeoutPolicy,
                task.OnErrorPolicy,
                null,
                task.DispatchType,
                task.IsEnabled);

        private static string GetSagaId(OrchestrationInstance instance)
            => string.IsNullOrWhiteSpace(instance.SagaId)
                ? instance.Id.ToString()
                : instance.SagaId;

        private static string ResolveCompensationTaskKey(
            ITaskRuntimeAdapter adapter,
            CompensationArtifact compensation)
        {
            if (adapter is null)
            {
                return compensation.CompensationTaskKind.ToString();
            }

            try
            {
                return adapter.GetCompensationDestination(compensation);
            }
            catch (InvalidOperationException)
            {
                return compensation.CompensationTaskKind.ToString();
            }
        }

        private async Task<bool> ExecuteCompensationAsync(
            OrchestrationInstance instance,
            ResolvedOrchestrationArtifact resolvedArtifact,
            string stageKey,
            Id? stageExecutionId,
            string sourceElementKey,
            Id? sourceTaskExecutionId,
            TaskExecution sourceTaskExecution,
            TaskArtifact transformationTask,
            CompensationArtifact compensationArtifact,
            string sourceElementType,
            string fallbackPayload,
            CancellationToken cancellationToken,
            Id? compensationPlanExecutionId = null,
            Id? compensationTaskDefinitionId = null,
            ICollection<PreparedCompensationDispatch> dispatchBatch = null)
        {
            var adapter = _adapterRegistry.TryGet(compensationArtifact.CompensationTaskKind, out var resolvedAdapter)
                ? resolvedAdapter
                : null;
            var compensationTaskKey = transformationTask.LinkedCall is { } child
                ? $"child:{child.ChildVersion}:{child.Entry}"
                : compensationTaskDefinitionId.HasValue
                ? transformationTask.Key
                : ResolveCompensationTaskKey(adapter, compensationArtifact);
            var existingCompensation = await FindExistingCompensationAsync(
                instance.Id,
                sourceTaskExecutionId,
                compensationTaskKey,
                cancellationToken,
                compensationPlanExecutionId,
                compensationTaskDefinitionId);
            if (existingCompensation is not null)
            {
                return ResolveExistingCompensation(existingCompensation, compensationArtifact);
            }

            var payloadContext = _payloadContextFactory.Create(
                instance,
                stageKey,
                sourceElementKey,
                resolvedArtifact.Artifact.MetadataDescriptors);
            if (resolvedArtifact.Artifact.TriggerPathGraph is not null)
                payloadContext.ContextPayload["input"] = ParsePayload(fallbackPayload);
            var condition = await _conditionEvaluator.EvaluateAsync(
                new OrchestrationConditionEvaluationRequest
                {
                    Condition = compensationArtifact.ExecutionCondition,
                    PayloadContext = payloadContext,
                    ElementKey = sourceElementKey,
                    Phase = sourceElementType == "Trigger" ? "TriggerCompensation" : "Compensation"
                },
                cancellationToken);
            var compensation = new CompensationExecution
            {
                Id = Id.NewDistributed(),
                OrchestrationInstanceId = instance.Id,
                SourceTaskExecutionId = sourceTaskExecutionId,
                CompensationPlanExecutionId = compensationPlanExecutionId,
                CompensationTaskDefinitionId = compensationTaskDefinitionId,
                CompensationTaskKey = compensationTaskKey,
                Status = "Pending",
                StartedOnUtc = DateTime.UtcNow,
                RequestPayload = ParsePayload(fallbackPayload)
            };
            compensation.Metadata["SourceElementType"] = JsonValue.Create(sourceElementType);
            compensation.Metadata["SourceElementKey"] = JsonValue.Create(sourceElementKey);
            await PersistStateAsync(
                token => _compensationRepository.Create(compensation, token),
                cancellationToken);

            if (!condition.Succeeded)
            {
                await MarkCompensationConditionFailedAsync(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    compensation,
                    condition,
                    IsTerminalCompensationFailure(compensationArtifact),
                    cancellationToken);
                return ShouldContinueAfterCompensationFailure(compensationArtifact);
            }

            if (!condition.ShouldExecute)
            {
                await SkipCompensationAsync(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    sourceElementKey,
                    compensation,
                    cancellationToken);
                return true;
            }

            if (adapter is null)
            {
                await MarkCompensationFailedAsync(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    compensation,
                    new InvalidOperationException($"No runtime task adapter is configured for compensation task kind '{compensationArtifact.CompensationTaskKind}'."),
                    "CompensationTaskRuntimeAdapterNotConfigured",
                    IsTerminalCompensationFailure(compensationArtifact),
                    cancellationToken);
                return ShouldContinueAfterCompensationFailure(compensationArtifact);
            }

            var payloadPreparation = await PrepareCompensationPayloadAsync(
                transformationTask,
                payloadContext,
                compensationArtifact,
                fallbackPayload,
                cancellationToken);
            if (!payloadPreparation.Succeeded)
            {
                await MarkCompensationTransformationFailedAsync(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    compensation,
                    payloadPreparation,
                    IsTerminalCompensationFailure(compensationArtifact),
                    cancellationToken);
                return ShouldContinueAfterCompensationFailure(compensationArtifact);
            }

            compensation.RequestPayload = payloadPreparation.Payload?.DeepClone();

            try
            {
                var descriptor = transformationTask.LinkedCall is { } call
                    ? LinkedOrchestrationCommand.Describe(instance, call, true)
                    : await adapter.BuildCompensationCommandAsync(
                    new TaskRuntimeCompensationCommandRequest
                    {
                        Instance = instance,
                        SourceTaskExecution = sourceTaskExecution,
                        CompensationExecution = compensation,
                        Compensation = compensationArtifact,
                        Payload = payloadPreparation.PayloadText
                    },
                    cancellationToken);
                var propagationMetadata = _propagationMetadataStore.Load(instance);
                var messageMetadata = new OrchestrationMessageMetadata
                {
                    SagaId = GetSagaId(instance),
                    OrchestrationInstanceId = instance.Id.ToString(),
                    CurrentStage = stageKey,
                    CurrentTasks = [sourceElementKey],
                    CorrelationId = instance.CorrelationId,
                    TaskExecutionId = sourceTaskExecutionId?.ToString(),
                    CompensationExecutionId = compensation.Id.ToString(),
                    ReplyAddress = descriptor.ReplyAddress
                };

                var command = new RemoteCommand
                {
                    Payload = payloadPreparation.PayloadText,
                    RemoteCommandTransport = descriptor.Transport,
                    SettingsPayload = descriptor.SettingsPayload,
                    OrchestrationInstanceId = instance.Id.ToString(),
                    StageExecutionId = stageExecutionId?.ToString(),
                    TaskExecutionId = sourceTaskExecutionId?.ToString(),
                    TaskKey = sourceElementKey,
                    AwaitResponse = false,
                    PropagationMetadata = propagationMetadata,
                    MessageMetadata = messageMetadata
                };
                compensation.Metadata[CompensationDeliveryCommandMetadataKey] = JsonSerializer.SerializeToNode(command, SerializerOptions);
                compensation.Metadata[CompensationDeliveryTerminalFailureMetadataKey] = JsonValue.Create(
                    IsTerminalCompensationFailure(compensationArtifact));
                await PersistStateAsync(async token =>
                {
                    await _compensationRepository.Update(compensation, token);
                    await _transitionRepository.Create(new ExecutionTransition
                    {
                        Id = Id.NewDistributed(),
                        OrchestrationInstanceId = instance.Id,
                        StageExecutionId = stageExecutionId,
                        TaskExecutionId = sourceTaskExecutionId,
                        TransitionType = "CompensationDispatchQueued",
                        FromStatus = "Pending",
                        ToStatus = "Pending",
                        OccurredOnUtc = DateTime.UtcNow,
                        Message = $"Compensation '{compensation.CompensationTaskKey}' delivery intent persisted.",
                        Payload = compensation.RequestPayload?.DeepClone(),
                        ProducedBy = nameof(CompensateInstanceDecisionHandler)
                    }, token);
                }, cancellationToken);

                if (_instanceCoordinator is IOrchestrationPostLeaseWork postLeaseWork &&
                    postLeaseWork.IsWithinMutation(instance.Id))
                {
                    var compensationId = compensation.Id;
                    await postLeaseWork.ExecuteIsolatedAfterLeaseReleaseAsync(
                        instance.Id,
                        async (services, token) =>
                        {
                            var recovery = services.GetRequiredService<IOrchestrationCompensationRecoveryCoordinator>();
                            await recovery.RecoverCompensationAsync(compensationId, token);
                        },
                        cancellationToken);
                    return false;
                }

                var prepared = new PreparedCompensationDispatch(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    sourceElementKey,
                    sourceElementType,
                    compensation,
                    compensationArtifact,
                    command);
                if (dispatchBatch is not null)
                {
                    dispatchBatch.Add(prepared);
                    return true;
                }

                return await DispatchPreparedCompensationAsync(prepared, cancellationToken);
            }
            catch (Exception exception)
            {
                await MarkCompensationFailedAsync(
                    instance,
                    stageExecutionId,
                    sourceTaskExecutionId,
                    compensation,
                    exception,
                    "CompensationDispatchFailed",
                    IsTerminalCompensationFailure(compensationArtifact),
                    cancellationToken);
                return ShouldContinueAfterCompensationFailure(compensationArtifact);
            }

        }

        private async Task<bool> DispatchPreparedCompensationAsync(
            PreparedCompensationDispatch prepared,
            CancellationToken cancellationToken)
        {
            try
            {
                await _dispatcher.DispatchAsync(prepared.Command, cancellationToken);
            }
            catch (RemoteCommandDeliveryUncertainException exception)
            {
                await MarkCompensationDeliveryDeferredAsync(
                    prepared.Instance,
                    prepared.StageExecutionId,
                    prepared.SourceTaskExecutionId,
                    prepared.Execution,
                    exception,
                    cancellationToken);
                return false;
            }
            catch (Exception exception)
            {
                await MarkCompensationFailedAsync(
                    prepared.Instance,
                    prepared.StageExecutionId,
                    prepared.SourceTaskExecutionId,
                    prepared.Execution,
                    exception,
                    "CompensationDispatchFailed",
                    IsTerminalCompensationFailure(prepared.Artifact),
                    cancellationToken);
                return ShouldContinueAfterCompensationFailure(prepared.Artifact);
            }

            await CompletePreparedCompensationAsync(prepared, cancellationToken);
            return true;
        }

        private async Task<bool> DispatchPreparedCompensationBatchAsync(
            IReadOnlyCollection<PreparedCompensationDispatch> batch,
            int? maximumParallelism,
            CancellationToken cancellationToken)
        {
            if (batch.Count == 0)
            {
                return true;
            }

            var limit = Math.Max(1, maximumParallelism ?? batch.Count);
            using var gate = new SemaphoreSlim(limit, limit);
            var outcomes = await Task.WhenAll(batch.Select(async prepared =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    await _dispatcher.DispatchAsync(prepared.Command, cancellationToken);
                    return new PreparedCompensationDispatchOutcome(prepared, null);
                }
                catch (Exception exception)
                {
                    return new PreparedCompensationDispatchOutcome(prepared, exception);
                }
                finally
                {
                    gate.Release();
                }
            }));

            var canContinue = true;
            foreach (var outcome in outcomes)
            {
                if (outcome.Exception is RemoteCommandDeliveryUncertainException uncertain)
                {
                    await MarkCompensationDeliveryDeferredAsync(
                        outcome.Prepared.Instance,
                        outcome.Prepared.StageExecutionId,
                        outcome.Prepared.SourceTaskExecutionId,
                        outcome.Prepared.Execution,
                        uncertain,
                        cancellationToken);
                    canContinue = false;
                    continue;
                }

                if (outcome.Exception is not null)
                {
                    await MarkCompensationFailedAsync(
                        outcome.Prepared.Instance,
                        outcome.Prepared.StageExecutionId,
                        outcome.Prepared.SourceTaskExecutionId,
                        outcome.Prepared.Execution,
                        outcome.Exception,
                        "CompensationDispatchFailed",
                        IsTerminalCompensationFailure(outcome.Prepared.Artifact),
                        cancellationToken);
                    canContinue &= ShouldContinueAfterCompensationFailure(outcome.Prepared.Artifact);
                    continue;
                }

                await CompletePreparedCompensationAsync(outcome.Prepared, cancellationToken);
            }

            return canContinue;
        }

        private async Task CompletePreparedCompensationAsync(
            PreparedCompensationDispatch prepared,
            CancellationToken cancellationToken)
        {
            prepared.Execution.Status = "Completed";
            prepared.Execution.CompletedOnUtc = DateTime.UtcNow;
            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(prepared.Execution, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = prepared.Instance.Id,
                    StageExecutionId = prepared.StageExecutionId,
                    TaskExecutionId = prepared.SourceTaskExecutionId,
                    TransitionType = prepared.SourceElementType == "Trigger" ? "TriggerCompensationCompleted" : "CompensationCompleted",
                    FromStatus = "Pending",
                    ToStatus = "Completed",
                    OccurredOnUtc = prepared.Execution.CompletedOnUtc.Value,
                    Message = $"Compensation '{prepared.Execution.CompensationTaskKey}' completed for {prepared.SourceElementType.ToLowerInvariant()} '{prepared.SourceElementKey}'.",
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task<CompensationPayloadPreparationResult> PrepareCompensationPayloadAsync(
            TaskArtifact transformationTask,
            OrchestrationPayloadContext payloadContext,
            CompensationArtifact compensation,
            string fallbackPayload,
            CancellationToken cancellationToken)
        {
            if (compensation.Transformation?.IsEnabled != true)
            {
                var parsedPayload = ParsePayload(fallbackPayload);
                return CompensationPayloadPreparationResult.Success(parsedPayload);
            }

            var transformResult = await _transformationExecutor.TransformAsync(
                new OrchestrationTransformationRequest
                {
                    Task = transformationTask,
                    PayloadContext = payloadContext
                },
                cancellationToken);
            return transformResult.Succeeded
                ? CompensationPayloadPreparationResult.Success(transformResult.Payload?.DeepClone())
                : CompensationPayloadPreparationResult.Failure(
                    string.IsNullOrWhiteSpace(transformResult.ErrorCode) ? "CompensationTransformationFailed" : transformResult.ErrorCode,
                    string.IsNullOrWhiteSpace(transformResult.ErrorMessage) ? "Compensation transformation failed." : transformResult.ErrorMessage,
                    transformResult.Diagnostics);
        }

        private static TaskArtifact CreateTriggerCompensationTask(
            TriggerBindingArtifact trigger,
            string triggerKey)
            => new(
                trigger.Id,
                triggerKey,
                trigger.Description ?? triggerKey,
                0,
                string.Empty,
                trigger.Compensation.CompensationTaskKind,
                TaskExecutionMode.Sequential,
                null,
                null,
                trigger.Compensation.Transformation,
                trigger.Compensation.Configuration,
                trigger.Compensation.RetryPolicy,
                trigger.Compensation.TimeoutPolicy,
                ResolveCompensationOnErrorPolicy(trigger.Compensation.OnErrorPolicy),
                trigger.Compensation,
                trigger.Compensation.DispatchType,
                true);

        private static OnErrorPolicy ResolveCompensationOnErrorPolicy(OnErrorPolicy requested)
            => requested == OnErrorPolicy.Continue ? OnErrorPolicy.Continue : OnErrorPolicy.Stop;

        private static bool IsTerminalCompensationFailure(CompensationArtifact compensation)
            => ResolveCompensationOnErrorPolicy(compensation.OnErrorPolicy) == OnErrorPolicy.Stop;

        private static bool ShouldContinueAfterCompensationFailure(CompensationArtifact compensation)
            => !IsTerminalCompensationFailure(compensation);

        private async Task<CompensationExecution> FindExistingCompensationAsync(
            Id instanceId,
            Id? sourceTaskExecutionId,
            string compensationTaskKey,
            CancellationToken cancellationToken,
            Id? compensationPlanExecutionId = null,
            Id? compensationTaskDefinitionId = null)
        {
            var compensations = await _compensationRepository.GetByInstanceId(instanceId, cancellationToken);
            if (compensationPlanExecutionId.HasValue && compensationTaskDefinitionId.HasValue)
            {
                return compensations.FirstOrDefault(compensation =>
                    compensation.CompensationPlanExecutionId == compensationPlanExecutionId &&
                    compensation.CompensationTaskDefinitionId == compensationTaskDefinitionId);
            }

            return compensations.FirstOrDefault(compensation =>
                compensation.SourceTaskExecutionId == sourceTaskExecutionId &&
                string.Equals(
                    compensation.CompensationTaskKey,
                    compensationTaskKey,
                    StringComparison.OrdinalIgnoreCase));
        }

        private static bool ResolveExistingCompensation(
            CompensationExecution compensation,
            CompensationArtifact compensationArtifact)
        {
            if (string.Equals(compensation.Status, "Completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(compensation.Status, "Skipped", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(compensation.Status, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                return ShouldContinueAfterCompensationFailure(compensationArtifact);
            }

            return false;
        }

        private static bool IsCompensationTerminal(OrchestrationInstanceStatus status)
            => status is OrchestrationInstanceStatus.Completed
                or OrchestrationInstanceStatus.CompletedWithErrors
                or OrchestrationInstanceStatus.Compensated
                or OrchestrationInstanceStatus.DeadLettered
                or OrchestrationInstanceStatus.Aborted
                or OrchestrationInstanceStatus.Stopped;

        private static bool HasCompensationTerminalFailure(OrchestrationInstance instance)
            => instance.Metadata.TryGetValue(CompensationTerminalFailureMetadataKey, out var value) &&
               value is not null &&
               value.GetValueKind() == System.Text.Json.JsonValueKind.True;

        private static JsonNode ParsePayload(string payload)
            => string.IsNullOrWhiteSpace(payload) ? null : JsonNode.Parse(payload);

        private async Task MarkCompensationConditionFailedAsync(
            OrchestrationInstance instance,
            Id? stageExecutionId,
            Id? sourceTaskExecutionId,
            CompensationExecution compensation,
            OrchestrationConditionEvaluationResult condition,
            bool terminalFailure,
            CancellationToken cancellationToken)
        {
            compensation.Status = "Failed";
            compensation.FailedOnUtc = DateTime.UtcNow;
            compensation.ErrorMessage = condition.ErrorMessage;
            compensation.Metadata["ConditionErrorCode"] = JsonValue.Create(condition.ErrorCode);
            compensation.Metadata["ConditionErrorMessage"] = JsonValue.Create(condition.ErrorMessage);
            CopyDiagnostics(compensation.Metadata, condition.Diagnostics);

            if (terminalFailure)
            {
                instance.Status = OrchestrationInstanceStatus.Failed;
                instance.FailedOnUtc = compensation.FailedOnUtc;
                instance.ErrorSummary = condition.ErrorMessage;
                instance.LastUpdatedOnUtc = compensation.FailedOnUtc.Value;
                instance.Metadata[CompensationTerminalFailureMetadataKey] = JsonValue.Create(true);
            }

            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(compensation, token);
                if (terminalFailure)
                {
                    await _instanceRepository.Update(instance, token);
                }

                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecutionId,
                    TaskExecutionId = sourceTaskExecutionId,
                    TransitionType = "CompensationConditionFailed",
                    FromStatus = "Pending",
                    ToStatus = "Failed",
                    OccurredOnUtc = compensation.FailedOnUtc.Value,
                    Message = condition.ErrorMessage,
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task SkipCompensationAsync(
            OrchestrationInstance instance,
            Id? stageExecutionId,
            Id? sourceTaskExecutionId,
            string sourceElementKey,
            CompensationExecution compensation,
            CancellationToken cancellationToken)
        {
            compensation.Status = "Skipped";
            compensation.CompletedOnUtc = DateTime.UtcNow;
            compensation.Metadata["ConditionResult"] = JsonValue.Create(false);

            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(compensation, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecutionId,
                    TaskExecutionId = sourceTaskExecutionId,
                    TransitionType = "CompensationSkipped",
                    FromStatus = "Pending",
                    ToStatus = "Skipped",
                    OccurredOnUtc = compensation.CompletedOnUtc.Value,
                    Message = $"Compensation '{compensation.CompensationTaskKey}' for '{sourceElementKey}' skipped because its execution condition evaluated to false.",
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task MarkCompensationFailedAsync(
            OrchestrationInstance instance,
            Id? stageExecutionId,
            Id? sourceTaskExecutionId,
            CompensationExecution compensation,
            Exception exception,
            string errorCode,
            bool terminalFailure,
            CancellationToken cancellationToken)
        {
            var failedOnUtc = DateTime.UtcNow;
            compensation.Status = "Failed";
            compensation.FailedOnUtc = failedOnUtc;
            compensation.ErrorMessage = exception.Message;
            compensation.Metadata["ExecutionErrorCode"] = JsonValue.Create(errorCode);
            compensation.Metadata["ExecutionErrorMessage"] = JsonValue.Create(exception.Message);

            if (terminalFailure)
            {
                instance.Status = OrchestrationInstanceStatus.Failed;
                instance.FailedOnUtc = failedOnUtc;
                instance.ErrorSummary = exception.Message;
                instance.LastUpdatedOnUtc = failedOnUtc;
                instance.Metadata[CompensationTerminalFailureMetadataKey] = JsonValue.Create(true);
            }

            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(compensation, token);
                if (terminalFailure)
                {
                    await _instanceRepository.Update(instance, token);
                }

                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecutionId,
                    TaskExecutionId = sourceTaskExecutionId,
                    TransitionType = "CompensationFailed",
                    FromStatus = "Pending",
                    ToStatus = "Failed",
                    OccurredOnUtc = failedOnUtc,
                    Message = exception.Message,
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task MarkCompensationTransformationFailedAsync(
            OrchestrationInstance instance,
            Id? stageExecutionId,
            Id? sourceTaskExecutionId,
            CompensationExecution compensation,
            CompensationPayloadPreparationResult preparation,
            bool terminalFailure,
            CancellationToken cancellationToken)
        {
            var failedOnUtc = DateTime.UtcNow;
            compensation.Status = "Failed";
            compensation.FailedOnUtc = failedOnUtc;
            compensation.ErrorMessage = preparation.ErrorMessage;
            compensation.Metadata["TransformationErrorCode"] = JsonValue.Create(preparation.ErrorCode);
            compensation.Metadata["TransformationErrorMessage"] = JsonValue.Create(preparation.ErrorMessage);
            CopyDiagnostics(compensation.Metadata, preparation.Diagnostics, "Transformation");

            if (terminalFailure)
            {
                instance.Status = OrchestrationInstanceStatus.Failed;
                instance.FailedOnUtc = failedOnUtc;
                instance.ErrorSummary = preparation.ErrorMessage;
                instance.LastUpdatedOnUtc = failedOnUtc;
                instance.Metadata[CompensationTerminalFailureMetadataKey] = JsonValue.Create(true);
            }

            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(compensation, token);
                if (terminalFailure)
                {
                    await _instanceRepository.Update(instance, token);
                }

                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecutionId,
                    TaskExecutionId = sourceTaskExecutionId,
                    TransitionType = "CompensationTransformationFailed",
                    FromStatus = "Pending",
                    ToStatus = "Failed",
                    OccurredOnUtc = failedOnUtc,
                    Message = preparation.ErrorMessage,
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task MarkCompensationDeliveryDeferredAsync(
            OrchestrationInstance instance,
            Id? stageExecutionId,
            Id? sourceTaskExecutionId,
            CompensationExecution compensation,
            Exception exception,
            CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            compensation.Metadata["Runtime.Compensation.Delivery.LastFailure"] = JsonValue.Create(exception.Message);
            compensation.Metadata["Runtime.Compensation.Delivery.LastAttemptOnUtc"] = JsonValue.Create(now);

            await PersistStateAsync(async token =>
            {
                await _compensationRepository.Update(compensation, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecutionId,
                    TaskExecutionId = sourceTaskExecutionId,
                    TransitionType = "CompensationDispatchDeferred",
                    FromStatus = "Pending",
                    ToStatus = "Pending",
                    OccurredOnUtc = now,
                    Message = exception.Message,
                    ProducedBy = nameof(CompensateInstanceDecisionHandler)
                }, token);
            }, cancellationToken);
        }

        private async Task PersistStateAsync(Func<CancellationToken, Task> mutation, CancellationToken cancellationToken)
        {
            if (_stateTransaction is null)
            {
                await mutation(cancellationToken);
                return;
            }

            await _stateTransaction.ExecuteAsync(mutation, cancellationToken);
        }

        private static void CopyDiagnostics(
            IDictionary<string, JsonNode> metadata,
            IReadOnlyDictionary<string, JsonNode> diagnostics,
            string prefix = "Condition")
        {
            if (diagnostics is null)
            {
                return;
            }

            foreach (var diagnostic in diagnostics)
            {
                metadata[$"{prefix}.{diagnostic.Key}"] = diagnostic.Value?.DeepClone();
            }
        }

        private sealed record PreparedCompensationDispatch(
            OrchestrationInstance Instance,
            Id? StageExecutionId,
            Id? SourceTaskExecutionId,
            string SourceElementKey,
            string SourceElementType,
            CompensationExecution Execution,
            CompensationArtifact Artifact,
            RemoteCommand Command);

        private sealed record PreparedCompensationDispatchOutcome(
            PreparedCompensationDispatch Prepared,
            Exception Exception);

        private sealed record CompensationPayloadPreparationResult
        {
            public bool Succeeded { get; init; }

            public JsonNode Payload { get; init; }

            public string PayloadText { get; init; }

            public string ErrorCode { get; init; }

            public string ErrorMessage { get; init; }

            public IReadOnlyDictionary<string, JsonNode> Diagnostics { get; init; } = new Dictionary<string, JsonNode>();

            public static CompensationPayloadPreparationResult Success(JsonNode payload)
                => new()
                {
                    Succeeded = true,
                    Payload = payload,
                    PayloadText = payload?.ToJsonString()
                };

            public static CompensationPayloadPreparationResult Failure(
                string errorCode,
                string errorMessage,
                IReadOnlyDictionary<string, JsonNode> diagnostics)
                => new()
                {
                    Succeeded = false,
                    ErrorCode = errorCode,
                    ErrorMessage = errorMessage,
                    Diagnostics = diagnostics ?? new Dictionary<string, JsonNode>()
                };
        }

        private sealed record ForwardExecutionState(
            IReadOnlySet<Id> CompletedTaskDefinitionIds,
            IReadOnlyDictionary<Id, TaskExecution> TaskExecutions,
            Id? TriggerBindingId);

        private sealed record ExplicitBranchResult
        {
            public bool Succeeded { get; init; }

            public int? TargetStageIndex { get; init; }

            public string ErrorCode { get; init; } = string.Empty;

            public string ErrorMessage { get; init; } = string.Empty;

            public static ExplicitBranchResult None() => new() { Succeeded = true };

            public static ExplicitBranchResult Navigate(int targetStageIndex)
                => new() { Succeeded = true, TargetStageIndex = targetStageIndex };

            public static ExplicitBranchResult Failure(string errorCode, string errorMessage)
                => new() { ErrorCode = errorCode, ErrorMessage = errorMessage };
        }
    }
}
