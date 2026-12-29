namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

public sealed class TriggerBindingSnapshotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolvesGraphContractsTogetherAndNeverRefreshesFrozenBindings(bool staleJoin)
    {
        var gate = Id.New();
        var branch = Id.New();
        var target = Id.New();
        SchemaBindingArtifact Binding(string key) => new(Id.New(), ElementType.Orchestration,
            gate, Id.New(), key, new SemanticVersion(1, 0, 0), Id.New(), false) { RegistryProviderKey = "registry" };
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact
            { Dsl = "target { Name: $input.Name }" }) { IsEnabled = true };
        var condition = new ExecutionConditionArtifact(EngineType.DSL,
            new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        var version = new OrchestrationVersion
        {
            Id = Id.New(), CreatedBy = "designer", Checksum = new Checksum("draft"),
            TriggerPathGraph = new TriggerPathGraphArtifact([gate, branch, target],
                [new(gate, branch), new(branch, target), new(gate, target)], [])
            {
                Joins = [new(new(target, TriggerEventPortKind.TaskStarted), [gate, branch],
                    TriggerJoinMode.AllActive, Binding("joined"), gate)]
            },
            NormalizationGates = [new(gate, "gate", Binding("canonical"), [new("one", Binding("input"), mapping)])],
            SwitchGates = [new(branch, "switch", [new(Id.New(), "yes", condition, target, Binding("option"))])]
        };
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var request = call.Arg<SchemaContractResolutionRequest>();
                Assert.True(request.RequireRemoteResolution);
                var reference = request.Reference;
                return SchemaContractResolutionResult.Resolved(new global::Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
                {
                    Reference = staleJoin && reference.ContractKey == "joined"
                        ? reference with { ContractVersion = "2.0.0" } : reference,
                    SchemaFormat = "JsonSchema", SchemaJson = """{"type":"object"}""", ContentHash = reference.ContractKey
                });
            });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var service = new OrchestrationSchemaBindingSnapshotResolver(catalog);
        if (staleJoin)
        {
            await Assert.ThrowsAsync<SchemaRegistryException>(() => service.ResolveAsync(version));
            Assert.Null(version.NormalizationGates.Single().CanonicalOutput.Snapshot);
            Assert.Null(version.SwitchGates.Single().Options.Single().PayloadSchema.Snapshot);
            Assert.Null(version.TriggerPathGraph.Joins.Single().CanonicalPayload.Snapshot);
            return;
        }
        await service.ResolveAsync(version);
        await service.ResolveAsync(version);
        Assert.Equal("input", version.NormalizationGates.Single().Inputs.Single().InputSchema.Snapshot.ContentHash);
        Assert.Equal("canonical", version.NormalizationGates.Single().CanonicalOutput.Snapshot.ContentHash);
        Assert.Equal("option", version.SwitchGates.Single().Options.Single().PayloadSchema.Snapshot.ContentHash);
        Assert.Equal("joined", version.TriggerPathGraph.Joins.Single().CanonicalPayload.Snapshot.ContentHash);
        await resolver.Received(4).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
    }
}
