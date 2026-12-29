using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Changes an orchestration owner team only through an attributed transfer command.</summary>
public sealed class TransferOrchestrationOwnershipCommandHandler : IRequestHandler<TransferOrchestrationOwnershipCommand, bool>
{
    private readonly IOrchestrationDefinitionRepository _orchestrations;
    private readonly ITeamRepository _teams;

    /// <summary>Initializes the transfer with the orchestration and team repositories.</summary>
    public TransferOrchestrationOwnershipCommandHandler(IOrchestrationDefinitionRepository orchestrations,
        ITeamRepository teams)
    {
        _orchestrations = orchestrations ?? throw new ArgumentNullException(nameof(orchestrations));
        _teams = teams ?? throw new ArgumentNullException(nameof(teams));
    }

    /// <summary>Transfers to an active team and records the authenticated actor on the definition.</summary>
    public async Task<bool> Handle(TransferOrchestrationOwnershipCommand request, CancellationToken cancellationToken)
    {
        var current = await _orchestrations.GetById(PrimitiveParser.ParseId(request.Id), cancellationToken);
        var next = await _teams.GetById(PrimitiveParser.ParseId(request.OwnerTeamId), cancellationToken);
        if (next is not { IsActive: true })
            throw new InvalidOperationException("Selected owner team is invalid or disabled.");
        if (current.OwnerTeamId == next.Id) return false;

        current.OwnerTeamId = next.Id;
        current.OwnerTeamDisplayName = next.DisplayName;
        current.OwnerTeam = next.DisplayName;
        current.UpdatedBy = request.Actor;
        current.UpdatedOnUtc = DateTime.UtcNow;
        await _orchestrations.Update(current, cancellationToken);
        return true;
    }
}
