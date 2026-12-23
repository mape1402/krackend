using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;

/// <summary>
/// Provides application operations for Control Plane distribution environments.
/// </summary>
public sealed class DistributionEnvironmentApplicationService : IDistributionEnvironmentApplicationService
{
    private readonly IDistributionEnvironmentRepository _repository;

    /// <summary>
    /// Initializes a new instance of the <see cref="DistributionEnvironmentApplicationService"/> class.
    /// </summary>
    /// <param name="repository">Distribution environment repository.</param>
    public DistributionEnvironmentApplicationService(IDistributionEnvironmentRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public async Task<string> Upsert(UpsertDistributionEnvironmentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var parsedUlid = Ulid.NewUlid();
        var isUpdate = !string.IsNullOrWhiteSpace(input.EnvironmentId) && Ulid.TryParse(input.EnvironmentId, out parsedUlid);
        var existing = isUpdate
            ? await _repository.GetById(new Id(parsedUlid), cancellationToken)
            : null;

        var code = input.Code.Trim();
        var duplicate = await _repository.GetByCode(code, cancellationToken);
        if (duplicate is not null && (!isUpdate || duplicate.Id != new Id(parsedUlid)))
        {
            throw CreateDuplicateCodeFailure(code);
        }

        var environment = new DistributionEnvironment
        {
            Id = isUpdate ? new Id(parsedUlid) : Id.New(),
            Name = input.Name.Trim(),
            Code = code,
            Description = input.Description?.Trim() ?? string.Empty,
            IsEnabled = input.IsEnabled,
            CreatedAtUtc = existing?.CreatedAtUtc ?? DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        try
        {
            if (isUpdate) await _repository.Update(environment, cancellationToken);
            else await _repository.Create(environment, cancellationToken);
        }
        catch (DuplicateDistributionEnvironmentCodeException conflict)
        {
            throw CreateDuplicateCodeFailure(conflict.Code);
        }

        return environment.Id.ToString();
    }

    /// <inheritdoc />
    public async Task<ApplicationPagedResult<DistributionEnvironmentModel>> GetAll(ApplicationPagedSettings settings, CancellationToken cancellationToken = default)
    {
        var result = await _repository.GetAll(new PagedSettings(settings.PageNumber, settings.PageSize, Array.Empty<QueryFilter>(), Array.Empty<QuerySort>()), cancellationToken);
        return Map(result);
    }

    /// <inheritdoc />
    public async Task<ApplicationPagedResult<DistributionEnvironmentModel>> Search(ApplicationPagedSettings settings, string search,
        string sort, bool descending, CancellationToken cancellationToken = default)
    {
        var result = await _repository.Search(new PagedSettings(settings.PageNumber, settings.PageSize, [], []), search, sort, descending, cancellationToken);
        return Map(result);
    }

    /// <inheritdoc />
    public async Task<ApplicationPagedResult<DistributionEnvironmentModel>> SearchEnabled(ApplicationPagedSettings settings, string search, CancellationToken cancellationToken = default)
        => Map(await _repository.SearchEnabled(new PagedSettings(settings.PageNumber, settings.PageSize, [], []), search, cancellationToken));

    private static ValidationException CreateDuplicateCodeFailure(string code)
        => new([new ValidationFailure(nameof(UpsertDistributionEnvironmentInput.Code),
            $"Environment code '{code}' is already registered.") { ErrorCode = "DuplicateCode" }]);

    private static ApplicationPagedResult<DistributionEnvironmentModel> Map(PagedResult<DistributionEnvironment> result)
    {
        return new ApplicationPagedResult<DistributionEnvironmentModel>
        {
            PageNumber = result.PageNumber,
            PageSize = result.PageSize,
            TotalRows = (int)result.TotalRows,
            TotalPages = result.TotalPages,
            Rows = result.Rows.Select(x => new DistributionEnvironmentModel
            {
                Id = x.Id.ToString(),
                Name = x.Name,
                Code = x.Code,
                Description = x.Description,
                IsEnabled = x.IsEnabled,
                CreatedAtUtc = x.CreatedAtUtc,
                UpdatedAtUtc = x.UpdatedAtUtc
            }).ToArray()
        };
    }
}
