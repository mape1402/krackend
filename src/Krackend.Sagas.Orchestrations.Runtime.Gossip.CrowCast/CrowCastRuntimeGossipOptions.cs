namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

/// <summary>Controls Krackend-specific behavior layered on CrowCast.</summary>
public sealed class CrowCastRuntimeGossipOptions
{
    /// <summary>Gets or sets the window that collapses a burst of UI invalidations.</summary>
    public int InvalidationCoalesceMilliseconds { get; set; } = 50;
}
