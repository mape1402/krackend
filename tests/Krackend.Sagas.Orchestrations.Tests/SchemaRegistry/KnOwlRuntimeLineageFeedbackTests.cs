using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.KnOwl;
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.SchemaRegistry;

public sealed class KnOwlRuntimeLineageFeedbackTests
{
    [Theory]
    [InlineData("matched", KnOwlChildLineageStatus.Compared)]
    [InlineData("drift", KnOwlChildLineageStatus.Compared)]
    [InlineData("unlinked", KnOwlChildLineageStatus.UnlinkedChild)]
    [InlineData("missing-parent", KnOwlChildLineageStatus.MissingRuntimeReference)]
    [InlineData("wrong-key", KnOwlChildLineageStatus.InconsistentRuntimeReference)]
    [InlineData("wrong-pin", KnOwlChildLineageStatus.InconsistentRuntimeReference)]
    [InlineData("missing-map", KnOwlChildLineageStatus.MissingInventoryVersion)]
    public async Task OnlyVerifiedRuntimeLinksReachMapReconciliation(string fault, KnOwlChildLineageStatus expected)
    {
        var parent = Instance("parent");
        var child = Instance("child");
        var version = new SemanticVersion(1, 0, 0);
        OrchestrationArtifact Artifact(string key) => new(Id.New(), Id.New(), key, key, "domain", version,
            new Checksum("pin"), [], [], []);
        var parentVersion = Artifact("parent");
        var childVersion = Artifact("child");
        var entryId = Id.New();
        var binding = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, entryId, Id.New(), "payload", version, Id.New(), false);
        childVersion = childVersion with { TriggerPathGraph = new([], [], [])
            { CallableEntries = [new(entryId, Id.New(), binding, binding, [parentVersion.OrchestrationDefinitionId])] } };
        var call = new OrchestrationCallArtifact(Id.New(), childVersion.OrchestrationDefinitionId,
            childVersion.OrchestrationVersionId, version, "pin", entryId);
        parentVersion = parentVersion with { TriggerPathGraph = new([], [], []) { Calls = fault == "wrong-pin" ? [] : [call] } };
        var link = new LinkedOrchestrationCommand(call, parent.Id, parent.RuntimeOrchestrationArtifactId, call.StartKey(parent.Id), false);
        child.StartIdempotencyKey = fault == "wrong-key" ? "another-call" : link.StartKey;
        if (fault != "unlinked") child.Metadata["TriggerGraph.Parent"] = JsonSerializer.SerializeToNode(link)!;
        var instances = Substitute.For<IOrchestrationInstanceRepository>();
        instances.GetById(child.Id, Arg.Any<CancellationToken>()).Returns(child);
        instances.GetById(parent.Id, Arg.Any<CancellationToken>()).Returns(fault == "missing-parent" ? null! : parent);
        var artifacts = Substitute.For<IRuntimeArtifactRepository>();
        var serializer = Substitute.For<IRuntimeArtifactSerializer>();
        void Store(OrchestrationInstance instance, OrchestrationArtifact artifact)
        {
            var payload = JsonValue.Create(instance.OrchestrationDefinitionKey)!;
            artifacts.GetById(instance.RuntimeOrchestrationArtifactId, Arg.Any<CancellationToken>()).Returns(new RuntimeOrchestrationArtifact
            {
                Id = instance.RuntimeOrchestrationArtifactId, OrchestrationDefinitionKey = artifact.Key,
                SourceOrchestrationVersionId = artifact.OrchestrationVersionId, Version = artifact.Version,
                ArtifactType = "orchestration", ArtifactChecksum = artifact.Checksum, ArtifactPayload = payload
            });
            serializer.Deserialize(payload.ToJsonString()).Returns(artifact);
        }
        Store(parent, parentVersion);
        Store(child, childVersion);
        var map = Substitute.For<IKnOwlBackendMapClient>();
        KnOwlBackendMapDocument Graph(string key, string team)
        {
            var node = new KnOwlBackendMapNode(new(7, Guid.NewGuid()), key, "1.0.0", team, null);
            return new(node, [node], []);
        }
        var parentGraph = Graph("parent", "parent-team");
        var childGraph = Graph("child", "child-team");
        map.GetExactAsync("orchestration", "parent", "1.0.0", "parent-team", Arg.Any<CancellationToken>()).Returns(parentGraph);
        map.GetExactAsync("orchestration", "child", "1.0.0", "child-team", Arg.Any<CancellationToken>()).Returns(fault == "missing-map" ? null : childGraph);
        var edge = new KnOwlBackendMapEdge(parentGraph.Root.Id, 6, childGraph.Root.Id);
        map.ReconcileAsync("orchestration", "parent", "1.0.0", "parent-team", Arg.Any<IReadOnlyList<KnOwlBackendMapEdge>>(), Arg.Any<CancellationToken>())
            .Returns(fault == "drift" ? new KnOwlRuntimeLineageReconciliation([], [new(edge, [1, 3])]) : new([edge], []));
        var feedback = new KnOwlRuntimeLineageFeedback(instances, artifacts, serializer, map);
        var result = await feedback.CompareChildAsync(child.Id, "parent-team", "child-team");
        Assert.Equal(expected, result.Status);
        if (expected == KnOwlChildLineageStatus.Compared)
        {
            Assert.Equal(edge, Assert.Single(result.Observations));
            if (fault == "drift") Assert.Contains(3, Assert.Single(result.Comparison.Drift).Reasons);
            else Assert.Equal(edge, Assert.Single(result.Comparison.Matched));
        }
        else
        {
            Assert.Null(result.Comparison);
            await map.DidNotReceiveWithAnyArgs().ReconcileAsync(default!, default!, default!, default!, default!, default);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => feedback.CompareChildAsync(child.Id, " parent-team ", "child-team"));
        await instances.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    private static OrchestrationInstance Instance(string key) => new()
    {
        Id = Id.New(), RuntimeOrchestrationArtifactId = Id.New(), OrchestrationDefinitionKey = key,
        CorrelationId = "same-correlation-is-not-a-parent-link", SagaId = "saga", ExecutionKey = key
    };
}
