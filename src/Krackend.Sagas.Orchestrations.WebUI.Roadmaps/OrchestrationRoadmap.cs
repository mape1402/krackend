using Zoorce.Web.UI.Diagrams;

namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Immutable presentation model consumed by every orchestration roadmap view.</summary>
public sealed record OrchestrationRoadmap(
    ZoorceDiagramDocument Document,
    int TriggerCount,
    int StageCount,
    int TaskCount,
    int ParallelGroupCount,
    int BranchCount);

/// <summary>Controls how the shared roadmap consumes the available page space.</summary>
public enum OrchestrationRoadmapSize
{
    /// <summary>Uses a responsive fixed-height canvas suitable for side-by-side layouts.</summary>
    Standard,
    /// <summary>Fills the height supplied by the containing page.</summary>
    Fill
}

/// <summary>Options for the shared read-only orchestration roadmap component.</summary>
public sealed class OrchestrationRoadmapOptions
{
    public string Id { get; set; } = "orchestration-roadmap";
    public string Heading { get; set; } = "Execution roadmap";
    public string Description { get; set; } = "Read-only orchestration execution path.";
    public string DiagramTitle { get; set; } = "Orchestration roadmap";
    public string DiagramSummary { get; set; } = "Select a node to inspect its configuration.";
    public string AriaLabel { get; set; } = "Orchestration roadmap";
    public string CssClass { get; set; } = string.Empty;
    public decimal InitialZoom { get; set; } = .75m;
    public bool ShowLegend { get; set; } = true;
    public OrchestrationRoadmapSize Size { get; set; } = OrchestrationRoadmapSize.Standard;
    public required OrchestrationRoadmap Roadmap { get; set; }
}

/// <summary>Normalized model rendered by the shared roadmap component.</summary>
public sealed record OrchestrationRoadmapViewModel(
    OrchestrationRoadmapOptions Options,
    ZoorceDiagramOptions Diagram);
