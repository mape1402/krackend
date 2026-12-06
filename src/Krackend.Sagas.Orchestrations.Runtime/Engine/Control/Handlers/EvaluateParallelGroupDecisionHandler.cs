using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;

/// <summary>Evaluates and durably records the guard for a complete parallel group.</summary>
internal sealed class EvaluateParallelGroupDecisionHandler : IDecisionHandler<EvaluateParallelGroupDecision>
{
    private readonly IOrchestrationInstanceRepository _instanceRepository;
    private readonly IStageExecutionRepository _stageRepository;
    private readonly ITaskExecutionRepository _taskRepository;
    private readonly IExecutionTransitionRepository _transitionRepository;
    private readonly IOrchestrationConditionEvaluator _conditionEvaluator;
    private readonly IOrchestrationPayloadContextFactory _payloadContextFactory;
    private readonly IRuntimeStateTransaction _stateTransaction;

    public EvaluateParallelGroupDecisionHandler(
        IOrchestrationInstanceRepository instanceRepository,
        IStageExecutionRepository stageRepository,
        ITaskExecutionRepository taskRepository,
        IExecutionTransitionRepository transitionRepository,
        IOrchestrationConditionEvaluator conditionEvaluator,
        IOrchestrationPayloadContextFactory payloadContextFactory,
        IRuntimeStateTransaction stateTransaction = null)
    {
        _instanceRepository = instanceRepository ?? throw new ArgumentNullException(nameof(instanceRepository));
        _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
        _taskRepository = taskRepository ?? throw new ArgumentNullException(nameof(taskRepository));
        _transitionRepository = transitionRepository ?? throw new ArgumentNullException(nameof(transitionRepository));
        _conditionEvaluator = conditionEvaluator ?? throw new ArgumentNullException(nameof(conditionEvaluator));
        _payloadContextFactory = payloadContextFactory ?? throw new ArgumentNullException(nameof(payloadContextFactory));
        _stateTransaction = stateTransaction;
    }

    public async Task HandleAsync(EvaluateParallelGroupDecision decision, CancellationToken cancellationToken = default)
    {
        var instance = decision.Instance ?? await _instanceRepository.GetById(decision.InstanceId, cancellationToken);
        var stage = decision.StageExecution ?? await _stageRepository.GetById(decision.StageExecutionId, cancellationToken);
        var metadataKey = EvaluateParallelGroupDecision.ResultMetadataKey(decision.Group.Id);
        if (stage.Metadata.ContainsKey(metadataKey))
        {
            return;
        }

        var groupKey = string.IsNullOrWhiteSpace(decision.Group.Name)
            ? decision.Group.Id.ToString()
            : decision.Group.Name;
        var payloadContext = _payloadContextFactory.Create(
            instance,
            decision.StageKey,
            groupKey,
            decision.MetadataDescriptors);
        var result = await _conditionEvaluator.EvaluateAsync(
            new OrchestrationConditionEvaluationRequest
            {
                Condition = decision.Group.ExecutionCondition,
                PayloadContext = payloadContext,
                ElementKey = groupKey,
                Phase = "ParallelGroup"
            },
            cancellationToken);
        var now = DateTime.UtcNow;

        if (!result.Succeeded)
        {
            stage.Status = StageExecutionStatus.Failed;
            stage.FailedOnUtc = now;
            stage.ErrorSummary = result.ErrorMessage;
            stage.Metadata[metadataKey] = null;
            stage.Metadata[$"{metadataKey}.ErrorCode"] = JsonValue.Create(result.ErrorCode);
            instance.Status = OrchestrationInstanceStatus.Failed;
            instance.FailedOnUtc = now;
            instance.ErrorSummary = result.ErrorMessage;
            instance.LastUpdatedOnUtc = now;
            await PersistAsync(async token =>
            {
                await _stageRepository.Update(stage, token);
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(CreateTransition(
                    decision, now, "ParallelGroupConditionFailed", "Pending", "Failed", result.ErrorMessage), token);
            }, cancellationToken);
            return;
        }

        stage.Metadata[metadataKey] = JsonValue.Create(result.ShouldExecute);
        instance.LastUpdatedOnUtc = now;
        if (result.ShouldExecute)
        {
            await PersistAsync(async token =>
            {
                await _stageRepository.Update(stage, token);
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(CreateTransition(
                    decision,
                    now,
                    "ParallelGroupConditionPassed",
                    "Pending",
                    "Ready",
                    $"Parallel group '{groupKey}' is ready."), token);
            }, cancellationToken);
            return;
        }

        var skipped = decision.Tasks.Select(task => new TaskExecution
        {
            Id = Id.NewDistributed(),
            OrchestrationInstanceId = instance.Id,
            StageExecutionId = stage.Id,
            TaskKey = task.Key,
            TaskKind = task.Kind,
            ExecutionMode = task.ExecutionMode,
            ParallelGroupId = decision.Group.Id,
            Status = TaskExecutionStatus.Skipped,
            WasSkipped = true,
            SkipReason = "Parallel group execution condition evaluated to false.",
            ExecutionConditionResult = false,
            OnErrorPolicy = task.OnErrorPolicy,
            AwaitResponse = false,
            StartedOnUtc = now,
            CompletedOnUtc = now,
            LastAttemptNumber = 0,
            CorrelationId = string.IsNullOrWhiteSpace(instance.CorrelationId)
                ? Id.NewDistributed().ToString()
                : instance.CorrelationId,
            Metadata = new Dictionary<string, JsonNode>
            {
                ["ParallelGroupConditionResult"] = JsonValue.Create(false)
            }
        }).ToArray();

        instance.RecordCompletedTasks(skipped.Length);
        await PersistAsync(async token =>
        {
            foreach (var task in skipped)
            {
                await _taskRepository.Create(task, token);
            }
            await _stageRepository.Update(stage, token);
            await _instanceRepository.Update(instance, token);
            await _transitionRepository.Create(CreateTransition(
                decision,
                now,
                "ParallelGroupSkipped",
                "Pending",
                "Skipped",
                $"Parallel group '{groupKey}' was skipped because its execution condition evaluated to false."), token);
        }, cancellationToken);
        foreach (var task in skipped)
        {
            decision.State?.TrackTask(task);
        }
    }

    private static ExecutionTransition CreateTransition(
        EvaluateParallelGroupDecision decision,
        DateTime now,
        string type,
        string from,
        string to,
        string message)
        => new()
        {
            Id = Id.NewDistributed(),
            OrchestrationInstanceId = decision.InstanceId,
            StageExecutionId = decision.StageExecutionId,
            TransitionType = type,
            FromStatus = from,
            ToStatus = to,
            OccurredOnUtc = now,
            Message = message,
            ProducedBy = nameof(EvaluateParallelGroupDecisionHandler),
            Payload = new JsonObject { ["ParallelGroupId"] = decision.Group.Id.ToString() }
        };

    private Task PersistAsync(Func<CancellationToken, Task> mutation, CancellationToken cancellationToken)
        => _stateTransaction is null
            ? mutation(cancellationToken)
            : _stateTransaction.ExecuteAsync(mutation, cancellationToken);
}
