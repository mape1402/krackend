#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Ingress;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>
/// Lock-free process counters used by runtime diagnostics. Recording a signal never performs
/// I/O and never waits for the health collector.
/// </summary>
public sealed class RuntimeTrafficCounters
{
    private long _triggerMessagesReceived;
    private long _triggerMessagesProcessed;
    private long _backchannelMessagesReceived;
    private long _backchannelMessagesProcessed;
    private long _messagingMessagesReceived;
    private long _httpMessagesReceived;
    private long _eventsPublished;
    private long _tasksDispatched;
    private long _taskRetries;
    private long _tasksProcessed;
    private long _tasksFailed;

    /// <summary>Records one physical ingress delivery.</summary>
    public void RecordIngressReceived(IngressKind kind, IngressTransport transport)
    {
        if (kind == IngressKind.Backchannel)
            Interlocked.Increment(ref _backchannelMessagesReceived);
        else
            Interlocked.Increment(ref _triggerMessagesReceived);

        if (transport == IngressTransport.Http)
            Interlocked.Increment(ref _httpMessagesReceived);
        else
            Interlocked.Increment(ref _messagingMessagesReceived);
    }

    /// <summary>Records one ingress delivery accepted and processed by the runtime.</summary>
    public void RecordIngressProcessed(IngressKind kind)
    {
        if (kind == IngressKind.Backchannel)
            Interlocked.Increment(ref _backchannelMessagesProcessed);
        else
            Interlocked.Increment(ref _triggerMessagesProcessed);
    }

    /// <summary>Records one committed runtime event published to reactive consumers.</summary>
    public void RecordEventPublished() => Interlocked.Increment(ref _eventsPublished);

    /// <summary>Records one task command accepted by its execution provider.</summary>
    public void RecordTaskDispatched() => Interlocked.Increment(ref _tasksDispatched);

    /// <summary>Records one retry task command accepted by its execution provider.</summary>
    public void RecordTaskRetry() => Interlocked.Increment(ref _taskRetries);

    /// <summary>Records one task callback applied to durable orchestration state.</summary>
    public void RecordTaskProcessed(bool succeeded)
    {
        Interlocked.Increment(ref _tasksProcessed);
        if (!succeeded) Interlocked.Increment(ref _tasksFailed);
    }

    /// <summary>Returns a coherent-enough lock-free diagnostic observation.</summary>
    public RuntimeTrafficCounterSnapshot Snapshot() => new(
        Interlocked.Read(ref _triggerMessagesReceived),
        Interlocked.Read(ref _triggerMessagesProcessed),
        Interlocked.Read(ref _backchannelMessagesReceived),
        Interlocked.Read(ref _backchannelMessagesProcessed),
        Interlocked.Read(ref _messagingMessagesReceived),
        Interlocked.Read(ref _httpMessagesReceived),
        Interlocked.Read(ref _eventsPublished),
        Interlocked.Read(ref _tasksDispatched),
        Interlocked.Read(ref _taskRetries),
        Interlocked.Read(ref _tasksProcessed),
        Interlocked.Read(ref _tasksFailed));
}

/// <summary>One cumulative process traffic observation.</summary>
public sealed record RuntimeTrafficCounterSnapshot(
    long TriggerMessagesReceived,
    long TriggerMessagesProcessed,
    long BackchannelMessagesReceived,
    long BackchannelMessagesProcessed,
    long MessagingMessagesReceived,
    long HttpMessagesReceived,
    long EventsPublished,
    long TasksDispatched,
    long TaskRetries,
    long TasksProcessed,
    long TasksFailed);
