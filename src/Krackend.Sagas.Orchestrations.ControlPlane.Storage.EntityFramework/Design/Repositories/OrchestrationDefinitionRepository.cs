using Microsoft.EntityFrameworkCore;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Mappings;
using Sieve.Services;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;

/// <summary>
/// Represents OrchestrationDefinitionRepository.
/// </summary>
public sealed class OrchestrationDefinitionRepository : IOrchestrationDefinitionRepository
{
    private readonly ControlPlaneDbContext _dbContext;
    private readonly ISieveProcessor _sieveProcessor;

    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    /// <param name="dbContext">The dbContext value.</param>
    /// <param name="sieveProcessor">The sieveProcessor value.</param>
    public OrchestrationDefinitionRepository(ControlPlaneDbContext dbContext, ISieveProcessor sieveProcessor)
    {
        _dbContext = dbContext;
        _sieveProcessor = sieveProcessor;
    }

    /// <summary>
    /// Executes Create.
    /// </summary>
    public async Task Create(OrchestrationDefinition orchestrationDefinition, CancellationToken cancellationToken = default)
    {
        _dbContext.OrchestrationDefinitions.Add(orchestrationDefinition.ToEntity());
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes Update.
    /// </summary>
    public async Task Update(OrchestrationDefinition orchestrationDefinition, CancellationToken cancellationToken = default)
    {
        var current = await _dbContext.OrchestrationDefinitions.FirstOrDefaultAsync(x => x.Id == orchestrationDefinition.Id, cancellationToken)
            ?? throw new KeyNotFoundException($"OrchestrationDefinition '{orchestrationDefinition.Id}' was not found.");

        var next = orchestrationDefinition.ToEntity();
        // State transitions use their dedicated operation, never a stale ordinary edit DTO.
        current.Key = next.Key;
        current.Name = next.Name;
        current.Description = next.Description;
        current.Domain = next.Domain;
        current.DomainId = next.DomainId;
        current.OwnerTeam = next.OwnerTeam;
        current.OwnerTeamId = next.OwnerTeamId;
        current.UpdatedOnUtc = next.UpdatedOnUtc;
        current.UpdatedBy = next.UpdatedBy;
        current.Tags = next.Tags;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes SetIsActive.
    /// </summary>
    public Task SetIsActive(Id orchestrationDefinitionId, bool isActive, CancellationToken cancellationToken = default)
        => SetActiveState(orchestrationDefinitionId, isActive, null, cancellationToken);

    /// <inheritdoc />
    public Task SetIsActive(Id orchestrationDefinitionId, bool isActive, StatusChangeAudit audit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        if (!_dbContext.Database.IsRelational())
            throw new NotSupportedException("This provider does not support atomic audited definition status changes.");
        return SetActiveState(orchestrationDefinitionId, isActive, audit, cancellationToken);
    }

    private async Task SetActiveState(Id orchestrationDefinitionId, bool isActive, StatusChangeAudit audit, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsRelational())
        {
            var actor = audit?.Actor;
            DateTime? occurredOnUtc = audit?.OccurredOnUtc ?? DateTime.UtcNow;
            var affected = await _dbContext.OrchestrationDefinitions
                .Where(row => row.Id == orchestrationDefinitionId && row.IsActive != isActive)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsActive, isActive)
                    .SetProperty(row => row.StatusChangedBy, actor)
                    .SetProperty(row => row.StatusChangedOnUtc, occurredOnUtc), cancellationToken);
            if (affected == 0 && !await _dbContext.OrchestrationDefinitions.AnyAsync(row => row.Id == orchestrationDefinitionId, cancellationToken))
                throw new KeyNotFoundException($"OrchestrationDefinition '{orchestrationDefinitionId}' was not found.");
            return;
        }

        var current = await _dbContext.OrchestrationDefinitions.FirstOrDefaultAsync(x => x.Id == orchestrationDefinitionId, cancellationToken)
            ?? throw new KeyNotFoundException($"OrchestrationDefinition '{orchestrationDefinitionId}' was not found.");

        if (current.IsActive == isActive) return;
        current.IsActive = isActive;
        current.StatusChangedBy = audit?.Actor;
        current.StatusChangedOnUtc = audit?.OccurredOnUtc ?? DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes GetAll.
    /// </summary>
    public Task<PagedResult<OrchestrationDefinition>> GetAll(PagedSettings pagedSettings, CancellationToken cancellationToken = default)
        => Search(pagedSettings, string.Empty, cancellationToken);

    /// <inheritdoc />
    public async Task<PagedResult<OrchestrationDefinition>> Search(PagedSettings pagedSettings, string searchText, CancellationToken cancellationToken = default)
        => await SearchCore(pagedSettings, searchText, null, cancellationToken);

    /// <inheritdoc />
    public Task<PagedResult<OrchestrationDefinition>> SearchVisible(PagedSettings pagedSettings, string searchText,
        IReadOnlyCollection<Id> ownerTeamIds, CancellationToken cancellationToken = default)
        => SearchCore(pagedSettings, searchText, ownerTeamIds ?? throw new ArgumentNullException(nameof(ownerTeamIds)), cancellationToken);

    private async Task<PagedResult<OrchestrationDefinition>> SearchCore(PagedSettings pagedSettings, string searchText,
        IReadOnlyCollection<Id> ownerTeamIds, CancellationToken cancellationToken)
    {
        var sieveModel = pagedSettings.ToSieveModel();
        var baseQuery = _dbContext.OrchestrationDefinitions
            .AsNoTracking()
            .Include(x => x.DomainRef)
            .Include(x => x.OwnerTeamRef)
            .AsQueryable();
        if (ownerTeamIds is not null)
            baseQuery = baseQuery.Where(x => x.OwnerTeamId.HasValue && ownerTeamIds.Contains(x.OwnerTeamId.Value));
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim();
            baseQuery = baseQuery.Where(x => x.Key.Contains(term) || x.Name.Contains(term) || (x.Description != null && x.Description.Contains(term)));
        }
        var filteredAndSortedQuery = _sieveProcessor.Apply(sieveModel, baseQuery, applyPagination: false);

        var totalRows = await filteredAndSortedQuery.LongCountAsync(cancellationToken);
        var pageNumber = sieveModel.Page ?? 1;
        var pageSize = sieveModel.PageSize ?? 25;
        var totalPages = (int)Math.Ceiling((double)totalRows / pageSize);

        var rows = await _sieveProcessor.Apply(
                sieveModel,
                filteredAndSortedQuery,
                applyFiltering: false,
                applySorting: false,
                applyPagination: true)
            .ToListAsync(cancellationToken);

        return new PagedResult<OrchestrationDefinition>(
            pageNumber,
            totalPages,
            totalRows,
            pageSize,
            rows.Select(x => x.ToDefinition()));
    }

    /// <summary>
    /// Executes GetById.
    /// </summary>
    public async Task<OrchestrationDefinition> GetById(Id orchestrationDefinitionId, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.OrchestrationDefinitions
            .AsNoTracking()
            .Include(x => x.DomainRef)
            .Include(x => x.OwnerTeamRef)
            .FirstOrDefaultAsync(x => x.Id == orchestrationDefinitionId, cancellationToken)
            ?? throw new KeyNotFoundException($"OrchestrationDefinition '{orchestrationDefinitionId}' was not found.");

        return entity.ToDefinition();
    }
}
