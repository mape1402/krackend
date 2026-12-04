using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Repositories;

internal sealed class CompensationPlanExecutionRepository : RuntimeRepositoryBase, ICompensationPlanExecutionRepository
{
    public CompensationPlanExecutionRepository(RuntimeDbContext dbContext, IRuntimeStorageUnitOfWork unitOfWork)
        : base(dbContext, unitOfWork)
    {
    }

    public async Task Create(CompensationPlanExecution execution, CancellationToken cancellationToken = default)
    {
        DbContext.CompensationPlanExecutions.Add(execution);
        await SaveChanges(cancellationToken);
    }

    public async Task Update(CompensationPlanExecution execution, CancellationToken cancellationToken = default)
    {
        if (DbContext.Entry(execution).State == EntityState.Detached)
        {
            DetachLocalTrackedEntity(DbContext.CompensationPlanExecutions, execution);
            DbContext.CompensationPlanExecutions.Update(execution);
        }
        await SaveChanges(cancellationToken);
    }

    public Task<CompensationPlanExecution> TryGetByInstanceId(Id instanceId, CancellationToken cancellationToken = default)
        => DbContext.CompensationPlanExecutions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.OrchestrationInstanceId == instanceId, cancellationToken);
}
