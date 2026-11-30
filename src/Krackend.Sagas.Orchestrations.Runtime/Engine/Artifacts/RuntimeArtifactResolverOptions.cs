namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;

/// <summary>Controls the runtime artifact resolver's per-scope cache.</summary>
public sealed class RuntimeArtifactResolverOptions
{
    /// <summary>
    /// Allows the parsed graph to be shared within a scope. Enable only when the
    /// host guarantees that every serializer, migrator, adapter and extension
    /// treats the complete artifact graph, including lists and JsonNodes, as
    /// deeply immutable and writers change the checksum/generation on payload
    /// changes. The safe default returns an independent graph each time.
    /// </summary>
    public bool ConfirmImmutableArtifactGraphs { get; set; }
}
