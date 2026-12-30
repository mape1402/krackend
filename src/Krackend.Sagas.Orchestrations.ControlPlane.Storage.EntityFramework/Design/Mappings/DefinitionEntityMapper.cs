using System.Text.Json.Nodes;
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
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;
using TaskDefinitionModel = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TaskDefinition;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Mappings;

/// <summary>
/// Represents DefinitionEntityMapper.
/// </summary>
internal static class DefinitionEntityMapper
{
    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static OrchestrationDefinitionEntity ToEntity(this OrchestrationDefinition definition)
    {
        return new OrchestrationDefinitionEntity
        {
            Id = definition.Id,
            Key = definition.Key,
            Name = definition.Name,
            Domain = definition.Domain,
            DomainId = definition.DomainId,
            IsActive = definition.IsActive,
            StatusChangedBy = definition.StatusChangedBy,
            StatusChangedOnUtc = definition.StatusChangedOnUtc,
            CreatedOnUtc = definition.CreatedOnUtc,
            CreatedBy = definition.CreatedBy,
            UpdatedOnUtc = definition.UpdatedOnUtc,
            UpdatedBy = definition.UpdatedBy,
            Description = definition.Description,
            OwnerTeam = definition.OwnerTeam,
            OwnerTeamId = definition.OwnerTeamId,
            Tags = definition.Tags ?? new List<string>(),
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static OrchestrationDefinition ToDefinition(this OrchestrationDefinitionEntity entity)
    {
        return new OrchestrationDefinition
        {
            Id = entity.Id,
            Key = entity.Key,
            Name = entity.Name,
            Description = entity.Description,
            Domain = entity.Domain,
            DomainId = entity.DomainId,
            DomainDisplayName = entity.DomainRef?.DisplayName ?? entity.Domain ?? string.Empty,
            OwnerTeam = entity.OwnerTeam,
            OwnerTeamId = entity.OwnerTeamId,
            OwnerTeamDisplayName = entity.OwnerTeamRef?.DisplayName ?? entity.OwnerTeam ?? string.Empty,
            Tags = entity.Tags ?? new List<string>(),
            IsActive = entity.IsActive,
            StatusChangedBy = entity.StatusChangedBy,
            StatusChangedOnUtc = entity.StatusChangedOnUtc,
            CreatedOnUtc = entity.CreatedOnUtc,
            CreatedBy = entity.CreatedBy,
            UpdatedOnUtc = entity.UpdatedOnUtc,
            UpdatedBy = entity.UpdatedBy,
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static OrchestrationVersionEntity ToEntity(this OrchestrationVersion definition)
    {
        return new OrchestrationVersionEntity
        {
            Id = definition.Id,
            OrchestrationDefinitionId = definition.OrchestrationDefinitionId,
            Version = definition.Version?.ToString(),
            DraftSlot = string.IsNullOrWhiteSpace(definition.DraftSlot)
                ? GetDraftSlot(definition)
                : definition.DraftSlot,
            Status = definition.Status,
            VersionLabel = definition.VersionLabel,
            MaxInstanceDurationSeconds = definition.MaxInstanceDurationSeconds,
            IdleDurationSeconds = definition.IdleDurationSeconds,
            TriggerPathGraphJson = definition.TriggerPathGraph is null ? null : JsonSerializer.Serialize(definition.TriggerPathGraph),
            NormalizationGatesJson = definition.NormalizationGates is null ? null : JsonSerializer.Serialize(definition.NormalizationGates),
            SwitchGatesJson = definition.SwitchGates is null ? null : JsonSerializer.Serialize(definition.SwitchGates),
            Description = definition.Description,
            Checksum = definition.Checksum.ToString(),
            Notes = definition.Notes,
            CreatedOnUtc = definition.CreatedOnUtc,
            CreatedBy = definition.CreatedBy,
            ApprovedOnUtc = definition.ApprovedOnUtc,
            ApprovedBy = definition.ApprovedBy,
            UpdatedOnUtc = definition.UpdatedOnUtc,
            UpdatedBy = definition.UpdatedBy,
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static OrchestrationVersion ToDefinition(this OrchestrationVersionEntity entity)
    {
        return new OrchestrationVersion
        {
            Id = entity.Id,
            OrchestrationDefinitionId = entity.OrchestrationDefinitionId,
            Version = string.IsNullOrWhiteSpace(entity.Version) ? null : ParseSemanticVersion(entity.Version),
            DraftSlot = string.IsNullOrWhiteSpace(entity.DraftSlot)
                ? $"closed:{entity.Id}"
                : entity.DraftSlot,
            Status = entity.Status,
            VersionLabel = entity.VersionLabel,
            MaxInstanceDurationSeconds = entity.MaxInstanceDurationSeconds,
            IdleDurationSeconds = entity.IdleDurationSeconds,
            TriggerPathGraph = string.IsNullOrEmpty(entity.TriggerPathGraphJson) ? null : JsonSerializer.Deserialize<TriggerPathGraphArtifact>(entity.TriggerPathGraphJson),
            NormalizationGates = string.IsNullOrEmpty(entity.NormalizationGatesJson) ? null : JsonSerializer.Deserialize<NormalizationGateArtifact[]>(entity.NormalizationGatesJson),
            SwitchGates = string.IsNullOrEmpty(entity.SwitchGatesJson) ? null : JsonSerializer.Deserialize<SwitchGateArtifact[]>(entity.SwitchGatesJson),
            Description = entity.Description,
            Checksum = new Checksum(entity.Checksum),
            Notes = entity.Notes,
            CreatedOnUtc = entity.CreatedOnUtc,
            CreatedBy = entity.CreatedBy,
            ApprovedOnUtc = entity.ApprovedOnUtc,
            ApprovedBy = entity.ApprovedBy,
            UpdatedOnUtc = entity.UpdatedOnUtc,
            UpdatedBy = entity.UpdatedBy,
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static StageDefinitionEntity ToEntity(this StageDefinition definition)
    {
        return new StageDefinitionEntity
        {
            Id = definition.Id,
            OrchestrationVersionId = definition.OrchestrationVersionId,
            Key = definition.Key,
            Name = definition.Name,
            Order = definition.Order,
            Description = definition.Description,
            IsEnabled = definition.IsEnabled,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static DomainEntity ToEntity(this Domain definition)
    {
        return new DomainEntity
        {
            Id = definition.Id,
            Key = definition.Key,
            DisplayName = definition.DisplayName,
            Description = definition.Description,
            IsActive = definition.IsActive,
            CreatedOnUtc = definition.CreatedOnUtc,
            UpdatedOnUtc = definition.UpdatedOnUtc,
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static Domain ToDefinition(this DomainEntity entity)
    {
        return new Domain
        {
            Id = entity.Id,
            Key = entity.Key,
            DisplayName = entity.DisplayName,
            Description = entity.Description,
            IsActive = entity.IsActive,
            CreatedOnUtc = entity.CreatedOnUtc,
            UpdatedOnUtc = entity.UpdatedOnUtc,
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static MetadataDescriptorEntity ToEntity(this MetadataDescriptor descriptor)
    {
        return new MetadataDescriptorEntity
        {
            Id = descriptor.Id,
            Key = descriptor.Key,
            SourceKey = descriptor.SourceKey,
            DisplayName = descriptor.DisplayName,
            Description = descriptor.Description,
            SchemaJson = descriptor.SchemaJson,
            ContentHash = descriptor.ContentHash,
            CreatedOnUtc = descriptor.CreatedOnUtc,
            UpdatedOnUtc = descriptor.UpdatedOnUtc,
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static MetadataDescriptor ToDefinition(this MetadataDescriptorEntity entity)
    {
        return new MetadataDescriptor
        {
            Id = entity.Id,
            Key = entity.Key,
            SourceKey = string.IsNullOrWhiteSpace(entity.SourceKey) ? entity.Key : entity.SourceKey,
            DisplayName = entity.DisplayName,
            Description = entity.Description,
            SchemaJson = entity.SchemaJson,
            ContentHash = entity.ContentHash,
            CreatedOnUtc = entity.CreatedOnUtc,
            UpdatedOnUtc = entity.UpdatedOnUtc,
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static StageDefinition ToDefinition(this StageDefinitionEntity entity)
    {
        return new StageDefinition
        {
            Id = entity.Id,
            OrchestrationVersionId = entity.OrchestrationVersionId,
            Key = entity.Key,
            Name = entity.Name,
            Description = entity.Description,
            Order = entity.Order,
            IsEnabled = entity.IsEnabled,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static TaskDefinitionEntity ToEntity(this TaskDefinitionModel definition)
    {
        return new TaskDefinitionEntity
        {
            Id = definition.Id,
            StageDefinitionId = definition.StageDefinitionId,
            Key = definition.Key,
            Name = definition.Name,
            Order = definition.Order,
            Kind = definition.Kind,
            ExecutionMode = definition.ExecutionMode,
            ParallelGroupId = definition.ParallelGroupId,
            OnErrorPolicy = definition.OnErrorPolicy,
            DispatchType = definition.DispatchType,
            IsEnabled = definition.IsEnabled,
            Notes = definition.Notes,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
            Transformation = ToOptionalJson(definition.Transformation, definition.HasTransformation),
            Configuration = ToJson(definition.Configuration),
            RetryPolicy = ToOptionalJson(definition.RetryPolicy),
            TimeoutPolicy = ToOptionalJson(definition.TimeoutPolicy),
            CompensationDefinition = ToOptionalJson(definition.CompensationDefinition),
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static TaskDefinitionModel ToDefinition(this TaskDefinitionEntity entity)
    {
        return new TaskDefinitionModel
        {
            Id = entity.Id,
            StageDefinitionId = entity.StageDefinitionId,
            Key = entity.Key,
            Name = entity.Name,
            Order = entity.Order,
            Notes = entity.Notes,
            Kind = entity.Kind,
            ExecutionMode = entity.ExecutionMode,
            ParallelGroupId = entity.ParallelGroupId,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
            Transformation = ToStoredModel(entity.Transformation),
            HasTransformation = IsTransformationEnabled(entity.Transformation),
            Configuration = ToModel(entity.Configuration),
            RetryPolicy = ToOptionalModel(entity.RetryPolicy),
            TimeoutPolicy = ToOptionalModel(entity.TimeoutPolicy),
            OnErrorPolicy = entity.OnErrorPolicy,
            CompensationDefinition = ToOptionalModel(entity.CompensationDefinition),
            DispatchType = entity.DispatchType,
            IsEnabled = entity.IsEnabled,
        };
    }

    /// <summary>Maps a compensation plan to its root persistence row.</summary>
    public static CompensationPlanEntity ToEntity(this CompensationPlanDefinition definition)
        => new()
        {
            Id = definition.Id,
            OrchestrationVersionId = definition.OrchestrationVersionId,
        };

    /// <summary>Maps a compensation stage to persistence.</summary>
    public static CompensationStageDefinitionEntity ToEntity(this CompensationStageDefinition definition)
        => new()
        {
            Id = definition.Id,
            CompensationPlanId = definition.CompensationPlanId,
            ForwardStageId = definition.ForwardStageId,
            InsertBeforeForwardStageId = definition.InsertBeforeForwardStageId,
            Key = definition.Key,
            Name = definition.Name,
            Description = definition.Description,
            Order = definition.Order,
            IsEnabled = definition.IsEnabled,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
        };

    /// <summary>Maps a compensation task to persistence.</summary>
    public static CompensationTaskDefinitionEntity ToEntity(this CompensationTaskDefinition definition)
        => new()
        {
            Id = definition.Id,
            CompensationStageDefinitionId = definition.CompensationStageDefinitionId,
            Key = definition.Key,
            Name = definition.Name,
            Order = definition.Order,
            Notes = definition.Notes,
            Kind = definition.Kind,
            ExecutionMode = definition.ExecutionMode,
            ParallelGroupId = definition.ParallelGroupId,
            InsertBeforeForwardTaskId = definition.InsertBeforeForwardTaskId,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
            Transformation = ToOptionalJson(definition.Transformation, definition.HasTransformation),
            Configuration = ToJson(definition.Configuration),
            RetryPolicy = ToOptionalJson(definition.RetryPolicy),
            TimeoutPolicy = ToOptionalJson(definition.TimeoutPolicy),
            OnErrorPolicy = definition.OnErrorPolicy,
            DispatchType = definition.DispatchType,
            IsEnabled = definition.IsEnabled,
        };

    /// <summary>Maps a compensation parallel group to persistence.</summary>
    public static CompensationParallelGroupDefinitionEntity ToEntity(this CompensationParallelGroupDefinition definition)
        => new()
        {
            Id = definition.Id,
            CompensationStageDefinitionId = definition.CompensationStageDefinitionId,
            Order = definition.Order,
            ForwardParallelGroupId = definition.ForwardParallelGroupId,
            InsertBeforeForwardTaskId = definition.InsertBeforeForwardTaskId,
            Name = definition.Name,
            JoinPolicy = definition.JoinPolicy,
            MaxParallelAgents = definition.MaxParallelAgents,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
        };

    /// <summary>Maps a compensation branch rule to persistence.</summary>
    public static CompensationBranchRuleDefinitionEntity ToEntity(this CompensationBranchRuleDefinition definition)
        => new()
        {
            Id = definition.Id,
            CompensationStageDefinitionId = definition.CompensationStageDefinitionId,
            FromType = definition.FromType,
            FromId = definition.FromId,
            Condition = ToOptionalJson(definition.Condition, isEnabled: true),
            NavigateToType = definition.NavigateToType,
            NavigateToId = definition.NavigateToId,
        };

    /// <summary>Maps a compensation relation to persistence.</summary>
    public static CompensationRelationEntity ToEntity(this CompensationRelation definition)
        => new()
        {
            Id = definition.Id,
            CompensationPlanId = definition.CompensationPlanId,
            ForwardElementType = definition.ForwardElementType,
            ForwardElementId = definition.ForwardElementId,
            CompensationTaskId = definition.CompensationTaskId,
            ActivationPolicy = definition.ActivationPolicy,
        };

    /// <summary>Maps a compensation stage from persistence.</summary>
    public static CompensationStageDefinition ToDefinition(this CompensationStageDefinitionEntity entity)
        => new()
        {
            Id = entity.Id,
            CompensationPlanId = entity.CompensationPlanId,
            ForwardStageId = entity.ForwardStageId,
            InsertBeforeForwardStageId = entity.InsertBeforeForwardStageId,
            Key = entity.Key,
            Name = entity.Name,
            Description = entity.Description,
            Order = entity.Order,
            IsEnabled = entity.IsEnabled,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
        };

    /// <summary>Maps a compensation task from persistence.</summary>
    public static CompensationTaskDefinition ToDefinition(this CompensationTaskDefinitionEntity entity)
        => new()
        {
            Id = entity.Id,
            CompensationStageDefinitionId = entity.CompensationStageDefinitionId,
            Key = entity.Key,
            Name = entity.Name,
            Order = entity.Order,
            Notes = entity.Notes,
            Kind = entity.Kind,
            ExecutionMode = entity.ExecutionMode,
            ParallelGroupId = entity.ParallelGroupId,
            InsertBeforeForwardTaskId = entity.InsertBeforeForwardTaskId,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
            Transformation = ToStoredModel(entity.Transformation),
            HasTransformation = IsTransformationEnabled(entity.Transformation),
            Configuration = ToModel(entity.Configuration),
            RetryPolicy = ToOptionalModel(entity.RetryPolicy),
            TimeoutPolicy = ToOptionalModel(entity.TimeoutPolicy),
            OnErrorPolicy = entity.OnErrorPolicy,
            DispatchType = entity.DispatchType,
            IsEnabled = entity.IsEnabled,
        };

    /// <summary>Maps a compensation parallel group from persistence.</summary>
    public static CompensationParallelGroupDefinition ToDefinition(this CompensationParallelGroupDefinitionEntity entity)
        => new()
        {
            Id = entity.Id,
            CompensationStageDefinitionId = entity.CompensationStageDefinitionId,
            Order = entity.Order,
            ForwardParallelGroupId = entity.ForwardParallelGroupId,
            InsertBeforeForwardTaskId = entity.InsertBeforeForwardTaskId,
            Name = entity.Name,
            JoinPolicy = entity.JoinPolicy,
            MaxParallelAgents = entity.MaxParallelAgents,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
        };

    /// <summary>Maps a compensation branch rule from persistence.</summary>
    public static CompensationBranchRuleDefinition ToDefinition(this CompensationBranchRuleDefinitionEntity entity)
        => new()
        {
            Id = entity.Id,
            CompensationStageDefinitionId = entity.CompensationStageDefinitionId,
            FromType = entity.FromType,
            FromId = entity.FromId,
            Condition = ToStoredModel(entity.Condition),
            NavigateToType = entity.NavigateToType,
            NavigateToId = entity.NavigateToId,
        };

    /// <summary>Maps a compensation relation from persistence.</summary>
    public static CompensationRelation ToDefinition(this CompensationRelationEntity entity)
        => new()
        {
            Id = entity.Id,
            CompensationPlanId = entity.CompensationPlanId,
            ForwardElementType = entity.ForwardElementType,
            ForwardElementId = entity.ForwardElementId,
            CompensationTaskId = entity.CompensationTaskId,
            ActivationPolicy = entity.ActivationPolicy,
        };

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static TriggerBindingEntity ToEntity(this TriggerBinding definition)
    {
        return new TriggerBindingEntity
        {
            Id = definition.Id,
            OrchestrationVersionId = definition.OrchestrationVersionId,
            Key = definition.Key,
            TriggerType = definition.TriggerType,
            IsEnabled = definition.IsEnabled,
            Description = definition.Description,
            TriggerChannel = ToJson(definition.TriggerChannel),
            CompensationDefinition = ToOptionalJson(definition.CompensationDefinition),
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static TriggerBinding ToDefinition(this TriggerBindingEntity entity)
    {
        return new TriggerBinding
        {
            Id = entity.Id,
            OrchestrationVersionId = entity.OrchestrationVersionId,
            Key = entity.Key,
            TriggerType = entity.TriggerType,
            TriggerChannel = ToModel(entity.TriggerChannel),
            IsEnabled = entity.IsEnabled,
            Description = entity.Description,
            CompensationDefinition = ToOptionalModel(entity.CompensationDefinition),
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static VariableDefinitionEntity ToEntity(this VariableDefinition definition)
    {
        return new VariableDefinitionEntity
        {
            Id = definition.Id,
            OrchestrationVersionId = definition.OrchestrationVersionId,
            Key = definition.Key,
            DisplayName = definition.DisplayName,
            Description = definition.Description,
            Scope = definition.Scope,
            ValueType = definition.ValueType,
            DefaultValue = definition.DefaultValue,
            IsRequired = definition.IsRequired,
            IsSensitive = definition.IsSensitive,
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static VariableDefinition ToDefinition(this VariableDefinitionEntity entity)
    {
        return new VariableDefinition
        {
            Id = entity.Id,
            OrchestrationVersionId = entity.OrchestrationVersionId,
            Key = entity.Key,
            DisplayName = entity.DisplayName,
            Description = entity.Description,
            Scope = entity.Scope,
            ValueType = entity.ValueType,
            DefaultValue = entity.DefaultValue,
            IsRequired = entity.IsRequired,
            IsSensitive = entity.IsSensitive,
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static ParallelGroupDefinitionEntity ToEntity(this ParallelGroupDefinition definition)
    {
        return new ParallelGroupDefinitionEntity
        {
            Id = definition.Id,
            StageDefinitionId = definition.StageDefinitionId,
            Name = definition.Name,
            Order = definition.Order,
            JoinPolicy = definition.JoinPolicy,
            MaxParallelAgents = definition.MaxParallelAgents,
            ExecutionCondition = ToOptionalJson(definition.ExecutionCondition, definition.HasExecutionCondition),
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static ParallelGroupDefinition ToDefinition(this ParallelGroupDefinitionEntity entity)
    {
        return new ParallelGroupDefinition
        {
            Id = entity.Id,
            StageDefinitionId = entity.StageDefinitionId,
            Name = entity.Name,
            Order = entity.Order,
            JoinPolicy = entity.JoinPolicy,
            MaxParallelAgents = entity.MaxParallelAgents,
            ExecutionCondition = ToStoredModel(entity.ExecutionCondition),
            HasExecutionCondition = IsExecutionConditionEnabled(entity.ExecutionCondition),
        };
    }

    /// <summary>
    /// Executes ToEntity.
    /// </summary>
    public static BranchRuleDefinitionEntity ToEntity(this BranchRuleDefinition definition, Id stageDefinitionId)
    {
        return new BranchRuleDefinitionEntity
        {
            Id = definition.Id,
            StageDefinitionId = stageDefinitionId,
            FromType = definition.FromType,
            FromId = definition.FromId,
            NavigateToType = definition.NavigateToType,
            NavigateToId = definition.NavigateToId,
            Condition = ToJson(definition.Condition),
        };
    }

    /// <summary>
    /// Executes ToDefinition.
    /// </summary>
    public static BranchRuleDefinition ToDefinition(this BranchRuleDefinitionEntity entity)
    {
        return new BranchRuleDefinition
        {
            Id = entity.Id,
            FromType = entity.FromType,
            FromId = entity.FromId,
            Condition = ToModel(entity.Condition),
            NavigateToType = entity.NavigateToType,
            NavigateToId = entity.NavigateToId,
        };
    }

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static ExecutionConditionJsonModel ToJson(ExecutionCondition source)
        => new()
        {
            IsEnabled = true,
            Engine = source.Engine,
            Configuration = source.Configuration switch
            {
                DslConditionConfiguration dsl => new ConditionConfigurationEnvelopeJsonModel
                {
                    Type = "dsl",
                    Dsl = new DslConditionConfigurationJsonModel { Expression = dsl.Expression.ToString() },
                },
                _ => throw new NotSupportedException($"Condition configuration '{source.Configuration?.GetType().Name}' is not supported."),
            },
          };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static ExecutionConditionJsonModel ToOptionalJson(ExecutionCondition source)
        => source is null ? null : ToJson(source);

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static ExecutionConditionJsonModel ToOptionalJson(ExecutionCondition source, bool isEnabled)
    {
        if (!isEnabled)
        {
            var json = source is null ? new ExecutionConditionJsonModel() : ToJson(source);
            json.IsEnabled = false;
            return json;
        }

        return source is null
            ? null
            : ToJson(source);
    }

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static ExecutionCondition ToModel(ExecutionConditionJsonModel source)
    {
        var type = (source?.Configuration?.Type ?? string.Empty).Trim().ToLowerInvariant();
        var dslExpression = source?.Configuration?.Dsl?.Expression;
        var shouldUseDsl = type == "dsl" || !string.IsNullOrWhiteSpace(dslExpression);

        return new ExecutionCondition
        {
            Engine = source?.Engine ?? EngineType.DSL,
            Configuration = shouldUseDsl
                ? new DslConditionConfiguration { Expression = new Expression(dslExpression ?? string.Empty) }
                : new DslConditionConfiguration(),
        };
    }

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static RetryPolicyJsonModel ToJson(RetryPolicy source)
        => new()
        {
            MaxRetries = source.MaxRetries,
            StrategyType = source.StrategyType,
            Strategy = source.Strategy switch
            {
                FixedRetryStrategy fixedStrategy => new RetryStrategyEnvelopeJsonModel
                {
                    Type = "fixed",
                    Fixed = new FixedRetryStrategyJsonModel { Delay = fixedStrategy.Delay.Value },
                },
                _ => throw new NotSupportedException($"Retry strategy '{source.Strategy?.GetType().Name}' is not supported."),
            },
            RetryableErrorCodes = source.RetryableErrorCodes ?? new List<string>(),
            StopOnNonRetryableError = source.StopOnNonRetryableError,
          };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static RetryPolicyJsonModel ToOptionalJson(RetryPolicy source)
        => source is null ? null : ToJson(source);

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static RetryPolicy ToModel(RetryPolicyJsonModel source)
        => new()
        {
            MaxRetries = source?.MaxRetries ?? 0,
            StrategyType = source?.StrategyType ?? RetryStrategyType.Fixed,
            Strategy = (source?.Strategy?.Type ?? string.Empty).ToLowerInvariant() switch
            {
                "fixed" => new FixedRetryStrategy { Delay = new Duration(source.Strategy.Fixed?.Delay ?? TimeSpan.Zero) },
                _ => new FixedRetryStrategy(),
            },
            RetryableErrorCodes = source?.RetryableErrorCodes ?? new List<string>(),
            StopOnNonRetryableError = source?.StopOnNonRetryableError ?? false,
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static TimeoutPolicyJsonModel ToJson(TimeoutPolicy source)
        => new()
        {
            Timeout = source.Timeout.Value,
            TimeoutBehavior = source.TimeoutBehavior,
            TimeoutBehaviorPolicy = source.TimeoutBehaviorPolicy switch
            {
                FailTimeoutBehaviorPolicy fail => new TimeoutBehaviorPolicyEnvelopeJsonModel
                {
                    Type = "fail",
                    Fail = new FailTimeoutBehaviorPolicyJsonModel { ErrorCode = fail.ErrorCode },
                },
                WaitTimeoutBehaviorPolicy wait => new TimeoutBehaviorPolicyEnvelopeJsonModel
                {
                    Type = "wait",
                    Wait = new WaitTimeoutBehaviorPolicyJsonModel
                    {
                        OrchestrationAction = wait.OrchestrationAction,
                        WaitingTime = wait.WaitingTime.Value,
                    },
                },
                ReconcileTimeoutBehaviorPolicy reconcile => new TimeoutBehaviorPolicyEnvelopeJsonModel
                {
                    Type = "reconcile",
                    Reconcile = new ReconcileTimeoutBehaviorPolicyJsonModel
                    {
                        OrchestrationAction = reconcile.OrchestrationAction,
                        RetryPolicy = ToJson(reconcile.RetryPolicy),
                    },
                },
                _ => throw new NotSupportedException($"Timeout behavior policy '{source.TimeoutBehaviorPolicy?.GetType().Name}' is not supported."),
            },
          };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static TimeoutPolicyJsonModel ToOptionalJson(TimeoutPolicy source)
        => source is null ? null : ToJson(source);

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static TimeoutPolicy ToModel(TimeoutPolicyJsonModel source)
        => new()
        {
            Timeout = new Duration(source?.Timeout ?? TimeSpan.Zero),
            TimeoutBehavior = source?.TimeoutBehavior ?? TimeoutBehavior.Fail,
            TimeoutBehaviorPolicy = (source?.TimeoutBehaviorPolicy?.Type ?? string.Empty).ToLowerInvariant() switch
            {
                "fail" => new FailTimeoutBehaviorPolicy { ErrorCode = source.TimeoutBehaviorPolicy.Fail?.ErrorCode },
                "wait" => new WaitTimeoutBehaviorPolicy
                {
                    OrchestrationAction = source.TimeoutBehaviorPolicy.Wait?.OrchestrationAction ?? OrchestrationActionOnTimeout.Block,
                    WaitingTime = new Duration(source.TimeoutBehaviorPolicy.Wait?.WaitingTime ?? TimeSpan.Zero),
                },
                "reconcile" => new ReconcileTimeoutBehaviorPolicy
                {
                    OrchestrationAction = source.TimeoutBehaviorPolicy.Reconcile?.OrchestrationAction ?? OrchestrationActionOnTimeout.Block,
                    RetryPolicy = ToModel(source.TimeoutBehaviorPolicy.Reconcile?.RetryPolicy),
                },
                _ => new FailTimeoutBehaviorPolicy(),
            },
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static TransformationDefinitionJsonModel ToJson(TransformationDefinition source)
        => new()
        {
            IsEnabled = true,
            Engine = source.Engine,
            Configuration = source.Configuration switch
            {
                DslTransformationConfiguration dsl => new TransformationConfigurationEnvelopeJsonModel
                {
                    Type = "dsl",
                    Dsl = new DslTransformationConfigurationJsonModel
                    {
                        Dsl = dsl.Dsl,
                        SourceContextHash = dsl.SourceContextHash,
                        TargetSchemaHash = dsl.TargetSchemaHash,
                        SemanticDiagnosticsJson = dsl.SemanticDiagnosticsJson,
                    },
                },
                _ => throw new NotSupportedException($"Transformation configuration '{source.Configuration?.GetType().Name}' is not supported."),
            },
          };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static TransformationDefinitionJsonModel ToOptionalJson(TransformationDefinition source)
        => source is null ? null : ToJson(source);

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static TransformationDefinitionJsonModel ToOptionalJson(TransformationDefinition source, bool isEnabled)
    {
        if (!isEnabled)
        {
            var json = source is null ? new TransformationDefinitionJsonModel() : ToJson(source);
            json.IsEnabled = false;
            return json;
        }

        return source is null
            ? null
            : ToJson(source);
    }

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static TransformationDefinition ToModel(TransformationDefinitionJsonModel source)
        => new()
        {
            Engine = source?.Engine ?? EngineType.DSL,
            Configuration = (source?.Configuration?.Type ?? string.Empty).ToLowerInvariant() switch
            {
                "dsl" => ToModel(source.Configuration.Dsl),
                _ => ToModel(source?.Configuration?.Dsl),
            },
        };

    private static DslTransformationConfiguration ToModel(DslTransformationConfigurationJsonModel source)
        => new()
        {
            Dsl = source?.Dsl ?? string.Empty,
            SourceContextHash = source?.SourceContextHash ?? string.Empty,
            TargetSchemaHash = source?.TargetSchemaHash ?? string.Empty,
            SemanticDiagnosticsJson = string.IsNullOrWhiteSpace(source?.SemanticDiagnosticsJson)
                ? "{}"
                : source.SemanticDiagnosticsJson,
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static ValidationDefinitionJsonModel ToJson(ValidationDefinition source)
        => new()
        {
            IsEnabled = true,
            Engine = source.Engine,
            ErrorCode = string.IsNullOrWhiteSpace(source.ErrorCode) ? "PayloadValidationFailed" : source.ErrorCode,
            Configuration = ToJson(source.Configuration),
        };

    private static ValidationConfigurationEnvelopeJsonModel ToJson(IValidationConfiguration configuration)
        => configuration switch
        {
            DslValidationConfiguration dsl => new ValidationConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslValidationConfigurationJsonModel
                    {
                        Dsl = dsl.Dsl,
                        SchemaHash = dsl.SchemaHash,
                        SourceContextHash = dsl.SourceContextHash,
                        SemanticDiagnosticsJson = dsl.SemanticDiagnosticsJson,
                    },
            },
            null => new ValidationConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslValidationConfigurationJsonModel(),
            },
            _ => throw new NotSupportedException($"Validation configuration '{configuration.GetType().Name}' is not supported."),
        };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static ValidationDefinitionJsonModel ToOptionalJson(
        ValidationDefinition source,
        bool isEnabled,
        string fallbackErrorCode)
    {
        if (!isEnabled)
        {
            var json = source is null ? CreateEmptyValidationJson(fallbackErrorCode) : ToJson(source);
            json.IsEnabled = false;
            return json;
        }

        if (source is null)
        {
            var json = CreateEmptyValidationJson(fallbackErrorCode);
            json.IsEnabled = true;
            return json;
        }

        var enabledJson = ToJson(source);
        enabledJson.IsEnabled = true;
        return enabledJson;
    }

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static ValidationDefinition ToModel(ValidationDefinitionJsonModel source)
        => new()
        {
            Engine = source?.Engine ?? EngineType.DSL,
            ErrorCode = string.IsNullOrWhiteSpace(source?.ErrorCode) ? "PayloadValidationFailed" : source.ErrorCode,
            Configuration = (source?.Configuration?.Type ?? string.Empty).ToLowerInvariant() switch
            {
                "dsl" => ToModel(source.Configuration.Dsl),
                _ => ToModel(source?.Configuration?.Dsl),
            },
        };

    private static DslValidationConfiguration ToModel(DslValidationConfigurationJsonModel source)
        => new()
        {
            Dsl = source?.Dsl ?? string.Empty,
            SchemaHash = source?.SchemaHash ?? string.Empty,
            SourceContextHash = source?.SourceContextHash ?? string.Empty,
            SemanticDiagnosticsJson = string.IsNullOrWhiteSpace(source?.SemanticDiagnosticsJson)
                ? "{}"
                : source.SemanticDiagnosticsJson,
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static TaskConfigurationEnvelopeJsonModel ToJson(ITaskConfiguration source)
        => source switch
        {
            HttpTaskConfiguration http => new TaskConfigurationEnvelopeJsonModel
            {
                Type = "http",
                Http = new HttpTaskConfigurationJsonModel
                {
                SchemaBinding = ToJson(http.SchemaBinding, http.HasSchemaValidation),
                BaseUrlVariableRef = http.BaseUrlVariableRef,
                RelativePath = http.RelativePath,
                Method = http.Method,
                HeadersTemplateJson = http.HeadersTemplate?.ToJsonString(),
                QueryTemplateJson = http.QueryTemplate?.ToJsonString(),
                ExpectedStatusCodes = http.ExpectedStatusCodes ?? new List<int>(),
                AllowSyncResponse = http.AllowSyncResponse,
                },
            },
            MessagingTaskConfiguration messaging => new TaskConfigurationEnvelopeJsonModel
            {
                Type = "messaging",
                Messaging = new MessagingTaskConfigurationJsonModel
                {
                    Topic = messaging.Topic,
                    RoutingScope = messaging.RoutingScope,
                    Version = messaging.Version.ToString(),
                    SchemaBinding = ToJson(messaging.SchemaBinding, HasAnyMessagingValidation(messaging)),
                    RequestSchemaBinding = ToJson(
                        messaging.RequestSchemaBinding ?? messaging.SchemaBinding,
                        IsRequestValidationEnabled(messaging),
                        SchemaContractKind.CommandRequest),
                    ResponseSchemaBinding = ToJson(
                        messaging.ResponseSchemaBinding,
                        IsResponseValidationEnabled(messaging),
                        SchemaContractKind.CommandResponse),
                    RequestValidation = ToOptionalJson(
                        messaging.RequestValidation,
                        IsRequestValidationEnabled(messaging),
                        "RequestValidationFailed"),
                    ResponseValidation = ToOptionalJson(
                        messaging.ResponseValidation,
                        IsResponseValidationEnabled(messaging),
                        "ResponseValidationFailed"),
                },
            },
            PluginTaskConfiguration plugin => new TaskConfigurationEnvelopeJsonModel
            {
                Type = "plugin",
                Plugin = new PluginTaskConfigurationJsonModel
                {
                    PluginId = plugin.PluginId.ToString(),
                },
            },
            HumanApprovalTaskConfiguration => new TaskConfigurationEnvelopeJsonModel
            {
                Type = "humanApproval",
                HumanApproval = new HumanApprovalTaskConfigurationJsonModel(),
            },
            _ => throw new NotSupportedException($"Task configuration '{source?.GetType().Name}' is not supported."),
        };

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static ITaskConfiguration ToModel(TaskConfigurationEnvelopeJsonModel source)
    {
        if (source is null)
        {
            return new HumanApprovalTaskConfiguration();
        }

        return (source.Type ?? string.Empty).ToLowerInvariant() switch
        {
            "http" => new HttpTaskConfiguration
            {
                SchemaBinding = ToModel(source.Http?.SchemaBinding),
                HasSchemaValidation = IsSchemaValidationEnabled(source.Http?.SchemaBinding),
                BaseUrlVariableRef = source.Http?.BaseUrlVariableRef,
                RelativePath = source.Http?.RelativePath,
                Method = source.Http?.Method,
                HeadersTemplate = string.IsNullOrWhiteSpace(source.Http?.HeadersTemplateJson) ? null : JsonNode.Parse(source.Http.HeadersTemplateJson),
                QueryTemplate = string.IsNullOrWhiteSpace(source.Http?.QueryTemplateJson) ? null : JsonNode.Parse(source.Http.QueryTemplateJson),
                ExpectedStatusCodes = source.Http?.ExpectedStatusCodes ?? new List<int>(),
                AllowSyncResponse = source.Http?.AllowSyncResponse ?? false,
            },
            "messaging" => ToMessagingTaskConfiguration(source.Messaging),
            "plugin" => new PluginTaskConfiguration
            {
                PluginId = ParseId(source.Plugin?.PluginId),
            },
            _ => new HumanApprovalTaskConfiguration(),
        };
    }

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static CompensationDefinitionJsonModel ToJson(CompensationDefinition source)
        => new()
        {
            CompensationTaskKind = source.CompensationTaskKind,
            HasTransformation = source.HasTransformation,
            HasExecutionCondition = source.HasExecutionCondition,
            Transformation = ToOptionalJson(source.Transformation, source.HasTransformation),
            ExecutionCondition = ToOptionalJson(source.ExecutionCondition, source.HasExecutionCondition),
            Configuration = ToJson(source.Configuration),
            RetryPolicy = ToOptionalJson(source.RetryPolicy),
            TimeoutPolicy = ToOptionalJson(source.TimeoutPolicy),
            DispatchType = source.DispatchType,
            OnErrorPolicy = ResolveCompensationOnErrorPolicy(source.OnErrorPolicy),
        };

    /// <summary>
    /// Executes ToOptionalJson.
    /// </summary>
    private static CompensationDefinitionJsonModel ToOptionalJson(CompensationDefinition source)
        => source is null ? null : ToJson(source);

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static CompensationDefinition ToModel(CompensationDefinitionJsonModel source)
        => new()
        {
            CompensationTaskKind = source?.CompensationTaskKind ?? TaskKind.Messaging,
            Transformation = ToOptionalModel(source?.Transformation),
            HasTransformation = source?.HasTransformation ?? false,
            ExecutionCondition = ToOptionalModel(source?.ExecutionCondition),
            HasExecutionCondition = source?.HasExecutionCondition ?? false,
            Configuration = ToModel(source?.Configuration),
            RetryPolicy = ToOptionalModel(source?.RetryPolicy),
            TimeoutPolicy = ToOptionalModel(source?.TimeoutPolicy),
            DispatchType = source?.DispatchType ?? TaskDispatchType.FireAndForget,
            OnErrorPolicy = ResolveCompensationOnErrorPolicy(source?.OnErrorPolicy ?? OnErrorPolicy.Stop),
        };

    private static OnErrorPolicy ResolveCompensationOnErrorPolicy(OnErrorPolicy requested)
        => requested == OnErrorPolicy.Continue ? OnErrorPolicy.Continue : OnErrorPolicy.Stop;

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static ExecutionCondition ToOptionalModel(ExecutionConditionJsonModel source)
    {
        if (!IsExecutionConditionEnabled(source))
        {
            return null;
        }

        // Treat empty JSON payloads as no execution condition.
        var config = source.Configuration;
        var type = (config?.Type ?? string.Empty).Trim();
        var dslExpression = config?.Dsl?.Expression;
        if (config is null && string.IsNullOrWhiteSpace(type) && string.IsNullOrWhiteSpace(dslExpression))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(type) && string.IsNullOrWhiteSpace(dslExpression))
        {
            return null;
        }

        return ToModel(source);
    }

    private static string GetDraftSlot(OrchestrationVersion definition)
        => definition.Status is OrchestrationVersionStatus.Draft or OrchestrationVersionStatus.PendingDeployment
            ? $"open:{definition.OrchestrationDefinitionId}"
            : $"closed:{definition.Id}";

    /// <summary>
    /// Restores a stored condition even when it is disabled. Its activation flag is exposed
    /// separately through <c>HasExecutionCondition</c> so editing a version never erases DSL.
    /// </summary>
    private static ExecutionCondition ToStoredModel(ExecutionConditionJsonModel source)
    {
        if (source is null)
        {
            return null;
        }

        var config = source.Configuration;
        var type = (config?.Type ?? string.Empty).Trim();
        var dslExpression = config?.Dsl?.Expression;
        return config is null || (string.IsNullOrWhiteSpace(type) && string.IsNullOrWhiteSpace(dslExpression))
            ? null
            : ToModel(source);
    }

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static TransformationDefinition ToOptionalModel(TransformationDefinitionJsonModel source)
        => IsTransformationEnabled(source) ? ToModel(source) : null;

    /// <summary>
    /// Restores a stored mapping independently of its activation state.
    /// </summary>
    private static TransformationDefinition ToStoredModel(TransformationDefinitionJsonModel source)
        => source?.Configuration is null ? null : ToModel(source);

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static ValidationDefinition ToOptionalModel(ValidationDefinitionJsonModel source)
        => IsValidationEnabled(source) ? ToModel(source) : null;

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static RetryPolicy ToOptionalModel(RetryPolicyJsonModel source)
        => source is null ? null : ToModel(source);

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static TimeoutPolicy ToOptionalModel(TimeoutPolicyJsonModel source)
        => source is null ? null : ToModel(source);

    /// <summary>
    /// Executes ToOptionalModel.
    /// </summary>
    private static CompensationDefinition ToOptionalModel(CompensationDefinitionJsonModel source)
        => source is null ? null : ToModel(source);

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static TriggerChannelEnvelopeJsonModel ToJson(ITriggerChannel source)
        => source switch
        {
            EventTriggerChannel evt => new TriggerChannelEnvelopeJsonModel
            {
                Type = "event",
                Event = new EventTriggerChannelJsonModel
                {
                    SchemaBinding = ToJson(evt.SchemaBinding, evt.HasSchemaValidation),
                    Validation = ToOptionalJson(
                        evt.Validation,
                        IsEventValidationEnabled(evt),
                        "TriggerValidationFailed"),
                    Topic = evt.Topic,
                    Version = evt.Version.ToString(),
                },
            },
            _ => throw new NotSupportedException($"Trigger channel '{source?.GetType().Name}' is not supported."),
        };

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static ITriggerChannel ToModel(TriggerChannelEnvelopeJsonModel source)
        => (source?.Type ?? string.Empty).ToLowerInvariant() switch
        {
            "event" => ToEventTriggerChannel(source.Event),
            _ => new EventTriggerChannel(),
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static SchemaBindingJsonModel ToJson(SchemaBinding source)
        => new()
        {
            Id = source.Id.ToString(),
            ElementType = source.ElementType,
            ElementId = source.ElementId.ToString(),
            ContractId = source.ContractId.ToString(),
            ContractKey = source.ContractKey,
            ContractVersion = source.ContractVersion.ToString(),
            RegistryProviderId = source.RegistryProviderId.ToString(),
            RegistryProviderKey = source.RegistryProviderKey,
            ContractKind = source.ContractKind,
            StrictMode = source.StrictMode,
            IsValidationEnabled = source.IsValidationEnabled,
            Snapshot = ToJson(source.Snapshot),
        };

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static SchemaBindingJsonModel ToJson(SchemaBinding source, bool isValidationEnabled)
        => ToJson(source, isValidationEnabled, source?.ContractKind ?? SchemaContractKind.Unspecified);

    /// <summary>
    /// Executes ToJson.
    /// </summary>
    private static SchemaBindingJsonModel ToJson(SchemaBinding source, bool isValidationEnabled, SchemaContractKind contractKind)
    {
        if (!isValidationEnabled)
        {
            var disabledJson = source is null ? new SchemaBindingJsonModel() : ToJson(source);
            disabledJson.IsValidationEnabled = false;
            disabledJson.ContractKind = contractKind;
            return disabledJson;
        }

        var json = source is null ? new SchemaBindingJsonModel() : ToJson(source);
        json.IsValidationEnabled = true;
        json.ContractKind = contractKind;
        return json;
    }

    /// <summary>
    /// Executes ToModel.
    /// </summary>
    private static SchemaBinding ToModel(SchemaBindingJsonModel source)
    {
        // Null and the disabled empty marker emitted by ToJson(null, false) mean
        // no reference. Preserve any configured data (including whitespace) so
        // malformed, strict or validation-enabled bindings still reach validation.
        if (source is null ||
            (!source.IsValidationEnabled && !source.StrictMode && source.Snapshot is null &&
             string.IsNullOrEmpty(source.Id) && string.IsNullOrEmpty(source.ElementId) &&
             string.IsNullOrEmpty(source.ContractId) && string.IsNullOrEmpty(source.ContractKey) &&
             string.IsNullOrEmpty(source.ContractVersion) && string.IsNullOrEmpty(source.RegistryProviderId) &&
             string.IsNullOrEmpty(source.RegistryProviderKey)))
        {
            return null;
        }

        return new()
        {
            Id = ParseId(source?.Id),
            ElementType = source?.ElementType ?? ElementType.Task,
            ElementId = ParseId(source?.ElementId),
            ContractId = ParseId(source?.ContractId),
            ContractKey = source?.ContractKey ?? string.Empty,
            ContractVersion = ParseSemanticVersion(source?.ContractVersion),
            RegistryProviderId = ParseId(source?.RegistryProviderId),
            RegistryProviderKey = source?.RegistryProviderKey ?? string.Empty,
            ContractKind = source?.ContractKind ?? SchemaContractKind.Unspecified,
            StrictMode = source?.StrictMode ?? false,
            Snapshot = ToModel(source?.Snapshot),
            IsValidationEnabled = IsSchemaValidationEnabled(source),
        };
    }

    private static SchemaContractSnapshotJsonModel ToJson(DesignSchemaContractSnapshot source)
    {
        if (source is null)
        {
            return null;
        }

        return new SchemaContractSnapshotJsonModel
        {
            ContractKind = source.ContractKind,
            RegistryProviderId = source.RegistryProviderId,
            RegistryProviderKey = source.RegistryProviderKey,
            ContractId = source.ContractId,
            ContractKey = source.ContractKey,
            ContractVersion = source.ContractVersion,
            SchemaFormat = source.SchemaFormat,
            SchemaJson = source.SchemaJson,
            ContentHash = source.ContentHash,
            SourceArtifactId = source.SourceArtifactId,
            ResolvedBy = source.ResolvedBy,
            ResolvedAtUtc = source.ResolvedAtUtc,
        };
    }

    private static DesignSchemaContractSnapshot ToModel(SchemaContractSnapshotJsonModel source)
    {
        if (source is null)
        {
            return null;
        }

        return new DesignSchemaContractSnapshot
        {
            ContractKind = source.ContractKind,
            RegistryProviderId = source.RegistryProviderId ?? string.Empty,
            RegistryProviderKey = source.RegistryProviderKey ?? string.Empty,
            ContractId = source.ContractId ?? string.Empty,
            ContractKey = source.ContractKey ?? string.Empty,
            ContractVersion = source.ContractVersion ?? string.Empty,
            SchemaFormat = string.IsNullOrWhiteSpace(source.SchemaFormat) ? "ButterMorph" : source.SchemaFormat,
            SchemaJson = string.IsNullOrWhiteSpace(source.SchemaJson) ? "{}" : source.SchemaJson,
            ContentHash = source.ContentHash ?? string.Empty,
            SourceArtifactId = source.SourceArtifactId ?? string.Empty,
            ResolvedBy = source.ResolvedBy ?? string.Empty,
            ResolvedAtUtc = source.ResolvedAtUtc == default ? DateTimeOffset.UtcNow : source.ResolvedAtUtc,
        };
    }

    private static ValidationDefinitionJsonModel CreateEmptyValidationJson(string fallbackErrorCode)
        => new()
        {
            IsEnabled = false,
            Engine = EngineType.DSL,
            ErrorCode = string.IsNullOrWhiteSpace(fallbackErrorCode) ? "PayloadValidationFailed" : fallbackErrorCode,
            Configuration = new ValidationConfigurationEnvelopeJsonModel
            {
                Type = "dsl",
                Dsl = new DslValidationConfigurationJsonModel(),
            },
        };

    private static MessagingTaskConfiguration ToMessagingTaskConfiguration(MessagingTaskConfigurationJsonModel source)
    {
        var requestSchemaBinding = ToModel(source?.RequestSchemaBinding ?? source?.SchemaBinding);
        var responseSchemaBinding = ToModel(source?.ResponseSchemaBinding);
        var isRequestValidationEnabled = IsValidationEnabled(source?.RequestValidation) ||
            IsSchemaValidationEnabled(source?.RequestSchemaBinding) ||
            (source?.RequestSchemaBinding is null && IsSchemaValidationEnabled(source?.SchemaBinding));
        var isResponseValidationEnabled = IsValidationEnabled(source?.ResponseValidation) ||
            IsSchemaValidationEnabled(source?.ResponseSchemaBinding);

        return new MessagingTaskConfiguration
        {
            Topic = source?.Topic,
            RoutingScope = string.IsNullOrWhiteSpace(source?.RoutingScope) ? null : source.RoutingScope.Trim(),
            Version = ParseSemanticVersion(source?.Version),
            SchemaBinding = ToModel(source?.SchemaBinding),
            RequestSchemaBinding = requestSchemaBinding,
            ResponseSchemaBinding = responseSchemaBinding,
            HasSchemaValidation = IsSchemaValidationEnabled(source?.SchemaBinding) ||
                IsSchemaValidationEnabled(source?.RequestSchemaBinding) ||
                IsSchemaValidationEnabled(source?.ResponseSchemaBinding),
            RequestValidation = ToOptionalModel(source?.RequestValidation),
            HasRequestValidation = isRequestValidationEnabled,
            ResponseValidation = ToOptionalModel(source?.ResponseValidation),
            HasResponseValidation = isResponseValidationEnabled,
        };
    }

    private static EventTriggerChannel ToEventTriggerChannel(EventTriggerChannelJsonModel source)
        => new()
        {
            SchemaBinding = ToModel(source?.SchemaBinding),
            HasSchemaValidation = IsSchemaValidationEnabled(source?.SchemaBinding),
            Validation = ToOptionalModel(source?.Validation),
            HasValidation = IsValidationEnabled(source?.Validation) || IsSchemaValidationEnabled(source?.SchemaBinding),
            Topic = source?.Topic,
            Version = ParseSemanticVersion(source?.Version),
        };

    private static bool HasAnyMessagingValidation(MessagingTaskConfiguration source)
        => IsRequestValidationEnabled(source) || IsResponseValidationEnabled(source);

    private static bool IsRequestValidationEnabled(MessagingTaskConfiguration source)
        => source?.HasRequestValidation == true || source?.HasSchemaValidation == true;

    private static bool IsResponseValidationEnabled(MessagingTaskConfiguration source)
        => source?.HasResponseValidation == true || source?.HasSchemaValidation == true;

    private static bool IsEventValidationEnabled(EventTriggerChannel source)
        => source?.HasValidation == true || source?.HasSchemaValidation == true;

    private static bool IsExecutionConditionEnabled(ExecutionConditionJsonModel source)
    {
        if (source is null)
        {
            return false;
        }

        return source.IsEnabled;
    }

    private static bool IsTransformationEnabled(TransformationDefinitionJsonModel source)
    {
        if (source is null)
        {
            return false;
        }

        return source.IsEnabled;
    }

    private static bool IsValidationEnabled(ValidationDefinitionJsonModel source)
    {
        if (source is null)
        {
            return false;
        }

        return source.IsEnabled;
    }

    private static bool IsSchemaValidationEnabled(SchemaBindingJsonModel source)
    {
        if (source is null)
        {
            return false;
        }

        return source.IsValidationEnabled;
    }

    /// <summary>
    /// Executes ParseId.
    /// </summary>
    private static Id ParseId(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? default : new Id(Ulid.Parse(value));
    }

    /// <summary>
    /// Executes ParseSemanticVersion.
    /// </summary>
    private static SemanticVersion ParseSemanticVersion(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new SemanticVersion(0, 0, 0);
        }

        var parts = value.Split('.');
        if (parts.Length != 3)
        {
            throw new FormatException($"Invalid semantic version '{value}'.");
        }

        return new SemanticVersion(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
    }
}
