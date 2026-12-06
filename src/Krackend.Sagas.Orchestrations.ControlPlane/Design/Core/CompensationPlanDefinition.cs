namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Defines an independent compensation graph for one orchestration version.
/// </summary>
public sealed class CompensationPlanDefinition
{
    /// <summary>Gets or sets the plan identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the owning orchestration version identifier.</summary>
    public Id OrchestrationVersionId { get; set; }

    /// <summary>Gets or sets compensation stages.</summary>
    public List<CompensationStageDefinition> StageDefinitions { get; set; } = new();

    /// <summary>Gets or sets optional forward-to-compensation relations.</summary>
    public List<CompensationRelation> Relations { get; set; } = new();
}

/// <summary>
/// Defines a stage in a compensation graph.
/// </summary>
public sealed class CompensationStageDefinition
{
    /// <summary>Gets or sets the stage identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the compensation plan identifier.</summary>
    public Id CompensationPlanId { get; set; }

    /// <summary>
    /// Gets or sets the optional forward stage represented by this compensation stage.
    /// The inverse backbone itself is projected and is never persisted.
    /// </summary>
    public Id? ForwardStageId { get; set; }

    /// <summary>
    /// Gets or sets the forward stage before which an independent compensation stage is placed.
    /// A null value places the stage after the projected inverse backbone.
    /// </summary>
    public Id? InsertBeforeForwardStageId { get; set; }

    /// <summary>Gets or sets the stable stage key.</summary>
    public required string Key { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the execution order.</summary>
    public int Order { get; set; }

    /// <summary>Gets or sets whether this stage is enabled.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Gets or sets the optional execution condition.</summary>
    public ExecutionCondition ExecutionCondition { get; set; }

    /// <summary>Gets or sets whether the execution condition is enabled.</summary>
    public bool HasExecutionCondition { get; set; }

    /// <summary>Gets or sets compensation tasks.</summary>
    public List<CompensationTaskDefinition> TaskDefinitions { get; set; } = new();

    /// <summary>Gets or sets parallel groups.</summary>
    public List<CompensationParallelGroupDefinition> ParallelGroups { get; set; } = new();

    /// <summary>Gets or sets branch rules.</summary>
    public List<CompensationBranchRuleDefinition> BranchRules { get; set; } = new();
}

/// <summary>
/// Defines one independently addressable compensation task.
/// </summary>
public sealed class CompensationTaskDefinition
{
    /// <summary>Gets or sets the task identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the compensation stage identifier.</summary>
    public Id CompensationStageDefinitionId { get; set; }

    /// <summary>Gets or sets the stable task key.</summary>
    public required string Key { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the order.</summary>
    public int Order { get; set; }

    /// <summary>Gets or sets notes.</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>Gets or sets the task kind.</summary>
    public TaskKind Kind { get; set; }

    /// <summary>Gets or sets the execution mode.</summary>
    public TaskExecutionMode ExecutionMode { get; set; }

    /// <summary>Gets or sets the optional parallel group identifier.</summary>
    public Id? ParallelGroupId { get; set; }

    /// <summary>
    /// Gets or sets the forward task before which an independent compensation task is placed.
    /// This is authoring metadata only; projected backbone tasks are never persisted.
    /// </summary>
    public Id? InsertBeforeForwardTaskId { get; set; }

    /// <summary>Gets or sets the optional execution condition.</summary>
    public ExecutionCondition ExecutionCondition { get; set; }

    /// <summary>Gets or sets whether the execution condition is enabled.</summary>
    public bool HasExecutionCondition { get; set; }

    /// <summary>Gets or sets the optional request transformation.</summary>
    public TransformationDefinition Transformation { get; set; }

    /// <summary>Gets or sets whether the transformation is enabled.</summary>
    public bool HasTransformation { get; set; }

    /// <summary>Gets or sets the task configuration.</summary>
    public ITaskConfiguration Configuration { get; set; }

    /// <summary>Gets or sets the retry policy.</summary>
    public RetryPolicy RetryPolicy { get; set; }

    /// <summary>Gets or sets the timeout policy.</summary>
    public TimeoutPolicy TimeoutPolicy { get; set; }

    /// <summary>Gets or sets failure behavior.</summary>
    public OnErrorPolicy OnErrorPolicy { get; set; } = OnErrorPolicy.Stop;

    /// <summary>Gets or sets dispatch behavior.</summary>
    public TaskDispatchType DispatchType { get; set; }

    /// <summary>Gets or sets whether this task is enabled.</summary>
    public bool IsEnabled { get; set; } = true;
}

/// <summary>
/// Defines a parallel group inside a compensation stage.
/// </summary>
public sealed class CompensationParallelGroupDefinition
{
    /// <summary>Gets or sets the group identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the compensation stage identifier.</summary>
    public Id CompensationStageDefinitionId { get; set; }

    /// <summary>Gets or sets the order among independently authored blocks at the same anchor.</summary>
    public int Order { get; set; }

    /// <summary>Gets or sets the optional forward parallel group represented by this group.</summary>
    public Id? ForwardParallelGroupId { get; set; }

    /// <summary>
    /// Gets or sets the forward task before which an independent parallel group is placed.
    /// </summary>
    public Id? InsertBeforeForwardTaskId { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the join policy.</summary>
    public ParallelJoinPolicy JoinPolicy { get; set; }

    /// <summary>Gets or sets the optional parallelism ceiling.</summary>
    public int? MaxParallelAgents { get; set; }

    /// <summary>Gets or sets the optional condition that guards the entire group.</summary>
    public ExecutionCondition ExecutionCondition { get; set; }

    /// <summary>Gets or sets whether the group execution condition is enabled.</summary>
    public bool HasExecutionCondition { get; set; }
}

/// <summary>
/// Defines a conditional branch inside a compensation graph.
/// </summary>
public sealed class CompensationBranchRuleDefinition
{
    /// <summary>Gets or sets the rule identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the compensation stage identifier.</summary>
    public Id CompensationStageDefinitionId { get; set; }

    /// <summary>Gets or sets the source element type.</summary>
    public ElementType FromType { get; set; }

    /// <summary>Gets or sets the source element identifier.</summary>
    public Id FromId { get; set; }

    /// <summary>Gets or sets the branch condition.</summary>
    public required ExecutionCondition Condition { get; set; }

    /// <summary>Gets or sets the target element type.</summary>
    public ElementType NavigateToType { get; set; }

    /// <summary>Gets or sets the target element identifier.</summary>
    public Id NavigateToId { get; set; }
}

/// <summary>
/// Relates a forward element to a compensation task. The relation controls eligibility, not ordering.
/// </summary>
public sealed class CompensationRelation
{
    /// <summary>Gets or sets the relation identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the compensation plan identifier.</summary>
    public Id CompensationPlanId { get; set; }

    /// <summary>Gets or sets the forward element type.</summary>
    public ForwardElementType ForwardElementType { get; set; }

    /// <summary>Gets or sets the forward element identifier.</summary>
    public Id ForwardElementId { get; set; }

    /// <summary>Gets or sets the compensation task identifier.</summary>
    public Id CompensationTaskId { get; set; }

    /// <summary>Gets or sets how multiple relations activate their compensation task.</summary>
    public CompensationActivationPolicy ActivationPolicy { get; set; } = CompensationActivationPolicy.AnyCompleted;
}
