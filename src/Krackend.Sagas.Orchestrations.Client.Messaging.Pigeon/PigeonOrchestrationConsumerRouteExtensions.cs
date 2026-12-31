namespace Microsoft.Extensions.DependencyInjection;

using Krackend.Sagas.Orchestrations.Client.Messaging.Pigeon;

/// <summary>Configures orchestration completion callbacks for an individual Pigeon consumer.</summary>
public static class PigeonOrchestrationConsumerRouteExtensions
{
    /// <summary>
    /// Enables terminal rejection callbacks and retained completion replay for this exact topic, version and subscription.
    /// Replay requires the consumer to publish its original completion through the orchestration client.
    /// </summary>
    /// <param name="builder">The consumer route to opt into orchestration completion.</param>
    /// <returns>The same route builder.</returns>
    public static PigeonConsumerRouteBuilder UseOrchestration(this PigeonConsumerRouteBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddConsumeDecisionObserver<KrackendPigeonReplayDecisionObserver>();
    }
}
