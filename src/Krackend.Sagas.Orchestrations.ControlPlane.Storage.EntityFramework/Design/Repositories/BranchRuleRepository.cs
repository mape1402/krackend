using Microsoft.EntityFrameworkCore;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Mappings;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;

/// <summary>
/// Represents BranchRuleRepository.
/// </summary>
public sealed class BranchRuleRepository : IBranchRuleRepository
{
    private readonly ControlPlaneDbContext _dbContext;

    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    /// <param name="dbContext">The dbContext value.</param>
    public BranchRuleRepository(ControlPlaneDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <summary>
    /// Executes Create.
    /// </summary>
    public async Task Create(BranchRuleDefinition branchRuleDefinition, CancellationToken cancellationToken = default)
    {
        var stageDefinitionId = await ResolveOwningStage(branchRuleDefinition, default, cancellationToken);
        _dbContext.BranchRuleDefinitions.Add(branchRuleDefinition.ToEntity(stageDefinitionId));
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes Update.
    /// </summary>
    public async Task Update(BranchRuleDefinition branchRuleDefinition, CancellationToken cancellationToken = default)
    {
        var current = await _dbContext.BranchRuleDefinitions.FirstOrDefaultAsync(x => x.Id == branchRuleDefinition.Id, cancellationToken)
            ?? throw new KeyNotFoundException($"BranchRuleDefinition '{branchRuleDefinition.Id}' was not found.");

        var stageDefinitionId = await ResolveOwningStage(branchRuleDefinition, current.StageDefinitionId, cancellationToken);

        var next = branchRuleDefinition.ToEntity(stageDefinitionId);
        _dbContext.Entry(current).CurrentValues.SetValues(next);

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes Delete.
    /// </summary>
    public async Task Delete(Id branchRuleDefinitionId, CancellationToken cancellationToken = default)
    {
        var current = await _dbContext.BranchRuleDefinitions.FirstOrDefaultAsync(x => x.Id == branchRuleDefinitionId, cancellationToken)
            ?? throw new KeyNotFoundException($"BranchRuleDefinition '{branchRuleDefinitionId}' was not found.");

        _dbContext.BranchRuleDefinitions.Remove(current);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Executes GetAll.
    /// </summary>
    public async Task<IEnumerable<BranchRuleDefinition>> GetAll(Id stageDefinitionId, CancellationToken cancellationToken = default)
    {
        return await ForStage(_dbContext, stageDefinitionId)
            .OrderBy(x => x.Id)
            .Select(x => x.ToDefinition())
            .ToListAsync(cancellationToken);
    }

    // Derive task-origin ownership from the existing task for legacy rows whose
    // stored stage is empty or stale. Reading does not migrate those rows.
    internal static IQueryable<BranchRuleDefinitionEntity> ForStage(ControlPlaneDbContext dbContext, Id stageDefinitionId)
        => dbContext.BranchRuleDefinitions.AsNoTracking().Where(branch =>
            branch.FromType == ElementType.Task
                ? dbContext.TaskDefinitions.Any(task => task.Id == branch.FromId && task.StageDefinitionId == stageDefinitionId)
                : branch.StageDefinitionId == stageDefinitionId);

    private async Task<Id> ResolveOwningStage(BranchRuleDefinition branch, Id fallback, CancellationToken cancellationToken)
    {
        if (branch.FromType == ElementType.Stage) return branch.FromId;
        if (branch.FromType != ElementType.Task) return fallback;

        var task = await _dbContext.TaskDefinitions.AsNoTracking()
            .Where(row => row.Id == branch.FromId)
            .Select(row => new { row.StageDefinitionId })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException($"TaskDefinition '{branch.FromId}' was not found.");
        return task.StageDefinitionId;
    }

    /// <summary>
    /// Executes GetById.
    /// </summary>
    public async Task<BranchRuleDefinition> GetById(Id branchRuleDefinitionId, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.BranchRuleDefinitions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == branchRuleDefinitionId, cancellationToken)
            ?? throw new KeyNotFoundException($"BranchRuleDefinition '{branchRuleDefinitionId}' was not found.");

        return entity.ToDefinition();
    }
}
