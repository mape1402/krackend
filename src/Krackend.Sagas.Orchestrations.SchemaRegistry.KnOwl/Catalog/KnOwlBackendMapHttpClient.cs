#nullable enable
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Reads the KnOwl backend map over the existing host-configured HTTP boundary.</summary>
public sealed class KnOwlBackendMapHttpClient(HttpClient client, IKnOwlControlPlaneCatalogRequestConfigurator configurator) : IKnOwlBackendMapClient
{
    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly IKnOwlControlPlaneCatalogRequestConfigurator _configurator = configurator ?? throw new ArgumentNullException(nameof(configurator));

    /// <inheritdoc />
    public async Task<KnOwlBackendMapDocument?> GetExactAsync(string kind, string key, string version, string ownerTeam, CancellationToken cancellationToken = default)
    {
        var kindId = KindId(kind);
        if (kindId < 0 || key is "." or ".." || version is "." or ".." || !Valid(key, 100) || !Valid(version, 64) || !Valid(ownerTeam, 100))
            throw new ArgumentException("An exact supported kind, key, version and owner are required.");
        var path = $"api/v1/control-plane/registry/map/{Uri.EscapeDataString(kind)}/{Uri.EscapeDataString(key)}/versions/{Uri.EscapeDataString(version)}?ownerTeam={Uri.EscapeDataString(ownerTeam)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await _configurator.ConfigureAsync(request, cancellationToken);
        using var response = await _client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.Conflict) throw new InvalidOperationException("The KnOwl map contains an ambiguous or unresolved version or owner.");
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is not { } media || !media.Contains("json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The KnOwl map returned non-JSON content.");
        KnOwlBackendMapDocument? graph;
        try
        {
            graph = await response.Content.ReadFromJsonAsync<KnOwlBackendMapDocument>(cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("The KnOwl map returned an incomplete or malformed graph.", exception);
        }
        if (graph?.Root?.Id is null || graph.Nodes is null || graph.Edges is null || graph.Root.Id.Kind != kindId ||
            graph.Root.Key != key || graph.Root.VersionNumber != version || graph.Root.OwnerTeam != ownerTeam)
            throw new InvalidOperationException("The KnOwl map did not return the requested exact identity.");
        var identities = new HashSet<KnOwlBackendMapId>();
        foreach (var node in graph.Nodes)
            if (node?.Id is null || node.Id.Id == Guid.Empty || node.Id.Kind is < 0 or > 7 || !Valid(node.Key, 100) ||
                !Valid(node.VersionNumber, 64) || !Valid(node.OwnerTeam, 100) || !identities.Add(node.Id))
                throw new InvalidOperationException("The KnOwl map contains an invalid or ambiguous version.");
        if (graph.Nodes.Any(node => node.Id != graph.Root.Id && node.Id.Kind == kindId &&
                node.Key == key && node.VersionNumber == version && node.OwnerTeam == ownerTeam))
            throw new InvalidOperationException("The requested KnOwl map version and owner are ambiguous.");
        if (!graph.Nodes.Contains(graph.Root) || graph.Edges.Any(edge => edge?.From is null || edge.To is null ||
                edge.Relation is < 0 or > 6 || !identities.Contains(edge.From) || !identities.Contains(edge.To)))
            throw new InvalidOperationException("The KnOwl map contains a dangling or inconsistent relationship.");
        return graph;
    }

    /// <inheritdoc />
    public async Task<KnOwlRuntimeLineageReconciliation?> ReconcileAsync(string kind, string key, string version, string ownerTeam,
        IReadOnlyList<KnOwlBackendMapEdge> observations, CancellationToken cancellationToken = default)
    {
        var kindId = KindId(kind);
        if (kindId < 0 || !Valid(key, 100) || !Valid(version, 64) || !Valid(ownerTeam, 100))
            throw new ArgumentException("An exact supported kind, key, version and owner are required.");
        ArgumentNullException.ThrowIfNull(observations);
        if (observations.Any(edge => !ValidEdge(edge)))
            throw new ArgumentException("Each observation needs explicit identities and a supported relationship.");
        var expected = observations.ToHashSet();
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/control-plane/registry/map/reconcile")
        {
            Content = JsonContent.Create(new { Query = new { Kind = kindId, Key = key, VersionNumber = version, OwnerTeam = ownerTeam }, Observations = observations })
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await _configurator.ConfigureAsync(request, cancellationToken);
        using var response = await _client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.Conflict) throw new InvalidOperationException("The KnOwl map contains an ambiguous or unresolved version or owner.");
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is not { } media || !media.Contains("json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The KnOwl map returned non-JSON content.");
        var result = await response.Content.ReadFromJsonAsync<KnOwlRuntimeLineageReconciliation>(cancellationToken);
        if (result?.Matched is null || result.Drift is null || result.Matched.Any(edge => !ValidEdge(edge)) ||
            result.Drift.Any(item => item is null || !ValidEdge(item.Observation) || item.Reasons is null || item.Reasons.Count == 0 || item.Reasons.Any(reason => reason is < 0 or > 3)))
            throw new InvalidOperationException("The KnOwl map returned an invalid reconciliation.");
        var returned = result.Matched.Concat(result.Drift.Select(item => item.Observation)).ToArray();
        if (returned.Length != expected.Count || returned.Distinct().Count() != returned.Length || returned.Any(edge => !expected.Contains(edge)))
            throw new InvalidOperationException("The KnOwl map returned inconsistent observations.");
        return result;
    }

    private static int KindId(string? kind) => kind switch { "service" => 1, "api" => 3, "event" => 5, "command" => 6, "orchestration" => 7, "capability" => 2, _ => -1 };
    private static bool ValidEdge(KnOwlBackendMapEdge? edge) => edge?.From is not null && edge.To is not null && edge.From.Id != Guid.Empty && edge.To.Id != Guid.Empty &&
        edge.From.Kind is >= 0 and <= 7 && edge.To.Kind is >= 0 and <= 7 && edge.Relation is >= 0 and <= 6 &&
        (edge.Relation != 6 || (edge.From.Kind == 7 && edge.To.Kind == 7));

    private static bool Valid(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();
}
