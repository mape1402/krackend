using Microsoft.EntityFrameworkCore;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Enums;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Sieve.Models;
using Sieve.Services;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Repositories;

/// <summary>Persists release targets, operation attempts and atomic pull availability attribution.</summary>
public sealed class ReleaseTargetRepository : IReleaseTargetRepository
{
    private readonly ControlPlaneDbContext _dbContext;
    private readonly ISieveProcessor _sieveProcessor;

    public ReleaseTargetRepository(ControlPlaneDbContext dbContext, ISieveProcessor sieveProcessor)
    {
        _dbContext = dbContext;
        _sieveProcessor = sieveProcessor;
    }

    public async Task Create(ReleaseTarget assignment, CancellationToken cancellationToken = default)
    {
        _dbContext.ReleaseTargets.Add(new ReleaseTargetEntity
        {
            Id = assignment.Id,
            RuntimeNodeId = assignment.RuntimeNodeId,
            ArtifactId = assignment.ArtifactId,
            ReleaseId = assignment.ReleaseId,
            RolloutGroup = assignment.RolloutGroup,
            Status = assignment.Status,
            ActivationStatus = assignment.ActivationStatus,
            AssignedAtUtc = assignment.AssignedAtUtc,
            AvailableAtUtc = assignment.AvailableAtUtc,
            DeliveredAtUtc = assignment.DeliveredAtUtc,
            AcknowledgedAtUtc = assignment.AcknowledgedAtUtc,
            ActivatedAtUtc = assignment.ActivatedAtUtc,
            FailedAtUtc = assignment.FailedAtUtc,
            FailureReason = assignment.FailureReason,
            RuntimeVersionApplied = assignment.RuntimeVersionApplied,
            CorrelationId = assignment.CorrelationId
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Update(ReleaseTarget assignment, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.ReleaseTargets.FirstAsync(x => x.Id == assignment.Id, cancellationToken);
        entity.RuntimeNodeId = assignment.RuntimeNodeId;
        entity.ArtifactId = assignment.ArtifactId;
        entity.ReleaseId = assignment.ReleaseId;
        entity.RolloutGroup = assignment.RolloutGroup;
        entity.Status = assignment.Status;
        entity.ActivationStatus = assignment.ActivationStatus;
        entity.AssignedAtUtc = assignment.AssignedAtUtc;
        entity.AvailableAtUtc = assignment.AvailableAtUtc;
        entity.DeliveredAtUtc = assignment.DeliveredAtUtc;
        entity.AcknowledgedAtUtc = assignment.AcknowledgedAtUtc;
        entity.ActivatedAtUtc = assignment.ActivatedAtUtc;
        entity.FailedAtUtc = assignment.FailedAtUtc;
        entity.FailureReason = assignment.FailureReason;
        entity.RuntimeVersionApplied = assignment.RuntimeVersionApplied;
        entity.CorrelationId = assignment.CorrelationId;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task AddAttempt(ReleaseAttempt attempt, CancellationToken cancellationToken = default)
    {
        _dbContext.ReleaseAttempts.Add(new ReleaseAttemptEntity
        {
            Id = attempt.Id,
            ReleaseTargetId = attempt.ReleaseTargetId,
            Action = attempt.Action,
            InitiatedBy = attempt.InitiatedBy,
            StartedAtUtc = attempt.StartedAtUtc,
            FinishedAtUtc = attempt.FinishedAtUtc,
            Succeeded = attempt.Succeeded,
            ErrorCode = attempt.ErrorCode,
            ErrorMessage = attempt.ErrorMessage,
            ExternalReference = attempt.ExternalReference
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ReleaseTarget> MakeAvailableForPull(Id assignmentId, ReleaseAttempt attempt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        _ = new StatusChangeAudit(attempt.InitiatedBy, attempt.StartedAtUtc);
        if (attempt.ReleaseTargetId != assignmentId || attempt.Action != "MakeAvailableForPull" || !attempt.Succeeded
            || attempt.FinishedAtUtc is not { Kind: DateTimeKind.Utc } finished || finished < attempt.StartedAtUtc
            || !string.IsNullOrEmpty(attempt.ErrorCode) || !string.IsNullOrEmpty(attempt.ErrorMessage)
            || !string.IsNullOrEmpty(attempt.ExternalReference))
            throw new ArgumentException("A completed pull-availability attempt for this target is required.", nameof(attempt));

        if (!_dbContext.Database.IsRelational())
            throw new NotSupportedException("Atomic pull availability audit requires relational storage.");
        if (_dbContext.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Atomic pull availability requires a context without pending changes.");
        var existing = _dbContext.Database.CurrentTransaction;
        if (existing is not null && !existing.SupportsSavepoints)
            throw new NotSupportedException("Atomic pull availability requires transaction savepoint support.");

        // Snapshot caller-owned mutable data before any asynchronous work.
        var entity = new ReleaseAttemptEntity
        {
            Id = attempt.Id, ReleaseTargetId = assignmentId, Action = attempt.Action, InitiatedBy = attempt.InitiatedBy,
            StartedAtUtc = attempt.StartedAtUtc, FinishedAtUtc = finished, Succeeded = true,
            ErrorCode = string.Empty, ErrorMessage = string.Empty, ExternalReference = string.Empty
        };
        await using var owned = existing is null ? await _dbContext.Database.BeginTransactionAsync(cancellationToken) : null;
        var transaction = existing ?? owned;
        var savepoint = existing is null ? null : "PullAudit_" + Guid.NewGuid().ToString("N")[..20];
        if (savepoint is not null) await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        try
        {
            var changed = await _dbContext.ReleaseTargets
                .Where(row => row.Id == assignmentId && row.Status != ReleaseTargetStatus.Activated)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, ReleaseTargetStatus.AvailableForPull)
                    .SetProperty(row => row.AvailableAtUtc, row => row.AvailableAtUtc ?? finished), cancellationToken);
            if (changed != 1) throw new InvalidOperationException("The target is missing or already activated.");
            _dbContext.ReleaseAttempts.Add(entity);
            await _dbContext.SaveChangesAsync(cancellationToken);
            var result = await GetById(assignmentId, cancellationToken);
            if (savepoint is not null) await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
            else await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            try
            {
                if (savepoint is not null)
                {
                    await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                    await transaction.ReleaseSavepointAsync(savepoint, CancellationToken.None);
                }
                else await transaction.RollbackAsync(CancellationToken.None);
            }
            finally { _dbContext.Entry(entity).State = EntityState.Detached; }
            throw;
        }
    }

    public async Task<ReleaseTarget> GetById(Id assignmentId, CancellationToken cancellationToken = default)
    {
        var x = await _dbContext.ReleaseTargets.AsNoTracking().FirstAsync(y => y.Id == assignmentId, cancellationToken);
        return Map(x);
    }

    public async Task<ReleaseTarget> GetByArtifactAndRuntimeNode(
        Id artifactId,
        Id runtimeNodeId,
        CancellationToken cancellationToken = default)
    {
        var x = await _dbContext.ReleaseTargets.AsNoTracking()
            .Where(y => y.ArtifactId == artifactId && y.RuntimeNodeId == runtimeNodeId)
            .OrderByDescending(y => y.AssignedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        return x is null ? null : Map(x);
    }

    public async Task<IReadOnlyCollection<ReleaseAttempt>> GetAttempts(Id assignmentId, CancellationToken cancellationToken = default)
    {
        var rows = await _dbContext.ReleaseAttempts.AsNoTracking()
            .Where(x => x.ReleaseTargetId == assignmentId)
            .OrderByDescending(x => x.StartedAtUtc)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapAttempt).ToArray();
    }

    public async Task<PagedResult<ReleaseAttempt>> SearchAttempts(Id assignmentId, int pageNumber, int pageSize, string search, bool descending, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ReleaseAttempts.AsNoTracking().Where(x => x.ReleaseTargetId == assignmentId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Action.Contains(term) || x.InitiatedBy.Contains(term)
                || (x.ErrorCode != null && x.ErrorCode.Contains(term)) || (x.ErrorMessage != null && x.ErrorMessage.Contains(term)));
        }
        var total = await query.LongCountAsync(cancellationToken);
        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);
        var ordered = descending ? query.OrderByDescending(x => x.StartedAtUtc) : query.OrderBy(x => x.StartedAtUtc);
        var rows = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToArrayAsync(cancellationToken);
        return new PagedResult<ReleaseAttempt>(page, total == 0 ? 1 : (int)Math.Ceiling(total / (double)size), total, size, rows.Select(MapAttempt).ToArray());
    }

    public async Task<IReadOnlyCollection<ReleaseTarget>> GetPendingForRuntimeNode(Id runtimeNodeId, CancellationToken cancellationToken = default)
    {
        var rows = await _dbContext.ReleaseTargets.AsNoTracking()
            .Where(x => x.RuntimeNodeId == runtimeNodeId
                && (x.Status == ReleaseTargetStatus.AvailableForPull
                    || x.Status == ReleaseTargetStatus.Pending
                    || x.Status == ReleaseTargetStatus.PushScheduled
                    || x.Status == ReleaseTargetStatus.Failed))
            .OrderBy(x => x.AssignedAtUtc)
            .ToArrayAsync(cancellationToken);

        return rows.Select(Map).ToArray();
    }

    public async Task<PagedResult<ReleaseTarget>> GetAll(PagedSettings pagedSettings, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ReleaseTargets.AsNoTracking().OrderByDescending(x => x.AssignedAtUtc);
        var processed = _sieveProcessor.Apply(new SieveModel { Page = pagedSettings.PageNumber, PageSize = pagedSettings.PageSize }, query);
        var rows = await processed.ToArrayAsync(cancellationToken);
        var totalRows = await query.CountAsync(cancellationToken);
        var totalPages = totalRows == 0 ? 1 : (int)Math.Ceiling(totalRows / (double)pagedSettings.PageSize);
        return new PagedResult<ReleaseTarget>(pagedSettings.PageNumber, totalPages, totalRows, pagedSettings.PageSize, rows.Select(Map).ToArray());
    }

    public async Task<PagedResult<ReleaseTargetCatalogItem>> Search(int pageNumber, int pageSize, string search, string sort, bool descending, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ReleaseTargets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var hasId = Ulid.TryParse(term, out var ulid);
            var id = hasId ? new Id(ulid) : default;
            var hasStatus = Enum.TryParse<ReleaseTargetStatus>(term, true, out var status);
            query = query.Where(x => (hasId && (x.Id == id || x.RuntimeNodeId == id || x.ArtifactId == id || x.ReleaseId == id))
                || (hasStatus && x.Status == status)
                || (x.RolloutGroup != null && x.RolloutGroup.Contains(term))
                || (x.CorrelationId != null && x.CorrelationId.Contains(term))
                || (x.RuntimeNode != null && (x.RuntimeNode.Name.Contains(term) || x.RuntimeNode.Code.Contains(term))));
        }
        var total = await query.LongCountAsync(cancellationToken);
        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);
        var ordered = (sort, descending) switch
        {
            ("status", false) => query.OrderBy(x => x.Status),
            ("status", true) => query.OrderByDescending(x => x.Status),
            ("assigned", false) => query.OrderBy(x => x.AssignedAtUtc),
            _ => query.OrderByDescending(x => x.AssignedAtUtc)
        };
        var rows = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size)
            .Select(x => new { Target = x, RuntimeNodeName = x.RuntimeNode.Name }).ToArrayAsync(cancellationToken);
        return new PagedResult<ReleaseTargetCatalogItem>(page, total == 0 ? 1 : (int)Math.Ceiling(total / (double)size), total, size,
            rows.Select(x => new ReleaseTargetCatalogItem(Map(x.Target), x.RuntimeNodeName)).ToArray());
    }

    public async Task<IReadOnlyCollection<ReleaseTarget>> GetByRelease(Id releaseId, CancellationToken cancellationToken = default)
    {
        var rows = await _dbContext.ReleaseTargets.AsNoTracking()
            .Where(x => x.ReleaseId == releaseId)
            .OrderByDescending(x => x.AssignedAtUtc)
            .ToArrayAsync(cancellationToken);
        return rows.Select(Map).ToArray();
    }

    public async Task<PagedResult<ReleaseTarget>> SearchPendingForRuntimeNode(Id runtimeNodeId, bool includeScheduled, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);
        var query = _dbContext.ReleaseTargets.AsNoTracking().Where(x => x.RuntimeNodeId == runtimeNodeId &&
            (x.Status == ReleaseTargetStatus.AvailableForPull || x.Status == ReleaseTargetStatus.Pending ||
             (includeScheduled && (x.Status == ReleaseTargetStatus.PushScheduled || x.Status == ReleaseTargetStatus.Failed))));
        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderBy(x => x.AssignedAtUtc).ThenBy(x => x.Id)
            .Skip((page - 1) * size).Take(size).ToArrayAsync(cancellationToken);
        return new PagedResult<ReleaseTarget>(page, total == 0 ? 1 : (int)Math.Ceiling(total / (double)size), total, size, rows.Select(Map).ToArray());
    }

