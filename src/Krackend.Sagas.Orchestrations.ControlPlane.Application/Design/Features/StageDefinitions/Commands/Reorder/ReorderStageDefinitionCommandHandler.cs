using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Persists stage layout changes without rewriting stage configuration.</summary>
public sealed class ReorderStageDefinitionCommandHandler : IRequestHandler<ReorderStageDefinitionCommand, bool>
{
    private readonly IStageRepository _repository;

    public ReorderStageDefinitionCommandHandler(IStageRepository repository)
        => _repository = repository ?? throw new ArgumentNullException(nameof(repository));

    public async Task<bool> Handle(ReorderStageDefinitionCommand request, CancellationToken cancellationToken)
    {
        var stage = await _repository.GetById(PrimitiveParser.ParseId(request.Id), cancellationToken);
        stage.Order = request.Order;
        await _repository.Update(stage, cancellationToken);
        return true;
    }
}
