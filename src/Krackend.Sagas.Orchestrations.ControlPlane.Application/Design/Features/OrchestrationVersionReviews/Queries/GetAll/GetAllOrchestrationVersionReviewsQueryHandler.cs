namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Pelican.Mediator;

/// <summary>Handles paged lifecycle-review listings independent of a roadmap.</summary>
public sealed class GetAllOrchestrationVersionReviewsQueryHandler
    : IRequestHandler<GetAllOrchestrationVersionReviewsQuery, ApplicationPagedResult<OrchestrationVersionReviewModel>>
{
    private readonly IOrchestrationVersionReviewRepository _repository;

    /// <summary>Initializes a new instance.</summary>
    public GetAllOrchestrationVersionReviewsQueryHandler(IOrchestrationVersionReviewRepository repository)
        => _repository = repository ?? throw new ArgumentNullException(nameof(repository));

    /// <inheritdoc />
    public async Task<ApplicationPagedResult<OrchestrationVersionReviewModel>> Handle(
        GetAllOrchestrationVersionReviewsQuery request,
        CancellationToken cancellationToken)
    {
        var settings = PrimitiveParser.ToStoragePagedSettings(request.Settings);
        var reviews = request.VisibleOwnerTeamIds is not null
            ? await _repository.SearchVisible(settings, request.SearchText, request.SortField,
                request.Descending, request.VisibleOwnerTeamIds, cancellationToken)
            : string.IsNullOrWhiteSpace(request.SearchText) && string.IsNullOrWhiteSpace(request.SortField)
                ? await _repository.GetAll(settings, cancellationToken)
                : await _repository.Search(settings, request.SearchText, request.SortField, request.Descending, cancellationToken);

        return new ApplicationPagedResult<OrchestrationVersionReviewModel>(
            reviews.PageNumber,
            reviews.TotalPages,
            reviews.TotalRows,
            reviews.PageSize,
            reviews.Rows.Select(GetOrchestrationVersionReviewByIdQueryHandler.Map).ToArray());
    }
}
