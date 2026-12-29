using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Metadata;

/// <summary>
/// Represents orchestration metadata descriptor management page.
/// </summary>
public sealed class IndexModel : PageModel
{
    private const int PageSize = 25;

    private readonly IMetadataDescriptorApplicationService _service;
    private readonly KrackendAuthorizationService _authorization;
    private readonly KrackendPermissionCatalog _permissions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="IndexModel"/> class.
    /// </summary>
    /// <param name="service">Metadata descriptor interaction service.</param>
    public IndexModel(IMetadataDescriptorApplicationService service, KrackendAuthorizationService authorization = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _authorization = authorization;
    }

    /// <summary>Gets whether the current user can create metadata.</summary>
    public bool CanCreate { get; private set; } = true;

    /// <summary>Gets whether the current user can edit metadata.</summary>
    public bool CanEdit { get; private set; } = true;

    /// <summary>Gets whether the current user can retire metadata.</summary>
    public bool CanRetire { get; private set; } = true;

    /// <summary>
    /// Handles page get request.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken = default)
    {
        if (!await MayAsync("view", cancellationToken)) return StatusCode(403);
        await LoadPermissionsAsync(cancellationToken);
        return Page();
    }

    /// <summary>Loads a filtered page without transmitting schema snapshots to the catalog.</summary>
    public async Task<IActionResult> OnGetListAsync([FromQuery(Name = "page")] int page = 1, int pageSize = PageSize,
        string search = null, string sort = null, bool descending = false, CancellationToken cancellationToken = default)
    {
        if (!await MayAsync("view", cancellationToken)) return StatusCode(403);
        await LoadPermissionsAsync(cancellationToken);
        var field = sort switch
        {
            "key" => "key",
            "sourceKey" => "sourceKey",
            "description" => "description",
            _ => "displayName"
        };
        var sorts = new List<ApplicationSort> { new(field, descending) };
        if (field != "key") sorts.Add(new ApplicationSort("key", false));
        var result = await _service.GetAll(new GetMetadataDescriptorsQuery(new ApplicationPagedSettings
        {
            PageNumber = Math.Max(page, 1), PageSize = Math.Clamp(pageSize, 1, 100), Sorts = sorts
        }, search?.Trim() ?? string.Empty), cancellationToken);
        return new JsonResult(new
        {
            items = result.Rows.Select(row => new
            {
                id = row.Id, key = row.Key, sourceKey = row.SourceKey,
                displayName = row.DisplayName, description = row.Description,
                canEdit = CanEdit, canRetire = CanRetire
            }),
            totalCount = result.TotalRows,
            hasMore = result.PageNumber < result.TotalPages,
            search = search?.Trim() ?? string.Empty,
            sort = sort ?? string.Empty,
            descending
        });
    }

    /// <summary>
    /// Handles metadata descriptor delete requests.
    /// </summary>
    /// <param name="metadataDescriptorId">Descriptor identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Redirect result.</returns>
    public async Task<IActionResult> OnPostDeleteAsync(
        string metadataDescriptorId,
        CancellationToken cancellationToken = default)
    {
        if (!await MayAsync("retire", cancellationToken)) return StatusCode(403);
        await _service.Delete(new DeleteMetadataDescriptorCommand(metadataDescriptorId), cancellationToken);
        return RedirectToPage();
    }

    private async Task LoadPermissionsAsync(CancellationToken cancellationToken)
    {
        CanCreate = await MayAsync("create", cancellationToken);
        CanEdit = await MayAsync("edit", cancellationToken);
        CanRetire = await MayAsync("retire", cancellationToken);
    }

    private ValueTask<bool> MayAsync(string action, CancellationToken cancellationToken)
        => _authorization is null
            ? ValueTask.FromResult(true)
            : _authorization.CanAsync(new KrackendAuthorizationRequest(User, _permissions.ForAction(action)), cancellationToken);

}
