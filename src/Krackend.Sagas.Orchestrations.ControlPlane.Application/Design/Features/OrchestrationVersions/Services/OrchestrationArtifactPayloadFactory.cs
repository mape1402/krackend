using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.SchemaRegistry;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Builds immutable orchestration artifact payloads from design definitions.
/// </summary>
public sealed class OrchestrationArtifactPayloadFactory : IOrchestrationArtifactPayloadFactory
{
    /// <inheritdoc />
    public string CreatePayloadJson(
        OrchestrationDefinition definition,
        OrchestrationVersion version)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(version);

        if (!version.Version.HasValue)
        {
            throw new InvalidOperationException($"Orchestration version '{version.Id}' must have a semantic version before an artifact can be generated.");
        }

        var artifact = new OrchestrationArtifact(
            definition.Id,
            version.Id,
            definition.Key,
            definition.Name,
            definition.Domain,
            version.Version.Value,
            version.Checksum,
            version.TriggerBindings.Select(MapTrigger).ToArray(),
            version.VariableDefinitions.Select(MapVariable).ToArray(),
            version.StageDefinitions.OrderBy(x => x.Order).Select(MapStage).ToArray(),
            definition.Description,
            version.VersionLabel,
            version.Notes)
        {
            ArtifactSchemaVersion = version.CompensationPlan is null
                ? OrchestrationArtifactSchemaVersions.Current
                : OrchestrationArtifactSchemaVersions.CompensationGraphV3,
            MaxInstanceDurationSeconds = version.MaxInstanceDurationSeconds,
            IdleDurationSeconds = version.IdleDurationSeconds,
            CompensationPlan = CreateCompensationPlanArtifact(version.CompensationPlan),
            TriggerPathGraph = version.TriggerPathGraph,
            NormalizationGates = version.NormalizationGates,
            SwitchGates = version.SwitchGates,
            MetadataDescriptors = (version.MetadataDescriptors ?? [])
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(MapMetadataDescriptor)
                .ToArray()
        };

