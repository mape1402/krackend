namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

public sealed class NormalizationInputSelectionTests
{
    [Fact]
    public void SelectsTheMatchingFrozenContractNotBindingIdOrInputOrder()
    {
        var first = Snapshot("1.0.0", "hash-v1", "{\"type\":\"object\"}");
        var second = Snapshot("2.0.0", "hash-v2", "{\"type\":\"string\"}");
        var gate = Gate(Input("v2", second, 2), Input("v1", first, 1));
        var incoming = first with { ResolvedAtUtc = first.ResolvedAtUtc.AddMinutes(5) };
        Assert.Equal("v1", gate.SelectInput(incoming).Key);
        Assert.NotEqual(gate.Inputs[0].InputSchema.Id, gate.Inputs[1].InputSchema.Id);
    }

    [Fact]
    public void RejectsUnknownAmbiguousAndCorruptSnapshots()
    {
        var snapshot = Snapshot("1.0.0", "hash-v1", "{\"type\":\"object\"}");
        var gate = Gate(Input("v1", snapshot, 1));
        Assert.Contains("no input", Assert.Throws<InvalidOperationException>(() => gate.SelectInput(snapshot with { ContractVersion = "2.0.0" })).Message);
        Assert.Contains("no input", Assert.Throws<InvalidOperationException>(() => gate.SelectInput(snapshot with { SchemaJson = "{\"type\":\"string\"}" })).Message);
        Assert.Contains("incomplete", Assert.Throws<InvalidOperationException>(() => gate.SelectInput(snapshot with { ContentHash = "" })).Message);
        Assert.Contains("ambiguous", Assert.Throws<InvalidOperationException>(() => Gate(Input("v1", snapshot, 1), Input("duplicate", snapshot, 1)).SelectInput(snapshot)).Message);
        Assert.Contains("stale", Assert.Throws<InvalidOperationException>(() => Gate(Input("v1", snapshot with { ContractVersion = "2.0.0" }, 1)).SelectInput(snapshot)).Message);
        Assert.Contains("stale", Assert.Throws<InvalidOperationException>(() => Gate(Input("v1", snapshot, 1) with { InputSchema = Input("v1", snapshot, 1).InputSchema with { Snapshot = null! } }).SelectInput(snapshot)).Message);
    }

    private static SchemaContractSnapshotArtifact Snapshot(string version, string hash, string json) => new()
    {
        RegistryProviderId = "provider-id", RegistryProviderKey = "registry", ContractId = "contract-id",
        ContractKey = "orders", ContractVersion = version, SchemaFormat = "JSON Schema", SchemaJson = json,
        ContentHash = hash, SourceArtifactId = "source"
    };

    private static NormalizationInputArtifact Input(string key, SchemaContractSnapshotArtifact snapshot, int major)
    {
        var binding = new SchemaBindingArtifact(Id.New(), ElementType.Task, Id.New(), Id.New(), "orders",
            new SemanticVersion(major, 0, 0), Id.New(), false) { RegistryProviderKey = "registry", Snapshot = snapshot };
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        return new NormalizationInputArtifact(key, binding, mapping);
    }

    private static NormalizationGateArtifact Gate(params NormalizationInputArtifact[] inputs) =>
        new(Id.New(), "normalize", inputs[0].InputSchema, inputs);
}
