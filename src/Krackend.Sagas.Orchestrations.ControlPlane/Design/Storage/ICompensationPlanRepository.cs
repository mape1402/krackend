namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

/// <summary>
/// Persists the independent compensation graph owned by an orchestration version.
/// </summary>
public interface ICompensationPlanRepository
{
    /// <summary>Gets the complete compensation graph for a version, or null when it uses legacy compensation.</summary>
    Task<CompensationPlanDefinition> GetByVersionId(Id orchestrationVersionId, CancellationToken cancellationToken = default);

    /// <summary>Atomically creates or replaces the complete compensation graph.</summary>
    Task Upsert(CompensationPlanDefinition plan, CancellationToken cancellationToken = default);

    /// <summary>Deletes the explicit compensation graph for a version.</summary>
    Task DeleteByVersionId(Id orchestrationVersionId, CancellationToken cancellationToken = default);
}
