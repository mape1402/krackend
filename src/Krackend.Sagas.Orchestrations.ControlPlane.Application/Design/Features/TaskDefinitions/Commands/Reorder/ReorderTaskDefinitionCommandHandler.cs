using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Persists task layout changes without rewriting the task configuration.</summary>
public sealed class ReorderTaskDefinitionCommandHandler : IRequestHandler<ReorderTaskDefinitionCommand, bool>
{
    private readonly ITaskRepository _repository;

    public ReorderTaskDefinitionCommandHandler(ITaskRepository repository)
        => _repository = repository ?? throw new ArgumentNullException(nameof(repository));

    public async Task<bool> Handle(ReorderTaskDefinitionCommand request, CancellationToken cancellationToken)
    {
        var task = await _repository.GetById(PrimitiveParser.ParseId(request.Id), cancellationToken);
        task.Order = request.Order;
        task.ExecutionMode = request.ExecutionMode;
        task.ParallelGroupId = string.IsNullOrWhiteSpace(request.ParallelGroupId)
            ? null
            : PrimitiveParser.ParseId(request.ParallelGroupId);
        await _repository.Update(task, cancellationToken);
        return true;
    }
}
