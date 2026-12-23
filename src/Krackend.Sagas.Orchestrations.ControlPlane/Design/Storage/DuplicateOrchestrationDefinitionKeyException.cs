namespace Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

/// <summary>Identifies an orchestration key collision confirmed by a storage provider.</summary>
public sealed class DuplicateOrchestrationDefinitionKeyException : InvalidOperationException
{
    /// <summary>Initializes the confirmed key collision without classifying unrelated provider failures.</summary>
    /// <param name="key">The orchestration key already present in storage.</param>
    public DuplicateOrchestrationDefinitionKeyException(string key)
        : base($"Orchestration key '{key}' already exists.")
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = key;
    }

    /// <summary>Gets the key that storage confirmed was already present.</summary>
    public string Key { get; }
}
