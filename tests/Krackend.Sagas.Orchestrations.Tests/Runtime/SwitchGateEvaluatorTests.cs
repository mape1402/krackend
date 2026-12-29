namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Branching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using NSubstitute;

public sealed class SwitchGateEvaluatorTests
{
    [Theory]
    [InlineData(true, false, "first", null)]
    [InlineData(false, true, "second", null)]
    [InlineData(false, false, null, "SwitchNoMatch")]
    [InlineData(true, true, null, "SwitchMultipleMatches")]
    public async Task RequiresExactlyOneMatchingOption(bool first, bool second, string selected, string error)
    {
        var evaluator = Substitute.For<IOrchestrationConditionEvaluator>();
        evaluator.EvaluateAsync(Arg.Is<OrchestrationConditionEvaluationRequest>(request => request.ElementKey == "first"), Arg.Any<CancellationToken>()).Returns(OrchestrationConditionEvaluationResult.Success(first));
        evaluator.EvaluateAsync(Arg.Is<OrchestrationConditionEvaluationRequest>(request => request.ElementKey == "second"), Arg.Any<CancellationToken>()).Returns(OrchestrationConditionEvaluationResult.Success(second));
        var result = await new SwitchGateEvaluator(evaluator).EvaluateAsync(Gate(), new OrchestrationPayloadContext { StageKey = "stage", TaskKey = "switch" });
        Assert.Equal(selected, result.SelectedOption?.Key);
        Assert.Equal(error, result.ErrorCode);
    }

    [Fact]
    public async Task ConditionFailureIsReportedWithoutSelectingAnOption()
    {
        var evaluator = Substitute.For<IOrchestrationConditionEvaluator>();
        evaluator.EvaluateAsync(Arg.Any<OrchestrationConditionEvaluationRequest>(), Arg.Any<CancellationToken>()).Returns(OrchestrationConditionEvaluationResult.Failure("BadCondition", "invalid"));
        var result = await new SwitchGateEvaluator(evaluator).EvaluateAsync(Gate(), new OrchestrationPayloadContext { StageKey = "stage", TaskKey = "switch" });
        Assert.Null(result.SelectedOption);
        Assert.Equal("BadCondition", result.ErrorCode);
    }

    [Fact]
    public void SwitchOptionsMustHaveExplicitGraphConnections()
    {
        var gate = Gate();
        var graph = new TriggerPathGraphArtifact([gate.Id, gate.Options[0].Target, gate.Options[1].Target],
            [new(gate.Id, gate.Options[0].Target)], []);
        var error = Assert.Throws<ArgumentException>(() => gate.ValidateConnections(graph));
        Assert.Contains(gate.Options[1].Id.ToString(), error.Message, StringComparison.Ordinal);
        (gate with { Options = [gate.Options[0]] }).ValidateConnections(graph);
    }

    [Fact]
    public void RequiresContractsAndRejectsExecutionUntilRuntimeSupportsSwitches()
    {
        var gate = Gate();
        Assert.Throws<ArgumentException>(() => (gate with { Options = [gate.Options[0], gate.Options[0]] }).Validate());
        Assert.Throws<ArgumentException>(() => (gate with { Options = [gate.Options[0] with { PayloadSchema = null! }] }).Validate());
        var artifact = new OrchestrationArtifact(Id.New(), Id.New(), "key", "name", "domain", new SemanticVersion(1, 0, 0), new Checksum("checksum"), [], [], []);
        Assert.DoesNotContain("SwitchGates", JsonSerializer.Serialize(artifact));
        Assert.Throws<NotSupportedException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(artifact with { SwitchGates = [gate] }));
    }

    private static SwitchGateArtifact Gate()
    {
        var id = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, id, Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false);
        var condition = new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        return new SwitchGateArtifact(id, "switch", [new(Id.New(), "first", condition, Id.New(), schema), new(Id.New(), "second", condition, Id.New(), schema)]);
    }
}
