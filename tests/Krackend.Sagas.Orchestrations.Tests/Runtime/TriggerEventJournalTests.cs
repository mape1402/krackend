namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

public sealed class TriggerEventJournalTests
{
    [Fact]
    public void RestartPreservesEventOrderReadinessAndIdempotentDelivery()
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task], [new(stage, task)], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)]);
        var entered = new TriggerEventPort(stage, TriggerEventPortKind.StageEntered);
        var started = new TriggerEventPort(task, TriggerEventPortKind.TaskStarted);
        var journal = TriggerEventJournal.Start(plan).Append("stage-entered", entered);
        Assert.Same(journal, journal.Append("stage-entered", entered));
        var snapshot = JsonSerializer.Deserialize<TriggerEventJournalArtifact>(JsonSerializer.Serialize(journal.Freeze()))!;
        var restored = TriggerEventJournal.Restore(snapshot);
        Assert.True(restored.Ready().SetEquals([started]));
        var next = restored.Append("task-started", started).Freeze();
        Assert.Equal([1L, 2L], next.Events.Select(receipt => receipt.Sequence).ToArray());
        Assert.Throws<InvalidOperationException>(() => restored.Append("stage-entered", started));
        Assert.Throws<InvalidOperationException>(() => restored.Append("another-id", entered));
    }

    [Fact]
    public void RejectsOutOfOrderEventsAndTamperedReceipts()
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task], [new(stage, task)], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)]);
        var entered = new TriggerEventPort(stage, TriggerEventPortKind.StageEntered);
        var done = new TriggerEventPort(task, TriggerEventPortKind.TaskCompleted);
        var journal = TriggerEventJournal.Start(plan);
        Assert.Throws<InvalidOperationException>(() => journal.Append("task-done", done));
        Assert.Throws<ArgumentException>(() => journal.Append(" ", entered));
        var valid = journal.Append("stage-entered", entered).Freeze();
        Assert.Throws<ArgumentException>(() => TriggerEventJournal.Restore(valid with { Events = [new(2, "stage-entered", entered)] }));
        Assert.Throws<ArgumentException>(() => TriggerEventJournal.Restore(valid with { Events = [new(1, "stage-entered", entered), new(2, "stage-entered", entered)] }));
    }

    [Theory]
    [InlineData("reused-id")]
    [InlineData("repeated-port")]
    [InlineData("out-of-order")]
    [InlineData("foreign-port")]
    public void RestoreChecksEveryPrefixOfTheJournal(string fault)
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task], [new(stage, task)], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)]);
        var entered = new TriggerEventPort(stage, TriggerEventPortKind.StageEntered);
        var started = new TriggerEventPort(task, TriggerEventPortKind.TaskStarted);
        TriggerEventReceipt[] events = fault switch
        {
            "reused-id" => [new(1, "a", entered), new(2, "a", started)],
            "repeated-port" => [new(1, "a", entered), new(2, "b", entered)],
            "out-of-order" => [new(1, "a", started), new(2, "b", entered)],
            _ => [new(1, "a", new(Id.New(), TriggerEventPortKind.StageEntered))]
        };
        Assert.Throws<InvalidOperationException>(() => TriggerEventJournal.Restore(new(plan.Freeze(), events)));
    }

    [Fact]
    public void RestoreLongSerialHistoryWithoutRecursiveTraversal()
    {
        var ports = Enumerable.Range(0, 5000).Select(_ => Id.New()).SelectMany(id => new[]
        {
            new TriggerEventPort(id, TriggerEventPortKind.StageEntered),
            new TriggerEventPort(id, TriggerEventPortKind.StageCompleted)
        }).ToArray();
        var edges = ports.Zip(ports.Skip(1), (fromPort, toPort) => new TriggerEventDependency(fromPort, toPort)).ToArray();
        var plan = new TriggerEventPlanArtifact(Id.New(), ports[0], ports, edges);
        var receipts = ports.SkipLast(1).Select((port, index) => new TriggerEventReceipt(index + 1, $"event-{index}", port)).ToArray();
        var restored = TriggerEventJournal.Restore(new(plan, receipts));
        Assert.Equal(ports[^1], Assert.Single(restored.Ready()));
    }
}
