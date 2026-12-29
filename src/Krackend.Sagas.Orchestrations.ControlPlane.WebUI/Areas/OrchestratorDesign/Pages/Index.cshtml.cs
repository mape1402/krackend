using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages;

/// <summary>
/// Represents the root page model for the orchestrator design area.
/// </summary>
[ServiceFilter(typeof(DesignActionAuthorizationFilter))]
public sealed class IndexModel : PageModel
{
}
