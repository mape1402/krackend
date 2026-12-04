namespace Krackend.Sagas.Orchestrations.Abstractions.Runtime;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Durable execution state for one explicit compensation graph.
/// </summary>
public sealed class CompensationPlanExecution
{
    /// <summary>Gets or sets the execution identifier.</summary>
    public Id Id { get; set; }

    /// <summary>Gets or sets the orchestration instance identifier.</summary>
    public Id OrchestrationInstanceId { get; set; }

    /// <summary>Gets or sets the runtime artifact identifier.</summary>
    public Id RuntimeArtifactId { get; set; }

    /// <summary>Gets or sets the compensation plan definition identifier.</summary>
    public Id CompensationPlanId { get; set; }

    /// <summary>Gets or sets the plan execution status.</summary>
    public required string Status { get; set; }

    /// <summary>Gets or sets the start time.</summary>
    public DateTime StartedOnUtc { get; set; }

    /// <summary>Gets or sets the completion time.</summary>
    public DateTime? CompletedOnUtc { get; set; }

    /// <summary>Gets or sets the last update time.</summary>
    public DateTime LastUpdatedOnUtc { get; set; }

    /// <summary>Gets or sets a terminal error summary.</summary>
    public string ErrorMessage { get; set; }
}
