namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Represents an immutable messaging task configuration.
/// </summary>
public sealed record MessagingTaskConfigurationArtifact(
    string Topic,
    SemanticVersion Version,
    SchemaBindingArtifact SchemaBinding) : ITaskConfigurationArtifact
{
    /// <summary>
    /// Gets the optional provider-specific routing scope. Null or blank uses the provider default.
    /// </summary>
    public string RoutingScope { get; init; }

    /// <summary>
    /// Gets messaging task kind.
    /// </summary>
    public TaskKind Kind => TaskKind.Messaging;

    /// <summary>
    /// Gets the schema binding for the command request payload sent to the worker service.
    /// </summary>
    public SchemaBindingArtifact RequestSchemaBinding { get; init; } = SchemaBinding;

    /// <summary>
    /// Gets the schema binding for the command response payload returned by the worker service.
    /// </summary>
    public SchemaBindingArtifact ResponseSchemaBinding { get; init; }

    /// <summary>
    /// Gets the validation contract for the command request payload sent to the worker service.
    /// </summary>
    public ValidationArtifact RequestValidation { get; init; }

    /// <summary>
    /// Gets the validation contract for the command response payload returned by the worker service.
    /// </summary>
    public ValidationArtifact ResponseValidation { get; init; }
}
