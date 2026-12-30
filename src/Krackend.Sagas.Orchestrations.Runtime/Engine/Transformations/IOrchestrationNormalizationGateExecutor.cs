namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;

/// <summary>Runs an individual normalization gate without manufacturing a task.</summary>
public interface IOrchestrationNormalizationGateExecutor
{
    /// <summary>Validates input, applies its mapping, and validates canonical output.</summary>
    Task<NormalizationGateExecutionResult> ExecuteAsync(NormalizationGateExecutionRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Describes the selected gate and authoritative incoming contract.</summary>
public sealed record NormalizationGateExecutionRequest
{
    /// <summary>The gate definition.</summary>
    public required NormalizationGateArtifact Gate { get; init; }
    /// <summary>The frozen identity carried by the incoming payload token.</summary>
    public required SchemaContractSnapshotArtifact IncomingContract { get; init; }
    /// <summary>The incoming business payload.</summary>
    public JsonNode InputPayload { get; init; }
    /// <summary>Optional accumulated sources for the mapping.</summary>
    public OrchestrationPayloadContext Context { get; init; }
}

/// <summary>Result of validating and transforming one gate payload.</summary>
public sealed record NormalizationGateExecutionResult
{
    public bool Succeeded { get; init; }
    public string InputKey { get; init; }
    public JsonNode OutputPayload { get; init; }
    public SchemaContractSnapshotArtifact OutputContract { get; init; }
    public string ErrorCode { get; init; }
    public string ErrorMessage { get; init; }
    public IReadOnlyDictionary<string, JsonNode> Diagnostics { get; init; } = new Dictionary<string, JsonNode>();
}
