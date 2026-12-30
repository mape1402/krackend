namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Microsoft.Extensions.DependencyInjection;

public sealed class ButterMorphNormalizationGateExecutorTests
{
    [Fact]
    public async Task ValidatesInputMapsAndValidatesCanonicalOutputWithoutChangingRawPayload()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IOrchestrationNormalizationGateExecutor>();
        var gate = Gate();
        var raw = JsonNode.Parse("""{"Name":"Ada"}""")!;
        var result = await executor.ExecuteAsync(new NormalizationGateExecutionRequest
        {
            Gate = gate, IncomingContract = gate.Inputs[0].InputSchema.Snapshot, InputPayload = raw
        });
        Assert.True(result.Succeeded, $"{result.ErrorCode}: {result.ErrorMessage}");
        Assert.Equal("Ada", result.OutputPayload!["Label"]!.GetValue<string>());
        Assert.Equal("Ada", raw["Name"]!.GetValue<string>());
        Assert.Null(raw["Label"]);
        Assert.Equal(gate.CanonicalOutput.Snapshot.ContentHash, result.OutputContract.ContentHash);
    }

    [Fact]
    public async Task UnknownContractAndInvalidPayloadsFailAtTheirOwnPhase()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IOrchestrationNormalizationGateExecutor>();
        var gate = Gate();
        var snapshot = gate.Inputs[0].InputSchema.Snapshot;
        var unknown = await executor.ExecuteAsync(new NormalizationGateExecutionRequest
            { Gate = gate, IncomingContract = snapshot with { ContractVersion = "2.0.0" }, InputPayload = JsonNode.Parse("""{"Name":"Ada"}""") });
        var invalidInput = await executor.ExecuteAsync(new NormalizationGateExecutionRequest
            { Gate = gate, IncomingContract = snapshot, InputPayload = JsonNode.Parse("{}") });
        var invalidOutputGate = gate with { CanonicalOutput = Binding("output", """{"type":"object","properties":{"Missing":{"type":"string"}},"required":["Missing"]}""") };
        var invalidOutput = await executor.ExecuteAsync(new NormalizationGateExecutionRequest
            { Gate = invalidOutputGate, IncomingContract = snapshot, InputPayload = JsonNode.Parse("""{"Name":"Ada"}""") });
        Assert.Equal("NormalizationInputNotResolved", unknown.ErrorCode);
        Assert.Equal("GateInputSchemaValidationFailed", invalidInput.ErrorCode);
        Assert.Equal("GateOutputSchemaValidationFailed", invalidOutput.ErrorCode);
        Assert.False(unknown.Succeeded || invalidInput.Succeeded || invalidOutput.Succeeded);
    }

    [Fact]
    public async Task MissingOutputIdentityAndShadowedInputAliasFailClosed()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IOrchestrationNormalizationGateExecutor>();
        var gate = Gate();
        var request = new NormalizationGateExecutionRequest
            { Gate = gate, IncomingContract = gate.Inputs[0].InputSchema.Snapshot, InputPayload = JsonNode.Parse("""{"Name":"Ada"}""") };
        var missing = await executor.ExecuteAsync(request with { Gate = gate with { CanonicalOutput = gate.CanonicalOutput with { Snapshot = null! } } });
        var stale = await executor.ExecuteAsync(request with { Gate = gate with
        {
            CanonicalOutput = gate.CanonicalOutput with { Snapshot = gate.CanonicalOutput.Snapshot with { ContractVersion = "2.0.0" } }
        } });
        var shadowed = await executor.ExecuteAsync(request with
        {
            Context = new OrchestrationPayloadContext { StageKey = "stage", TaskKey = "task", MetadataPayload = JsonNode.Parse("""{"input":{"value":1}}""")! }
        });
        Assert.Equal("NormalizationOutputContractMissing", missing.ErrorCode);
        Assert.Equal("GateOutputSchemaNotConfigured", stale.ErrorCode);
        Assert.Equal("NormalizationInputAliasConflict", shadowed.ErrorCode);
    }

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddKrackendOrchestrationsRuntimeButterMorph();
        return services.BuildServiceProvider();
    }

    private static NormalizationGateArtifact Gate()
    {
        var input = Binding("input", """{"type":"object","properties":{"Name":{"type":"string"}},"required":["Name"]}""");
        var output = Binding("output", """{"type":"object","properties":{"Label":{"type":"string"}},"required":["Label"]}""");
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "target { Label: $input.Name }" }) { IsEnabled = true };
        return new NormalizationGateArtifact(Id.New(), "normalize", output, [new NormalizationInputArtifact("v1", input, mapping)]);
    }

    private static SchemaBindingArtifact Binding(string key, string json) => new(
        Id.New(), ElementType.Task, Id.New(), Id.New(), key, new SemanticVersion(1, 0, 0), Id.New(), false)
    {
        RegistryProviderKey = "registry",
        Snapshot = new SchemaContractSnapshotArtifact
        {
            RegistryProviderId = "provider", RegistryProviderKey = "registry", ContractId = key,
            ContractKey = key, ContractVersion = "1.0.0", SchemaFormat = "JsonSchema", SchemaJson = json, ContentHash = key + "-hash"
        }
    };
}