        if (artifact.NormalizationGates is not null)
            foreach (var gate in artifact.NormalizationGates)
                (gate ?? throw new ArgumentException("Normalization gate definitions cannot be null.")).Validate();
        if (artifact.SwitchGates is not null)
            foreach (var gate in artifact.SwitchGates)
                (gate ?? throw new ArgumentException("Switch gate definitions cannot be null.")).Validate();
        artifact.TriggerPathGraph?.ValidateReferences(artifact);
        if (artifact.TriggerPathGraph is { } graph)
        {
            graph = graph.WithCommandPaths();
            var stages = artifact.StageDefinitions.Select(stage => stage.Id).ToArray();
            var owners = artifact.StageDefinitions.SelectMany(stage => stage.TaskDefinitions.Select(task => (task.Id, stage.Id))).ToArray();
            var gateIds = (artifact.NormalizationGates ?? []).Select(gate => gate.Id)
                .Concat((artifact.SwitchGates ?? []).Select(gate => gate.Id)).ToArray();
            var enabled = artifact.TriggerBindings.Where(trigger => trigger.IsEnabled).Select(trigger => trigger.Id).ToHashSet();
            enabled.UnionWith((graph.CallableEntries ?? []).Select(e => e.Id));
            artifact = artifact with
            {
                RequiredCapabilities = [.. artifact.RequiredCapabilities, TriggerGraphRequirements.Capability],
                TriggerEventPlans = graph.Entries.Where(entry => enabled.Contains(entry.Trigger))
                    .Select(entry => TriggerEventGraph.Expand(graph, entry.Trigger, stages, owners, gateIds).Freeze()).ToArray()
            };
        }
        return JsonSerializer.Serialize(artifact);
    }

    /// <inheritdoc />
    public CompensationPlanArtifact CreateCompensationPlanArtifact(CompensationPlanDefinition plan)
        => plan is null
            ? null
            : new CompensationPlanArtifact(
                plan.Id,
                plan.StageDefinitions.OrderBy(x => x.Order).Select(MapCompensationStage).ToArray(),
                plan.Relations.Select(x => new CompensationRelationArtifact(
                    x.Id,
                    x.ForwardElementType,
                    x.ForwardElementId,
                    x.CompensationTaskId,
                    x.ActivationPolicy)).ToArray());

    private static CompensationStageArtifact MapCompensationStage(CompensationStageDefinition stage)
        => new(
            stage.Id,
            stage.Key,
            stage.Name,
            stage.Order,
            stage.IsEnabled,
            MapCondition(stage.ExecutionCondition, stage.HasExecutionCondition),
            stage.TaskDefinitions.OrderBy(x => x.Order).Select(MapCompensationTask).ToArray(),
            stage.ParallelGroups.Select(group => new ParallelGroupArtifact(
                group.Id,
                group.JoinPolicy,
                group.MaxParallelAgents,
                group.Name,
                group.Order,
                group.ForwardParallelGroupId,
                group.InsertBeforeForwardTaskId,
                MapCondition(group.ExecutionCondition, group.HasExecutionCondition))).ToArray(),
            stage.BranchRules.Select(rule => new BranchRuleArtifact(
                rule.Id,
                rule.FromType,
                rule.FromId,
                MapCondition(rule.Condition, isEnabled: true),
                rule.NavigateToType,
                rule.NavigateToId)).ToArray(),
            stage.Description,
            stage.ForwardStageId,
            stage.InsertBeforeForwardStageId);

    private static CompensationTaskArtifact MapCompensationTask(CompensationTaskDefinition task)
        => new(
            task.Id,
            task.Key,
            task.Name,
            task.Order,
            task.Notes,
            task.Kind,
            task.ExecutionMode,
            task.ParallelGroupId,
            MapCondition(task.ExecutionCondition, task.HasExecutionCondition),
            MapTransformation(task.Transformation, task.HasTransformation),
            MapTaskConfiguration(task.Configuration),
            MapRetryPolicy(task.RetryPolicy),
            MapTimeoutPolicy(task.TimeoutPolicy),
            ResolveCompensationOnErrorPolicy(task.OnErrorPolicy),
            task.DispatchType,
            task.IsEnabled,
            task.InsertBeforeForwardTaskId);

    private static TriggerBindingArtifact MapTrigger(TriggerBinding trigger)
        => new(
            trigger.Id,
            trigger.TriggerType,
            MapTriggerChannel(trigger.TriggerChannel),
            trigger.IsEnabled,
            trigger.Description,
            MapCompensation(trigger.CompensationDefinition)) { Key = trigger.Key };

    internal static ITriggerChannelArtifact MapTriggerChannel(ITriggerChannel channel)
    {
        if (channel is EventTriggerChannel eventChannel)
        {
            return new EventTriggerChannelArtifact(
                MapSchemaBinding(eventChannel.SchemaBinding, eventChannel.HasSchemaValidation, SchemaContractKind.Event),
                eventChannel.Topic,
                eventChannel.Version)
            {
                Validation = MapValidation(
                    eventChannel.Validation,
                    eventChannel.HasValidation || eventChannel.HasSchemaValidation,
                    "TriggerValidationFailed"),
            };
        }

        throw new InvalidOperationException($"Trigger channel '{channel.GetType().Name}' is not supported.");
    }

    private static VariableDefinitionArtifact MapVariable(VariableDefinition variable)
        => new(
            variable.Id,
            variable.Key,
            variable.DisplayName,
            variable.Description,
            variable.Scope,
            variable.ValueType,
            variable.DefaultValue,
            variable.IsRequired,
            variable.IsSensitive);

    private static MetadataDescriptorArtifact MapMetadataDescriptor(MetadataDescriptor descriptor)
        => new(
            descriptor.Id,
            descriptor.Key,
            string.IsNullOrWhiteSpace(descriptor.SourceKey) ? descriptor.Key : descriptor.SourceKey,
            descriptor.DisplayName,
            descriptor.Description,
            "JsonSchema",
            descriptor.SchemaJson,
            descriptor.ContentHash);

    internal static StageArtifact MapStage(StageDefinition stage)
        => new(
            stage.Id,
            stage.Key,
            stage.Name,
            stage.Order,
            stage.IsEnabled,
            MapCondition(stage.ExecutionCondition, stage.HasExecutionCondition),
            stage.TaskDefinitions.OrderBy(x => x.Order).Select(MapTask).ToArray(),
            stage.ParallelGroups.Select(MapParallelGroup).ToArray(),
            stage.BranchRules.Select(MapBranchRule).ToArray(),
            stage.Description);

    private static ParallelGroupArtifact MapParallelGroup(ParallelGroupDefinition group)
        => new(
            group.Id,
            group.JoinPolicy,
            group.MaxParallelAgents,
            group.Name,
            group.Order,
            ExecutionCondition: MapCondition(group.ExecutionCondition, group.HasExecutionCondition));

    private static BranchRuleArtifact MapBranchRule(BranchRuleDefinition rule)
        => new(
            rule.Id,
            rule.FromType,
            rule.FromId,
            MapCondition(rule.Condition, isEnabled: true),
            rule.NavigateToType,
            rule.NavigateToId);

    private static TaskArtifact MapTask(TaskDefinition task)
        => new(
            task.Id,
            task.Key,
            task.Name,
            task.Order,
            task.Notes,
            task.Kind,
            task.ExecutionMode,
            task.ParallelGroupId,
            MapCondition(task.ExecutionCondition, task.HasExecutionCondition),
            MapTransformation(task.Transformation, task.HasTransformation),
            MapTaskConfiguration(task.Configuration),
            MapRetryPolicy(task.RetryPolicy),
            MapTimeoutPolicy(task.TimeoutPolicy),
            task.OnErrorPolicy,
            MapCompensation(task.CompensationDefinition),
            task.DispatchType,
            task.IsEnabled);

    private static CompensationArtifact MapCompensation(CompensationDefinition compensation)
        => compensation is null
            ? null
            : new(
            compensation.CompensationTaskKind,
            MapTransformation(compensation.Transformation, compensation.HasTransformation),
            MapCondition(compensation.ExecutionCondition, compensation.HasExecutionCondition),
            MapTaskConfiguration(compensation.Configuration),
            MapRetryPolicy(compensation.RetryPolicy),
            MapTimeoutPolicy(compensation.TimeoutPolicy),
            compensation.DispatchType,
            ResolveCompensationOnErrorPolicy(compensation.OnErrorPolicy));

    private static OnErrorPolicy ResolveCompensationOnErrorPolicy(OnErrorPolicy requested)
        => requested == OnErrorPolicy.Continue ? OnErrorPolicy.Continue : OnErrorPolicy.Stop;

    private static ExecutionConditionArtifact MapCondition(ExecutionCondition condition, bool isEnabled)
    {
        if (condition is null)
        {
            return new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression(string.Empty)))
            {
                IsEnabled = false
            };
        }

        return new ExecutionConditionArtifact(condition.Engine, MapConditionConfiguration(condition.Configuration))
        {
            IsEnabled = isEnabled
        };
    }

    private static IConditionConfigurationArtifact MapConditionConfiguration(IConditionConfiguration configuration)
        => configuration switch
        {
            DslConditionConfiguration dsl => new DslConditionConfigurationArtifact(dsl.Expression),
            _ => throw new InvalidOperationException($"Condition configuration '{configuration.GetType().Name}' is not supported.")
        };

    private static TransformationArtifact MapTransformation(TransformationDefinition transformation, bool isEnabled)
    {
        if (transformation is null)
        {
            return new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact())
            {
                IsEnabled = false
            };
        }

        return new TransformationArtifact(transformation.Engine, MapTransformationConfiguration(transformation.Configuration))
        {
            IsEnabled = isEnabled
        };
    }

    private static ITransformationConfigurationArtifact MapTransformationConfiguration(ITransformationConfiguration configuration)
        => configuration switch
        {
            DslTransformationConfiguration dsl => new DslTransformationConfigurationArtifact
            {
                Dsl = dsl.Dsl,
                SourceContextHash = dsl.SourceContextHash,
                TargetSchemaHash = dsl.TargetSchemaHash,
                SemanticDiagnosticsJson = dsl.SemanticDiagnosticsJson,
            },
            _ => throw new InvalidOperationException($"Transformation configuration '{configuration.GetType().Name}' is not supported.")
        };

    private static ValidationArtifact MapValidation(
        ValidationDefinition validation,
        bool isEnabled,
        string fallbackErrorCode)
    {
        if (validation is null)
        {
            return new ValidationArtifact(EngineType.DSL, new DslValidationConfigurationArtifact())
            {
                IsEnabled = isEnabled,
                ErrorCode = fallbackErrorCode,
            };
        }

        return new ValidationArtifact(validation.Engine, MapValidationConfiguration(validation.Configuration))
        {
            IsEnabled = isEnabled,
            ErrorCode = string.IsNullOrWhiteSpace(validation.ErrorCode) ? fallbackErrorCode : validation.ErrorCode,
        };
    }

    private static IValidationConfigurationArtifact MapValidationConfiguration(IValidationConfiguration configuration)
        => configuration switch
        {
            DslValidationConfiguration dsl => new DslValidationConfigurationArtifact
            {
                Dsl = dsl.Dsl,
                SchemaHash = dsl.SchemaHash,
                SourceContextHash = dsl.SourceContextHash,
                SemanticDiagnosticsJson = dsl.SemanticDiagnosticsJson,
            },
            null => new DslValidationConfigurationArtifact(),
            _ => throw new InvalidOperationException($"Validation configuration '{configuration.GetType().Name}' is not supported.")
        };

    internal static ITaskConfigurationArtifact MapTaskConfiguration(ITaskConfiguration configuration)
        => configuration switch
        {
            MessagingTaskConfiguration messaging => new MessagingTaskConfigurationArtifact(
                messaging.Topic,
                messaging.Version,
                MapSchemaBinding(
                    GetRequestSchemaBinding(messaging),
                    IsRequestValidationEnabled(messaging),
                    SchemaContractKind.CommandRequest))
            {
                RoutingScope = string.IsNullOrWhiteSpace(messaging.RoutingScope)
                    ? null
                    : messaging.RoutingScope.Trim(),
                RequestSchemaBinding = MapSchemaBinding(
                    GetRequestSchemaBinding(messaging),
                    IsRequestValidationEnabled(messaging),
                    SchemaContractKind.CommandRequest),
                ResponseSchemaBinding = MapSchemaBinding(
                    GetResponseSchemaBinding(messaging),
                    IsResponseValidationEnabled(messaging),
                    SchemaContractKind.CommandResponse),
                RequestValidation = MapValidation(
                    messaging.RequestValidation,
                    IsRequestValidationEnabled(messaging),
                    "RequestValidationFailed"),
                ResponseValidation = MapValidation(
                    messaging.ResponseValidation,
                    IsResponseValidationEnabled(messaging),
                    "ResponseValidationFailed"),
            },
            HttpTaskConfiguration http => new HttpTaskConfigurationArtifact(
                MapSchemaBinding(http.SchemaBinding, http.HasSchemaValidation),
                http.BaseUrlVariableRef,
                http.RelativePath,
                http.Method,
                http.HeadersTemplate,
                http.QueryTemplate,
                http.ExpectedStatusCodes,
                http.AllowSyncResponse),
            PluginTaskConfiguration plugin => new PluginTaskConfigurationArtifact(plugin.PluginId),
            HumanApprovalTaskConfiguration => new HumanApprovalTaskConfigurationArtifact(),
            _ => throw new InvalidOperationException($"Task configuration '{configuration.GetType().Name}' is not supported.")
        };

    private static RetryPolicyArtifact MapRetryPolicy(RetryPolicy retryPolicy)
        => retryPolicy is null
            ? null
            : new(
            retryPolicy.MaxRetries,
            retryPolicy.StrategyType,
            MapRetryStrategy(retryPolicy.Strategy),
            retryPolicy.RetryableErrorCodes,
            retryPolicy.StopOnNonRetryableError);

    private static IRetryStrategyArtifact MapRetryStrategy(IRetryStrategy strategy)
        => strategy switch
        {
            FixedRetryStrategy fixedRetry => new FixedRetryStrategyArtifact(fixedRetry.Delay),
            _ => throw new InvalidOperationException($"Retry strategy '{strategy.GetType().Name}' is not supported.")
        };

    private static TimeoutPolicyArtifact MapTimeoutPolicy(TimeoutPolicy timeoutPolicy)
        => timeoutPolicy is null
            ? null
            : new(
            timeoutPolicy.Timeout,
            timeoutPolicy.TimeoutBehavior,
            MapTimeoutBehaviorPolicy(timeoutPolicy.TimeoutBehaviorPolicy));

    private static ITimeoutBehaviorPolicyArtifact MapTimeoutBehaviorPolicy(ITimeoutBehaviorPolicy policy)
        => policy switch
        {
            FailTimeoutBehaviorPolicy fail => new FailTimeoutBehaviorPolicyArtifact(fail.ErrorCode),
            WaitTimeoutBehaviorPolicy wait => new WaitTimeoutBehaviorPolicyArtifact(wait.OrchestrationAction, wait.WaitingTime),
            ReconcileTimeoutBehaviorPolicy reconcile => new ReconcileTimeoutBehaviorPolicyArtifact(
                reconcile.OrchestrationAction,
                MapRetryPolicy(reconcile.RetryPolicy)),
            _ => throw new InvalidOperationException($"Timeout behavior policy '{policy.GetType().Name}' is not supported.")
        };

    internal static SchemaBindingArtifact MapSchemaBinding(SchemaBinding binding, bool isValidationEnabled)
        => MapSchemaBinding(binding, isValidationEnabled, binding?.ContractKind ?? SchemaContractKind.Unspecified);

    private static SchemaBindingArtifact MapSchemaBinding(SchemaBinding binding, bool isValidationEnabled, SchemaContractKind contractKind)
    {
        if (binding is null)
        {
            binding = new SchemaBinding
            {
                Id = Id.New(),
                ElementType = ElementType.Orchestration,
                ElementId = Id.New(),
                ContractId = Id.New(),
                ContractKey = string.Empty,
                ContractVersion = new SemanticVersion(0, 0, 0),
                RegistryProviderId = Id.New(),
                ContractKind = contractKind,
                StrictMode = false,
                IsValidationEnabled = false
            };
        }

        return new SchemaBindingArtifact(
            binding.Id,
            binding.ElementType,
            binding.ElementId,
            binding.ContractId,
            binding.ContractKey,
            binding.ContractVersion,
            binding.RegistryProviderId,
            binding.StrictMode)
        {
            IsValidationEnabled = isValidationEnabled && binding.IsValidationEnabled,
            RegistryProviderKey = binding.RegistryProviderKey,
            ContractKind = contractKind == SchemaContractKind.Unspecified ? binding.ContractKind : contractKind,
            BackendMap = binding.BackendMap,
            Snapshot = MapSnapshot(binding, contractKind)
        };
    }

    private static SchemaContractSnapshotArtifact MapSnapshot(SchemaBinding binding, SchemaContractKind contractKind)
    {
        if (binding?.Snapshot is null)
        {
            return null;
        }

        return new SchemaContractSnapshotArtifact
        {
            ContractKind = contractKind == SchemaContractKind.Unspecified ? binding.Snapshot.ContractKind : contractKind,
            RegistryProviderId = string.IsNullOrWhiteSpace(binding.Snapshot.RegistryProviderId) ? binding.RegistryProviderId.ToString() : binding.Snapshot.RegistryProviderId,
            RegistryProviderKey = string.IsNullOrWhiteSpace(binding.Snapshot.RegistryProviderKey) ? binding.RegistryProviderKey : binding.Snapshot.RegistryProviderKey,
            ContractId = string.IsNullOrWhiteSpace(binding.Snapshot.ContractId) ? binding.ContractId.ToString() : binding.Snapshot.ContractId,
            ContractKey = string.IsNullOrWhiteSpace(binding.Snapshot.ContractKey) ? binding.ContractKey : binding.Snapshot.ContractKey,
            ContractVersion = string.IsNullOrWhiteSpace(binding.Snapshot.ContractVersion) ? binding.ContractVersion.ToString() : binding.Snapshot.ContractVersion,
            SchemaFormat = binding.Snapshot.SchemaFormat,
            SchemaJson = binding.Snapshot.SchemaJson,
            ContentHash = binding.Snapshot.ContentHash,
            SourceArtifactId = binding.Snapshot.SourceArtifactId,
            ResolvedBy = binding.Snapshot.ResolvedBy,
            ResolvedAtUtc = binding.Snapshot.ResolvedAtUtc,
        };
    }

    private static bool IsRequestValidationEnabled(MessagingTaskConfiguration configuration)
        => configuration?.HasRequestValidation == true || configuration?.HasSchemaValidation == true;

    private static bool IsResponseValidationEnabled(MessagingTaskConfiguration configuration)
        => configuration?.HasResponseValidation == true || configuration?.ResponseSchemaBinding?.IsValidationEnabled == true;

    private static SchemaBinding GetRequestSchemaBinding(MessagingTaskConfiguration configuration)
    {
        if (configuration is null)
        {
            return null;
        }

        if (HasUsableSnapshot(configuration.RequestSchemaBinding))
        {
            return configuration.RequestSchemaBinding;
        }

        var commandRequestBinding = CreateCommandSideBinding(configuration.SchemaBinding, SchemaContractKind.CommandRequest);
        if (HasUsableSnapshot(commandRequestBinding))
        {
            return commandRequestBinding;
        }

        if (HasUsableSnapshot(configuration.SchemaBinding))
        {
            return configuration.SchemaBinding;
        }

        return IsUsableBindingReference(configuration.RequestSchemaBinding)
            ? configuration.RequestSchemaBinding
            : commandRequestBinding ?? configuration.SchemaBinding;
    }

    private static SchemaBinding GetResponseSchemaBinding(MessagingTaskConfiguration configuration)
    {
        if (configuration is null)
        {
            return null;
        }

        if (HasUsableSnapshot(configuration.ResponseSchemaBinding))
        {
            return configuration.ResponseSchemaBinding;
        }

        var commandResponseBinding = CreateCommandSideBinding(configuration.SchemaBinding, SchemaContractKind.CommandResponse);
        if (HasUsableSnapshot(commandResponseBinding))
        {
            return commandResponseBinding;
        }

        return IsUsableBindingReference(configuration.ResponseSchemaBinding)
            ? configuration.ResponseSchemaBinding
            : commandResponseBinding;
    }

    private static SchemaBinding CreateCommandSideBinding(SchemaBinding binding, SchemaContractKind contractKind)
    {
        if (binding?.ContractKind != SchemaContractKind.Command)
        {
            return null;
        }

        return new SchemaBinding
        {
            Id = binding.Id,
            ElementType = binding.ElementType,
            ElementId = binding.ElementId,
            ContractId = binding.ContractId,
            BackendMap = binding.BackendMap,
            ContractKey = binding.ContractKey,
            ContractVersion = binding.ContractVersion,
            RegistryProviderId = binding.RegistryProviderId,
            RegistryProviderKey = binding.RegistryProviderKey,
            ContractKind = contractKind,
            StrictMode = binding.StrictMode,
            IsValidationEnabled = contractKind == SchemaContractKind.CommandRequest && binding.IsValidationEnabled,
            Snapshot = binding.Snapshot?.ContractKind == contractKind ? binding.Snapshot : null
        };
    }

    private static bool IsUsableBindingReference(SchemaBinding binding)
        => binding is not null &&
            (!string.IsNullOrWhiteSpace(binding.ContractKey) || HasUsableSnapshot(binding));

    private static bool HasUsableSnapshot(SchemaBinding binding)
        => !string.IsNullOrWhiteSpace(binding?.Snapshot?.SchemaJson) ||
            !string.IsNullOrWhiteSpace(binding?.Snapshot?.ContentHash);
}
