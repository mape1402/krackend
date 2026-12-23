using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Reads the selected active domain and owner team without changing eligibility or classifying unrelated failures.</summary>
internal sealed class OrchestrationDefinitionSelectionReader
{
    private readonly IDomainRepository _domains;
    private readonly ITeamRepository _teams;

    /// <summary>Initializes the explicit selection lookup dependencies.</summary>
    public OrchestrationDefinitionSelectionReader(IDomainRepository domainRepository, ITeamRepository teamRepository)
    {
        _domains = domainRepository ?? throw new ArgumentNullException(nameof(domainRepository));
        _teams = teamRepository ?? throw new ArgumentNullException(nameof(teamRepository));
    }

    /// <summary>Returns active selections or precise input failures for malformed, missing or disabled choices.</summary>
    public async Task<(Domain Domain, Team OwnerTeam)> Read(string domainId, string ownerTeamId, CancellationToken cancellationToken)
    {
        var domainField = nameof(CreateOrchestrationDefinitionCommand.DomainId);
        var teamField = nameof(CreateOrchestrationDefinitionCommand.OwnerTeamId);
        if (!ValidationRules.IsUlid(domainId))
            throw InvalidSelection(domainField, "Select an active domain.");
        Domain domain;
        try
        {
            domain = await _domains.GetById(PrimitiveParser.ParseId(domainId), cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            throw InvalidSelection(domainField, "Select an active domain.");
        }
        if (domain is null || !domain.IsActive)
            throw InvalidSelection(domainField, "Select an active domain.");

        if (!ValidationRules.IsUlid(ownerTeamId))
            throw InvalidSelection(teamField, "Select an active owner team.");
        Team team;
        try
        {
            team = await _teams.GetById(PrimitiveParser.ParseId(ownerTeamId), cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            throw InvalidSelection(teamField, "Select an active owner team.");
        }
        if (team is null || !team.IsActive)
            throw InvalidSelection(teamField, "Select an active owner team.");

        return (domain, team);
    }

    private ValidationException InvalidSelection(string field, string message)
        => new([new ValidationFailure(field, message) { ErrorCode = "InvalidSelection" }]);
}
