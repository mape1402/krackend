namespace Krackend.Sagas.Orchestrations.Runtime.ButterMorph;

using System.Text.Json.Nodes;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using global::ButterMorph.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

/// <summary>Runs the validation and mapping portion of a normalization gate.</summary>
public sealed class ButterMorphNormalizationGateExecutor(
    IOrchestrationSchemaSnapshotValidator schemaValidator,
    IButterMorphEngine engine,
    IDslParser parser,
    IButterMorphSourceGraphBuilder sources,
    IButterMorphDiagnosticMetadataMapper diagnostics) : IOrchestrationNormalizationGateExecutor
{
    /// <inheritdoc />
    public async Task<NormalizationGateExecutionResult> ExecuteAsync(NormalizationGateExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Gate is null) return Failure("NormalizationInputNotResolved", "The normalization gate is missing.");
        NormalizationInputArtifact input;
        try { input = request.Gate.SelectInput(request.IncomingContract); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return Failure("NormalizationInputNotResolved", error.Message);
        }

        var outputContract = request.Gate.CanonicalOutput?.Snapshot;
        if (outputContract is null || string.IsNullOrWhiteSpace(outputContract.ContentHash) ||
            string.IsNullOrWhiteSpace(outputContract.ContractVersion) ||
            (string.IsNullOrWhiteSpace(outputContract.RegistryProviderId) && string.IsNullOrWhiteSpace(outputContract.RegistryProviderKey)) ||
            (string.IsNullOrWhiteSpace(outputContract.ContractId) && string.IsNullOrWhiteSpace(outputContract.ContractKey)))
            return Failure("NormalizationOutputContractMissing", "The canonical output has no complete frozen contract identity.", input.Key);

        var validatedInput = await schemaValidator.ValidateAsync(input.InputSchema, request.InputPayload?.DeepClone(), "GateInput", cancellationToken);
        if (!validatedInput.Succeeded) return Failure(validatedInput.ErrorCode, validatedInput.ErrorMessage, input.Key, validatedInput.Diagnostics);
        if (input.Mapping.Configuration is not DslTransformationConfigurationArtifact configuration || string.IsNullOrWhiteSpace(configuration.Dsl))
            return Failure("NormalizationMappingNotConfigured", "The selected normalization input has no executable mapping.", input.Key);

        JsonNode output;
        try
        {
            var available = request.Context is null
                ? new Dictionary<string, IStructureGraph>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, IStructureGraph>(sources.Build(request.Context), StringComparer.OrdinalIgnoreCase);
            if (available.ContainsKey("input"))
                return Failure("NormalizationInputAliasConflict", "The input alias is already used by another source.", input.Key);
            available["input"] = new JsonReader().Read(new StructureInput { Format = "json", Content = request.InputPayload?.ToJsonString() ?? "null" });
            var mapped = engine.Transform(new TransformationRequest
            {
                Sources = available,
                Definition = parser.Parse(new DslDefinition { Content = configuration.Dsl })
            });
            if (!mapped.Succeeded || mapped.ResultGraph is null)
                return Failure("NormalizationMappingFailed", "The selected normalization mapping failed or produced no graph.", input.Key, diagnostics.Map(mapped.Diagnostics));
            var result = new JsonWriter().Write(mapped.ResultGraph);
            if (string.IsNullOrWhiteSpace(result?.Content))
                return Failure("NormalizationMappingFailed", "The selected normalization mapping produced no payload.", input.Key);
            output = JsonNode.Parse(result.Content);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Failure("NormalizationMappingFailed", error.Message, input.Key, diagnostics.Map(error));
        }

        var validatedOutput = await schemaValidator.ValidateAsync(request.Gate.CanonicalOutput, output?.DeepClone(), "GateOutput", cancellationToken);
        if (!validatedOutput.Succeeded) return Failure(validatedOutput.ErrorCode, validatedOutput.ErrorMessage, input.Key, validatedOutput.Diagnostics);
        return new NormalizationGateExecutionResult { Succeeded = true, InputKey = input.Key, OutputPayload = output, OutputContract = outputContract };
    }

    private static NormalizationGateExecutionResult Failure(string code, string message, string key = null,
        IReadOnlyDictionary<string, JsonNode> detail = null) => new()
        { ErrorCode = code, ErrorMessage = message, InputKey = key, Diagnostics = detail ?? new Dictionary<string, JsonNode>() };
}
