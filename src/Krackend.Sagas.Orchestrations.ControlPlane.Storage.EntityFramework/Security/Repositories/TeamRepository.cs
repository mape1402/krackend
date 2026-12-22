using Microsoft.EntityFrameworkCore;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Mappings;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Security.Repositories;

/// <summary>
/// Persists and queries team data.
/// </summary>
public sealed class TeamRepository : ITeamRepository
{
    private readonly ControlPlaneDbContext _dbContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="TeamRepository"/> class.
    /// </summary>
    /// <param name="dbContext">Security db context.</param>
    public TeamRepository(ControlPlaneDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    /// <inheritdoc />
    public async Task Upsert(Team team, CancellationToken cancellationToken = default)
    {
        var exists = await _dbContext.Teams.AnyAsync(x => x.Id == team.Id, cancellationToken);
        if (!exists)
        {
            _dbContext.Teams.Add(team.ToEntity());
        }
        else
        {
            var current = await _dbContext.Teams.FirstAsync(x => x.Id == team.Id, cancellationToken);
            // Ordinary edits must not restore a stale active flag or erase status attribution.
            current.Key = team.Key;
            current.DisplayName = team.DisplayName;
            current.Description = team.Description;
            current.UpdatedOnUtc = team.UpdatedOnUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task SetIsActive(Id teamId, bool isActive, CancellationToken cancellationToken = default)
        => SetActiveState(teamId, isActive, null, cancellationToken);

    /// <inheritdoc />
    public Task SetIsActive(Id teamId, bool isActive, StatusChangeAudit audit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        if (!_dbContext.Database.IsRelational())
            throw new NotSupportedException("This provider does not support atomic audited team status changes.");
        return SetActiveState(teamId, isActive, audit, cancellationToken);
    }

    private async Task SetActiveState(Id teamId, bool isActive, StatusChangeAudit audit, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsRelational())
        {
            var actor = audit?.Actor;
            DateTime? occurredOnUtc = audit?.OccurredOnUtc ?? DateTime.UtcNow;
            var updatedOnUtc = DateTime.UtcNow;
            var affected = await _dbContext.Teams.Where(row => row.Id == teamId && row.IsActive != isActive)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsActive, isActive)
                    .SetProperty(row => row.StatusChangedBy, actor)
                    .SetProperty(row => row.StatusChangedOnUtc, occurredOnUtc)
                    .SetProperty(row => row.UpdatedOnUtc, (DateTime?)updatedOnUtc), cancellationToken);
            if (affected == 0 && !await _dbContext.Teams.AnyAsync(row => row.Id == teamId, cancellationToken))
                throw new KeyNotFoundException($"Team '{teamId}' was not found.");
            return;
        }

        var current = await _dbContext.Teams.FirstOrDefaultAsync(x => x.Id == teamId, cancellationToken)
            ?? throw new KeyNotFoundException($"Team '{teamId}' was not found.");

        if (current.IsActive == isActive) return;
        current.IsActive = isActive;
        current.StatusChangedBy = audit?.Actor;
        current.StatusChangedOnUtc = audit?.OccurredOnUtc ?? DateTime.UtcNow;
        current.UpdatedOnUtc = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Team> GetById(Id teamId, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Teams.AsNoTracking().FirstOrDefaultAsync(x => x.Id == teamId, cancellationToken)
            ?? throw new KeyNotFoundException($"Team '{teamId}' was not found.");

        return entity.ToDefinition();
    }

    /// <inheritdoc />
    public async Task<Team> GetByKey(string key, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var entity = await _dbContext.Teams.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        return entity?.ToDefinition();
    }

    /// <inheritdoc />
    public async Task<PagedResult<Team>> GetAll(int pageNumber, int pageSize, string searchText = "", CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Teams.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim().ToLowerInvariant();
            query = query.Where(x =>
                x.Key.ToLower().Contains(term)
                || x.DisplayName.ToLower().Contains(term)
                || (x.Description != null && x.Description.ToLower().Contains(term)));
        }

        var totalRows = await query.LongCountAsync(cancellationToken);
        var safePageSize = pageSize <= 0 ? 25 : pageSize;
        var safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
        var totalPages = (int)Math.Ceiling((double)totalRows / safePageSize);

        var rows = await query
            .OrderBy(x => x.DisplayName)
            .Skip((safePageNumber - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Team>(
            safePageNumber,
            totalPages,
            totalRows,
            safePageSize,
            rows.Select(x => x.ToDefinition()));
    }

    /// <inheritdoc />
    public Task<PagedResult<Team>> Search(int pageNumber, int pageSize, string searchText, string sort, bool descending, CancellationToken cancellationToken = default)
        => Search(pageNumber, pageSize, searchText, sort, descending, false, cancellationToken);

    /// <inheritdoc />
    public Task<PagedResult<Team>> SearchActive(int pageNumber, int pageSize, string searchText, CancellationToken cancellationToken = default)
        => Search(pageNumber, pageSize, searchText, "", false, true, cancellationToken);

    private async Task<PagedResult<Team>> Search(int pageNumber, int pageSize, string searchText, string sort, bool descending, bool activeOnly, CancellationToken cancellationToken)
    {
        var query = _dbContext.Teams.AsNoTracking();
        if (activeOnly)
            query = query.Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim().ToLowerInvariant();
            query = query.Where(x => x.Key.ToLower().Contains(term) || x.DisplayName.ToLower().Contains(term) || (x.Description != null && x.Description.ToLower().Contains(term)));
        }
        var total = await query.LongCountAsync(cancellationToken);
        var page = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 100);
        var ordered = (sort, descending) switch
        {
            ("key", false) => query.OrderBy(x => x.Key),
            ("key", true) => query.OrderByDescending(x => x.Key),
            ("status", false) => query.OrderBy(x => x.IsActive),
            ("status", true) => query.OrderByDescending(x => x.IsActive),
            (_, true) => query.OrderByDescending(x => x.DisplayName),
            _ => query.OrderBy(x => x.DisplayName)
        };
        var rows = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToArrayAsync(cancellationToken);
        return new PagedResult<Team>(page, total == 0 ? 1 : (int)Math.Ceiling(total / (double)size), total, size, rows.Select(x => x.ToDefinition()));
    }
}
