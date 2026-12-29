namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using global::ButterMorph.Json.Schema;
using global::ButterMorph.SchemaDesign;
using global::ButterMorph.Validation;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using Microsoft.Extensions.DependencyInjection;

public sealed class ButterMorphSchemaSnapshotValidatorTests
{
    [Fact]
    public void RuntimeRegistrationResolvesSchemaSnapshotValidator()
    {
        var services = new ServiceCollection();
        services.AddKrackendOrchestrationsRuntimeButterMorph();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.IsType<ButterMorphSchemaSnapshotValidator>(scope.ServiceProvider.GetRequiredService<IOrchestrationSchemaSnapshotValidator>());
    }

    [Fact]
    public async Task ValidatesFrozenSchemaWithoutValidationDsl()
    {
        const string schema = """{"type":"object","properties":{"name":{"type":"string","minLength":3}},"required":["name"]}""";
        var binding = Binding(schema);
        var validator = Validator();
        var valid = await validator.ValidateAsync(binding, JsonNode.Parse("""{"name":"Ada"}"""), "Input");
        var missing = await validator.ValidateAsync(binding, JsonNode.Parse("{}"), "Input");
        var shortName = await validator.ValidateAsync(binding, JsonNode.Parse("""{"name":"Al"}"""), "Input");
        var wrongType = await validator.ValidateAsync(binding, JsonNode.Parse("""{"name":123}"""), "Input");
        Assert.True(valid.Succeeded);
        Assert.False(missing.Succeeded);
        Assert.False(shortName.Succeeded);
        Assert.False(wrongType.Succeeded);
        Assert.Equal("InputSchemaValidationFailed", missing.ErrorCode);
    }

    [Fact]
    public async Task MissingUnsupportedAndMalformedSnapshotsFailClosed()
    {
        var validator = Validator();
        var missing = await validator.ValidateAsync(Binding("{}") with { Snapshot = null! }, JsonNode.Parse("{}"), "Input");
        var unknown = await validator.ValidateAsync(Binding("""{"type":"object","oneOf":[]}"""), JsonNode.Parse("{}"), "Input");
        var malformed = await validator.ValidateAsync(Binding("""{"type":"object","required":"name"}"""), JsonNode.Parse("{}"), "Input");
        var reference = await validator.ValidateAsync(Binding("""{"type":"object","$ref":"#/definitions/A"}"""), JsonNode.Parse("{}"), "Input");
        var numericOverflow = await validator.ValidateAsync(Binding("""{"type":"number","maximum":7}"""), JsonNode.Parse("1e100"), "Input");
        var fractionalBound = await validator.ValidateAsync(Binding("""{"type":"number","maximum":7.5}"""), JsonNode.Parse("7"), "Input");
        Assert.Equal("InputSchemaNotConfigured", missing.ErrorCode);
        Assert.Equal("InputSchemaUnsupported", unknown.ErrorCode);
        Assert.Equal("InputSchemaUnsupported", malformed.ErrorCode);
        Assert.Equal("InputSchemaUnsupported", reference.ErrorCode);
        Assert.Equal("InputSchemaUnsupported", fractionalBound.ErrorCode);
        Assert.False(missing.Succeeded || unknown.Succeeded || malformed.Succeeded || reference.Succeeded || numericOverflow.Succeeded || fractionalBound.Succeeded);
    }

    [Theory]
    [InlineData("""{"type":"array","items":{"type":"integer"},"minItems":2}""", "[1,2]", "[1]")]
    [InlineData("""{"type":"number","minimum":3,"maximum":7}""", "5", "2")]
    [InlineData("""{"type":"boolean"}""", "true", "\"true\"")]
    [InlineData("""{"type":"integer"}""", "1", "1.5")]
    public async Task SupportedCollectionAndNumericConstraintsUseTheInstalledValidator(string schema, string good, string bad)
    {
        var validator = Validator();
        Assert.True((await validator.ValidateAsync(Binding(schema), JsonNode.Parse(good), "Output")).Succeeded);
        Assert.False((await validator.ValidateAsync(Binding(schema), JsonNode.Parse(bad), "Output")).Succeeded);
    }

    [Fact]
    public async Task UnicodeLengthMustNotTreatOneSupplementaryCharacterAsTwo()
    {
        var validator = Validator();
        var result = await validator.ValidateAsync(Binding("""{"type":"string","minLength":2}"""), JsonNode.Parse("\"😀\""), "Input");
        var maximum = await validator.ValidateAsync(Binding("""{"type":"string","maxLength":1}"""), JsonNode.Parse("\"😀\""), "Input");
        var nested = await validator.ValidateAsync(Binding("""{"type":"object","properties":{"name":{"type":"string","minLength":2}},"required":["name"]}"""), JsonNode.Parse("""{"name":"😀"}"""), "Input");
        Assert.False(result.Succeeded);
        Assert.True(maximum.Succeeded);
        Assert.False(nested.Succeeded);
    }

    [Fact]
    public async Task ValidatesButterMorphPayloadDefinitionsUsingFrozenSnapshot()
    {
        const string schema = """{"key":"payload","name":"Payload","version":"1.0.0","type":"object","properties":{"Name":{"type":"string","required":true}}}""";
        var binding = Binding(schema);
        binding = binding with { Snapshot = binding.Snapshot with { SchemaFormat = "ButterMorph" } };
        var validator = Validator();
        var valid = await validator.ValidateAsync(binding, JsonNode.Parse("""{"Name":"Ada"}"""), "Input");
        var missing = await validator.ValidateAsync(binding, JsonNode.Parse("{}"), "Input");
        Assert.True(valid.Succeeded, $"{valid.ErrorCode}: {valid.ErrorMessage}");
        Assert.False(missing.Succeeded);
        Assert.Equal("InputSchemaValidationFailed", missing.ErrorCode);
        var unsupported = binding with { Snapshot = binding.Snapshot with { SchemaJson = schema.Replace("\"type\":\"string\",\"required\":true", "\"type\":\"string\",\"required\":true,\"pattern\":\"x\"") } };
        var unsupportedResult = await validator.ValidateAsync(unsupported, JsonNode.Parse("""{"Name":"x"}"""), "Input");
        Assert.Equal("InputSchemaUnsupported", unsupportedResult.ErrorCode);
    }

    [Fact]
    public async Task ButterMorphFormatCanCarryAStandardJsonSchema()
    {
        var binding = Binding("""{"type":"object","properties":{"Name":{"type":"string"}},"required":["Name"]}""");
        binding = binding with { Snapshot = binding.Snapshot with { SchemaFormat = "ButterMorph" } };
        var result = await Validator().ValidateAsync(binding, JsonNode.Parse("{}"), "Input");
        Assert.Equal("InputSchemaValidationFailed", result.ErrorCode);
    }

    private static ButterMorphSchemaSnapshotValidator Validator() =>
        new(new JsonSchemaImporter(), new SchemaValidator(), new ButterMorphDiagnosticMetadataMapper(),
            new PayloadSchemaDefinitionHydrator(), new PayloadSchemaBuilder());

    private static SchemaBindingArtifact Binding(string schema) => new(
        Id.New(), ElementType.Task, Id.New(), Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false)
    {
        Snapshot = new SchemaContractSnapshotArtifact { SchemaFormat = "JsonSchema", SchemaJson = schema, ContentHash = "snapshot-hash" }
    };
}
