namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json;

public sealed class TriggerEventGraphTests
{
    private static TriggerEventPort Port(Id id, TriggerEventPortKind kind) => new(id, kind);

    [Fact]
    public void StageEntersBeforeItsTaskAndCompletesOnlyAfterSelectedChild()
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New(); var next = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task, next],
            [new(stage, task), new(stage, next)], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage, next], [(task, stage)]);
        var entered = Port(stage, TriggerEventPortKind.StageEntered);
        var started = Port(task, TriggerEventPortKind.TaskStarted);
        var done = Port(task, TriggerEventPortKind.TaskCompleted);
        var completed = Port(stage, TriggerEventPortKind.StageCompleted);
        var nextEntry = Port(next, TriggerEventPortKind.StageEntered);
        Assert.True(plan.ReadyAfter([]).SetEquals([entered]));
        Assert.True(plan.ReadyAfter([entered]).SetEquals([started]));
        Assert.True(plan.ReadyAfter([entered, started]).SetEquals([done]));
        Assert.True(plan.ReadyAfter([entered, started, done]).SetEquals([completed]));
        Assert.True(plan.ReadyAfter([entered, started, done, completed]).SetEquals([nextEntry]));
        Assert.Throws<ArgumentException>(() => plan.ReadyAfter([entered, completed]));
    }

    [Fact]
    public void TriggerSpecificSelectionDoesNotWaitForAnotherTriggersTask()
    {
        var t1 = Id.New(); var t2 = Id.New(); var a = Id.New(); var b = Id.New();
        var stage = Id.New(); var first = Id.New(); var other = Id.New();
        var graph = new TriggerPathGraphArtifact([a, b, first, other],
            [new(a, first), new(b, other)], [new(t1, a), new(t2, b)]);
        var plan = TriggerEventGraph.Expand(graph, t1, [a, b, stage], [(first, stage), (other, stage)]);
        Assert.DoesNotContain(plan.Dependencies, edge => edge.From.Element == other || edge.To.Element == other);
        Assert.DoesNotContain(plan.Dependencies, edge => edge.From.Element == b || edge.To.Element == b);
        Assert.Equal(Port(a, TriggerEventPortKind.StageEntered), plan.Entry);
    }

    [Fact]
    public void TaskRootActivatesItsOwnerAndDoesNotGuessPastAnEntryPrerequisite()
    {
        var trigger = Id.New(); var owner = Id.New(); var task = Id.New(); var upstream = Id.New();
        var graph = new TriggerPathGraphArtifact([task], [], [new(trigger, task)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [owner], [(task, owner)]);
        Assert.Equal(Port(owner, TriggerEventPortKind.StageEntered), plan.Entry);
        Assert.True(plan.ReadyAfter([]).SetEquals([plan.Entry]));
        var anotherPath = new TriggerPathGraphArtifact([upstream, owner, task], [new(upstream, owner)], [new(trigger, task)]);
        Assert.Equal(Port(owner, TriggerEventPortKind.StageEntered),
            TriggerEventGraph.Expand(anotherPath, trigger, [upstream, owner], [(task, owner)]).Entry);
        var invalid = new TriggerPathGraphArtifact([upstream, owner, task], [new(task, owner)], [new(trigger, task)]);
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Expand(invalid, trigger, [upstream, owner], [(task, owner)]));
    }

    [Fact]
    public void TasksInOneScopeExecuteInOrderWithoutReenteringTheirStage()
    {
        var trigger = Id.New(); var stage = Id.New(); var first = Id.New(); var second = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, first, second],
            [new(stage, first), new(first, second)], [new(trigger, stage)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], [(first, stage), (second, stage)]);
        var entered = Port(stage, TriggerEventPortKind.StageEntered);
        var firstStarted = Port(first, TriggerEventPortKind.TaskStarted);
        var firstCompleted = Port(first, TriggerEventPortKind.TaskCompleted);
        var secondStarted = Port(second, TriggerEventPortKind.TaskStarted);
        Assert.True(plan.ReadyAfter([entered, firstStarted, firstCompleted]).SetEquals([secondStarted]));
        Assert.DoesNotContain(plan.Dependencies, edge => edge.From == firstCompleted && edge.To == entered);
    }

    [Fact]
    public void FrozenPlanRoundTripsAndRejectsCorruptOrUnreachableEvents()
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task], [new(stage, task)], [new(trigger, stage)]);
        var original = TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)]);
        var json = JsonSerializer.Serialize(original.Freeze());
        var artifact = JsonSerializer.Deserialize<TriggerEventPlanArtifact>(json)!;
        var restored = TriggerEventGraph.Restore(artifact);
        Assert.Equal(trigger, restored.Trigger);
        Assert.Equal(original.Entry, restored.Entry);
        Assert.Equal(original.Freeze().Dependencies.ToArray(), restored.Freeze().Dependencies.ToArray());
        var orphan = Port(Id.New(), TriggerEventPortKind.TaskStarted);
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Restore(artifact with { Ports = [.. artifact.Ports, orphan] }));
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Restore(artifact with { Dependencies = [.. artifact.Dependencies, artifact.Dependencies[0]] }));
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Restore(artifact with { Ports = artifact.Ports.Where(port => port.Kind != TriggerEventPortKind.TaskCompleted).ToArray() }));
    }

    [Fact]
    public void NormalizationGateCompletesBeforeItsSuccessorAndSupportsTriggerEntry()
    {
        var trigger = Id.New(); var gate = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([gate, stage, task],
            [new(gate, stage), new(stage, task)], [new(trigger, gate)]);
        var plan = TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)], [gate]);
        var started = Port(gate, TriggerEventPortKind.GateStarted);
        var completed = Port(gate, TriggerEventPortKind.GateCompleted);
        var entered = Port(stage, TriggerEventPortKind.StageEntered);
        Assert.True(plan.ReadyAfter([]).SetEquals([started]));
        Assert.True(plan.ReadyAfter([started]).SetEquals([completed]));
        Assert.True(plan.ReadyAfter([started, completed]).SetEquals([entered]));
        var restored = TriggerEventGraph.Restore(plan.Freeze());
        Assert.Equal(started, restored.Entry);
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)], [stage, gate]));
    }

    [Fact]
    public void ExpandedContainmentCycleAndUnknownNodesAreRejected()
    {
        var trigger = Id.New(); var stage = Id.New(); var task = Id.New();
        var graph = new TriggerPathGraphArtifact([stage, task], [new(task, stage)], [new(trigger, task)]);
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Expand(graph, trigger, [stage], [(task, stage)]));
        var unknown = new TriggerPathGraphArtifact([stage, task], [new(stage, task)], [new(trigger, stage)]);
        Assert.Throws<NotSupportedException>(() => TriggerEventGraph.Expand(unknown, trigger, [stage], []));
        Assert.Throws<ArgumentException>(() => TriggerEventGraph.Expand(unknown, trigger, [stage], [(task, Id.New())]));
    }

    [Fact]
    public void EveryAlternativeNeedsAnExplicitOutcomeEvenWhenAnotherPathTerminates()
    {
        var entry = Id.New();
        var left = Id.New();
        var right = Id.New();
        var graph = new TriggerPathGraphArtifact([entry, left, right],
            [new(entry, left), new(entry, right)], [new(Id.New(), entry)])
        {
            Terminals = [new(left, TriggerPathTerminalOutcome.Success)]
        };
        var error = Assert.Throws<ArgumentException>(() => graph.ValidateAuthoredLeaves());
        Assert.Contains(right.ToString(), error.Message, StringComparison.Ordinal);
        (graph with { Terminals = [new(left, TriggerPathTerminalOutcome.Success),
            new(right, TriggerPathTerminalOutcome.Failure)] }).ValidateAuthoredLeaves();
    }
}
