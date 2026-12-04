using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.InMemory;

internal sealed class InMemoryCompensationPlanExecutionRepository : ICompensationPlanExecutionRepository
{
    private readonly InMemoryRuntimeStore _store;

    public InMemoryCompensationPlanExecutionRepository(InMemoryRuntimeStore store)
        => _store = store ?? throw new ArgumentNullException(nameof(store));

    public Task Create(CompensationPlanExecution execution, CancellationToken cancellationToken = default)
    {
        _store.CompensationPlans[execution.Id] = execution;
        return Task.CompletedTask;
    }

    public Task Update(CompensationPlanExecution execution, CancellationToken cancellationToken = default)
    {
        _store.CompensationPlans[execution.Id] = execution;
        return Task.CompletedTask;
    }

    public Task<CompensationPlanExecution> TryGetByInstanceId(Id instanceId, CancellationToken cancellationToken = default)
        => Task.FromResult(_store.CompensationPlans.Values.SingleOrDefault(x => x.OrchestrationInstanceId == instanceId));
}
