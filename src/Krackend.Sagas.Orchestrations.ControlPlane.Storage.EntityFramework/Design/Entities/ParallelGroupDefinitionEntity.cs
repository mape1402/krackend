using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;

/// <summary>
/// Represents ParallelGroupDefinitionEntity.
/// </summary>
public sealed class ParallelGroupDefinitionEntity
{
    /// <summary>
    /// Gets or sets Id.
    /// </summary>
    public Id Id { get; set; }
    /// <summary>
    /// Gets or sets StageDefinitionId.
    /// </summary>
    public Id StageDefinitionId { get; set; }
    /// <summary>
    /// Gets or sets Name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Gets or sets the group's position among stage flow blocks.</summary>
    public int Order { get; set; }
    /// <summary>
    /// Gets or sets JoinPolicy.
    /// </summary>
    public ParallelJoinPolicy JoinPolicy { get; set; }
    /// <summary>
    /// Gets or sets MaxParallelAgents.
    /// </summary>
    public int? MaxParallelAgents { get; set; }
    /// <summary>Gets or sets the optional group execution condition.</summary>
    public ExecutionConditionJsonModel ExecutionCondition { get; set; }
}
