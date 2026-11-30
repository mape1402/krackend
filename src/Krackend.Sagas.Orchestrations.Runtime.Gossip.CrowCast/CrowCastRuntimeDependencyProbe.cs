using Krackend.Sagas.Orchestrations.Runtime.Operations;

namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

internal sealed class CrowCastRuntimeDependencyProbe(
    CrowCastRuntimeFanout fanout) : IRuntimeDependencyProbe
{
    public string Name => "crowcast-gossip";
    public RuntimeDependencyKind Kind => RuntimeDependencyKind.Optional;

    public ValueTask<RuntimeDependencyProbeResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var current = fanout.Current;
        return ValueTask.FromResult(new RuntimeDependencyProbeResult(
            Name,
            Kind,
            current.IsConnected,
            current.IsConnected ? null : current.Reason));
    }
}
