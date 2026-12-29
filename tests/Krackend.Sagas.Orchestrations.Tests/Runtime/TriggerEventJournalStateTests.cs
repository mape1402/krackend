namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

public sealed class TriggerEventJournalStateTests
{
    [Fact]
    public void RejectsPlanReplacementAndCorruptStoredVersion()
    {
        var instance = new OrchestrationInstance { Id = Id.New(), OrchestrationDefinitionKey = "demo", CorrelationId = "c", SagaId = "s", ExecutionKey = "e" };
        instance.Metadata = null!;
        Assert.Null(TriggerEventJournalState.Read(instance));
        var trigger = Id.New(); var stage = Id.New();
        var graph = new TriggerPathGraphArtifact([stage], [], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], []);
        Assert.True(TriggerEventJournalState.Initialize(instance, plan));
        var before = instance.Metadata["TriggerGraph.EventJournal"]!.DeepClone();
        var otherTrigger = Id.New(); var otherStage = Id.New();
        var other = TriggerEventGraph.Expand(new TriggerPathGraphArtifact([otherStage], [], [new(otherTrigger, otherStage)]), otherTrigger, [otherStage], []);
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournalState.Initialize(instance, other));
        Assert.True(JsonNode.DeepEquals(before, instance.Metadata["TriggerGraph.EventJournal"]));
        instance.Metadata["TriggerGraph.EventJournal"] = new JsonObject { ["Version"] = 99 };
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournalState.Read(instance));
    }
}
