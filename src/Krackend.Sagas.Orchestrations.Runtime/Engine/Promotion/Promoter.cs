using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Promotion
{
    internal class Promoter : IPromoter
    {
        private readonly IRuntimeArtifactResolver _artifactResolver;
        private readonly IOrchestrationInstanceRepository _instanceRepository;
        private readonly IExecutionTransitionRepository _transitionRepository;
        private readonly IResolvedOrchestrationArtifactAccessor _artifactAccessor;
        private readonly IOrchestrationPayloadState _payloadState;
        private readonly ITriggerPayloadValidator _triggerPayloadValidator;
        private readonly IOrchestrationPropagationMetadataStore _propagationMetadataStore;
        private readonly IRuntimeStateTransaction _stateTransaction;
        private readonly OrchestrationTimeoutOptions _timeoutOptions;

        public Promoter(
            IRuntimeArtifactResolver artifactResolver,
            IOrchestrationInstanceRepository instanceRepository,
            IExecutionTransitionRepository transitionRepository,
            IResolvedOrchestrationArtifactAccessor artifactAccessor,
            IOrchestrationPayloadState payloadState,
            ITriggerPayloadValidator triggerPayloadValidator,
            IOrchestrationPropagationMetadataStore propagationMetadataStore = null,
            IRuntimeStateTransaction stateTransaction = null,
            IOptions<OrchestrationTimeoutOptions> timeoutOptions = null)
        {
            _artifactResolver = artifactResolver ?? throw new ArgumentNullException(nameof(artifactResolver));
            _instanceRepository = instanceRepository ?? throw new ArgumentNullException(nameof(instanceRepository));
            _transitionRepository = transitionRepository ?? throw new ArgumentNullException(nameof(transitionRepository));
            _artifactAccessor = artifactAccessor ?? throw new ArgumentNullException(nameof(artifactAccessor));
            _payloadState = payloadState ?? throw new ArgumentNullException(nameof(payloadState));
            _triggerPayloadValidator = triggerPayloadValidator ?? throw new ArgumentNullException(nameof(triggerPayloadValidator));
            _propagationMetadataStore = propagationMetadataStore ?? new DefaultOrchestrationPropagationMetadataStore();
            _stateTransaction = stateTransaction;
            _timeoutOptions = timeoutOptions?.Value ?? new OrchestrationTimeoutOptions();
        }

        public async Task<PromotionResult> PromoteToInstanceAsync(PromotionRequest request, CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var triggerMetadata = GetTriggerMetadata(request.PropagationMetadata);
            var startIdempotencyKey = ResolveStartIdempotencyKey(request, triggerMetadata);
            if (!string.IsNullOrWhiteSpace(startIdempotencyKey))
            {
                var existingInstance = await _instanceRepository.TryGetByStartIdempotencyKey(
                    startIdempotencyKey,
                    cancellationToken);
                if (existingInstance is not null)
                    return FromExistingInstance(existingInstance);
            }

            // Relational storage still uses its unique start-key index to arbitrate a
            // true concurrent race. The preflight read is also required because the
            // batched transaction can perform its physical SaveChanges after this
            // method returns, outside the conflict handler below.

            var resolvedArtifact = await _artifactResolver.ResolveAsync(request.ArtifactId, cancellationToken);
            if (!resolvedArtifact.RuntimeArtifact.IsActive ||
                resolvedArtifact.RuntimeArtifact.Status != RuntimeOrchestrationArtifactStatus.Ready ||
                resolvedArtifact.RuntimeArtifact.LifecycleStatus != RuntimeOrchestrationLifecycleStatus.Active)
            {
                return new PromotionResult
                {
                    Success = false,
                    ErrorMessage = "The orchestration version is not active and ready to start new instances."
                };
            }
            _artifactAccessor.Set(resolvedArtifact);
            var validationResult = await _triggerPayloadValidator.ValidateAsync(
                resolvedArtifact,
                request.Payload,
                request.IngressConfigurationKey,
                cancellationToken);
            if (!validationResult.Succeeded)
            {
                return new PromotionResult
                {
                    Success = false,
                    ErrorMessage = string.IsNullOrWhiteSpace(validationResult.ErrorMessage)
                        ? "Trigger payload validation failed."
                        : validationResult.ErrorMessage
                };
            }

            var instanceId = request.ProposedInstanceId ?? Id.NewDistributed();
            var correlationId = FirstNonEmpty(triggerMetadata.CorrelationId, request.MessageMetadata?.CorrelationId)
                ?? Id.NewDistributed().ToString();
            var sagaId = string.IsNullOrWhiteSpace(request.MessageMetadata?.SagaId)
                ? instanceId.ToString()
                : request.MessageMetadata.SagaId;

            var instance = new OrchestrationInstance
            {
                Id = instanceId,
                OrchestrationDefinitionKey = resolvedArtifact.RuntimeArtifact.OrchestrationDefinitionKey,
                RuntimeOrchestrationArtifactId = resolvedArtifact.RuntimeArtifact.Id,
                OrchestrationVersion = resolvedArtifact.RuntimeArtifact.Version.ToString(),
                TotalTaskCount = (resolvedArtifact.Artifact.StageDefinitions ?? [])
                    .Where(stage => stage.IsEnabled)
                    .Sum(stage => (stage.TaskDefinitions ?? []).Count(task => task.IsEnabled)),
                CompletedTaskCount = 0,
                TriggerIntakeId = default,
                StartIdempotencyKey = startIdempotencyKey,
                CorrelationId = correlationId,
                SagaId = sagaId,
                ExecutionKey = $"{resolvedArtifact.Artifact.Key}:{instanceId}",
                Status = OrchestrationInstanceStatus.Created,
                CurrentStageKey = string.Empty,
                CurrentTaskKey = string.Empty,
                CurrentParallelGroupKey = string.Empty,
                StartedOnUtc = now,
                LastUpdatedOnUtc = now,
                FinalOutcome = string.Empty,
                ErrorSummary = string.Empty,
                SnapshotPayload = _payloadState.CreateInitialPayload(request.Payload)
            };
            InstanceLifetimePolicy.Project(instance, resolvedArtifact.Artifact, _timeoutOptions, now);
            AddTriggerMetadataDiagnostics(instance, triggerMetadata);
            Add(instance, "IngressConfigurationKey", request.IngressConfigurationKey);
            var triggerBindingId = TryGetTriggerBindingId(request.IngressConfigurationKey);
            Add(instance, "TriggerBindingId", triggerBindingId);
            if (resolvedArtifact.Artifact.TriggerPathGraph is not null)
            {
                try
                {
                    var artifact = resolvedArtifact.Artifact;
                    if (!Ulid.TryParse(triggerBindingId, out var selectedId))
                        throw new ArgumentException("The graph requires a resolved trigger binding.");
                    var triggerId = new Id(selectedId);
                    if ((artifact.TriggerBindings ?? []).Count(trigger => trigger.IsEnabled && trigger.Id == triggerId) != 1)
                        throw new ArgumentException("The graph trigger binding is missing or ambiguous.");
                    var frozen = (artifact.TriggerEventPlans ?? []).Where(plan => plan.Trigger == triggerId).ToArray();
                    if (frozen.Length != 1)
                        throw new ArgumentException("The selected trigger has no unique frozen event plan.");
                    artifact.TriggerPathGraph.ValidateReferences(artifact);
                    var stages = artifact.StageDefinitions ?? [];
                    var expected = TriggerEventGraph.Expand(artifact.TriggerPathGraph, triggerId,
                        stages.Select(stage => stage.Id),
                        stages.SelectMany(stage => (stage.TaskDefinitions ?? []).Select(task => (task.Id, stage.Id))),
                        (artifact.NormalizationGates ?? []).Select(gate => gate.Id)
                            .Concat((artifact.SwitchGates ?? []).Select(gate => gate.Id))).Freeze();
                    if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(frozen[0])))
                        throw new ArgumentException("The frozen trigger event plan does not match the artifact graph.");
                    instance.TotalTaskCount = expected.Ports.Count(port => port.Kind == TriggerEventPortKind.TaskStarted);
                    TriggerEventJournalState.Initialize(instance, TriggerEventGraph.Restore(frozen[0]));
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    return new PromotionResult { Success = false, ErrorMessage = $"Trigger event plan is invalid: {error.Message}" };
                }
            }
            if (Ulid.TryParse(triggerBindingId, out var parsedTriggerId))
            {
                var trigger = resolvedArtifact.Artifact.TriggerBindings?.FirstOrDefault(binding => binding.IsEnabled && binding.Id.Value == parsedTriggerId);
                if (trigger is not null)
                {
                    Add(instance, "TriggerBindingKey", trigger.Key);
                    if (trigger.TriggerChannel is EventTriggerChannelArtifact { SchemaBinding: { } schema })
                        Add(instance, "TriggerSchemaVersion", schema.ContractVersion.ToString());
                }
            }
            Add(instance, "StartIdempotencyKey", startIdempotencyKey);
            _propagationMetadataStore.Save(instance, request.PropagationMetadata);

            try
            {
                await PersistStateAsync(async token =>
                {
                    await _instanceRepository.Create(instance, token);
                    await _transitionRepository.Create(new ExecutionTransition
                    {
                        Id = Id.NewDistributed(),
                        OrchestrationInstanceId = instance.Id,
                        TransitionType = "InstancePromoted",
                        FromStatus = string.Empty,
                        ToStatus = OrchestrationInstanceStatus.Created.ToString(),
                        OccurredOnUtc = now,
                        Message = "Mule work item promoted to orchestration instance.",
                        Payload = request.Payload?.DeepClone(),
                        ProducedBy = nameof(Promoter)
                    }, token);
                }, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException &&
                !string.IsNullOrWhiteSpace(startIdempotencyKey))
            {
                var existingInstance = await _instanceRepository.TryGetByStartIdempotencyKey(
                    startIdempotencyKey,
                    cancellationToken);
                if (existingInstance is not null)
                {
                    return FromExistingInstance(existingInstance);
                }

                throw;
            }

            return new PromotionResult
            {
                Success = true,
                SagaId = sagaId,
                CorrelationId = correlationId,
                InstanceId = instance.Id.ToString(),
                Instance = instance
            };
        }

        private static PromotionResult FromExistingInstance(OrchestrationInstance instance)
            => new()
            {
                Success = true,
                SagaId = instance.SagaId,
                CorrelationId = instance.CorrelationId,
                InstanceId = instance.Id.ToString(),
                AlreadyPromoted = true,
                Instance = instance
            };

        private async Task PersistStateAsync(Func<CancellationToken, Task> mutation, CancellationToken cancellationToken)
        {
            if (_stateTransaction is null)
            {
                await mutation(cancellationToken);
                return;
            }

            await _stateTransaction.ExecuteAsync(mutation, cancellationToken);
        }

        private static OrchestrationTriggerMetadata GetTriggerMetadata(OrchestrationPropagationMetadata propagationMetadata)
        {
            if (propagationMetadata?.Items is null ||
                (!propagationMetadata.Items.TryGetValue(OrchestrationMetadataConstants.TriggerMetadataKey, out var payload) &&
                 !propagationMetadata.Items.TryGetValue(OrchestrationMetadataConstants.LegacyTriggerMetadataKey, out payload)))
            {
                return new OrchestrationTriggerMetadata();
            }

            return OrchestrationTriggerMetadata.FromJson(payload);
        }

        private static string ResolveStartIdempotencyKey(
            PromotionRequest request,
            OrchestrationTriggerMetadata triggerMetadata)
        {
            if (!string.IsNullOrWhiteSpace(request.StartIdempotencyKey))
            {
                return request.StartIdempotencyKey.Trim();
            }

            if (!string.IsNullOrWhiteSpace(triggerMetadata.IdempotencyKey))
            {
                return $"trigger:{request.ArtifactId}:{triggerMetadata.IdempotencyKey.Trim()}";
            }

            return null;
        }

        private static void AddTriggerMetadataDiagnostics(
            OrchestrationInstance instance,
            OrchestrationTriggerMetadata triggerMetadata)
        {
            Add(instance, "TriggerTraceId", triggerMetadata.TraceId);
            Add(instance, "TriggerEventId", triggerMetadata.EventId);
            Add(instance, "TriggerEventType", triggerMetadata.EventType);
            Add(instance, "TriggerIdempotencyKey", triggerMetadata.IdempotencyKey);
            Add(instance, "TriggerAggregateId", triggerMetadata.AggregateId);
            Add(instance, "TriggerAggregateType", triggerMetadata.AggregateType);
            Add(instance, "TriggerCausationId", triggerMetadata.CausationId);
        }

        private static void Add(OrchestrationInstance instance, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                instance.Metadata[key] = System.Text.Json.Nodes.JsonValue.Create(value);
            }
        }

        private static string FirstNonEmpty(params string[] values)
            => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        private static string TryGetTriggerBindingId(string configurationKey)
        {
            const string prefix = "trigger:";
            return !string.IsNullOrWhiteSpace(configurationKey) &&
                   configurationKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? configurationKey[prefix.Length..]
                : null;
        }
    }
}
