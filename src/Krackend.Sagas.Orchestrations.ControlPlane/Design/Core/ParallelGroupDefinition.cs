namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Represents a parallel execution group inside a stage.
/// </summary>
public sealed class ParallelGroupDefinition
{
    /// <summary>
    /// Gets or sets id.
    /// </summary>
    public Id Id { get; set; }

    /// <summary>
    /// Gets or sets stage definition id.
    /// </summary>
    public Id StageDefinitionId { get; set; }

    /// <summary>
    /// Gets or sets name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the group's position among the stage flow blocks.</summary>
    public int Order { get; set; }

    /// <summary>
    /// Gets or sets join policy.
    /// </summary>
    public ParallelJoinPolicy JoinPolicy { get; set; }

    /// <summary>
    /// Gets or sets max parallel agents.
    /// </summary>
    public int? MaxParallelAgents { get; set; }

    /// <summary>
    /// Gets or sets the optional condition that guards the entire group.
    /// </summary>
    public ExecutionCondition ExecutionCondition { get; set; }

    /// <summary>
    /// Gets or sets whether the group execution condition is enabled.
    /// </summary>
    public bool HasExecutionCondition { get; set; }
}
