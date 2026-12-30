namespace Krackend.Sagas.Orchestrations.Runtime.Distribution;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching.Messaging;
using Krackend.Sagas.Orchestrations.Runtime.Extensions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

/// <summary>
/// Validates deployable artifacts against configured runtime task adapter capabilities.
/// </summary>
public sealed class MessagingRuntimeArtifactCompatibilityValidator : IRuntimeArtifactCompatibilityValidator
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly ITaskRuntimeAdapterRegistry _adapterRegistry;
    private readonly IOrchestrationArtifactMigrator _artifactMigrator;
    private readonly IOrchestrationSchemaSnapshotValidator _graphValidator;
    private readonly IRuntimeExtensionPackageRepository _extensionPackageRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="MessagingRuntimeArtifactCompatibilityValidator"/> class.
    /// </summary>
    public MessagingRuntimeArtifactCompatibilityValidator()
        : this(new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]), new DefaultOrchestrationArtifactMigrator())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MessagingRuntimeArtifactCompatibilityValidator"/> class.
    /// </summary>
    /// <param name="adapterRegistry">Runtime task adapter registry.</param>
    public MessagingRuntimeArtifactCompatibilityValidator(ITaskRuntimeAdapterRegistry adapterRegistry)
        : this(adapterRegistry, new DefaultOrchestrationArtifactMigrator())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MessagingRuntimeArtifactCompatibilityValidator"/> class.
    /// </summary>
    /// <param name="adapterRegistry">Runtime task adapter registry.</param>
    /// <param name="artifactMigrator">Artifact migrator.</param>
    public MessagingRuntimeArtifactCompatibilityValidator(
        ITaskRuntimeAdapterRegistry adapterRegistry,
        IOrchestrationArtifactMigrator artifactMigrator)
        : this(adapterRegistry, artifactMigrator, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MessagingRuntimeArtifactCompatibilityValidator"/> class.
    /// </summary>
    /// <param name="adapterRegistry">Runtime task adapter registry.</param>
    /// <param name="artifactMigrator">Artifact migrator.</param>
    /// <param name="extensionPackageRepository">Runtime extension package repository.</param>
    /// <param name="graphValidator">Configured snapshot validation capability for graph inputs.</param>
    public MessagingRuntimeArtifactCompatibilityValidator(
        ITaskRuntimeAdapterRegistry adapterRegistry,
        IOrchestrationArtifactMigrator artifactMigrator,
        IRuntimeExtensionPackageRepository extensionPackageRepository,
        IOrchestrationSchemaSnapshotValidator graphValidator = null)
    {
        _graphValidator = graphValidator;
        _adapterRegistry = adapterRegistry ?? throw new ArgumentNullException(nameof(adapterRegistry));
        _artifactMigrator = artifactMigrator ?? throw new ArgumentNullException(nameof(artifactMigrator));
        _extensionPackageRepository = extensionPackageRepository;
    }

    /// <inheritdoc />
    public async Task<RuntimeArtifactCompatibilityValidationResult> ValidateAsync(
        JsonNode artifactPayload,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (artifactPayload is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Failure(
                "ArtifactPayloadMissing",
                "Artifact payload is required for runtime compatibility validation.");
        }

        OrchestrationArtifact artifact;
        try
        {
            artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(
                artifactPayload.ToJsonString(),
                SerializerOptions);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return RuntimeArtifactCompatibilityValidationResult.Failure(
                "ArtifactPayloadNotDeserializable",
                $"Artifact payload could not be deserialized as an orchestration artifact: {exception.Message}");
        }

        if (artifact is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Failure(
                "ArtifactPayloadNotDeserializable",
                "Artifact payload could not be deserialized as an orchestration artifact.");
        }

        if (artifact.TriggerPathGraph is not null)
        {
            if ((artifact.RequiredCapabilities ?? []).Any(capability =>
                capability.ExtensionKey == TriggerGraphRequirements.ExtensionKey && !TriggerGraphRequirements.Matches(capability)))
                return Failure("TriggerGraphCapabilityUnsupported", "This runtime cannot execute the requested trigger graph contract version.");
            if (!(artifact.RequiredCapabilities ?? []).Any(TriggerGraphRequirements.Matches))
                return Failure("TriggerGraphCapabilityMissing", "Graph artifacts must declare the versioned trigger graph capability.");
            if (_graphValidator is null)
                return Failure("TriggerGraphValidatorMissing", "The runtime has no graph schema snapshot validator.");
        }
        try { return await ValidateArtifactAsync(_artifactMigrator.Migrate(artifact), cancellationToken); }
        catch (Exception error) when (artifact.TriggerPathGraph is not null && error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return Failure("TriggerGraphInvalid", error.Message);
        }
    }

    private async Task<RuntimeArtifactCompatibilityValidationResult> ValidateArtifactAsync(
        OrchestrationArtifact artifact,
        CancellationToken cancellationToken)
    {
        if (artifact.MaxInstanceDurationSeconds is < 0 || artifact.IdleDurationSeconds is <= 0)
            return Failure("InvalidInstanceLifetimePolicy", "Maximum instance lifetime must be non-negative and idle duration must be positive.");
        var stages = artifact.StageDefinitions?.OrderBy(stage => stage.Order).ToArray() ?? [];
        var bundleResult = await ValidateRequiredBundlesAsync(artifact, cancellationToken);
        if (!bundleResult.Succeeded)
        {
            return bundleResult;
        }

        var capabilityResult = await ValidateRequiredCapabilitiesAsync(artifact, cancellationToken);
        if (!capabilityResult.Succeeded)
        {
            return capabilityResult;
        }

        foreach (var trigger in artifact.TriggerBindings?.Where(trigger => trigger.IsEnabled) ?? Enumerable.Empty<TriggerBindingArtifact>())
        {
            if (artifact.TriggerPathGraph?.CallableEntries?.Any(entry => entry.Id == trigger.Id) == true) continue;
            if (trigger.TriggerType != TriggerType.Event ||
                trigger.TriggerChannel is not EventTriggerChannelArtifact)
            {
                return Failure(
                    "TriggerTransportNotSupported",
                    $"Trigger '{trigger.Id}' uses '{trigger.TriggerType}', but this runtime currently supports event messaging triggers.");
            }

            var eventChannel = (EventTriggerChannelArtifact)trigger.TriggerChannel;
            if (string.IsNullOrWhiteSpace(eventChannel.Topic))
            {
                return Failure(
                    "TriggerTopicMissing",
                    $"Trigger '{trigger.Id}' does not contain a messaging topic.");
            }

            var validationResult = ValidateValidation(
                eventChannel.Validation,
                eventChannel.SchemaBinding,
                $"trigger '{trigger.Id}'");
            if (!validationResult.Succeeded)
            {
                return validationResult;
            }

            var compensationResult = ValidateTriggerCompensation(trigger);
            if (!compensationResult.Succeeded)
            {
                return compensationResult;
            }
        }

        foreach (var stage in stages)
        {
            var conditionResult = ValidateCondition(stage.ExecutionCondition, $"stage '{stage.Key}'");
            if (!conditionResult.Succeeded)
            {
                return conditionResult;
            }

            var branchResult = ValidateBranches(stage, stages);
            if (!branchResult.Succeeded)
            {
                return branchResult;
            }

            foreach (var group in stage.ParallelGroups ?? [])
            {
                var groupConditionResult = ValidateCondition(
                    group.ExecutionCondition,
                    $"parallel group '{(string.IsNullOrWhiteSpace(group.Name) ? group.Id : group.Name)}'");
                if (!groupConditionResult.Succeeded)
                {
                    return groupConditionResult;
                }
            }

            foreach (var task in stage.TaskDefinitions?.Where(task => task.IsEnabled) ?? Enumerable.Empty<TaskArtifact>())
            {
                var taskResult = ValidateTask(task, stage);
                if (!taskResult.Succeeded)
                {
                    return taskResult;
                }
            }
        }

        var compensationPlanResult = ValidateCompensationPlan(artifact);
        if (!compensationPlanResult.Succeeded)
        {
            return compensationPlanResult;
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private RuntimeArtifactCompatibilityValidationResult ValidateCompensationPlan(OrchestrationArtifact artifact)
    {
        var plan = artifact.CompensationPlan;
        if (plan is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        var stages = (plan.StageDefinitions ?? []).OrderBy(stage => stage.Order).ToArray();
        var tasks = stages.SelectMany(stage => stage.TaskDefinitions ?? []).ToArray();
        if (stages.Select(stage => stage.Id).Distinct().Count() != stages.Length ||
            stages.Select(stage => stage.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != stages.Length ||
            tasks.Select(task => task.Id).Distinct().Count() != tasks.Length)
        {
            return Failure(
                "CompensationGraphIdentityConflict",
                "The explicit compensation graph contains duplicate stage or task identities.");
        }

        var forwardTaskIds = (artifact.StageDefinitions ?? [])
            .SelectMany(stage => stage.TaskDefinitions ?? [])
            .Select(task => task.Id)
            .ToHashSet();
        var triggerIds = (artifact.TriggerBindings ?? []).Select(trigger => trigger.Id).ToHashSet();
        var taskIds = tasks.Select(task => task.Id).ToHashSet();
        foreach (var relation in plan.Relations ?? [])
        {
            if (!taskIds.Contains(relation.CompensationTaskId) ||
                relation.ForwardElementType is not (ForwardElementType.Task or ForwardElementType.Trigger) ||
                relation.ForwardElementType == ForwardElementType.Task && !forwardTaskIds.Contains(relation.ForwardElementId) ||
                relation.ForwardElementType == ForwardElementType.Trigger && !triggerIds.Contains(relation.ForwardElementId))
            {
                return Failure(
                    "CompensationRelationTargetNotFound",
                    $"Compensation relation '{relation.Id}' contains a forward or compensation element that does not exist.");
            }
        }

        foreach (var relationGroup in (plan.Relations ?? []).GroupBy(relation => relation.CompensationTaskId))
        {
            if (relationGroup.Select(relation => relation.ActivationPolicy).Distinct().Count() > 1)
            {
                return Failure(
                    "CompensationActivationPolicyConflict",
                    $"Compensation task '{relationGroup.Key}' mixes activation policies across its forward relations.");
            }
        }

        foreach (var stage in stages)
        {
            var stageCondition = ValidateCondition(stage.ExecutionCondition, $"compensation stage '{stage.Key}'");
            if (!stageCondition.Succeeded)
            {
                return stageCondition;
            }

            var branchResult = ValidateCompensationBranches(stage, stages);
            if (!branchResult.Succeeded)
            {
                return branchResult;
            }

            var stageGroups = stage.ParallelGroups ?? [];
            if (stageGroups.Select(group => group.Id).Distinct().Count() != stageGroups.Count)
            {
                return Failure(
                    "CompensationParallelGroupIdentityConflict",
                    $"Compensation stage '{stage.Key}' contains duplicate parallel group identities.");
            }
            if (stageGroups.Any(group => group.MaxParallelAgents is <= 0))
            {
                return Failure(
                    "CompensationParallelismInvalid",
                    $"Compensation stage '{stage.Key}' contains a parallelism ceiling that is not greater than zero.");
            }
            foreach (var group in stageGroups)
            {
                var groupConditionResult = ValidateCondition(
                    group.ExecutionCondition,
                    $"compensation parallel group '{(string.IsNullOrWhiteSpace(group.Name) ? group.Id : group.Name)}'");
                if (!groupConditionResult.Succeeded)
                {
                    return groupConditionResult;
                }
            }

            var groups = stageGroups.Select(group => group.Id).ToHashSet();
            foreach (var task in stage.TaskDefinitions?.Where(task => task.IsEnabled) ?? [])
            {
                if (task.ParallelGroupId.HasValue && !groups.Contains(task.ParallelGroupId.Value))
                {
                    return Failure(
                        "CompensationParallelGroupNotFound",
                        $"Compensation task '{task.Key}' references a parallel group that does not exist in stage '{stage.Key}'.");
                }
                if (task.ExecutionMode == TaskExecutionMode.Parallel && !task.ParallelGroupId.HasValue ||
                    task.ExecutionMode != TaskExecutionMode.Parallel && task.ParallelGroupId.HasValue)
                {
                    return Failure(
                        "CompensationParallelModeInvalid",
                        $"Compensation task '{task.Key}' must use parallel execution exactly when it belongs to a parallel group.");
                }

                if (!_adapterRegistry.TryGet(task.Kind, out var adapter))
                {
                    return Failure(
                        "CompensationTaskRuntimeAdapterNotConfigured",
                        $"Compensation task '{task.Key}' in stage '{stage.Key}' uses '{task.Kind}', but no runtime task adapter is configured.");
                }

                var compensation = new CompensationArtifact(
                    task.Kind,
                    task.Transformation,
                    task.ExecutionCondition,
                    task.Configuration,
                    task.RetryPolicy,
                    task.TimeoutPolicy,
                    task.DispatchType,
                    task.OnErrorPolicy);
                var syntheticTask = new TaskArtifact(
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
                    compensation,
                    task.DispatchType,
                    task.IsEnabled);
                var adapterResult = adapter.ValidateCompensation(syntheticTask, stage.Key);
                if (!adapterResult.Succeeded)
                {
                    return adapterResult;
                }

                var retryResult = ValidateRetryPolicy(task.RetryPolicy, $"compensation task '{task.Key}'");
                if (!retryResult.Succeeded) return retryResult;
                var timeoutResult = ValidateTimeoutPolicy(task.TimeoutPolicy, $"compensation task '{task.Key}'");
                if (!timeoutResult.Succeeded) return timeoutResult;
                var conditionResult = ValidateCondition(task.ExecutionCondition, $"compensation task '{task.Key}'");
                if (!conditionResult.Succeeded) return conditionResult;
                var transformationResult = ValidateTransformation(task.Transformation, $"compensation task '{task.Key}'");
                if (!transformationResult.Succeeded) return transformationResult;
            }
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateCompensationBranches(
        CompensationStageArtifact stage,
        IReadOnlyCollection<CompensationStageArtifact> stages)
    {
        var sourceIds = (stage.TaskDefinitions ?? []).Select(task => task.Id).Append(stage.Id).ToHashSet();
        foreach (var rule in stage.BranchRules ?? [])
        {
            if (!sourceIds.Contains(rule.FromId) ||
                rule.FromType is not (ElementType.Stage or ElementType.Task))
            {
                return Failure(
                    "CompensationBranchSourceNotFound",
                    $"Compensation branch '{rule.Id}' in stage '{stage.Key}' has an invalid source.");
            }

            var target = stages.FirstOrDefault(candidate => candidate.Id == rule.NavigateToId);
            if (rule.NavigateToType != ElementType.Stage || target is null || target.Order <= stage.Order)
            {
                return Failure(
                    "CompensationBranchTargetInvalid",
                    $"Compensation branch '{rule.Id}' in stage '{stage.Key}' must target an existing later stage.");
            }

            var conditionResult = ValidateCondition(rule.Condition, $"compensation branch '{rule.Id}'");
            if (!conditionResult.Succeeded)
            {
                return conditionResult;
            }
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private RuntimeArtifactCompatibilityValidationResult ValidateTask(TaskArtifact task, StageArtifact stage)
    {
        if (!_adapterRegistry.TryGet(task.Kind, out var adapter))
        {
            return Failure(
                "TaskRuntimeAdapterNotConfigured",
                $"Task '{task.Key}' in stage '{stage.Key}' uses '{task.Kind}', but no runtime task adapter is configured for that task kind.");
        }

        var adapterResult = adapter.ValidateTask(task, stage.Key);
        if (!adapterResult.Succeeded)
        {
            return adapterResult;
        }

        var retryPolicyResult = ValidateRetryPolicy(task.RetryPolicy, $"task '{task.Key}'");
        if (!retryPolicyResult.Succeeded)
        {
            return retryPolicyResult;
        }

        var timeoutPolicyResult = ValidateTimeoutPolicy(task.TimeoutPolicy, $"task '{task.Key}'");
        if (!timeoutPolicyResult.Succeeded)
        {
            return timeoutPolicyResult;
        }

        var conditionResult = ValidateCondition(task.ExecutionCondition, $"task '{task.Key}'");
        if (!conditionResult.Succeeded)
        {
            return conditionResult;
        }

        var transformationResult = ValidateTransformation(task.Transformation, $"task '{task.Key}'");
        if (!transformationResult.Succeeded)
        {
            return transformationResult;
        }

        var requestValidationResult = ValidateRequestValidation(task.Configuration, $"task '{task.Key}' request");
        if (!requestValidationResult.Succeeded)
        {
            return requestValidationResult;
        }

        var responseValidationResult = ValidateResponseValidation(task.Configuration, $"task '{task.Key}' response");
        if (!responseValidationResult.Succeeded)
        {
            return responseValidationResult;
        }

        return ValidateCompensation(task, stage);
    }

    private RuntimeArtifactCompatibilityValidationResult ValidateTriggerCompensation(TriggerBindingArtifact trigger)
    {
        if (trigger.Compensation is null || trigger.Compensation.Configuration is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (!_adapterRegistry.TryGet(trigger.Compensation.CompensationTaskKind, out var adapter))
        {
            return Failure(
                "CompensationTaskRuntimeAdapterNotConfigured",
                $"Compensation for trigger '{trigger.Id}' uses '{trigger.Compensation.CompensationTaskKind}', but no runtime task adapter is configured for that compensation task kind.");
        }

        var syntheticTask = new TaskArtifact(
            trigger.Id,
            $"trigger:{trigger.Id}",
            trigger.Description ?? $"trigger:{trigger.Id}",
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
        var adapterResult = adapter.ValidateCompensation(syntheticTask, "trigger");
        if (!adapterResult.Succeeded)
        {
            return adapterResult;
        }

        var retryPolicyResult = ValidateRetryPolicy(trigger.Compensation.RetryPolicy, $"compensation for trigger '{trigger.Id}'");
        if (!retryPolicyResult.Succeeded)
        {
            return retryPolicyResult;
        }

        var timeoutPolicyResult = ValidateTimeoutPolicy(trigger.Compensation.TimeoutPolicy, $"compensation for trigger '{trigger.Id}'");
        if (!timeoutPolicyResult.Succeeded)
        {
            return timeoutPolicyResult;
        }

        var conditionResult = ValidateCondition(trigger.Compensation.ExecutionCondition, $"compensation for trigger '{trigger.Id}'");
        if (!conditionResult.Succeeded)
        {
            return conditionResult;
        }

        return ValidateTransformation(trigger.Compensation.Transformation, $"compensation for trigger '{trigger.Id}'");
    }

    private RuntimeArtifactCompatibilityValidationResult ValidateCompensation(TaskArtifact task, StageArtifact stage)
    {
        if (task.Compensation is null || task.Compensation.Configuration is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (!_adapterRegistry.TryGet(task.Compensation.CompensationTaskKind, out var adapter))
        {
            return Failure(
                "CompensationTaskRuntimeAdapterNotConfigured",
                $"Compensation for task '{task.Key}' in stage '{stage.Key}' uses '{task.Compensation.CompensationTaskKind}', but no runtime task adapter is configured for that compensation task kind.");
        }

        var adapterResult = adapter.ValidateCompensation(task, stage.Key);
        if (!adapterResult.Succeeded)
        {
            return adapterResult;
        }

        var retryPolicyResult = ValidateRetryPolicy(task.Compensation.RetryPolicy, $"compensation for task '{task.Key}'");
        if (!retryPolicyResult.Succeeded)
        {
            return retryPolicyResult;
        }

        var timeoutPolicyResult = ValidateTimeoutPolicy(task.Compensation.TimeoutPolicy, $"compensation for task '{task.Key}'");
        if (!timeoutPolicyResult.Succeeded)
        {
            return timeoutPolicyResult;
        }

        var conditionResult = ValidateCondition(task.Compensation.ExecutionCondition, $"compensation for task '{task.Key}'");
        if (!conditionResult.Succeeded)
        {
            return conditionResult;
        }

        return ValidateTransformation(task.Compensation.Transformation, $"compensation for task '{task.Key}'");
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateBranches(
        StageArtifact stage,
        IReadOnlyCollection<StageArtifact> stages)
    {
        foreach (var rule in stage.BranchRules ?? [])
        {
            if (rule.FromType != ElementType.Stage)
            {
                return Failure(
                    "BranchSourceTypeNotSupported",
                    $"Branch rule '{rule.Id}' in stage '{stage.Key}' starts from '{rule.FromType}', but this runtime currently supports stage-level branch rules.");
            }

            if (rule.NavigateToType != ElementType.Stage)
            {
                return Failure(
                    "BranchTargetTypeNotSupported",
                    $"Branch rule '{rule.Id}' in stage '{stage.Key}' navigates to '{rule.NavigateToType}', but this runtime currently supports stage targets.");
            }

            var target = stages.FirstOrDefault(candidate => candidate.Id == rule.NavigateToId);
            if (target is null)
            {
                return Failure(
                    "BranchTargetNotFound",
                    $"Branch rule '{rule.Id}' in stage '{stage.Key}' targets stage '{rule.NavigateToId}', but that stage is not present in the artifact.");
            }

            if (target.Order <= stage.Order)
            {
                return Failure(
                    "BranchTargetOrderNotSupported",
                    $"Branch rule '{rule.Id}' in stage '{stage.Key}' targets stage '{target.Key}', but this runtime currently supports forward stage navigation.");
            }

            var conditionResult = ValidateCondition(rule.Condition, $"branch rule '{rule.Id}'");
            if (!conditionResult.Succeeded)
            {
                return conditionResult;
            }
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateRetryPolicy(
        RetryPolicyArtifact retryPolicy,
        string owner)
    {
        if (retryPolicy is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (retryPolicy.MaxRetries < 0)
        {
            return Failure(
                "RetryMaxRetriesInvalid",
                $"The retry policy configured for {owner} uses a negative max retry count.");
        }

        if (retryPolicy.StrategyType != RetryStrategyType.Fixed ||
            retryPolicy.Strategy is not FixedRetryStrategyArtifact fixedRetry ||
            fixedRetry.Delay.Value < TimeSpan.Zero)
        {
            return Failure(
                "RetryStrategyNotSupported",
                $"The retry policy configured for {owner} uses '{retryPolicy.StrategyType}', but this runtime currently supports Fixed retry strategy.");
        }

        if (retryPolicy.MaxRetries > 0 &&
            retryPolicy.RetryableErrorCodes?.Any(code => !string.IsNullOrWhiteSpace(code)) != true)
        {
            return Failure(
                "RetryableErrorCodesMissing",
                $"The retry policy configured for {owner} must list explicit retryable error codes when max retries is greater than zero.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private async Task<RuntimeArtifactCompatibilityValidationResult> ValidateRequiredBundlesAsync(
        OrchestrationArtifact artifact,
        CancellationToken cancellationToken)
    {
        foreach (var bundle in artifact.RequiredBundles ?? Array.Empty<RequiredExtensionBundleArtifact>())
        {
            if (string.IsNullOrWhiteSpace(bundle.ExtensionKey) ||
                string.Equals(bundle.ExtensionKey, ExtensionConstants.BuiltInExtensionKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(bundle.BundleId))
            {
                return Failure(
                    "ExtensionBundleReferenceInvalid",
                    $"Artifact contains an invalid bundle reference for extension '{bundle.ExtensionKey}'.");
            }

            if (_extensionPackageRepository is not null &&
                await _extensionPackageRepository.TryGetActiveBundleAsync(
                    bundle.BundleId,
                    bundle.ExtensionKey,
                    bundle.Version,
                    bundle.Sha256,
                    cancellationToken) is not null)
            {
                continue;
            }

            return Failure(
                "ExtensionBundleNotActivated",
                $"Artifact requires extension bundle '{bundle.BundleId}' for '{bundle.ExtensionKey}' version '{bundle.Version}', but that bundle is not activated on this runtime node.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private async Task<RuntimeArtifactCompatibilityValidationResult> ValidateRequiredCapabilitiesAsync(
        OrchestrationArtifact artifact,
        CancellationToken cancellationToken)
    {
        foreach (var capability in artifact.RequiredCapabilities ?? Array.Empty<RequiredCapabilityArtifact>())
        {
            if (capability.ExtensionKey == TriggerGraphRequirements.ExtensionKey)
            {
                if (TriggerGraphRequirements.Matches(capability)) continue;
                return Failure("TriggerGraphCapabilityUnsupported", "This runtime cannot execute the requested trigger graph contract version.");
            }
            if (string.IsNullOrWhiteSpace(capability.ExtensionKey) ||
                string.Equals(capability.ExtensionKey, ExtensionConstants.BuiltInExtensionKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_extensionPackageRepository is not null &&
                await _extensionPackageRepository.TryGetActiveAsync(
                    capability.ExtensionKey,
                    capability.Version,
                    cancellationToken) is RuntimeExtensionPackage package &&
                PackageContainsCapability(package, capability))
            {
                continue;
            }

            return Failure(
                "ExtensionCapabilityNotConfigured",
                $"Artifact requires extension capability '{capability.ExtensionKey}/{capability.CapabilityKey}', but external extension execution is not enabled on this runtime node.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static bool PackageContainsCapability(
        RuntimeExtensionPackage package,
        RequiredCapabilityArtifact capability)
        => package.Manifest?.Capabilities?.Any(descriptor =>
            string.Equals(descriptor.Key.Value, capability.CapabilityKey, StringComparison.OrdinalIgnoreCase) &&
            descriptor.Version.Equals(capability.Version) &&
            (string.IsNullOrWhiteSpace(capability.Kind) ||
                string.IsNullOrWhiteSpace(descriptor.Kind) ||
                string.Equals(descriptor.Kind, capability.Kind, StringComparison.OrdinalIgnoreCase))) == true;

    private static OnErrorPolicy ResolveCompensationOnErrorPolicy(OnErrorPolicy requested)
        => requested == OnErrorPolicy.Continue ? OnErrorPolicy.Continue : OnErrorPolicy.Stop;

    private static RuntimeArtifactCompatibilityValidationResult ValidateRequestValidation(
        ITaskConfigurationArtifact configuration,
        string owner)
        => configuration is MessagingTaskConfigurationArtifact messaging
            ? ValidateValidation(
                messaging.RequestValidation,
                messaging.RequestSchemaBinding ?? messaging.SchemaBinding,
                owner)
            : RuntimeArtifactCompatibilityValidationResult.Success();

    private static RuntimeArtifactCompatibilityValidationResult ValidateResponseValidation(
        ITaskConfigurationArtifact configuration,
        string owner)
        => configuration is MessagingTaskConfigurationArtifact messaging
            ? ValidateValidation(
                messaging.ResponseValidation,
                messaging.ResponseSchemaBinding,
                owner)
            : RuntimeArtifactCompatibilityValidationResult.Success();

    private static RuntimeArtifactCompatibilityValidationResult ValidateTimeoutPolicy(
        TimeoutPolicyArtifact timeoutPolicy,
        string owner)
    {
        if (timeoutPolicy is null)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (timeoutPolicy.Timeout.Value <= TimeSpan.Zero)
        {
            return Failure(
                "TimeoutDurationInvalid",
                $"The timeout policy configured for {owner} must use a positive timeout duration.");
        }

        if (timeoutPolicy.TimeoutBehaviorPolicy is null ||
            timeoutPolicy.TimeoutBehaviorPolicy.Behavior != timeoutPolicy.TimeoutBehavior)
        {
            return Failure(
                "TimeoutBehaviorMismatch",
                $"The timeout policy configured for {owner} does not match the selected timeout behavior.");
        }

        if (timeoutPolicy.TimeoutBehaviorPolicy is ReconcileTimeoutBehaviorPolicyArtifact reconcile)
        {
            return ValidateRetryPolicy(reconcile.RetryPolicy, $"{owner} timeout reconciliation");
        }

        if (timeoutPolicy.TimeoutBehaviorPolicy is WaitTimeoutBehaviorPolicyArtifact wait &&
            wait.WaitingTime.Value <= TimeSpan.Zero)
        {
            return Failure(
                "TimeoutWaitDurationInvalid",
                $"The wait timeout policy configured for {owner} must use a positive wait duration.");
        }

        if (timeoutPolicy.TimeoutBehaviorPolicy is FailTimeoutBehaviorPolicyArtifact or WaitTimeoutBehaviorPolicyArtifact)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        return Failure(
            "TimeoutBehaviorNotSupported",
            $"The timeout policy configured for {owner} uses '{timeoutPolicy.TimeoutBehavior}', but this runtime cannot interpret its behavior payload.");
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateCondition(
        ExecutionConditionArtifact condition,
        string owner)
    {
        if (condition?.IsEnabled != true)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (condition.Engine != EngineType.DSL ||
            condition.Configuration is not DslConditionConfigurationArtifact dsl)
        {
            return Failure(
                "ConditionEngineNotSupported",
                $"The condition configured for {owner} uses '{condition.Engine}', but this runtime currently supports DSL conditions.");
        }

        if (string.IsNullOrWhiteSpace(dsl.Expression.ToString()))
        {
            return Failure(
                "ConditionExpressionMissing",
                $"The condition configured for {owner} is enabled but does not contain an expression.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateTransformation(
        TransformationArtifact transformation,
        string owner)
    {
        if (transformation?.IsEnabled != true)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (transformation.Engine != EngineType.DSL ||
            transformation.Configuration is not DslTransformationConfigurationArtifact dsl)
        {
            return Failure(
                "TransformationEngineNotSupported",
                $"The transformation configured for {owner} uses '{transformation.Engine}', but this runtime currently supports DSL transformations.");
        }

        if (string.IsNullOrWhiteSpace(dsl.Dsl))
        {
            return Failure(
                "TransformationDslMissing",
                $"The transformation configured for {owner} is enabled but does not contain executable DSL.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static RuntimeArtifactCompatibilityValidationResult ValidateValidation(
        ValidationArtifact validation,
        SchemaBindingArtifact schemaBinding,
        string owner)
    {
        if (validation?.IsEnabled != true &&
            schemaBinding?.IsValidationEnabled != true)
        {
            return RuntimeArtifactCompatibilityValidationResult.Success();
        }

        if (validation is null)
        {
            return Failure(
                "ValidationDslMissing",
                $"The validation configured for {owner} is enabled by schema binding but does not contain an executable validation contract.");
        }

        if (validation.Engine != EngineType.DSL ||
            validation.Configuration is not DslValidationConfigurationArtifact dsl)
        {
            return Failure(
                "ValidationEngineNotSupported",
                $"The validation configured for {owner} uses '{validation.Engine}', but this runtime currently supports DSL validations.");
        }

        if (string.IsNullOrWhiteSpace(dsl.Dsl))
        {
            return Failure(
                "ValidationDslMissing",
                $"The validation configured for {owner} is enabled but does not contain executable DSL.");
        }

        return RuntimeArtifactCompatibilityValidationResult.Success();
    }

    private static RuntimeArtifactCompatibilityValidationResult Failure(string errorCode, string errorMessage)
        => RuntimeArtifactCompatibilityValidationResult.Failure(errorCode, errorMessage);
}
