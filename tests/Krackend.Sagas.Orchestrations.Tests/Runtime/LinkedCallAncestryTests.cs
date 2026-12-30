namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using NSubstitute;

public sealed partial class TriggerPortRuntimeTests
{
    [Theory]
    [InlineData(1, 5, "valid")]
    [InlineData(5, 5, "valid")]
    [InlineData(6, 5, "depth")]
    [InlineData(2, 1, "depth")]
    [InlineData(1, 5, "cycle")]
    [InlineData(2, 5, "cycle")]
    [InlineData(2, 5, "version")]
    [InlineData(2, 5, "checksum")]
    [InlineData(2, 5, "entry")]
    [InlineData(2, 5, "origin")]
    public async Task ChildStartChecksPinnedAncestryAndRuntimeDepth(int depth, int maximum, string fault)
    {
        var repository = Substitute.For<IOrchestrationInstanceRepository>();
        var resolver = Substitute.For<IRuntimeArtifactResolver>();
        var instances = Enumerable.Range(0, depth).Select(_ => new OrchestrationInstance
        {
            Id = Id.New(), RuntimeOrchestrationArtifactId = Id.New(), OrchestrationVersion = Version.ToString(),
            OrchestrationDefinitionKey = "parent", SagaId = "saga", ExecutionKey = "run", CorrelationId = "correlation"
        }).ToArray();
        var artifacts = instances.Select(_ => Build(false)).ToArray();
        var leafDefinition = fault == "cycle" ? artifacts[0].OrchestrationDefinitionId : Id.New();
        var calls = artifacts.Select((_, index) => new OrchestrationCallArtifact(Id.New(),
            index + 1 == depth ? leafDefinition : artifacts[index + 1].OrchestrationDefinitionId,
            index + 1 == depth ? Id.New() : artifacts[index + 1].OrchestrationVersionId,
            Version, "test", Id.New())).ToArray();
        LinkedOrchestrationCommand Command(int index) => new(calls[index], instances[index].Id,
            instances[index].RuntimeOrchestrationArtifactId, calls[index].StartKey(instances[index].Id), false);
        for (var index = 0; index < depth; index++)
        {
            var instance = instances[index];
            var artifact = artifacts[index] with
            {
                TriggerPathGraph = artifacts[index].TriggerPathGraph with { Calls = [calls[index]] }
            };
            repository.GetById(instance.Id, default).Returns(instance);
            resolver.ResolveAsync(instance.RuntimeOrchestrationArtifactId.ToString(), default).Returns(new ResolvedOrchestrationArtifact
            {
                Artifact = artifact,
                RuntimeArtifact = new RuntimeOrchestrationArtifact
                {
                    Id = instance.RuntimeOrchestrationArtifactId, OrchestrationDefinitionKey = artifact.Key,
                    ArtifactType = "orchestration-version-snapshot", Version = Version,
                    ArtifactChecksum = artifact.Checksum, ArtifactPayload = JsonSerializer.SerializeToNode(artifact)!
                }
            });
            if (index == 0) continue;
            var parent = Command(index - 1);
            instance.Metadata[LinkedCallAncestry.Key] = JsonSerializer.SerializeToNode(
                Enumerable.Range(0, index).Select(i => new LinkedCallAncestor(instances[i].Id,
                    instances[i].RuntimeOrchestrationArtifactId, artifacts[i].OrchestrationDefinitionId)).ToArray());
            instance.StartIdempotencyKey = parent.StartKey;
            instance.Metadata["TriggerBindingId"] = System.Text.Json.Nodes.JsonValue.Create(parent.Call.Entry.ToString());
            if (fault == "version") parent = parent with { Call = parent.Call with { ChildVersion = Id.New() } };
            if (fault == "checksum") parent = parent with { Call = parent.Call with { Checksum = "wrong" } };
            if (fault == "entry") instance.Metadata["TriggerBindingId"] = System.Text.Json.Nodes.JsonValue.Create(Id.New().ToString());
            if (fault == "origin") instance.StartIdempotencyKey = "wrong";
            instance.Metadata["TriggerGraph.Parent"] = JsonSerializer.SerializeToNode(parent);
        }
        var error = await Record.ExceptionAsync(() => LinkedCallAncestry.ValidateAsync(Command(depth - 1),
            repository, resolver, maximum, default));
        if (fault == "valid") Assert.Null(error);
        else Assert.IsType<InvalidOperationException>(error);
    }
}
