using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Handles create orchestration definition command requests.
/// </summary>
public sealed class CreateOrchestrationDefinitionCommandHandler : IRequestHandler<CreateOrchestrationDefinitionCommand, string>
{
    private readonly IOrchestrationDefinitionRepository _repository;
    private readonly OrchestrationDefinitionSelectionReader _selectionReader;

    /// <summary>
    /// Initializes a new instance of the <see cref="CreateOrchestrationDefinitionCommandHandler"/> class.
    /// </summary>
    /// <param name="repository">Repository dependency.</param>
    public CreateOrchestrationDefinitionCommandHandler(
        IOrchestrationDefinitionRepository repository,
        IDomainRepository domainRepository,
        ITeamRepository teamRepository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _selectionReader = new OrchestrationDefinitionSelectionReader(domainRepository, teamRepository);
    }

    /// <summary>
    /// Handles the request.
    /// </summary>
    /// <param name="request">Request to process.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>Identifier or textual result of the operation.</returns>
    public async Task<string> Handle(CreateOrchestrationDefinitionCommand request, CancellationToken cancellationToken)
    {
        Id id = Id.New();
        var (domain, ownerTeam) = await _selectionReader.Read(request.DomainId, request.OwnerTeamId, cancellationToken);

        OrchestrationDefinition model = new()
        {
            Id = id,
            Key = request.Key,
            Name = request.Name,
            Description = request.Description,
            Domain = domain.DisplayName,
            DomainId = domain.Id,
            DomainDisplayName = domain.DisplayName,
            OwnerTeam = ownerTeam.DisplayName,
            OwnerTeamId = ownerTeam.Id,
            OwnerTeamDisplayName = ownerTeam.DisplayName,
            Tags = request.Tags?.Distinct().ToList() ?? new List<string>(),
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = request.CreatedBy,
            UpdatedOnUtc = default,
            UpdatedBy = string.Empty,
        };

        try
        {
            await _repository.Create(model, cancellationToken);
        }
        catch (DuplicateOrchestrationDefinitionKeyException)
        {
            throw new ValidationException([
                new ValidationFailure(nameof(request.Key), $"Orchestration key '{request.Key}' already exists.")
                {
                    ErrorCode = "DuplicateKey"
                }
            ]);
        }
        return id.ToString();
    }
}


