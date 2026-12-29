using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using System.Text.Json.Nodes;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers
{
    internal sealed class StartStageDecisionHandler : IDecisionHandler<StartStageDecision>
    {
        private const string BranchNextStageIdMetadataKey = "Branch.NextStageId";
        private const string BranchNextStageKeyMetadataKey = "Branch.NextStageKey";
        private const string BranchRuleIdMetadataKey = "Branch.RuleId";

        private readonly IOrchestrationInstanceRepository _instanceRepository;
        private readonly IStageExecutionRepository _stageRepository;
        private readonly IExecutionTransitionRepository _transitionRepository;
        private readonly IOrchestrationConditionEvaluator _conditionEvaluator;
        private readonly IOrchestrationPayloadContextFactory _payloadContextFactory;
        private readonly IRuntimeStateTransaction _stateTransaction;

        public StartStageDecisionHandler(
            IOrchestrationInstanceRepository instanceRepository,
            IStageExecutionRepository stageRepository,
            IExecutionTransitionRepository transitionRepository,
            IOrchestrationConditionEvaluator conditionEvaluator,
            IOrchestrationPayloadContextFactory payloadContextFactory,
            IRuntimeStateTransaction stateTransaction = null)
        {
            _instanceRepository = instanceRepository ?? throw new ArgumentNullException(nameof(instanceRepository));
            _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
            _transitionRepository = transitionRepository ?? throw new ArgumentNullException(nameof(transitionRepository));
            _conditionEvaluator = conditionEvaluator ?? throw new ArgumentNullException(nameof(conditionEvaluator));
            _payloadContextFactory = payloadContextFactory ?? throw new ArgumentNullException(nameof(payloadContextFactory));
            _stateTransaction = stateTransaction;
        }

        public async Task HandleAsync(StartStageDecision decision, CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var instance = decision.Instance ?? await _instanceRepository.GetById(decision.InstanceId, cancellationToken);
            if (IsTerminal(instance.Status) ||
                (decision.Instance is null && await StageAlreadyExistsAsync(instance.Id, decision.Stage.Key, cancellationToken)))
            {
                return;
            }

            var payloadContext = _payloadContextFactory.Create(
                instance,
                decision.Stage.Key,
                string.Empty,
                decision.MetadataDescriptors);
            var condition = await _conditionEvaluator.EvaluateAsync(
                new OrchestrationConditionEvaluationRequest
                {
                    Condition = decision.Stage.ExecutionCondition,
                    PayloadContext = payloadContext,
                    ElementKey = decision.Stage.Key,
                    Phase = "Stage"
                },
                cancellationToken);

            if (!condition.Succeeded)
            {
                await MarkConditionFailedAsync(decision, instance, condition, now, cancellationToken);
                return;
            }

            if (!condition.ShouldExecute)
            {
                await SkipStageAsync(decision, instance, now, cancellationToken);
                return;
            }

            TriggerPortState.Start(instance, new(decision.Stage.Id,
                Abstractions.Artifacts.TriggerEventPortKind.StageEntered), decision.Payload, decision.GraphSource);
            var stageExecution = new StageExecution
            {
                Id = Id.NewDistributed(),
                OrchestrationInstanceId = decision.InstanceId,
                StageKey = decision.Stage.Key,
                Order = decision.Stage.Order,
                Status = StageExecutionStatus.Running,
                WasSkipped = false,
                SkipReason = string.Empty,
                ExecutionConditionResult = true,
                StartedOnUtc = now,
                ErrorSummary = string.Empty,
                ParallelGroupCount = decision.Stage.ParallelGroups?.Count ?? 0
            };

            instance.Status = OrchestrationInstanceStatus.Running;
            instance.IdleSinceUtc = null;
            instance.IdleExpiresOnUtc = null;
            instance.CurrentStageKey = decision.Stage.Key;
            instance.CurrentTaskKey = string.Empty;
            instance.LastUpdatedOnUtc = now;
            instance.WaitingSinceUtc = null;
            ClearBranchNavigation(instance, decision.Stage.Id.ToString());

            await PersistStateAsync(async token =>
            {
                await _stageRepository.Create(stageExecution, token);
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecution.Id,
                    TransitionType = "StageStarted",
                    FromStatus = StageExecutionStatus.Pending.ToString(),
                    ToStatus = StageExecutionStatus.Running.ToString(),
                    OccurredOnUtc = now,
                    Message = $"Stage '{decision.Stage.Key}' started.",
                    ProducedBy = nameof(StartStageDecisionHandler)
                }, token);
            }, decision.State is not null, cancellationToken);
            decision.State?.AddStage(stageExecution);
        }

        private async Task MarkConditionFailedAsync(
            StartStageDecision decision,
            OrchestrationInstance instance,
            OrchestrationConditionEvaluationResult condition,
            DateTime now,
            CancellationToken cancellationToken)
        {
            var stageExecution = new StageExecution
            {
                Id = Id.NewDistributed(),
                OrchestrationInstanceId = decision.InstanceId,
                StageKey = decision.Stage.Key,
                Order = decision.Stage.Order,
                Status = StageExecutionStatus.Failed,
                WasSkipped = false,
                SkipReason = string.Empty,
                ExecutionConditionResult = null,
                StartedOnUtc = now,
                FailedOnUtc = now,
                ErrorSummary = condition.ErrorMessage,
                ParallelGroupCount = decision.Stage.ParallelGroups?.Count ?? 0
            };

            stageExecution.Metadata["ConditionErrorCode"] = JsonValue.Create(condition.ErrorCode);
            stageExecution.Metadata["ConditionErrorMessage"] = JsonValue.Create(condition.ErrorMessage);
            CopyDiagnostics(stageExecution.Metadata, condition.Diagnostics, "Condition");

            instance.Status = OrchestrationInstanceStatus.Failed;
            instance.CurrentStageKey = decision.Stage.Key;
            instance.CurrentTaskKey = string.Empty;
            instance.FailedOnUtc = now;
            instance.ErrorSummary = condition.ErrorMessage;
            instance.LastUpdatedOnUtc = now;
            instance.WaitingSinceUtc = null;
            ClearBranchNavigation(instance, decision.Stage.Id.ToString());

            await PersistStateAsync(async token =>
            {
                await _stageRepository.Create(stageExecution, token);
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecution.Id,
                    TransitionType = "StageConditionFailed",
                    FromStatus = StageExecutionStatus.Pending.ToString(),
                    ToStatus = StageExecutionStatus.Failed.ToString(),
                    OccurredOnUtc = now,
                    Message = condition.ErrorMessage,
                    ProducedBy = nameof(StartStageDecisionHandler)
                }, token);
            }, decision.State is not null, cancellationToken);
            decision.State?.AddStage(stageExecution);
        }

        private async Task SkipStageAsync(
            StartStageDecision decision,
            OrchestrationInstance instance,
            DateTime now,
            CancellationToken cancellationToken)
        {
            instance.RecordCompletedTasks((decision.Stage.TaskDefinitions ?? []).Count(task => task.IsEnabled));
            var stageExecution = new StageExecution
            {
                Id = Id.NewDistributed(),
                OrchestrationInstanceId = decision.InstanceId,
                StageKey = decision.Stage.Key,
                Order = decision.Stage.Order,
                Status = StageExecutionStatus.Skipped,
                WasSkipped = true,
                SkipReason = "Execution condition evaluated to false.",
                ExecutionConditionResult = false,
                StartedOnUtc = now,
                CompletedOnUtc = now,
                ErrorSummary = string.Empty,
                ParallelGroupCount = decision.Stage.ParallelGroups?.Count ?? 0
            };

            instance.Status = OrchestrationInstanceStatus.Running;
            instance.IdleSinceUtc = null;
            instance.IdleExpiresOnUtc = null;
            instance.CurrentStageKey = string.Empty;
            instance.CurrentTaskKey = string.Empty;
            instance.LastUpdatedOnUtc = now;
            instance.WaitingSinceUtc = null;
            ClearBranchNavigation(instance, decision.Stage.Id.ToString());

            await PersistStateAsync(async token =>
            {
                await _stageRepository.Create(stageExecution, token);
                await _instanceRepository.Update(instance, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = stageExecution.Id,
                    TransitionType = "StageSkipped",
                    FromStatus = StageExecutionStatus.Pending.ToString(),
                    ToStatus = StageExecutionStatus.Skipped.ToString(),
                    OccurredOnUtc = now,
                    Message = $"Stage '{decision.Stage.Key}' skipped because its execution condition evaluated to false.",
                    ProducedBy = nameof(StartStageDecisionHandler)
                }, token);
            }, decision.State is not null, cancellationToken);
            decision.State?.AddStage(stageExecution);
        }

        private static void CopyDiagnostics(
            IDictionary<string, JsonNode> metadata,
            IReadOnlyDictionary<string, JsonNode> diagnostics,
            string prefix)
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

        private async Task PersistStateAsync(
            Func<CancellationToken, Task> mutation,
            bool deferWithinActivation,
            CancellationToken cancellationToken)
        {
            if (_stateTransaction is null)
            {
                await mutation(cancellationToken);
                return;
            }

            if (deferWithinActivation)
                await _stateTransaction.ExecuteDeferredAsync(mutation, cancellationToken);
            else
                await _stateTransaction.ExecuteAsync(mutation, cancellationToken);
        }

        private static void ClearBranchNavigation(OrchestrationInstance instance, string stageId)
        {
            var branchTarget = TryGetString(instance.Metadata, BranchNextStageIdMetadataKey);
            if (!string.Equals(branchTarget, stageId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            instance.Metadata.Remove(BranchNextStageIdMetadataKey);
            instance.Metadata.Remove(BranchNextStageKeyMetadataKey);
            instance.Metadata.Remove(BranchRuleIdMetadataKey);
        }

        private static string TryGetString(
            IReadOnlyDictionary<string, JsonNode> metadata,
            string key)
        {
            if (metadata is null ||
                !metadata.TryGetValue(key, out var value) ||
                value is null)
            {
                return null;
            }

            return value.GetValueKind() == System.Text.Json.JsonValueKind.String
                ? value.GetValue<string>()
                : value.ToJsonString();
        }

        private async Task<bool> StageAlreadyExistsAsync(
            Id instanceId,
            string stageKey,
            CancellationToken cancellationToken)
            => (await _stageRepository.GetByInstanceId(instanceId, cancellationToken))
                .Any(stage => string.Equals(stage.StageKey, stageKey, StringComparison.OrdinalIgnoreCase));

        private static bool IsTerminal(OrchestrationInstanceStatus status)
            => status is OrchestrationInstanceStatus.Completed
                or OrchestrationInstanceStatus.CompletedWithErrors
                or OrchestrationInstanceStatus.Failed
                or OrchestrationInstanceStatus.DeadLettered
                or OrchestrationInstanceStatus.Compensating
                or OrchestrationInstanceStatus.Compensated
                or OrchestrationInstanceStatus.Aborted
                or OrchestrationInstanceStatus.Stopped;
    }
}