    public async Task<IReadOnlyCollection<ReleaseTarget>> GetByReleases(IReadOnlyCollection<Id> releaseIds, CancellationToken cancellationToken = default)
    {
        if (releaseIds.Count == 0) return Array.Empty<ReleaseTarget>();
        var ids = releaseIds.ToArray();
        var rows = await _dbContext.ReleaseTargets.AsNoTracking()
            .Where(x => x.ReleaseId.HasValue && ids.Contains(x.ReleaseId.Value))
            .OrderByDescending(x => x.AssignedAtUtc).ToArrayAsync(cancellationToken);
        return rows.Select(Map).ToArray();
    }

    private static ReleaseTarget Map(ReleaseTargetEntity x) => new()
    {
        Id = x.Id,
        RuntimeNodeId = x.RuntimeNodeId,
        ArtifactId = x.ArtifactId,
        ReleaseId = x.ReleaseId,
        RolloutGroup = x.RolloutGroup,
        Status = x.Status,
        ActivationStatus = x.ActivationStatus,
        AssignedAtUtc = x.AssignedAtUtc,
        AvailableAtUtc = x.AvailableAtUtc,
        DeliveredAtUtc = x.DeliveredAtUtc,
        AcknowledgedAtUtc = x.AcknowledgedAtUtc,
        ActivatedAtUtc = x.ActivatedAtUtc,
        FailedAtUtc = x.FailedAtUtc,
        FailureReason = x.FailureReason,
        RuntimeVersionApplied = x.RuntimeVersionApplied,
        CorrelationId = x.CorrelationId
    };

    private static ReleaseAttempt MapAttempt(ReleaseAttemptEntity x) => new()
    {
        Id = x.Id, ReleaseTargetId = x.ReleaseTargetId, Action = x.Action, InitiatedBy = x.InitiatedBy,
        StartedAtUtc = x.StartedAtUtc, FinishedAtUtc = x.FinishedAtUtc, Succeeded = x.Succeeded,
        ErrorCode = x.ErrorCode, ErrorMessage = x.ErrorMessage, ExternalReference = x.ExternalReference
    };
}

