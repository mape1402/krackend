using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Persists the condition that guards an entire parallel group.</summary>
public sealed class SetParallelGroupExecutionConditionCommandHandler
    : IRequestHandler<SetParallelGroupExecutionConditionCommand, bool>
{
    private readonly IParallelGroupRepository _repository;

    /// <summary>Initializes a new instance.</summary>
    public SetParallelGroupExecutionConditionCommandHandler(IParallelGroupRepository repository)
        => _repository = repository ?? throw new ArgumentNullException(nameof(repository));

    /// <inheritdoc />
    public async Task<bool> Handle(
        SetParallelGroupExecutionConditionCommand request,
        CancellationToken cancellationToken)
    {
        var current = await _repository.GetById(PrimitiveParser.ParseId(request.Id), cancellationToken);
        current.ExecutionCondition = request.ExecutionCondition;
        current.HasExecutionCondition = request.ExecutionCondition is not null;
        await _repository.Update(current, cancellationToken);
        return true;
    }
}
