using Microsoft.AspNetCore.Mvc;
using Zoorce.Web.UI.Diagrams;

namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Renders one consistent read-only orchestration roadmap in every host.</summary>
[ViewComponent(Name = "OrchestrationRoadmap")]
public sealed class OrchestrationRoadmapViewComponent : ViewComponent
{
    public IViewComponentResult Invoke(OrchestrationRoadmapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Roadmap);
        var id = string.IsNullOrWhiteSpace(options.Id) ? "orchestration-roadmap" : options.Id.Trim();
        var diagram = new ZoorceDiagramOptions
        {
            Id = $"{id}-diagram",
            Title = options.DiagramTitle,
            Summary = options.DiagramSummary,
            Profile = ZoorceDiagramProfile.Flowchart,
            Mode = ZoorceDiagramMode.Viewer,
            Layout = ZoorceDiagramLayout.Manual,
            Document = options.Roadmap.Document,
            ShowPalette = false,
            ShowInspector = false,
            ShowMinimap = false,
            NodeDetailsEnabled = false,
            PanMode = ZoorceDiagramPanMode.Background,
            SnapToGrid = false,
            MinimumZoom = .25m,
            MaximumZoom = 2.5m,
            InitialZoom = options.InitialZoom,
            Capabilities = new ZoorceDiagramCapabilities
            {
                CanAddNodes = false,
                CanMoveNodes = false,
                CanEditConnections = false,
                CanEditContent = false,
                CanEditAppearance = false,
                CanRemoveElements = false,
                CanEditMetadata = false,
                CanExport = false,
                CanImport = false,
                CanInvokeNodeActions = false
            },
            Export = new ZoorceDiagramExportOptions { Enabled = false }
        };
        options.Id = id;
        return View(new OrchestrationRoadmapViewModel(options, diagram));
    }
}
