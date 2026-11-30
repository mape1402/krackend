using Krackend.Sagas.Orchestrations.Runtime.Gossip;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

internal sealed class CrowCastRuntimeArtifactReadyGossipPublisher(
    global::CrowCast.ICrowCast crowCast,
    IOptions<RuntimeGossipOptions> options) : IRuntimeArtifactReadyGossipPublisher
{
    public async Task PublishAsync(
        RuntimeArtifactReadyGossipMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!options.Value.Enabled) return;
        await crowCast.PublishToAllAsync(message, cancellationToken);
    }
}
