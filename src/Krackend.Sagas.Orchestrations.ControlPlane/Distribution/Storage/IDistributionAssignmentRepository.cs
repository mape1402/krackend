using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;

/// <summary>Persists release targets and their durable operation attempts.</summary>
public interface IReleaseTargetRepository
{
    Task Create(ReleaseTarget assignment, CancellationToken cancellationToken = default);
    Task Update(ReleaseTarget assignment, CancellationToken cancellationToken = default);
    Task AddAttempt(ReleaseAttempt attempt, CancellationToken cancellationToken = default);
    /// <summary>Atomically makes a target available for pull and records the initiating attempt, or fails before mutation.</summary>
    Task<ReleaseTarget> MakeAvailableForPull(Id assignmentId, ReleaseAttempt attempt, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support atomic pull availability audit.");
    Task<ReleaseTarget> GetById(Id assignmentId, CancellationToken cancellationToken = default);
    Task<ReleaseTarget> GetByArtifactAndRuntimeNode(Id artifactId, Id runtimeNodeId, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<ReleaseAttempt>> GetAttempts(Id assignmentId, CancellationToken cancellationToken = default);
    Task<PagedResult<ReleaseAttempt>> SearchAttempts(Id assignmentId, int pageNumber, int pageSize, string search, bool descending, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support attempt search.");
    Task<IReadOnlyCollection<ReleaseTarget>> GetPendingForRuntimeNode(Id runtimeNodeId, CancellationToken cancellationToken = default);
    Task<PagedResult<ReleaseTarget>> SearchPendingForRuntimeNode(Id runtimeNodeId, bool includeScheduled, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support paged pending releases.");
    Task<PagedResult<ReleaseTarget>> GetAll(PagedSettings pagedSettings, CancellationToken cancellationToken = default);
    Task<PagedResult<ReleaseTargetCatalogItem>> Search(int pageNumber, int pageSize, string search, string sort, bool descending, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support catalog search.");
    Task<IReadOnlyCollection<ReleaseTarget>> GetByRelease(Id releaseId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support release lookup.");
    Task<IReadOnlyCollection<ReleaseTarget>> GetByReleases(IReadOnlyCollection<Id> releaseIds, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("The configured release target storage does not support batch release lookup.");
}

