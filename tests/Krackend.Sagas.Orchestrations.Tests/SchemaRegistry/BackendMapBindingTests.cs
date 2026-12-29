#nullable enable
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

namespace Krackend.Sagas.Orchestrations.Tests.SchemaRegistry;

public sealed class BackendMapBindingTests
{
    private static BackendMapVersion Version(string key) => new(Guid.NewGuid(), key, "1.0.0", "team");

    [Theory]
    [InlineData("event")]
    [InlineData("command")]
    [InlineData("api")]
    public async Task RoundTripRequiresUnchangedIdentityAndOwnership(string kind)
    {
        var contract = Version("placed");
        var entry = new BackendMapEntry(kind == "api" ? Version("create") : contract, Version("sales"), Version("orders"))
        {
            RequestCommand = kind == "api" ? contract : null
        };
        var saved = new BackendMapBinding(kind, entry);
        var json = saved.Encode();
        Assert.Equal(saved, BackendMapBinding.Decode(json));
        Assert.True(BackendMapBinding.Accepts(json, kind, contract.Key, contract.Version));
        Assert.False(BackendMapBinding.Accepts(json, kind, contract.Key, "2.0.0"));
        Assert.False(BackendMapBinding.Accepts(json, kind, "different", contract.Version));
        var lookup = new Lookup(entry);
        await saved.ValidateAsync([lookup], kind, contract.Key, contract.Version);
        Assert.Equal((kind, entry.Target.Key, entry.Target.Version, entry.Target.OwnerTeam), lookup.Query);
        foreach (var changed in new BackendMapEntry?[] { null, entry with { Target = Version(entry.Target.Key) },
            entry with { Service = null }, entry with { Context = Version("sales") },
            entry with { Target = entry.Target with { OwnerTeam = "other" } } })
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                saved.ValidateAsync([new Lookup(changed)], kind, contract.Key, contract.Version));
        await Assert.ThrowsAsync<InvalidOperationException>(() => saved.ValidateAsync([], kind, contract.Key, contract.Version));
        await Assert.ThrowsAsync<InvalidOperationException>(() => saved.ValidateAsync([lookup, lookup], kind, contract.Key, contract.Version));
    }

    [Fact]
    public void UnlinkedDraftsRemainOptionalButBrokenLinksFailClosed()
    {
        Assert.True(BackendMapBinding.Accepts("", "event", "", ""));
        foreach (var value in new[] { "null", "{}", "{", "[]", "{\"kind\":\"event\",\"entry\":{}}" })
            Assert.False(BackendMapBinding.Accepts(value, "event", "created", "1.0.0"));
        var entry = new BackendMapEntry(Version("created"), Version("sales"), null);
        var saved = new BackendMapBinding("event", entry).Encode();
        Assert.True(BackendMapBinding.Accepts(saved, "event", "created", "1.0.0"));
        Assert.False(BackendMapBinding.Accepts(saved, "command", "created", "1.0.0"));
        Assert.False(BackendMapBinding.Accepts(new BackendMapBinding("api", entry).Encode(), "api", "created", "1.0.0"));
    }

    [Fact]
    public async Task ApiRequestIsNeverInferredFromResponseOrOtherDependencies()
    {
        static KnOwlBackendMapNode Node(int kind, string key) => new(new(kind, Guid.NewGuid()), key, "1.0.0", "team", null);
        var context = Node(0, "sales");
        var service = Node(1, "orders");
        var api = Node(3, "create");
        var request = Node(6, "request");
        var response = Node(6, "response");
        var graph = new KnOwlBackendMapDocument(api, [context, service, api, request, response],
            [new(context.Id, 0, service.Id), new(service.Id, 2, api.Id), new(api.Id, 5, response.Id)]);
        Task<BackendMapEntry?> Read(KnOwlBackendMapDocument map) =>
            new KnOwlBackendMapLookup(new Client(map)).FindAsync("api", "create", "1.0.0", "team");
        Assert.Null((await Read(graph))!.RequestCommand);
        var declared = graph with { Root = api with { RequestContractId = request.Id } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Read(declared));
        var complete = declared with { Edges = [.. graph.Edges, new(api.Id, 5, request.Id)] };
        Assert.Equal(request.Id.Id, (await Read(complete))!.RequestCommand!.Id);
    }

    private sealed class Lookup(BackendMapEntry? result) : IBackendMapLookup
    {
        public (string, string, string, string) Query { get; private set; }
        public Task<BackendMapEntry?> FindAsync(string kind, string key, string version, string ownerTeam, CancellationToken cancellationToken = default)
        {
            Query = (kind, key, version, ownerTeam);
            return Task.FromResult(result);
        }
    }

    private sealed class Client(KnOwlBackendMapDocument map) : IKnOwlBackendMapClient
    {
        public Task<KnOwlBackendMapDocument?> GetExactAsync(string kind, string key, string version, string ownerTeam, CancellationToken cancellationToken = default)
            => Task.FromResult<KnOwlBackendMapDocument?>(map);

        public Task<KnOwlRuntimeLineageReconciliation?> ReconcileAsync(string kind, string key, string version, string ownerTeam,
            IReadOnlyList<KnOwlBackendMapEdge> observations, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
