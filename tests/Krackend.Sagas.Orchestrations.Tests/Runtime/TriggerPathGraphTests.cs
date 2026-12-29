namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

public sealed class TriggerPathGraphTests
{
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
