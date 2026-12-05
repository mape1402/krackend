namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Represents an independently executable compensation graph.
/// </summary>
public sealed record CompensationPlanArtifact(
    Id Id,
    IReadOnlyList<CompensationStageArtifact> StageDefinitions,
    IReadOnlyList<CompensationRelationArtifact> Relations);

/// <summary>
/// Represents a stage inside a compensation graph.
/// </summary>
public sealed record CompensationStageArtifact(
    Id Id,
    string Key,
    string Name,
    int Order,
    bool IsEnabled,
    ExecutionConditionArtifact ExecutionCondition,
    IReadOnlyList<CompensationTaskArtifact> TaskDefinitions,
    IReadOnlyList<ParallelGroupArtifact> ParallelGroups,
    IReadOnlyList<BranchRuleArtifact> BranchRules,
    string Description = "",
    Id? ForwardStageId = null,
    Id? InsertBeforeForwardStageId = null);

/// <summary>
/// Represents a task that belongs to the compensation graph rather than a forward task.
/// </summary>
public sealed record CompensationTaskArtifact(
    Id Id,
    string Key,
    string Name,
    int Order,
    string Notes,
    TaskKind Kind,
    TaskExecutionMode ExecutionMode,
    Id? ParallelGroupId,
    ExecutionConditionArtifact ExecutionCondition,
    TransformationArtifact Transformation,
    ITaskConfigurationArtifact Configuration,
    RetryPolicyArtifact RetryPolicy,
    TimeoutPolicyArtifact TimeoutPolicy,
    OnErrorPolicy OnErrorPolicy,
    TaskDispatchType DispatchType,
    bool IsEnabled,
    Id? InsertBeforeForwardTaskId = null);

/// <summary>
/// Relates a forward element to a compensation task without affecting graph ordering.
/// </summary>
public sealed record CompensationRelationArtifact(
    Id Id,
    ForwardElementType ForwardElementType,
    Id ForwardElementId,
    Id CompensationTaskId,
    CompensationActivationPolicy ActivationPolicy = CompensationActivationPolicy.AnyCompleted);
