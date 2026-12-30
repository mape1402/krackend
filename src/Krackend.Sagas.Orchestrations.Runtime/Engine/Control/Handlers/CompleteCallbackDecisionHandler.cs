using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers
{
    internal sealed class CompleteCallbackDecisionHandler : IDecisionHandler<CompleteCallbackDecision>
    {
        private readonly IOrchestrationInstanceRepository _instanceRepository;
        private readonly IStageExecutionRepository _stageRepository;
        private readonly ITaskExecutionRepository _taskRepository;
        private readonly ITaskExecutionAttemptRepository _attemptRepository;
        private readonly ITaskDispatchRepository _dispatchRepository;
        private readonly IExecutionTransitionRepository _transitionRepository;
        private readonly IOrchestrationPayloadState _payloadState;
        private readonly IRuntimeArtifactResolver _artifactResolver;
        private readonly IOrchestrationValidationExecutor _validationExecutor;
        private readonly IRuntimeStateTransaction _stateTransaction;
        private readonly ITaskResponseTimeoutScheduler? _timeoutScheduler;
        private readonly IOrchestrationInstanceCoordinator? _coordinator;
        private readonly RuntimeTrafficCounters _trafficCounters;

        public CompleteCallbackDecisionHandler(
            IOrchestrationInstanceRepository instanceRepository,
            IStageExecutionRepository stageRepository,
            ITaskExecutionRepository taskRepository,
            ITaskExecutionAttemptRepository attemptRepository,
            ITaskDispatchRepository dispatchRepository,
            IExecutionTransitionRepository transitionRepository,
            IOrchestrationPayloadState payloadState,
            IRuntimeArtifactResolver artifactResolver,
            IOrchestrationValidationExecutor validationExecutor,
            IRuntimeStateTransaction stateTransaction = null,
            ITaskResponseTimeoutScheduler? timeoutScheduler = null,
            IOrchestrationInstanceCoordinator? coordinator = null,
            RuntimeTrafficCounters trafficCounters = null)
        {
            _instanceRepository = instanceRepository ?? throw new ArgumentNullException(nameof(instanceRepository));
            _stageRepository = stageRepository ?? throw new ArgumentNullException(nameof(stageRepository));
            _taskRepository = taskRepository ?? throw new ArgumentNullException(nameof(taskRepository));
            _attemptRepository = attemptRepository ?? throw new ArgumentNullException(nameof(attemptRepository));
            _dispatchRepository = dispatchRepository ?? throw new ArgumentNullException(nameof(dispatchRepository));
            _transitionRepository = transitionRepository ?? throw new ArgumentNullException(nameof(transitionRepository));
            _payloadState = payloadState ?? throw new ArgumentNullException(nameof(payloadState));
            _artifactResolver = artifactResolver ?? throw new ArgumentNullException(nameof(artifactResolver));
            _validationExecutor = validationExecutor ?? throw new ArgumentNullException(nameof(validationExecutor));
            _stateTransaction = stateTransaction;
            _timeoutScheduler = timeoutScheduler;
            _coordinator = coordinator;
            _trafficCounters = trafficCounters;
        }

        public async Task HandleAsync(CompleteCallbackDecision decision, CancellationToken cancellationToken = default)
        {
            if (decision.ResumeOnly)
            {
                await CompleteReceiptAsync(decision.Dispatch, cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;
            var instance = decision.Instance ?? await _instanceRepository.GetById(decision.InstanceId, cancellationToken);
            var task = decision.TaskExecution ?? await _taskRepository.GetById(decision.TaskExecutionId, cancellationToken);
            var stage = decision.StageExecution ??
                await _stageRepository.GetById(task.StageExecutionId, cancellationToken);
            var dispatch = decision.Dispatch ?? await _dispatchRepository.GetById(decision.DispatchId, cancellationToken);
            var attempt = decision.Attempt ?? await _attemptRepository.GetByDispatchId(decision.DispatchId, cancellationToken);
            var result = decision.ExecutionResultMetadata ?? BuildMissingExecutionResultMetadata();
            var responsePayload = ResolveResponsePayload(decision.Payload, result);
            result = await ApplyResponseValidationAsync(instance, stage, task, result, responsePayload, cancellationToken);
            var succeeded = result.Succeeded;
            if (!CanApplyCallback(instance, task, attempt, dispatch, succeeded))
            {
                return;
            }

            var errorMessage = result.ErrorMessage;
            var previousTaskStatus = task.Status;
            var previousAttemptStatus = attempt.Status;
            var timeoutActionId = task.TimeoutActionId;
            var timeoutActionLane = task.TimeoutActionLane;
            var timeoutDueOnUtc = task.ResponseDeadlineUtc;
            var timeoutAttemptId = attempt.Id;
            var timeoutAttemptNumber = attempt.AttemptNumber;
            var keepDeadLettered = instance.Status == OrchestrationInstanceStatus.DeadLettered;

            dispatch.DispatchStatus = succeeded ? "Acknowledged" : "Failed";
            // Prepared direct delivery does not write an independent publication
            // confirmation. Receipt of the callback is stronger evidence that the
            // command was published, and folding it here keeps the healthy path to one
            // functional commit per callback.
            dispatch.SentOnUtc ??= dispatch.CallbackAcceptedOnUtc ?? now;
            dispatch.AcknowledgedOnUtc = succeeded ? now : null;
            dispatch.FailedOnUtc = succeeded ? null : now;
            dispatch.FailureReason = succeeded ? null : errorMessage;
            task.Status = succeeded ? TaskExecutionStatus.Completed : TaskExecutionStatus.Failed;
            task.CompletedOnUtc = succeeded ? now : null;
            task.FailedOnUtc = succeeded ? null : now;
            task.TimedOutOnUtc = succeeded ? null : task.TimedOutOnUtc;
            task.WaitingSinceUtc = null;
            task.ResponseDeadlineUtc = null;
            task.TimeoutActionId = null;
            task.TimeoutActionLane = null;
            attempt.Status = succeeded ? TaskExecutionStatus.Completed : TaskExecutionStatus.Failed;
            attempt.CompletedOnUtc = succeeded ? now : null;
            attempt.FailedOnUtc = succeeded ? null : now;
            attempt.TimedOutOnUtc = succeeded ? null : attempt.TimedOutOnUtc;
            attempt.WaitingSinceUtc = null;
            attempt.ResponsePayload = responsePayload?.DeepClone();
            attempt.ErrorCode = succeeded ? null : result.ErrorCode;
            attempt.ErrorMessage = succeeded ? null : errorMessage;
            CopyExecutionResultMetadata(attempt, result);

            if (!keepDeadLettered)
            {
                instance.Status = OrchestrationInstanceStatus.Running;
                instance.FailedOnUtc = null;
                instance.ErrorSummary = succeeded ? null : errorMessage;
                instance.WaitingSinceUtc = null;
                instance.IdleSinceUtc = null;
                instance.IdleExpiresOnUtc = null;
                // A valid callback during Idle resumes the instance.
                instance.DispatchCancellationPending = false;
            }
            instance.LastUpdatedOnUtc = now;
            if (succeeded)
            {
                TriggerPortState.CompleteTask(instance, task, responsePayload);
                instance.RecordCompletedTasks(1);
                instance.SnapshotPayload = _payloadState.ApplyCallbackPayload(
                    instance,
                    stage.StageKey,
                    task.TaskKey,
                    responsePayload);
            }

            await PersistStateAsync(async token =>
            {
                await _dispatchRepository.Update(dispatch, token);
                await _attemptRepository.Update(attempt, token);
                await _taskRepository.Update(task, token);
                await _instanceRepository.Update(instance, token);
                // The receipt was persisted independently before engine entry. Clear
                // its recovery marker in this same state transaction so processing a
                // healthy callback costs one commit rather than a state commit plus a
                // second housekeeping commit.
                if (_dispatchRepository is ITaskDispatchCallbackReceiptRepository receipts &&
                    !string.IsNullOrWhiteSpace(dispatch.CallbackReceiptId))
                    await receipts.CompleteCallback(dispatch.Id, dispatch.CallbackReceiptId, token);
                await _transitionRepository.Create(new ExecutionTransition
                {
                    Id = Id.NewDistributed(),
                    OrchestrationInstanceId = instance.Id,
                    StageExecutionId = task.StageExecutionId,
                    TaskExecutionId = task.Id,
                    TaskExecutionAttemptId = attempt.Id,
                    TransitionType = succeeded ? "TaskCallbackCompleted" : "TaskCallbackFailed",
                    FromStatus = previousAttemptStatus == TaskExecutionStatus.WaitingResponse
                        ? previousTaskStatus.ToString()
                        : $"{previousTaskStatus}/{previousAttemptStatus}",
                    ToStatus = task.Status.ToString(),
                    OccurredOnUtc = now,
                    Message = succeeded
                        ? $"Callback completed task '{task.TaskKey}'."
                        : $"Callback failed task '{task.TaskKey}': {errorMessage}",
                    Payload = responsePayload?.DeepClone(),
                    ProducedBy = nameof(CompleteCallbackDecisionHandler)
                }, token);
            }, cancellationToken);

            _trafficCounters?.RecordTaskProcessed(succeeded);

            if (_timeoutScheduler?.UsesDurableScheduling == true)
            {
                var timeoutCancellation = new TaskResponseTimeoutCancellationRequest
                {
                    OrchestrationInstanceId = instance.Id,
                    TaskExecutionId = task.Id,
                    ActionId = timeoutActionId,
                    Lane = timeoutActionLane,
                    TaskExecutionAttemptId = timeoutAttemptId,
                    AttemptNumber = timeoutAttemptNumber,
                    DueOnUtc = timeoutDueOnUtc
                };

                if (_coordinator is IOrchestrationPostLeaseWork postLeaseWork)
                {
                    // Cancellation is durable housekeeping. Running it from another
                    // DbContext before this activation commits can make the saga wait
                    // on its own instance-row lock. Fan it out only after lease release.
                    await postLeaseWork.ExecuteIsolatedAfterLeaseReleaseAsync(
                        instance.Id,
                        async (services, token) =>
                        {
                            var scheduler = services.GetService<ITaskResponseTimeoutScheduler>();
                            if (scheduler is not null)
                                await scheduler.CancelAsync(timeoutCancellation, token);
                        },
                        cancellationToken);
                }
                else
                {
                    await _timeoutScheduler.CancelAsync(timeoutCancellation, cancellationToken);
                }
            }
        }

        private async Task CompleteReceiptAsync(TaskDispatch dispatch, CancellationToken cancellationToken)
        {
            if (dispatch is null || string.IsNullOrWhiteSpace(dispatch.CallbackReceiptId) ||
                _dispatchRepository is not ITaskDispatchCallbackReceiptRepository receipts)
                return;

            await PersistStateAsync(
                token => receipts.CompleteCallback(dispatch.Id, dispatch.CallbackReceiptId, token),
                cancellationToken);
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

        private static bool CanApplyCallback(
            OrchestrationInstance instance,
            TaskExecution task,
            TaskExecutionAttempt attempt,
            TaskDispatch dispatch,
            bool succeeded)
        {
            var lateParallelResult = instance.Status == OrchestrationInstanceStatus.DeadLettered &&
                task.ParallelGroupId.HasValue && task.Status == TaskExecutionStatus.WaitingResponse &&
                attempt.Status == TaskExecutionStatus.WaitingResponse &&
                string.Equals(dispatch.DispatchStatus, "WaitingResponse", StringComparison.OrdinalIgnoreCase) &&
                task.LastAttemptNumber == attempt.AttemptNumber;
            var cancelledParallelResult = DecisionControl.IsCancelledParallelCallback(instance, task, attempt, dispatch);
            if ((IsHardTerminal(instance.Status) && !lateParallelResult && !cancelledParallelResult) ||
                task.OrchestrationInstanceId != instance.Id ||
                attempt.TaskExecutionId != task.Id ||
                dispatch.TaskExecutionAttemptId != attempt.Id)
            {
                return false;
            }

            if (cancelledParallelResult) return true;

            if (dispatch.CallbackPending &&
                !string.IsNullOrWhiteSpace(dispatch.CallbackReceiptId) &&
                IsPublicationCandidate(task.Status, attempt.Status) &&
                IsDispatchAwaitingPublicationConfirmation(dispatch.DispatchStatus))
            {
                // A callback that already owns an atomic receipt is stronger proof of
                // publication than the housekeeping confirmation that follows it. Apply
                // the result directly; the publishing action will observe the terminal
                // dispatch and suppress its stale confirmation.
                return true;
            }

            if (task.Status == TaskExecutionStatus.WaitingResponse &&
                attempt.Status == TaskExecutionStatus.WaitingResponse &&
                string.Equals(dispatch.DispatchStatus, "WaitingResponse", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return succeeded &&
                task.Status is not (TaskExecutionStatus.Completed or TaskExecutionStatus.CompletedWithErrors or
                    TaskExecutionStatus.Skipped or TaskExecutionStatus.Compensated) &&
                task.LastAttemptNumber <= attempt.AttemptNumber &&
                instance.Status is (OrchestrationInstanceStatus.Idle
                    or OrchestrationInstanceStatus.Running) &&
                (attempt.Status is TaskExecutionStatus.WaitingResponse
                    or TaskExecutionStatus.TimedOut
                    or TaskExecutionStatus.Failed ||
                    IsFinishedDispatch(dispatch.DispatchStatus));
        }

        private static bool IsHardTerminal(OrchestrationInstanceStatus status)
            => status is OrchestrationInstanceStatus.Completed
                or OrchestrationInstanceStatus.CompletedWithErrors
                or OrchestrationInstanceStatus.Failed
                or OrchestrationInstanceStatus.DeadLettered
                or OrchestrationInstanceStatus.Stopped
                or OrchestrationInstanceStatus.Compensating
                or OrchestrationInstanceStatus.Compensated
                or OrchestrationInstanceStatus.Aborted;

        private static bool IsPublicationCandidate(
            TaskExecutionStatus taskStatus,
            TaskExecutionStatus attemptStatus)
            => taskStatus == TaskExecutionStatus.Running && attemptStatus == TaskExecutionStatus.Running ||
               taskStatus == TaskExecutionStatus.WaitingResponse && attemptStatus == TaskExecutionStatus.WaitingResponse;

        private static bool IsFinishedDispatch(string status)
            => string.Equals(status, "Acknowledged", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "TimedOut", StringComparison.OrdinalIgnoreCase);

        private static bool IsDispatchAwaitingPublicationConfirmation(string status)
            => string.Equals(status, "QueuePending", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "Enqueued", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "Scheduled", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "RetryPending", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "ReplayPending", StringComparison.OrdinalIgnoreCase);

        private static JsonNode ResolveResponsePayload(
            string payload,
            OrchestrationExecutionResultMetadata result)
        {
            if (PayloadWasNull(result))
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(payload) ? null : JsonNode.Parse(payload);
        }

        private static bool PayloadWasNull(OrchestrationExecutionResultMetadata result)
        {
            if (result?.Metadata is null ||
                !result.Metadata.TryGetValue(
                    OrchestrationMetadataConstants.OrchestrationPayloadWasNullMetadataKey,
                    out var value) ||
                value is null)
            {
                return false;
            }

            try
            {
                return value.GetValueKind() == System.Text.Json.JsonValueKind.True ||
                    (value.GetValueKind() == System.Text.Json.JsonValueKind.String &&
                    bool.TryParse(value.GetValue<string>(), out var parsed) &&
                    parsed);
            }
            catch (Exception exception) when (exception is InvalidOperationException or FormatException)
            {
                return false;
            }
        }

        private static OrchestrationExecutionResultMetadata BuildMissingExecutionResultMetadata()
            => new()
            {
                Succeeded = false,
                Status = "Failed",
                ErrorCode = "MissingExecutionResultMetadata",
                ErrorMessage = "Backchannel callback did not include orchestration execution result metadata.",
                CompletedOnUtc = DateTime.UtcNow
            };

        private async Task<OrchestrationExecutionResultMetadata> ApplyResponseValidationAsync(
            OrchestrationInstance instance,
            StageExecution stage,
            TaskExecution task,
            OrchestrationExecutionResultMetadata result,
            JsonNode responsePayload,
            CancellationToken cancellationToken)
        {
            if (!result.Succeeded)
            {
                return result;
            }

            var resolvedArtifact = await _artifactResolver.ResolveAsync(
                instance.RuntimeOrchestrationArtifactId.ToString(),
                cancellationToken);
            var taskArtifact = resolvedArtifact.Artifact.StageDefinitions
                .FirstOrDefault(x => x.Key == stage.StageKey)?
                .TaskDefinitions
                .FirstOrDefault(x => x.Key == task.TaskKey);

            if (taskArtifact?.Configuration is not MessagingTaskConfigurationArtifact messagingConfiguration)
            {
                return result;
            }

            var validationBinding = messagingConfiguration.ResponseSchemaBinding ?? messagingConfiguration.SchemaBinding;
            var validation = messagingConfiguration.ResponseValidation;
            if (!ShouldValidate(validationBinding, validation))
            {
                return result;
            }

            var validationResult = await _validationExecutor.ValidateAsync(
                new OrchestrationValidationRequest
                {
                    Task = taskArtifact,
                    SchemaBinding = validationBinding,
                    Payload = responsePayload?.DeepClone(),
                    ValidationDsl = GetValidationDsl(validation),
                    Phase = "Response"
                },
                cancellationToken);

            if (validationResult.Succeeded)
            {
                return result;
            }

            result.Succeeded = false;
            result.Status = "Failed";
            result.ErrorCode = GetValidationErrorCode(validationResult.ErrorCode, validation, "ResponseValidationFailed");
            result.ErrorMessage = string.IsNullOrWhiteSpace(validationResult.ErrorMessage)
                ? "Task response validation failed."
                : validationResult.ErrorMessage;
            result.ErrorType = "Validation";

            foreach (var diagnostic in validationResult.Diagnostics)
            {
                result.Metadata[$"Validation.{diagnostic.Key}"] = diagnostic.Value?.DeepClone();
            }

            return result;
        }

        private static bool ShouldValidate(SchemaBindingArtifact schemaBinding, ValidationArtifact validation)
            => schemaBinding?.IsValidationEnabled == true || validation?.IsEnabled == true;

        private static string GetValidationDsl(ValidationArtifact validation)
            => validation?.Configuration is DslValidationConfigurationArtifact dsl ? dsl.Dsl : string.Empty;

        private static string GetValidationErrorCode(
            string adapterErrorCode,
            ValidationArtifact validation,
            string fallbackErrorCode)
        {
            if (!string.IsNullOrWhiteSpace(adapterErrorCode))
            {
                return adapterErrorCode;
            }

            return string.IsNullOrWhiteSpace(validation?.ErrorCode) ? fallbackErrorCode : validation.ErrorCode;
        }

        private static void CopyExecutionResultMetadata(
            TaskExecutionAttempt attempt,
            OrchestrationExecutionResultMetadata result)
        {
            attempt.Metadata["ExecutionSucceeded"] = JsonValue.Create(result.Succeeded);
            attempt.Metadata["ExecutionStatus"] = JsonValue.Create(result.Status ?? string.Empty);

            if (!string.IsNullOrWhiteSpace(result.ErrorCode))
            {
                attempt.Metadata["ExecutionErrorCode"] = JsonValue.Create(result.ErrorCode);
            }

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                attempt.Metadata["ExecutionErrorMessage"] = JsonValue.Create(result.ErrorMessage);
            }

            if (!string.IsNullOrWhiteSpace(result.ErrorType))
            {
                attempt.Metadata["ExecutionErrorType"] = JsonValue.Create(result.ErrorType);
            }

            if (!string.IsNullOrWhiteSpace(result.ExceptionDetails))
            {
                attempt.Metadata["ExecutionExceptionDetails"] = JsonValue.Create(result.ExceptionDetails);
            }

            if (result.IsRetryableCandidate.HasValue)
            {
                attempt.Metadata["ExecutionIsRetryableCandidate"] = JsonValue.Create(result.IsRetryableCandidate.Value);
            }

            if (result.StartedOnUtc.HasValue)
            {
                attempt.Metadata["ExecutionStartedOnUtc"] = JsonValue.Create(result.StartedOnUtc.Value);
            }

            if (result.CompletedOnUtc.HasValue)
            {
                attempt.Metadata["ExecutionCompletedOnUtc"] = JsonValue.Create(result.CompletedOnUtc.Value);
            }

            if (result.ExecutionTimeMs.HasValue)
            {
                attempt.Metadata["ExecutionTimeMs"] = JsonValue.Create(result.ExecutionTimeMs.Value);
            }

            if (!string.IsNullOrWhiteSpace(result.RequestType))
            {
                attempt.Metadata["ExecutionRequestType"] = JsonValue.Create(result.RequestType);
            }

            if (!string.IsNullOrWhiteSpace(result.ResponseType))
            {
                attempt.Metadata["ExecutionResponseType"] = JsonValue.Create(result.ResponseType);
            }

            if (!string.IsNullOrWhiteSpace(result.ServiceName))
            {
                attempt.Metadata["ExecutionServiceName"] = JsonValue.Create(result.ServiceName);
            }

            if (!string.IsNullOrWhiteSpace(result.OperationName))
            {
                attempt.Metadata["ExecutionOperationName"] = JsonValue.Create(result.OperationName);
            }

            foreach (var metadata in result.Metadata)
            {
                if (string.Equals(
                    metadata.Key,
                    OrchestrationMetadataConstants.OrchestrationPayloadWasNullMetadataKey,
                    StringComparison.Ordinal))
                {
                    continue;
                }

                attempt.Metadata[$"Execution.{metadata.Key}"] = metadata.Value?.DeepClone();
            }
        }
    }
}
