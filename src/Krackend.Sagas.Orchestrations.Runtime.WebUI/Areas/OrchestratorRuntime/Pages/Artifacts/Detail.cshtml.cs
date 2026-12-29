#nullable enable

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http;
using System.Security.Cryptography;
using System.Text;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Artifacts;

/// <summary>Displays one immutable runtime artifact as a read-only execution map or ingress catalog.</summary>
public sealed class DetailModel : PageModel
{
    private readonly IRuntimeArtifactRepository _artifacts;
    private readonly IRuntimeIngressConfigurationRepository _ingresses;
    private readonly IRuntimeArtifactSerializer _serializer;
    private readonly ArtifactRoadmapSetBuilder _roadmapBuilder;
    private readonly IReadOnlyCollection<IRuntimeIngressPresentationDescriptor> _descriptors;
    private readonly KrackendAuthorizationService? _actionAuthorization;

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public DetailModel(
        IRuntimeArtifactRepository artifacts,
        IRuntimeIngressConfigurationRepository ingresses,
        IRuntimeArtifactSerializer serializer,
        ArtifactRoadmapSetBuilder roadmapBuilder,
        IEnumerable<IRuntimeIngressPresentationDescriptor> descriptors,
        KrackendAuthorizationService? actionAuthorization = null)
    {
        _artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
        _ingresses = ingresses ?? throw new ArgumentNullException(nameof(ingresses));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _roadmapBuilder = roadmapBuilder ?? throw new ArgumentNullException(nameof(roadmapBuilder));
        _descriptors = (descriptors ?? []).OrderByDescending(x => x.Priority).ToArray();
        _actionAuthorization = actionAuthorization;
    }

    public DetailModel(
        IRuntimeArtifactRepository artifacts,
        IRuntimeIngressConfigurationRepository ingresses,
        IRuntimeArtifactSerializer serializer,
        ArtifactRoadmapBuilder roadmapBuilder,
        IEnumerable<IRuntimeIngressPresentationDescriptor> descriptors)
        : this(artifacts, ingresses, serializer, new ArtifactRoadmapSetBuilder(roadmapBuilder), descriptors)
    {
    }

    public RuntimeOrchestrationArtifact Artifact { get; private set; } = null!;
    public string View { get; private set; } = "roadmap";
    public OrchestrationRoadmapSet? Roadmaps { get; private set; }
    public OrchestrationRoadmap? Roadmap => Roadmaps?.Forward;
    public IReadOnlyCollection<ArtifactVersionChoice> Versions { get; private set; } = [];
    public string RuntimeState { get; private set; } = string.Empty;
    public string LifecycleState { get; private set; } = string.Empty;
    public string IngressState { get; private set; } = string.Empty;
    /// <summary>Gets whether the current operator may manage the installed version lifecycle.</summary>
    public bool CanDisable { get; private set; } = true;

