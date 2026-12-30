namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

/// <summary>Validates a payload against a frozen schema rather than a live registry.</summary>
public interface IOrchestrationSchemaSnapshotValidator
{
    /// <summary>Returns a failed result when the schema cannot be faithfully validated.</summary>
    Task<OrchestrationValidationResult> ValidateAsync(SchemaBindingArtifact binding, JsonNode payload,
        string phase, CancellationToken cancellationToken = default);
}
