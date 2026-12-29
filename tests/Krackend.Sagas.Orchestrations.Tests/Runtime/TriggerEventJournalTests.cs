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
}
