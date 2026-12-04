using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Mappings;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;

/// <summary>
/// Entity Framework storage for first-class compensation graphs.
/// </summary>
public sealed class CompensationPlanRepository : ICompensationPlanRepository
{
    private readonly ControlPlaneDbContext _dbContext;

    /// <summary>Initializes the repository.</summary>
    public CompensationPlanRepository(ControlPlaneDbContext dbContext)
        => _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));

    /// <inheritdoc />
    public async Task<CompensationPlanDefinition> GetByVersionId(
        Id orchestrationVersionId,
        CancellationToken cancellationToken = default)
    {
        var root = await _dbContext.CompensationPlans.AsNoTracking()
            .SingleOrDefaultAsync(x => x.OrchestrationVersionId == orchestrationVersionId, cancellationToken);
        if (root is null)
        {
            return null;
        }

        var stageRows = await _dbContext.CompensationStageDefinitions.AsNoTracking()
            .Where(x => x.CompensationPlanId == root.Id)
            .OrderBy(x => x.Order)
            .ToArrayAsync(cancellationToken);
        var stageIds = stageRows.Select(x => x.Id).ToArray();
        var tasks = await _dbContext.CompensationTaskDefinitions.AsNoTracking()
            .Where(x => stageIds.Contains(x.CompensationStageDefinitionId))
            .OrderBy(x => x.Order)
            .ToArrayAsync(cancellationToken);
        var groups = await _dbContext.CompensationParallelGroups.AsNoTracking()
            .Where(x => stageIds.Contains(x.CompensationStageDefinitionId))
            .ToArrayAsync(cancellationToken);
        var branches = await _dbContext.CompensationBranchRules.AsNoTracking()
            .Where(x => stageIds.Contains(x.CompensationStageDefinitionId))
            .ToArrayAsync(cancellationToken);
        var relations = await _dbContext.CompensationRelations.AsNoTracking()
            .Where(x => x.CompensationPlanId == root.Id)
            .ToArrayAsync(cancellationToken);

        var plan = new CompensationPlanDefinition
        {
            Id = root.Id,
            OrchestrationVersionId = root.OrchestrationVersionId,
            Relations = relations.Select(x => x.ToDefinition()).ToList(),
        };
        foreach (var stageRow in stageRows)
        {
            var stage = stageRow.ToDefinition();
            stage.TaskDefinitions = tasks
                .Where(x => x.CompensationStageDefinitionId == stage.Id)
                .Select(x => x.ToDefinition())
                .ToList();
            stage.ParallelGroups = groups
                .Where(x => x.CompensationStageDefinitionId == stage.Id)
                .Select(x => x.ToDefinition())
                .ToList();
            stage.BranchRules = branches
                .Where(x => x.CompensationStageDefinitionId == stage.Id)
                .Select(x => x.ToDefinition())
                .ToList();
            plan.StageDefinitions.Add(stage);
        }

        return plan;
    }

    /// <inheritdoc />
    public async Task Upsert(CompensationPlanDefinition plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Validate(plan);

        await using var transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await DeleteCore(plan.OrchestrationVersionId, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        var stages = plan.StageDefinitions ?? [];
        _dbContext.CompensationPlans.Add(plan.ToEntity());
        _dbContext.CompensationStageDefinitions.AddRange(stages.Select(x => x.ToEntity()));
        _dbContext.CompensationTaskDefinitions.AddRange(stages.SelectMany(x => x.TaskDefinitions ?? []).Select(x => x.ToEntity()));
        _dbContext.CompensationParallelGroups.AddRange(stages.SelectMany(x => x.ParallelGroups ?? []).Select(x => x.ToEntity()));
        _dbContext.CompensationBranchRules.AddRange(stages.SelectMany(x => x.BranchRules ?? []).Select(x => x.ToEntity()));
        _dbContext.CompensationRelations.AddRange((plan.Relations ?? []).Select(x => x.ToEntity()));
        await _dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task DeleteByVersionId(Id orchestrationVersionId, CancellationToken cancellationToken = default)
    {
        await DeleteCore(orchestrationVersionId, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task DeleteCore(Id orchestrationVersionId, CancellationToken cancellationToken)
    {
        var root = await _dbContext.CompensationPlans
            .SingleOrDefaultAsync(x => x.OrchestrationVersionId == orchestrationVersionId, cancellationToken);
        if (root is null)
        {
            return;
        }

        var stageIds = await _dbContext.CompensationStageDefinitions
            .Where(x => x.CompensationPlanId == root.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        _dbContext.CompensationRelations.RemoveRange(_dbContext.CompensationRelations.Where(x => x.CompensationPlanId == root.Id));
        _dbContext.CompensationBranchRules.RemoveRange(_dbContext.CompensationBranchRules.Where(x => stageIds.Contains(x.CompensationStageDefinitionId)));
        _dbContext.CompensationParallelGroups.RemoveRange(_dbContext.CompensationParallelGroups.Where(x => stageIds.Contains(x.CompensationStageDefinitionId)));
        _dbContext.CompensationTaskDefinitions.RemoveRange(_dbContext.CompensationTaskDefinitions.Where(x => stageIds.Contains(x.CompensationStageDefinitionId)));
        _dbContext.CompensationStageDefinitions.RemoveRange(_dbContext.CompensationStageDefinitions.Where(x => x.CompensationPlanId == root.Id));
        _dbContext.CompensationPlans.Remove(root);
    }

    private static void Validate(CompensationPlanDefinition plan)
    {
        if (plan.Id == default || plan.OrchestrationVersionId == default)
        {
            throw new InvalidOperationException("A compensation plan requires both plan and orchestration version identifiers.");
        }

        var stages = plan.StageDefinitions ?? [];
        var tasks = stages.SelectMany(x => x.TaskDefinitions ?? []).ToArray();
        if (stages.Any(x => x.CompensationPlanId != plan.Id) ||
            tasks.Any(x => stages.All(stage => stage.Id != x.CompensationStageDefinitionId)) ||
            (plan.Relations ?? []).Any(x => x.CompensationPlanId != plan.Id || tasks.All(task => task.Id != x.CompensationTaskId)))
        {
            throw new InvalidOperationException("The compensation graph contains an element owned by another plan or a dangling relation.");
        }

        if (stages.Select(x => x.Id).Distinct().Count() != stages.Count ||
            stages.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != stages.Count ||
            tasks.Select(x => x.Id).Distinct().Count() != tasks.Length)
        {
            throw new InvalidOperationException("The compensation graph contains duplicate stage or task identities.");
        }

        foreach (var stage in stages)
        {
            var groups = stage.ParallelGroups ?? [];
            if (groups.Any(group => group.CompensationStageDefinitionId != stage.Id || group.MaxParallelAgents is <= 0) ||
                groups.Select(group => group.Id).Distinct().Count() != groups.Count)
            {
                throw new InvalidOperationException($"Compensation stage '{stage.Key}' contains an invalid parallel group.");
            }

            var groupIds = groups.Select(group => group.Id).ToHashSet();
            if ((stage.TaskDefinitions ?? []).Any(task =>
                    task.CompensationStageDefinitionId != stage.Id ||
                    task.ParallelGroupId.HasValue && !groupIds.Contains(task.ParallelGroupId.Value) ||
                    (task.ExecutionMode == TaskExecutionMode.Parallel) != task.ParallelGroupId.HasValue))
            {
                throw new InvalidOperationException($"Compensation stage '{stage.Key}' contains an invalid task/group assignment.");
            }

            var sourceIds = (stage.TaskDefinitions ?? []).Select(task => task.Id).Append(stage.Id).ToHashSet();
            foreach (var branch in stage.BranchRules ?? [])
            {
                var target = stages.SingleOrDefault(candidate => candidate.Id == branch.NavigateToId);
                if (branch.CompensationStageDefinitionId != stage.Id ||
                    branch.FromType is not (ElementType.Stage or ElementType.Task) ||
                    !sourceIds.Contains(branch.FromId) ||
                    branch.NavigateToType != ElementType.Stage ||
                    target is null || target.Order <= stage.Order)
                {
                    throw new InvalidOperationException($"Compensation stage '{stage.Key}' contains an invalid branch.");
                }
            }
        }

        if ((plan.Relations ?? []).Any(relation => relation.ForwardElementId == default) ||
            (plan.Relations ?? []).GroupBy(relation => relation.CompensationTaskId)
                .Any(group => group.Select(relation => relation.ActivationPolicy).Distinct().Count() > 1))
        {
            throw new InvalidOperationException("The compensation graph contains an invalid forward relation.");
        }
    }
}
