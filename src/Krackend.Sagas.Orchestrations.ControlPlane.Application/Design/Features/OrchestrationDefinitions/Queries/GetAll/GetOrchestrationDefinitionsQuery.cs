using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Represents get orchestration definitions query.
/// </summary>
public sealed record GetOrchestrationDefinitionsQuery(ApplicationPagedSettings Settings, string SearchText = "",
    IReadOnlyCollection<Krackend.Sagas.Orchestrations.Abstractions.Primitives.Id> OwnerTeamIds = null)
    : IRequest<ApplicationPagedResult<OrchestrationDefinitionModel>>;


