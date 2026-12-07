namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Semantic node kinds understood by the shared roadmap renderer.</summary>
public enum OrchestrationRoadmapNodeKind
{
    Trigger,
    Stage,
    Task,
    Condition,
    Transformation,
    Validation,
    ParallelSplit,
    ParallelJoin
}

/// <summary>Defines whether the shared roadmap is inspecting or authoring a document.</summary>
public enum OrchestrationRoadmapInteraction
{
    Inspect,
    Design
}

/// <summary>A point in the roadmap's transport-neutral logical coordinate space.</summary>
public sealed record OrchestrationRoadmapPoint(decimal X, decimal Y);

/// <summary>One immutable orchestration element in a roadmap document.</summary>
public sealed record OrchestrationRoadmapNode(
    string Id,
    OrchestrationRoadmapNodeKind Kind,
    string Title,
    OrchestrationRoadmapPoint Position,
    bool IsEnabled,
    string? Description,
    IReadOnlyDictionary<string, string?> Data,
    string? Key = null,
    string? ParentNodeId = null);

/// <summary>One directed connection between orchestration elements.</summary>
public sealed record OrchestrationRoadmapEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool IsBranch = false);

/// <summary>Transport-neutral roadmap document shared by every host and renderer.</summary>
public sealed record OrchestrationRoadmapDocument(
    int SchemaVersion,
    IReadOnlyList<OrchestrationRoadmapNode> Nodes,
    IReadOnlyList<OrchestrationRoadmapEdge> Edges,
    string Version,
    string Title,
    string Summary);

/// <summary>Immutable presentation model consumed by every orchestration roadmap view.</summary>
public sealed record OrchestrationRoadmap(
    OrchestrationRoadmapDocument Document,
    int TriggerCount,
    int StageCount,
    int TaskCount,
    int ParallelGroupCount,
    int BranchCount);

/// <summary>Optional visual relation between nodes that live in different roadmap views.</summary>
public sealed record OrchestrationRoadmapRelation(
    string ForwardNodeId,
    string CompensationNodeId,
    string ForwardLabel,
    string CompensationLabel);

/// <summary>Both independent roadmap views loaded by one component instance.</summary>
public sealed record OrchestrationRoadmapSet(
    OrchestrationRoadmap Forward,
    OrchestrationRoadmap Compensation,
    IReadOnlyList<OrchestrationRoadmapRelation> Relations);

/// <summary>Controls how the shared roadmap consumes the available page space.</summary>
public enum OrchestrationRoadmapSize
{
    Standard,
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
    public decimal InitialZoom { get; set; } = .78m;
    public bool ShowLegend { get; set; } = true;
    public OrchestrationRoadmapSize Size { get; set; } = OrchestrationRoadmapSize.Standard;
    public OrchestrationRoadmapInteraction Interaction { get; set; } = OrchestrationRoadmapInteraction.Inspect;
    public bool CanEdit { get; set; }
    public required OrchestrationRoadmap Roadmap { get; set; }

    /// <summary>Gets or sets an optional compensation roadmap rendered inside this same component.</summary>
    public OrchestrationRoadmap? CompensationRoadmap { get; set; }

    /// <summary>Gets or sets cross-view node relations used for in-component navigation.</summary>
    public IReadOnlyList<OrchestrationRoadmapRelation> Relations { get; set; } = Array.Empty<OrchestrationRoadmapRelation>();
}

/// <summary>One node normalized for the custom renderer.</summary>
public sealed record OrchestrationRoadmapRenderNode(
    OrchestrationRoadmapNode Node,
    decimal X,
    decimal Y,
    decimal Width,
    decimal Height,
    string CssKind,
    string Eyebrow,
    string? Meta);

/// <summary>One SVG path normalized for the custom renderer.</summary>
public sealed record OrchestrationRoadmapRenderEdge(
    OrchestrationRoadmapEdge Edge,
    string Path,
    string ArrowPath,
    decimal LabelX,
    decimal LabelY,
    decimal InsertionX,
    decimal InsertionY);

/// <summary>A stage boundary normalized for the custom renderer.</summary>
public sealed record OrchestrationRoadmapRenderGroup(
    string StageNodeId,
    string Label,
    decimal X,
    decimal Y,
    decimal Width,
    decimal Height);

/// <summary>A parallel execution boundary rendered between its fork and join nodes.</summary>
public sealed record OrchestrationRoadmapRenderParallelGroup(
    string Id,
    string StageNodeId,
    string Name,
    decimal X,
    decimal Y,
    decimal Width,
    decimal Height,
    int TaskCount);

/// <summary>One contextual insertion point placed on the executable flow between stage blocks.</summary>
public sealed record OrchestrationRoadmapRenderInsertion(
    string StageNodeId,
    string? AfterNodeId,
    string? BeforeNodeId,
    string? AfterGroupId,
    string? BeforeGroupId,
    decimal X,
    decimal Y,
    string AriaLabel,
    bool IsEndpoint,
    bool IsTerminal);

/// <summary>Normalized model rendered by the shared roadmap component.</summary>
public sealed record OrchestrationRoadmapViewModel(
    OrchestrationRoadmapOptions Options,
    IReadOnlyList<OrchestrationRoadmapRenderGroup> Groups,
    IReadOnlyList<OrchestrationRoadmapRenderParallelGroup> ParallelGroups,
    IReadOnlyList<OrchestrationRoadmapRenderNode> Nodes,
    IReadOnlyList<OrchestrationRoadmapRenderEdge> Edges,
    IReadOnlyList<OrchestrationRoadmapRenderInsertion> Insertions,
    decimal CanvasWidth,
    decimal CanvasHeight)
{
    /// <summary>Gets the optional second view loaded in the same component instance.</summary>
    public OrchestrationRoadmapViewModel? CompensationView { get; init; }
}
