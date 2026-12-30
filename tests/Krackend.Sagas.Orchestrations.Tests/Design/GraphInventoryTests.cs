namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

public sealed class GraphInventoryTests
{
    [Fact]
    public async Task EveryGraphPortRechecksCachedOwnershipBeforePublishingAnyGraphChanges()
    {
        var request = Binding(SchemaContractKind.CommandRequest);
        var draft = Draft(request, Binding(SchemaContractKind.CommandResponse));
        var mapping = new TransformationArtifact(EngineType.DSL,
            new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        draft.NormalizationGates = [new(Id.New(), "normalize", request, [new("source", request, mapping)])];
        var condition = new ExecutionConditionArtifact(EngineType.DSL,
            new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        draft.SwitchGates = [new(Id.New(), "route", [new(Id.New(), "accept", condition, Id.New(), request)])];
        draft.TriggerPathGraph = draft.TriggerPathGraph with
        {
            Joins = [new(new(Id.New(), TriggerEventPortKind.GateStarted), [], TriggerJoinMode.Exclusive, request)]
        };
        var count = 0;
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("command", "reserve", "1.0.0", "inventory", Arg.Any<CancellationToken>())
            .Returns(_ => ++count == 12 ? Entry with { Context = Entry.Context with { Id = Guid.NewGuid() } } : Entry);
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>(), [lookup]);
        await resolver.ResolveAsync(draft);
        Assert.Equal(6, count);
        var graph = draft.TriggerPathGraph;
        var gates = draft.NormalizationGates;
        var switches = draft.SwitchGates;
        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveAsync(draft));
        Assert.Equal(12, count);
        Assert.Same(graph, draft.TriggerPathGraph);
        Assert.Same(gates, draft.NormalizationGates);
        Assert.Same(switches, draft.SwitchGates);
    }

    private static readonly BackendMapEntry Entry = new(new(Guid.NewGuid(), "reserve", "1.0.0", "inventory"),
        new(Guid.NewGuid(), "sales", "1", "domain"), null);

    private static SchemaBindingArtifact Binding(SchemaContractKind kind) =>
        new(Id.New(), ElementType.Orchestration, Id.New(), Id.New(), "reserve", new SemanticVersion(1, 0, 0), Id.New(), true)
        {
            RegistryProviderKey = "registry", ContractKind = kind,
            BackendMap = new BackendMapBinding("command", Entry),
            Snapshot = new SchemaContractSnapshotArtifact
            {
                RegistryProviderKey = "registry", ContractKind = kind, ContractKey = "reserve",
                ContractVersion = "1.0.0", ContentHash = "cached", SchemaFormat = "JsonSchema", SchemaJson = "{}"
            }
        };

    private static OrchestrationVersion Draft(SchemaBindingArtifact request, SchemaBindingArtifact result)
    {
        var entry = new CallableEntryArtifact(Id.New(), Id.New(), request, result, []);
        return new OrchestrationVersion
        {
            Id = Id.New(), Status = OrchestrationVersionStatus.Draft, Checksum = new Checksum("draft"), CreatedBy = "tests",
            TriggerPathGraph = new TriggerPathGraphArtifact([entry.EntryNode], [], []) { CallableEntries = [entry] }
        };
    }

    [Fact]
    public async Task CachedChildResultDriftRejectsReviewWithoutReplacingGraph()
    {
        var draft = Draft(Binding(SchemaContractKind.CommandRequest), Binding(SchemaContractKind.CommandResponse));
        var graph = draft.TriggerPathGraph;
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("command", "reserve", "1.0.0", "inventory", Arg.Any<CancellationToken>())
            .Returns(Entry, Entry with { Context = Entry.Context with { Id = Guid.NewGuid() } });
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>(), [lookup]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveAsync(draft));
        Assert.Contains("ownership", error.Message);
        Assert.Same(graph, draft.TriggerPathGraph);
    }

    [Fact]
    public async Task EditTargetsOnlyOneChildPortEvenWhenBindingIdsAreReused()
    {
        var binding = Binding(SchemaContractKind.CommandRequest) with { BackendMap = null };
        var draft = Draft(binding, binding);
        var port = GraphInventoryEdit.Ports(draft.TriggerPathGraph, [], []).Single(p => p.RequiredRole == SchemaContractKind.CommandResponse);
        var edit = new GraphInventoryEdit(port.Location, binding.Id.ToString(), "reserve", "1.0.0",
            SchemaContractKind.CommandResponse, new BackendMapBinding("command", Entry));
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        repository.GetById(draft.Id, Arg.Any<CancellationToken>()).Returns(draft);
        var handler = new UpdateOrchestrationVersionCommandHandler(repository);
        var command = new UpdateOrchestrationVersionCommand(draft.Id.ToString(), "draft", "", "draft", "", "designer")
            { InventoryEdit = edit };
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(command with
            { InventoryEdit = edit with { Version = "2.0.0" } }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(command with
            { InventoryEdit = edit with { Role = SchemaContractKind.CommandRequest } }, default));
        await handler.Handle(command, default);
        var child = Assert.Single(draft.TriggerPathGraph.CallableEntries);
        Assert.Same(binding, child.Request);
        Assert.Equal(edit.Link, child.Result.BackendMap);
        Assert.Equal(SchemaContractKind.CommandResponse, child.Result.ContractKind);
        Assert.Null(child.Result.Snapshot);
    }
}
