using System.Text.Json;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution.Areas.OrchestratorDistribution.Pages.Artifacts;

/// <summary>Displays one immutable control-plane artifact and its shared execution roadmap.</summary>
public sealed class DetailsModel : PageModel
{
    private readonly IArtifactApplicationService _artifacts;
    private readonly ArtifactRoadmapSetBuilder _roadmaps;

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public DetailsModel(IArtifactApplicationService artifacts, ArtifactRoadmapSetBuilder roadmaps)
    {
        _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
        _roadmaps = roadmaps ?? throw new ArgumentNullException(nameof(roadmaps));
    }

    public DetailsModel(IArtifactApplicationService artifacts, ArtifactRoadmapBuilder roadmap)
        : this(artifacts, new ArtifactRoadmapSetBuilder(roadmap))
    {
    }

    public ArtifactModel Artifact { get; private set; } = null!;
    public OrchestrationRoadmapSet Roadmaps { get; private set; }
    public OrchestrationRoadmap Roadmap => Roadmaps?.Forward;
    public string PrettyPayload { get; private set; } = "{}";
    public string PreviewMessage { get; private set; } = string.Empty;
    /// <summary>Gets the recorded artifact actor, with an explicit legacy-data fallback.</summary>
    public string RecordedActor
    {
        get
        {
            var actor = Artifact.GetRecordedActor();
            return string.IsNullOrEmpty(actor) ? "Not recorded" : actor;
        }
    }

    public async Task<IActionResult> OnGetAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        if (!Ulid.TryParse(artifactId, out _)) return NotFound();
        Artifact = await _artifacts.GetById(artifactId, cancellationToken);
        if (Artifact is null) return NotFound();
        PrettyPayload = PrettyPrint(Artifact.Payload);
        try
        {
            Roadmaps = _roadmaps.Build(Artifact.Payload);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            PreviewMessage = "This lifecycle artifact does not contain a complete orchestration roadmap.";
        }
        return Page();
    }

    private static string PrettyPrint(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return "{}";
        try
        {
            using var document = JsonDocument.Parse(payload);
            return JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return payload;
        }
    }
}
