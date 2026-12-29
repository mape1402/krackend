using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Requests an explicit owner-team transfer for one orchestration.</summary>
public sealed record TransferOrchestrationOwnershipCommand(string Id, string OwnerTeamId, string Actor) : IRequest<bool>;
