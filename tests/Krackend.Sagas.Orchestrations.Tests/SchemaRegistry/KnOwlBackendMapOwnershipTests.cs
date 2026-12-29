#nullable enable
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

namespace Krackend.Sagas.Orchestrations.Tests.SchemaRegistry;

public sealed class KnOwlBackendMapOwnershipTests
{
    [Theory]
    [InlineData(3, 2)]
    [InlineData(5, 0)]
    [InlineData(6, 0)]
    public void ResolvesExplicitServiceAndContextForAnInventoryVersion(int kind, int relation)
    {
        var context = Node(0, "sales", "domain");
        var service = Node(1, "orders", "team");
        var target = Node(kind, "operation", "team");
        var graph = Graph(target, [context, service, target], [new(context.Id, 0, service.Id), new(service.Id, relation, target.Id)]);

        var result = KnOwlBackendMapOwnershipResolver.Resolve(graph, target.Id);

        Assert.Equal(context, result.Context);
        Assert.Equal(service, result.Service);
    }

    [Fact]
    public void ResolvesAContractOwnedDirectlyByItsContext()
    {
        var context = Node(0, "sales", "domain");
        var target = Node(5, "placed", "domain");
        var owner = KnOwlBackendMapOwnershipResolver.Resolve(Graph(target, [context, target], [new(context.Id, 0, target.Id)]), target.Id);
        Assert.Equal(context, owner.Context);
        Assert.Null(owner.Service);
    }

    [Fact]
    public void RejectsOrphanAndAmbiguousOwnership()
    {
        var context = Node(0, "sales", "domain");
        var service = Node(1, "orders", "team");
        var second = Node(1, "ledger", "team");
        var target = Node(5, "placed", "team");
        Assert.Throws<InvalidOperationException>(() => KnOwlBackendMapOwnershipResolver.Resolve(Graph(target, [target], []), target.Id));
        var graph = Graph(target, [context, service, second, target], [new(context.Id, 0, service.Id), new(context.Id, 0, second.Id), new(service.Id, 0, target.Id), new(second.Id, 0, target.Id)]);
        Assert.Throws<InvalidOperationException>(() => KnOwlBackendMapOwnershipResolver.Resolve(graph, target.Id));
    }

    [Fact]
    public void RejectsMissingReferencedOwnerAndDuplicateNodeIdentity()
    {
        var context = Node(0, "sales", "domain");
        var service = Node(1, "orders", "team");
        var target = Node(3, "create", "team");
        Assert.Throws<InvalidOperationException>(() => KnOwlBackendMapOwnershipResolver.Resolve(Graph(target, [service, target], [new(context.Id, 0, service.Id), new(service.Id, 2, target.Id)]), target.Id));
        Assert.Throws<InvalidOperationException>(() => KnOwlBackendMapOwnershipResolver.Resolve(Graph(target, [context, service, target, target], []), target.Id));
    }

    private static KnOwlBackendMapNode Node(int kind, string key, string owner) => new(new(kind, Guid.NewGuid()), key, "1", owner, null);
    private static KnOwlBackendMapDocument Graph(KnOwlBackendMapNode root, IReadOnlyList<KnOwlBackendMapNode> nodes, IReadOnlyList<KnOwlBackendMapEdge> edges) => new(root, nodes, edges);
}
