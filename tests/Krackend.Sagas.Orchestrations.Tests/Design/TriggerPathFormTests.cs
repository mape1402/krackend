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
}