    public async Task<IActionResult> OnGetAsync(string artifactId, string? view = null, CancellationToken cancellationToken = default)
    {
        CanDisable = _actionAuthorization is null || await _actionAuthorization.CanAsync(
            new KrackendAuthorizationRequest(User, "krackend.disable"), cancellationToken);
        if (!TryParseId(artifactId, out var id)) return NotFound();
        View = string.IsNullOrWhiteSpace(view) ? "roadmap" : view.Trim().ToLowerInvariant();
        if (View is not ("roadmap" or "ingresses")) return NotFound();

        try
        {
            Artifact = await _artifacts.GetById(id, cancellationToken);
            RuntimeState = ArtifactRuntimeStatePresentation.Resolve(Artifact.Status, Artifact.LifecycleStatus);
            LifecycleState = Artifact.LifecycleStatus.ToString();
            IngressState = ArtifactRuntimeStatePresentation.DescribeIngress(Artifact.IsActive, Artifact.LifecycleStatus);
            if (_artifacts is IRuntimeArtifactUiCatalog catalog)
            {
                var versions = await catalog.GetVersions(Artifact.OrchestrationDefinitionKey, 1, 100, string.Empty, cancellationToken);
                Versions = versions.Items.Select(x =>
                {
                    var lifecycle = ArtifactRuntimeStatePresentation.ResolveLifecycle(
                        x.Status, x.LifecycleStatus, x.IsActive, x.ActiveTriggerCount, x.TotalTriggerCount);
                    return new ArtifactVersionChoice(
                        x.Id.ToString(),
                        x.Version,
                        ArtifactRuntimeStatePresentation.Resolve(
                            x.Status, x.LifecycleStatus, x.IsActive, x.ActiveTriggerCount, x.TotalTriggerCount),
                        ArtifactRuntimeStatePresentation.DescribeIngress(x.IsActive, lifecycle));
                }).ToArray();
                var selected = versions.Items.FirstOrDefault(x => x.Id == Artifact.Id);
                if (selected is not null)
                {
                    LifecycleState = ArtifactRuntimeStatePresentation.ResolveLifecycle(
                        selected.Status, selected.LifecycleStatus, selected.IsActive,
                        selected.ActiveTriggerCount, selected.TotalTriggerCount);
                    RuntimeState = ArtifactRuntimeStatePresentation.Resolve(
                        selected.Status, selected.LifecycleStatus, selected.IsActive,
                        selected.ActiveTriggerCount, selected.TotalTriggerCount);
                    IngressState = ArtifactRuntimeStatePresentation.DescribeIngress(selected.IsActive, LifecycleState);
                }
            }
            if (!Versions.Any(x => string.Equals(x.Id, Artifact.Id.ToString(), StringComparison.Ordinal)))
                Versions = Versions.Append(new ArtifactVersionChoice(
                    Artifact.Id.ToString(), Artifact.Version.ToString(), RuntimeState, IngressState)).ToArray();

            if (View == "roadmap")
            {
                var checksumBytes = SHA256.HashData(Encoding.UTF8.GetBytes(Artifact.ArtifactChecksum.Value));
                var etag = $"\"artifact-{Convert.ToHexString(checksumBytes)}\"";
                Response.Headers.ETag = etag;
                Response.Headers.CacheControl = "private, max-age=60, must-revalidate";
                if (Request.Headers.IfNoneMatch.Any(value => string.Equals(value, etag, StringComparison.Ordinal)))
                    return StatusCode(StatusCodes.Status304NotModified);

                var definition = _serializer.Deserialize(Artifact.ArtifactPayload.ToJsonString());
                Roadmaps = _roadmapBuilder.Build(definition);
            }
            return Page();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return Page();
        }
    }

    public async Task<IActionResult> OnGetIngressesAsync(
        string artifactId,
        [FromQuery(Name = "page")] int page = 1,
        int pageSize = 24,
        string search = "",
        string kind = "",
        string transport = "",
        string active = "all",
        CancellationToken cancellationToken = default)
    {
        if (!TryParseId(artifactId, out var id)) return BadRequest();
        if (_ingresses is not IRuntimeIngressConfigurationUiCatalog catalog) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (!TryOptionalEnum(kind, out IngressKind? parsedKind) || !TryOptionalEnum(transport, out IngressTransport? parsedTransport))
            return BadRequest();
        var activeFilter = active?.Trim().ToLowerInvariant();
        bool? isActive = activeFilter switch
        {
            null or "" or "all" => null,
            "active" => true,
            "inactive" => false,
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(activeFilter) && activeFilter is not ("all" or "active" or "inactive")) return BadRequest();

        // The parent page establishes artifact existence. Do not load the immutable
        // artifact payload again for every infinite-scroll page.
        var result = await catalog.GetPageByArtifactIdAsync(id, page, pageSize, search ?? string.Empty,
            parsedKind, parsedTransport, isActive, cancellationToken);
        var items = result.Items.Select(configuration =>
        {
            var descriptor = _descriptors.FirstOrDefault(candidate => candidate.CanDescribe(configuration))
                ?? new DefaultRuntimeIngressPresentationDescriptor();
            var presentation = descriptor.Describe(configuration);
            return new
            {
                id = configuration.Id.ToString(),
                key = configuration.ConfigurationKey,
                role = configuration.IngressKind.ToString(),
                transport = presentation.Type,
                presentation.OriginLabel,
                presentation.Origin,
                presentation.OriginVersion,
                active = configuration.IsActive,
                disposition = configuration.MessageDisposition.ToString(),
                createdOnUtc = configuration.CreatedOnUtc,
                updatedOnUtc = configuration.UpdatedOnUtc,
                deactivatedOnUtc = configuration.DeactivatedOnUtc
            };
        }).ToArray();
        return new JsonResult(new
        {
            items,
            totalCount = result.TotalCount,
            hasMore = (long)result.PageNumber * result.PageSize < result.TotalCount
        });
    }

    private static bool TryParseId(string? value, out Id id)
    {
        id = default;
        if (!Ulid.TryParse(value, out var parsed)) return false;
        id = new Id(parsed);
        return true;
    }

    private static bool TryOptionalEnum<T>(string? value, out T? parsed) where T : struct, Enum
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "all", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Enum.TryParse<T>(value, true, out var item) || !Enum.IsDefined(item)) return false;
        parsed = item;
        return true;
    }
}

public sealed record ArtifactVersionChoice(string Id, string Version, string Status, string IngressState);
