namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

/// <summary>
/// Defines command-oriented persistence operations for orchestration definitions.
/// </summary>
public interface IOrchestrationDefinitionRepository
{
    /// <summary>
    /// Persists a new orchestration definition.
    /// </summary>
    /// <param name="orchestrationDefinition">Definition to create.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    Task Create(OrchestrationDefinition orchestrationDefinition, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists changes to an existing orchestration definition.
    /// </summary>
    /// <param name="orchestrationDefinition">Definition with updated values.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    Task Update(OrchestrationDefinition orchestrationDefinition, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the active flag of an orchestration definition.
    /// </summary>
    /// <param name="orchestrationDefinitionId">Identifier of the orchestration definition to update.</param>
    /// <param name="isActive">New active flag value.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    Task SetIsActive(Id orchestrationDefinitionId, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>Atomically changes status and its attribution; unsupported providers must fail before mutation.</summary>
    Task SetIsActive(Id orchestrationDefinitionId, bool isActive, Auditing.StatusChangeAudit audit, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This definition storage provider does not support audited status changes.");

    /// <summary>
    /// Returns orchestration definitions using paging, filtering, and sorting settings.
    /// </summary>
    /// <param name="pagedSettings">Paging, filter, and sort settings for the query.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>A paged result containing orchestration definitions.</returns>
    Task<PagedResult<OrchestrationDefinition>> GetAll(PagedSettings pagedSettings, CancellationToken cancellationToken = default);

    /// <summary>Returns a page matching a search term using the underlying storage provider.</summary>
    Task<PagedResult<OrchestrationDefinition>> Search(PagedSettings pagedSettings, string searchText, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This storage provider does not support orchestration search.");

    /// <summary>Filters owner teams before counting, sorting and paging visible search results.</summary>
    Task<PagedResult<OrchestrationDefinition>> SearchVisible(PagedSettings pagedSettings, string searchText,
        IReadOnlyCollection<Id> ownerTeamIds, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This storage provider does not support owner-scoped search.");

    /// <summary>
    /// Returns one orchestration definition by its identifier.
    /// </summary>
    /// <param name="orchestrationDefinitionId">Identifier of the orchestration definition.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>The orchestration definition that matches the identifier.</returns>
    Task<OrchestrationDefinition> GetById(Id orchestrationDefinitionId, CancellationToken cancellationToken = default);
}

