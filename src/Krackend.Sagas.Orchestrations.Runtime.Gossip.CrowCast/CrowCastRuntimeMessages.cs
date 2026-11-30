namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

internal sealed record RuntimeViewInvalidated(DateTime OccurredOnUtc);
internal sealed record RuntimeStatisticsInvalidated(DateTime OccurredOnUtc);
internal sealed record RuntimeResyncRequested(DateTime OccurredOnUtc);
