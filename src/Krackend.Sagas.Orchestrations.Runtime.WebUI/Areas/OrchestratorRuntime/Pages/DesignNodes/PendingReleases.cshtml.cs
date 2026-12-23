using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.DesignNodes;

/// <summary>Displays releases available from one design node.</summary>
public sealed class PendingReleasesModel(
    IAuthorizationService authorization = null,
    IOptions<OrchestratorRuntimeWebUIOptions> options = null) : PageModel
{
    /// <summary>Requires the host's runtime operator policy without granting connection administration.</summary>
    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (!await authorization.CanReadSensitiveDetailsAsync(User, options?.Value.ManagePolicy))
        {
            context.Result = StatusCode(403);
            return;
        }
        await next();
    }

    /// <summary>Gets the selected distribution source.</summary>
    [BindProperty(SupportsGet = true)]
    public string SourceKey { get; set; } = string.Empty;

    /// <summary>Validates the source for this view.</summary>
    public IActionResult OnGet() => string.IsNullOrWhiteSpace(SourceKey) ? BadRequest() : Page();
}
