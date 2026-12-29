#nullable enable
namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Looks up inventory ownership without treating producers as owners.</summary>
public sealed class KnOwlBackendMapLookup(IKnOwlBackendMapClient client) : IBackendMapLookup
{
    /// <inheritdoc />
    public async Task<BackendMapEntry?> FindAsync(string kind, string key, string version, string ownerTeam,
        CancellationToken cancellationToken = default)
    {
        if (kind is not ("event" or "command" or "api"))
            throw new ArgumentException("Unsupported designer inventory type.", nameof(kind));
        var graph = await client.GetExactAsync(kind, key, version, ownerTeam, cancellationToken);
        if (graph is null) return null;
        var ownership = KnOwlBackendMapOwnershipResolver.Resolve(graph, graph.Root.Id);
        static BackendMapVersion Version(KnOwlBackendMapNode node) =>
            new(node.Id.Id, node.Key, node.VersionNumber, node.OwnerTeam);
        BackendMapVersion? request = null;
        if (kind == "api" && graph.Root.RequestContractId is { Kind: 6 } id)
        {
            if (!graph.Edges.Any(e => e.From == graph.Root.Id && e.Relation == 5 && e.To == id))
                throw new InvalidOperationException("The operation request has no matching dependency.");
            request = Version(graph.Nodes.Single(n => n.Id == id));
        }
        return new(Version(graph.Root), Version(ownership.Context),
            ownership.Service is null ? null : Version(ownership.Service)) { RequestCommand = request };
    }
}
