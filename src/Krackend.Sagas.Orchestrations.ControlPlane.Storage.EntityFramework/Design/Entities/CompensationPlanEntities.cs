using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;

/// <summary>Persistent compensation plan owned by an orchestration version.</summary>
public sealed class CompensationPlanEntity
{
    public Id Id { get; set; }
    public Id OrchestrationVersionId { get; set; }
}

/// <summary>Persistent stage in a compensation plan.</summary>
public sealed class CompensationStageDefinitionEntity
{
    public Id Id { get; set; }
    public Id CompensationPlanId { get; set; }
    public Id? ForwardStageId { get; set; }
    public Id? InsertBeforeForwardStageId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Order { get; set; }
    public bool IsEnabled { get; set; }
    public ExecutionConditionJsonModel ExecutionCondition { get; set; }
}

/// <summary>Persistent task in a compensation plan.</summary>
public sealed class CompensationTaskDefinitionEntity
{
    public Id Id { get; set; }
    public Id CompensationStageDefinitionId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Order { get; set; }
    public string Notes { get; set; } = string.Empty;
    public TaskKind Kind { get; set; }
    public TaskExecutionMode ExecutionMode { get; set; }
    public Id? ParallelGroupId { get; set; }
    public Id? InsertBeforeForwardTaskId { get; set; }
    public ExecutionConditionJsonModel ExecutionCondition { get; set; }
    public TransformationDefinitionJsonModel Transformation { get; set; }
    public TaskConfigurationEnvelopeJsonModel Configuration { get; set; }
    public RetryPolicyJsonModel RetryPolicy { get; set; }
    public TimeoutPolicyJsonModel TimeoutPolicy { get; set; }
    public OnErrorPolicy OnErrorPolicy { get; set; }
    public TaskDispatchType DispatchType { get; set; }
    public bool IsEnabled { get; set; }
}

/// <summary>Persistent parallel group in a compensation stage.</summary>
public sealed class CompensationParallelGroupDefinitionEntity
{
    public Id Id { get; set; }
    public Id CompensationStageDefinitionId { get; set; }
    public int Order { get; set; }
    public Id? ForwardParallelGroupId { get; set; }
    public Id? InsertBeforeForwardTaskId { get; set; }
    public string Name { get; set; } = string.Empty;
    public ParallelJoinPolicy JoinPolicy { get; set; }
    public int? MaxParallelAgents { get; set; }
    public ExecutionConditionJsonModel ExecutionCondition { get; set; }
}

/// <summary>Persistent branch rule in a compensation stage.</summary>
public sealed class CompensationBranchRuleDefinitionEntity
{
    public Id Id { get; set; }
    public Id CompensationStageDefinitionId { get; set; }
    public ElementType FromType { get; set; }
    public Id FromId { get; set; }
    public ExecutionConditionJsonModel Condition { get; set; }
    public ElementType NavigateToType { get; set; }
    public Id NavigateToId { get; set; }
}

/// <summary>Persistent optional relation between a forward element and a compensation task.</summary>
public sealed class CompensationRelationEntity
{
    public Id Id { get; set; }
    public Id CompensationPlanId { get; set; }
    public ForwardElementType ForwardElementType { get; set; }
    public Id ForwardElementId { get; set; }
    public Id CompensationTaskId { get; set; }
    public CompensationActivationPolicy ActivationPolicy { get; set; }
}
