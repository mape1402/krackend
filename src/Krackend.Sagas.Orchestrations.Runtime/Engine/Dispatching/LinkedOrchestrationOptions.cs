namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

/// <summary>Limits nested command starts on this runtime.</summary>
public sealed class LinkedOrchestrationOptions
{
    /// <summary>Named HTTP client through which the host configures runtime authentication.</summary>
    public const string ClientName = "Krackend.LinkedOrchestrations";

    /// <summary>Logical node identity, shared by replicas of this runtime deployment.</summary>
    public string NodeKey { get; set; } = "local";

    /// <summary>Trusted node keys and their complete command endpoint addresses.</summary>
    public Dictionary<string, string> Nodes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Maximum number of call edges from the root instance to a new child.</summary>
    public int MaximumDepth { get; set; } = 5;
}
