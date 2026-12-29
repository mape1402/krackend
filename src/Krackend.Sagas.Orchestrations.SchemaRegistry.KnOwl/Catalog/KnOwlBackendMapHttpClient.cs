#nullable enable
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Reads the KnOwl backend map over the existing host-configured HTTP boundary.</summary>
public sealed class KnOwlBackendMapHttpClient(HttpClient client, IKnOwlControlPlaneCatalogRequestConfigurator configurator) : IKnOwlBackendMapClient
{
    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly IKnOwlControlPlaneCatalogRequestConfigurator _configurator = configurator ?? throw new ArgumentNullException(nameof(configurator));

    /// <inheritdoc />
    public async Task<KnOwlBackendMapDocument?> GetExactAsync(string kind, string key, string version, string ownerTeam, CancellationToken cancellationToken = default)
    {
        var kindId = kind switch { "service" => 1, "api" => 3, "event" => 5, "command" => 6, "orchestration" => 7, "capability" => 2, _ => -1 };
        if (kindId < 0 || !Valid(key, 100) || !Valid(version, 64) || !Valid(ownerTeam, 100))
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
        var graph = await response.Content.ReadFromJsonAsync<KnOwlBackendMapDocument>(cancellationToken);
        if (graph?.Root?.Id is null || graph.Nodes is null || graph.Edges is null || graph.Root.Id.Kind != kindId ||
            graph.Root.Key != key || graph.Root.VersionNumber != version || graph.Root.OwnerTeam != ownerTeam)
            throw new InvalidOperationException("The KnOwl map did not return the requested exact identity.");
        var identities = new HashSet<KnOwlBackendMapId>();
        foreach (var node in graph.Nodes)
            if (node?.Id is null || node.Id.Id == Guid.Empty || node.Id.Kind is < 0 or > 7 || !Valid(node.Key, 100) ||
                !Valid(node.VersionNumber, 64) || !Valid(node.OwnerTeam, 100) || !identities.Add(node.Id))
                throw new InvalidOperationException("The KnOwl map contains an invalid or ambiguous version.");
        if (!graph.Nodes.Contains(graph.Root) || graph.Edges.Any(edge => edge?.From is null || edge.To is null ||
                edge.Relation is < 0 or > 6 || !identities.Contains(edge.From) || !identities.Contains(edge.To)))
            throw new InvalidOperationException("The KnOwl map contains a dangling or inconsistent relationship.");
        return graph;
    }

    private static bool Valid(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();
}
