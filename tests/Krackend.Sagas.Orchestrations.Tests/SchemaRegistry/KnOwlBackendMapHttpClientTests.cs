#nullable enable
using System.Net;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using System.Net.Http.Json;
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Tests.SchemaRegistry;

public sealed class KnOwlBackendMapHttpClientTests
{
    [Fact]
    public void ConfiguredSchemaRegistryProvidesTheMapClient()
    {
        var services = new ServiceCollection();
        services.AddKrackendKnOwlSchemaRegistry(options => options.BaseUri = new Uri("https://knowl.example/"));
        using var provider = services.BuildServiceProvider();
        Assert.IsType<KnOwlBackendMapLookup>(provider.GetRequiredService<IBackendMapLookup>());
        Assert.IsType<KnOwlBackendMapHttpClient>(provider.GetRequiredService<IKnOwlBackendMapClient>());
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("relation")]
    public async Task MissingDiscriminatorDoesNotImplyContextOwnership(string missing)
    {
        var target = new KnOwlBackendMapNode(new(5, Guid.NewGuid()), "placed", "1", "orders", null);
        var context = new KnOwlBackendMapNode(new(0, Guid.NewGuid()), "sales", "1", "domain", null);
        var graph = new KnOwlBackendMapDocument(target, [target, context], [new(context.Id, 0, target.Id)]);
        var json = System.Text.Json.JsonSerializer.SerializeToNode(graph, System.Text.Json.JsonSerializerOptions.Web)!;
        var edge = json["edges"]![0]!;
        Assert.True((missing == "kind" ? edge["from"]! : edge).AsObject().Remove(missing));
        var reader = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(json) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.GetExactAsync("event", "placed", "1", "orders"));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("billing")]
    public async Task RootMustBeUniqueWithinTheRequestedTeam(string otherTeam)
    {
        var root = new KnOwlBackendMapNode(new(5, Guid.NewGuid()), "placed", "1", "orders", null);
        var other = root with { Id = new(5, Guid.NewGuid()), OwnerTeam = otherTeam };
        var graph = new KnOwlBackendMapDocument(root, [root, other], []);
        var reader = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(graph) }));
        if (otherTeam == root.OwnerTeam)
            await Assert.ThrowsAsync<InvalidOperationException>(() => reader.GetExactAsync("event", "placed", "1", "orders"));
        else
            Assert.Equal(root, (await reader.GetExactAsync("event", "placed", "1", "orders"))!.Root);
    }

    [Fact]
    public async Task ReadsExactEscapedVersionWithConfiguredRequest()
    {
        var node = new KnOwlBackendMapNode(new(5, Guid.NewGuid()), "placed & paid", "1", "team", Guid.NewGuid());
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnOwlBackendMapDocument(node, [node], [])) });
        var config = new Configurator();
        var reader = Create(handler, config);
        var graph = await reader.GetExactAsync("event", node.Key, node.VersionNumber, node.OwnerTeam);
        Assert.Equal(node, graph!.Root);
        Assert.Contains("/prefix/api/v1/control-plane/registry/map/event/placed%20%26%20paid/versions/1?ownerTeam=team", handler.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
        Assert.True(config.Called);
        Assert.Equal("application/json", handler.Accept);
    }

    [Fact]
    public async Task MissingConflictAndAuthorizationAreDistinct()
    {
        var missing = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Null(await missing.GetExactAsync("command", "reserve", "1", "team"));
        var conflict = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => conflict.GetExactAsync("command", "reserve", "1", "team"));
        var forbidden = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => forbidden.GetExactAsync("command", "reserve", "1", "team"));
        Assert.Equal(HttpStatusCode.Forbidden, failure.StatusCode);
    }

    [Fact]
    public async Task RejectsIncorrectOwnerAndDanglingEdges()
    {
        var node = new KnOwlBackendMapNode(new(3, Guid.NewGuid()), "create", "1", "wrong-team", null);
        var wrongOwner = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnOwlBackendMapDocument(node, [node], [])) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => wrongOwner.GetExactAsync("api", "create", "1", "team"));
        node = node with { OwnerTeam = "team" };
        var dangling = new KnOwlBackendMapEdge(node.Id, 5, new(5, Guid.NewGuid()));
        var badGraph = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnOwlBackendMapDocument(node, [node], [dangling])) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => badGraph.GetExactAsync("api", "create", "1", "team"));
    }

    [Fact]
    public async Task RejectsNonJsonAndInputThatWouldRequireGuessing()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>") });
        var reader = Create(handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.GetExactAsync("service", "orders", "1", "team"));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.GetExactAsync("service", "orders", "", "team"));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.GetExactAsync("service", "orders", "1", " team "));
    }

    [Fact]
    public async Task ReconciliationReturnsExplicitMatchesAndDriftWithoutInventingObservations()
    {
        var parent = new KnOwlBackendMapId(7, Guid.NewGuid());
        var matched = new KnOwlBackendMapEdge(parent, 6, new(7, Guid.NewGuid()));
        var unknown = new KnOwlBackendMapEdge(parent, 6, new(7, Guid.NewGuid()));
        var result = new KnOwlRuntimeLineageReconciliation([matched], [new(unknown, [1, 3])]);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result) });
        var config = new Configurator();
        var reader = Create(handler, config);
        var actual = await reader.ReconcileAsync("orchestration", "parent", "1", "team", [matched, unknown, matched]);
        Assert.NotNull(actual);
        Assert.Equal(matched, Assert.Single(actual.Matched));
        Assert.Equal(unknown, Assert.Single(actual.Drift).Observation);
        Assert.EndsWith("/prefix/api/v1/control-plane/registry/map/reconcile", handler.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
        Assert.True(config.Called);
    }

    [Fact]
    public async Task ReconciliationRejectsMissingOrInventedResultsAndBadIdentities()
    {
        var observed = new KnOwlBackendMapEdge(new(1, Guid.NewGuid()), 3, new(5, Guid.NewGuid()));
        var missing = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnOwlRuntimeLineageReconciliation([], [])) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => missing.ReconcileAsync("service", "orders", "1", "team", [observed]));
        var invented = new KnOwlBackendMapEdge(new(1, Guid.NewGuid()), 3, new(5, Guid.NewGuid()));
        var wrong = Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnOwlRuntimeLineageReconciliation([invented], [])) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => wrong.ReconcileAsync("service", "orders", "1", "team", [observed]));
        var invalid = observed with { To = new(5, Guid.Empty) };
        await Assert.ThrowsAsync<ArgumentException>(() => missing.ReconcileAsync("service", "orders", "1", "team", [invalid]));
        var invalidChild = observed with { Relation = 6 };
        await Assert.ThrowsAsync<ArgumentException>(() => missing.ReconcileAsync("service", "orders", "1", "team", [invalidChild]));
    }

    [Theory]
    [InlineData("event", 5, 0)]
    [InlineData("command", 6, 0)]
    [InlineData("api", 3, 2)]
    public async Task DesignerLookupReturnsExplicitVersionAndOwnership(string kind, int type, int relation)
    {
        var target = new KnOwlBackendMapNode(new(type, Guid.NewGuid()), "create", "2", "orders", null);
        var service = new KnOwlBackendMapNode(new(1, Guid.NewGuid()), "checkout", "3", "commerce", null);
        var context = new KnOwlBackendMapNode(new(0, Guid.NewGuid()), "sales", "1", "domain", null);
        var graph = new KnOwlBackendMapDocument(target, [target, context, service],
            [new(context.Id, 0, service.Id), new(service.Id, relation, target.Id)]);
        var lookup = new KnOwlBackendMapLookup(Create(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(graph) })));
        var entry = await lookup.FindAsync(kind, "create", "2", "orders");
        Assert.Equal(target.Id.Id, entry!.Target.Id);
        Assert.Equal(context.Id.Id, entry.Context.Id);
        Assert.Equal(service.Id.Id, entry.Service!.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lookup.FindAsync(kind, "create", "1", "orders"));
    }

    [Fact]
    public async Task DesignerLookupRejectsUnsupportedTypesAndPreservesNotFound()
    {
        var lookup = new KnOwlBackendMapLookup(Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        await Assert.ThrowsAsync<ArgumentException>(() => lookup.FindAsync("event", "..", "1", "orders"));
        await Assert.ThrowsAsync<ArgumentException>(() => lookup.FindAsync("api", "orders", ".", "orders"));
        Assert.Null(await lookup.FindAsync("event", "missing", "1", "orders"));
        await Assert.ThrowsAsync<ArgumentException>(() => lookup.FindAsync("service", "orders", "1", "orders"));
    }

    private static KnOwlBackendMapHttpClient Create(StubHandler handler, Configurator? config = null)
        => new(new HttpClient(handler) { BaseAddress = new Uri("https://knowl.example/prefix/") }, config ?? new());

    private sealed class Configurator : IKnOwlControlPlaneCatalogRequestConfigurator
    {
        public bool Called { get; private set; }
        public ValueTask ConfigureAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        { Called = true; return ValueTask.CompletedTask; }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? Accept { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { RequestUri = request.RequestUri; Accept = request.Headers.Accept.SingleOrDefault()?.MediaType; return Task.FromResult(response(request)); }
    }
}
