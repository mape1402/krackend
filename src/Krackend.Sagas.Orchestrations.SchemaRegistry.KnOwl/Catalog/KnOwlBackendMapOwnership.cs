#nullable enable
namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Explicit context and optional service owning one recorded inventory version.</summary>
public sealed record KnOwlBackendMapOwnership(KnOwlBackendMapNode Context, KnOwlBackendMapNode? Service);

/// <summary>Resolves ownership only from explicitly recorded map relationships.</summary>
public static class KnOwlBackendMapOwnershipResolver
{
    /// <summary>Resolves the owner of an event, command, API operation, or service version.</summary>
    public static KnOwlBackendMapOwnership Resolve(KnOwlBackendMapDocument graph, KnOwlBackendMapId target)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(target);
        if (graph.Nodes is null || graph.Edges is null || graph.Nodes.Any(n => n?.Id is null) ||
            graph.Nodes.Select(n => n.Id).Distinct().Count() != graph.Nodes.Count)
            throw new InvalidOperationException("The map has missing or ambiguous node identities.");
        var node = graph.Nodes.SingleOrDefault(n => n.Id == target)
            ?? throw new InvalidOperationException("The requested inventory version is not in the map.");
        if (node.Id.Kind is not (1 or 3 or 5 or 6))
            throw new ArgumentException("Only service, API, event and command versions have supported ownership.", nameof(target));

        KnOwlBackendMapNode[] Parents(KnOwlBackendMapId child, int relation, int parentKind)
        {
            var ids = graph.Edges.Where(e => e.To == child && e.Relation == relation && e.From.Kind == parentKind)
                .Select(e => e.From).Distinct().ToArray();
            return ids.Select(id => graph.Nodes.SingleOrDefault(n => n.Id == id)
                ?? throw new InvalidOperationException("An ownership relationship references a missing version.")).ToArray();
        }

        KnOwlBackendMapNode[] services = node.Id.Kind == 1 ? [node] : Parents(node.Id, node.Id.Kind == 3 ? 2 : 0, 1);
        KnOwlBackendMapNode[] directContexts = node.Id.Kind is 5 or 6 ? Parents(node.Id, 0, 0) : [];
        if (services.Length > 1 || directContexts.Length > 1 || (services.Length > 0 && directContexts.Length > 0))
            throw new InvalidOperationException("The inventory version has ambiguous ownership.");
        var service = services.SingleOrDefault();
        var contexts = service is null ? directContexts : Parents(service.Id, 0, 0);
        if (contexts.Length != 1)
            throw new InvalidOperationException("The inventory version does not have exactly one recorded bounded context.");
        return new(contexts[0], service);
    }
}
