#nullable enable

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class RuntimeTrafficHealthContributor(RuntimeTrafficCounters counters)
    : IRuntimeHealthContributor
{
    public string Name => "runtime-traffic";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var value = counters.Snapshot();
        return ValueTask.FromResult(new RuntimeHealthContribution([
            new RuntimeHealthComponentSnapshot(
                "traffic:runtime",
                "Runtime traffic",
                "Traffic",
                RuntimeHealthStatus.Healthy,
                RuntimeHealthCriticality.Informational,
                "Process-local message, event and task counters; collection performs no storage I/O.",
                LastSuccessOnUtc: context.ObservedOnUtc,
                Metrics:
                [
                    Count("messages.trigger.received", "Trigger messages received", value.TriggerMessagesReceived),
                    Count("messages.trigger.processed", "Trigger messages processed", value.TriggerMessagesProcessed),
                    Count("messages.backchannel.received", "Backchannels received", value.BackchannelMessagesReceived),
                    Count("messages.backchannel.processed", "Backchannels processed", value.BackchannelMessagesProcessed),
                    Count("messages.messaging.received", "Messaging deliveries", value.MessagingMessagesReceived),
                    Count("messages.http.received", "HTTP deliveries", value.HttpMessagesReceived),
                    Count("events.published", "Events published", value.EventsPublished),
                    Count("tasks.dispatched", "Tasks dispatched", value.TasksDispatched),
                    Count("tasks.retried", "Task retries", value.TaskRetries),
                    Count("tasks.processed", "Tasks processed", value.TasksProcessed),
                    Count("tasks.failed", "Tasks failed", value.TasksFailed)
                ])
        ]));
    }

    private static RuntimeHealthMetric Count(string key, string label, long value) =>
        new(key, label, value, "items", value.ToString("N0"));
}
