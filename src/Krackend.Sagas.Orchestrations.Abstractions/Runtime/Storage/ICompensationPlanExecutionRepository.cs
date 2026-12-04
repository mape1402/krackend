using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;

/// <summary>Stores explicit compensation plan executions.</summary>
public interface ICompensationPlanExecutionRepository
{
    /// <summary>Creates a plan execution.</summary>
    Task Create(CompensationPlanExecution execution, CancellationToken cancellationToken = default);

    /// <summary>Updates a plan execution.</summary>
    Task Update(CompensationPlanExecution execution, CancellationToken cancellationToken = default);

    /// <summary>Gets a plan execution by orchestration instance.</summary>
    Task<CompensationPlanExecution> TryGetByInstanceId(Id instanceId, CancellationToken cancellationToken = default);
}
