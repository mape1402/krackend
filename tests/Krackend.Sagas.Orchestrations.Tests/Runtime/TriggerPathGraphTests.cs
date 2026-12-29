namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json;

public sealed class TriggerPathGraphTests
{
    [Fact]
    public void TerminalDeclarationsRoundTripAndValidateEveryLeaf()
    {
        var trigger = Id.New(); var root = Id.New(); var left = Id.New(); var right = Id.New();
        var graph = new TriggerPathGraphArtifact([root, left, right],
            [new(root, left), new(root, right)], [new(trigger, root)])
        {
            Terminals = [new(left, TriggerPathTerminalOutcome.Success), new(right, TriggerPathTerminalOutcome.Failure)]
        };
        var json = JsonSerializer.Serialize(graph, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var restored = JsonSerializer.Deserialize<TriggerPathGraphArtifact>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        restored.ValidateAuthoredLeaves();
        Assert.Equal(TriggerPathTerminalOutcome.Failure, restored.Terminals.Single(x => x.Node == right).Outcome);
        Assert.Throws<ArgumentException>(() => (graph with { Terminals = [new(left, TriggerPathTerminalOutcome.Success)] }).ValidateAuthoredLeaves());
        Assert.Throws<ArgumentException>(() => (graph with { Terminals = [new(root, TriggerPathTerminalOutcome.Success), new(left, TriggerPathTerminalOutcome.Success), new(right, TriggerPathTerminalOutcome.Failure)] }).ValidateAuthoredLeaves());
        Assert.Throws<ArgumentException>(() => (graph with { Terminals = [new(left, TriggerPathTerminalOutcome.Success), new(left, TriggerPathTerminalOutcome.Failure)] }).ValidateAuthoredLeaves());
        Assert.Throws<ArgumentException>(() => (graph with { Terminals = [new(left, default), new(right, TriggerPathTerminalOutcome.Failure)] }).ValidateAuthoredLeaves());
        Assert.Throws<ArgumentException>(() => (graph with { Terminals = [new(left, (TriggerPathTerminalOutcome)42), new(right, TriggerPathTerminalOutcome.Failure)] }).ValidateAuthoredLeaves());
    }

    [Fact]
    public void ReadyNodesRespectConvergenceAndIgnoreOtherTriggerPath()
    {
        var triggerA = Id.New(); var triggerB = Id.New();
        var first = Id.New(); var other = Id.New(); var join = Id.New(); var last = Id.New();
        var graph = new TriggerPathGraph([first, other, join, last],
            [(first, join), (other, join), (join, last)], [(triggerA, first), (triggerB, other)]);
        Assert.True(graph.ReadyFrom(triggerA, []).SetEquals([first]));
        Assert.True(graph.ReadyFrom(triggerA, [first]).SetEquals([join]));
        Assert.True(graph.ReadyFrom(triggerB, [other, join]).SetEquals([last]));
        Assert.Empty(graph.ReadyFrom(triggerA, [first, join, last]));
        Assert.Throws<ArgumentException>(() => graph.ReadyFrom(triggerA, [other]));
    }

    [Fact]
    public void ReadyJoinWaitsForAllReachablePredecessors()
    {
        var trigger = Id.New(); var root = Id.New(); var left = Id.New(); var right = Id.New(); var join = Id.New();
        var graph = new TriggerPathGraph([root, left, right, join],
            [(root, left), (root, right), (left, join), (right, join)], [(trigger, root)]);
        Assert.True(graph.ReadyFrom(trigger, [root]).SetEquals([left, right]));
        Assert.True(graph.ReadyFrom(trigger, [root, left]).SetEquals([right]));
        Assert.True(graph.ReadyFrom(trigger, [root, left, right]).SetEquals([join]));
        Assert.Throws<ArgumentException>(() => graph.ReadyFrom(trigger, [root, join]));
    }

    [Fact]
    public void SerializableArtifactCanRecreateTriggerGraph()
    {
        var trigger = Id.New();
        var first = Id.New();
        var second = Id.New();
        var artifact = new TriggerPathGraphArtifact([first, second],
            [new(first, second)], [new(trigger, first)]);
        var json = JsonSerializer.Serialize(artifact, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var restored = JsonSerializer.Deserialize<TriggerPathGraphArtifact>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.True(restored.ToGraph().ReachableFrom(trigger).SetEquals([first, second]));
    }

    [Fact]
    public void TriggerPathsReachTheirOwnNodesAndSharedConvergence()
    {
        var firstTrigger = Id.New();
        var secondTrigger = Id.New();
        var firstStage = Id.New();
        var secondTask = Id.New();
        var shared = Id.New();
        var graph = new TriggerPathGraph(
            [firstStage, secondTask, shared],
            [(firstStage, shared), (secondTask, shared)],
            [(firstTrigger, firstStage), (secondTrigger, secondTask)]);

        Assert.True(graph.ReachableFrom(firstTrigger).SetEquals([firstStage, shared]));
        Assert.True(graph.ReachableFrom(secondTrigger).SetEquals([secondTask, shared]));
        Assert.Throws<ArgumentException>(() => graph.ReachableFrom(Id.New()));
    }

    [Fact]
    public void InvalidReferencesDuplicatesAndCyclesAreRejected()
    {
        var trigger = Id.New();
        var first = Id.New();
        var second = Id.New();
        Assert.Throws<ArgumentException>(() => new TriggerPathGraph([first, first], [], []));
        Assert.Throws<ArgumentException>(() => new TriggerPathGraph([first], [(first, second)], []));
        Assert.Throws<ArgumentException>(() => new TriggerPathGraph([first], [], [(trigger, second)]));
        Assert.Throws<ArgumentException>(() => new TriggerPathGraph([first], [], [(trigger, first), (trigger, first)]));
        Assert.Throws<ArgumentException>(() => new TriggerPathGraph([first, second], [(first, second), (second, first)], []));
    }
}
