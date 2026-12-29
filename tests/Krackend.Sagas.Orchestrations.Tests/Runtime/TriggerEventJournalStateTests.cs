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

    private static (OrchestrationInstance Instance, TriggerEventGraph Plan) CreateJournal()
    {
        var instance = new OrchestrationInstance
        {
            Id = Id.New(), RuntimeOrchestrationArtifactId = Id.New(), OrchestrationVersion = "1.2.3",
            OrchestrationDefinitionKey = "demo", CorrelationId = "c", SagaId = "s", ExecutionKey = "e"
        };
        var trigger = Id.New();
        var stage = Id.New();
        var plan = TriggerEventGraph.Expand(new TriggerPathGraphArtifact([stage], [], [new(trigger, stage)]),
            trigger, [stage], []);
        Assert.True(TriggerEventJournalState.Initialize(instance, plan));
        return (instance, plan);
    }

    [Theory]
    [InlineData("instance")]
    [InlineData("artifact")]
    [InlineData("version")]
    [InlineData("missing-origin")]
    [InlineData("downgrade")]
    public void RestartRejectsOriginDriftBeforeAnyWrite(string change)
    {
        var (instance, plan) = CreateJournal();
        Assert.True(TriggerEventJournalState.Record(instance, "entered", plan.Entry));
        const string key = "TriggerGraph.EventJournal";
        instance.Metadata[key] = JsonNode.Parse(instance.Metadata[key].ToJsonString())!;
        Assert.False(TriggerEventJournalState.Record(instance, "entered", plan.Entry));
        switch (change)
        {
            case "instance": instance.Id = Id.New(); break;
            case "artifact": instance.RuntimeOrchestrationArtifactId = Id.New(); break;
            case "version": instance.OrchestrationVersion = "1.2.4"; break;
            case "missing-origin": instance.Metadata[key].AsObject().Remove("Origin"); break;
            case "downgrade": instance.Metadata[key]["Version"] = 1; break;
        }

        var before = instance.Metadata[key].DeepClone();
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournalState.Read(instance));
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournalState.Initialize(instance, plan));
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournalState.Record(instance, "entered", plan.Entry));
        Assert.True(JsonNode.DeepEquals(before, instance.Metadata[key]));
    }

    [Fact]
    public void ReplayPreservesLegacyFormatWithoutInventingOrigin()
    {
        var (instance, plan) = CreateJournal();
        const string key = "TriggerGraph.EventJournal";
        instance.Metadata[key]["Version"] = 1;
        instance.Metadata[key].AsObject().Remove("Origin");
        Assert.True(TriggerEventJournalState.Record(instance, "entered", plan.Entry));
        Assert.Equal(1, instance.Metadata[key]["Version"]!.GetValue<int>());
        Assert.False(instance.Metadata[key].AsObject().ContainsKey("Origin"));
        Assert.Equal(plan.Entry, Assert.Single(TriggerEventJournalState.Read(instance).Freeze().Events).Port);
    }
}
