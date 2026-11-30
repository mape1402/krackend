namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Contributes one bounded set of signals to the runtime health snapshot.</summary>
public interface IRuntimeHealthContributor
{
    /// <summary>Gets a stable diagnostic name.</summary>
    string Name { get; }

    /// <summary>Collects health without performing unbounded reads.</summary>
    ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Marks a contributor whose storage observations should reuse their previous snapshot while
/// latency-sensitive orchestration work is active.
/// </summary>
public interface IRuntimeForegroundSensitiveHealthContributor : IRuntimeHealthContributor
{
}

/// <summary>Exposes the latest already-collected snapshot.</summary>
public interface IRuntimeHealthSnapshotProvider
{
    /// <summary>Gets the current immutable snapshot without querying dependencies.</summary>
    RuntimeHealthSnapshot Current { get; }

    /// <summary>Forces one bounded collection cycle.</summary>
    Task<RuntimeHealthSnapshot> RefreshAsync(CancellationToken cancellationToken = default);
}
