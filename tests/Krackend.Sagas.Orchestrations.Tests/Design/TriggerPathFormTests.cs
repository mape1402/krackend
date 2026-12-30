namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions;

public sealed class TriggerPathFormTests
{
    [Theory]
    [InlineData("AllActive")]
    [InlineData("Exclusive")]
    public void SavingAgainRetainsCanonicalBindingAndOutcome(string mode)
    {
        var left = Id.New();
        var right = Id.New();
        var target = Id.New();
        var graph = new TriggerPathGraphArtifact([left, right, target], [new(left, target), new(right, target)], []);
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Stage, left, Id.New(), "order",
            new SemanticVersion(1, 0, 0), Id.New(), true);
        var suffix = mode == "AllActive" ? $",{right}" : "";
        string Row(Id id) => $"{target},StageEntered,{mode},{id}{suffix}";
        var first = TriggerPathForm.Apply(graph, null!, [schema], $"{target},Success", Row(schema.Id));
        var binding = Assert.Single(first.Joins).CanonicalPayload;
        Assert.NotEqual(schema.Id, binding.Id);
        Assert.Equal(schema.ContractId, binding.ContractId);
        Assert.Equal(target, binding.ElementId);
        var next = TriggerPathForm.Apply(graph, first, TriggerPathForm.Bindings(first, [], []),
            $"{target},Success", Row(binding.Id));
        Assert.Equal(binding, Assert.Single(next.Joins).CanonicalPayload);
        Assert.Equal(TriggerPathTerminalOutcome.Success, Assert.Single(next.Terminals).Outcome);
        Assert.Equal(new[] { left, right }, next.Joins.Single().Sources);
        Assert.Throws<ArgumentException>(() => TriggerPathForm.Apply(graph, first, [binding], "", Row(Id.New())));
        Assert.Throws<ArgumentException>(() => TriggerPathForm.Apply(graph, first, [binding], $"{left},Failure", Row(binding.Id)));
        Assert.Throws<ArgumentException>(() => TriggerPathForm.Apply(graph, first, [binding], "",
            $"{target},StageEntered,AllActive,{binding.Id},{target}"));
    }

    [Fact]
    public void CommandPathsShareConvergenceWithoutCreatingAnEventBinding()
    {
        var trigger = Id.New();
        var command = Id.New();
        var left = Id.New();
        var right = Id.New();
        var target = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Stage, target, Id.New(), "order",
            new SemanticVersion(1, 0, 0), Id.New(), true);
        var graph = new TriggerPathGraphArtifact([left, right, target], [new(left, target), new(right, target)],
            [new(trigger, left)]);
        var original = graph with
        {
            CallableEntries = [new(command, right, schema, schema, [Id.New()])],
            Calls = [new(right, Id.New(), Id.New(), new SemanticVersion(2, 0, 0), "pin", Id.New())]
        };
        var saved = TriggerPathForm.Apply(graph, original, [schema], $"{target},Success",
            $"{target},StageEntered,Exclusive,{schema.Id}");
        Assert.Equal(original.Calls, saved.Calls);
        Assert.Equal(original.CallableEntries, saved.CallableEntries);
        var paths = TriggerPathSummary.Build(saved);
        Assert.Equal(2, paths.Count);
        Assert.All(paths, path => Assert.Equal(target, Assert.Single(path.SharedNodes)));
        Assert.Equal(right, paths.Single(p => p.Trigger == command).Entry);
        Assert.Equal(trigger, Assert.Single(saved.Entries).Trigger);
    }
}
