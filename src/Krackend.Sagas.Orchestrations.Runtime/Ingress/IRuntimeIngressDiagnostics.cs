namespace Krackend.Sagas.Orchestrations.Runtime.Ingress;

/// <summary>Exposes the process-local connector topology without contacting durable storage.</summary>
public interface IRuntimeIngressDiagnostics
{
    /// <summary>Returns the connectors currently stood up by this runtime replica.</summary>
    RuntimeIngressDiagnosticsSnapshot GetSnapshot();
}

/// <summary>One process-local ingress connector topology observation.</summary>
public sealed record RuntimeIngressDiagnosticsSnapshot(
    int Artifacts,
    int Connectors,
    int Triggers,
    int Backchannels,
    int Messaging,
    int Http)
{
    /// <summary>Gets connector counts keyed by the transport name reported by the runtime.</summary>
    public IReadOnlyDictionary<string, int> Transports { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
}
