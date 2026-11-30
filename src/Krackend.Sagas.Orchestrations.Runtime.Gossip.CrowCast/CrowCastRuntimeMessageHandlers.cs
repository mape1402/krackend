using CrowCast.Messaging;
using Krackend.Sagas.Orchestrations.Runtime.Gossip;

namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

internal sealed class CrowCastRuntimeInvalidationHandler(CrowCastRuntimeFanout fanout) :
    ICrowCastMessageHandler<RuntimeViewInvalidated>,
    ICrowCastMessageHandler<RuntimeStatisticsInvalidated>,
    ICrowCastMessageHandler<RuntimeResyncRequested>
{
    public ValueTask HandleAsync(
        CrowCastMessageContext<RuntimeViewInvalidated> context,
        CancellationToken cancellationToken)
    {
        if (context.Origin != context.CrowCast.LocalNode) fanout.ReceiveViewInvalidation();
        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(
        CrowCastMessageContext<RuntimeStatisticsInvalidated> context,
        CancellationToken cancellationToken)
    {
        if (context.Origin != context.CrowCast.LocalNode) fanout.ReceiveStatisticsInvalidation();
        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(
        CrowCastMessageContext<RuntimeResyncRequested> context,
        CancellationToken cancellationToken)
    {
        if (context.Origin != context.CrowCast.LocalNode) fanout.ReceiveResyncRequest();
        return ValueTask.CompletedTask;
    }
}

internal sealed class CrowCastRuntimeArtifactReadyHandler(
    IRuntimeArtifactReadyGossipHandler handler) :
    ICrowCastMessageHandler<RuntimeArtifactReadyGossipMessage>
{
    public async ValueTask HandleAsync(
        CrowCastMessageContext<RuntimeArtifactReadyGossipMessage> context,
        CancellationToken cancellationToken)
    {
        if (context.Origin == context.CrowCast.LocalNode) return;
        await handler.HandleAsync(context.Message, cancellationToken);
    }
}
