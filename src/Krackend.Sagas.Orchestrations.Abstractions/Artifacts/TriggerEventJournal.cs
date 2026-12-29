namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

/// <summary>A completed lifecycle event with a stable delivery identity and per-instance order.</summary>
public sealed record TriggerEventReceipt(long Sequence, string EventId, TriggerEventPort Port);

/// <summary>A serializable event plan and its observed events.</summary>
public sealed record TriggerEventJournalArtifact(TriggerEventPlanArtifact Plan, IReadOnlyList<TriggerEventReceipt> Events);

/// <summary>
/// Validates ordered, idempotent event application. Storage and transactional dispatch
/// are the responsibility of the runtime integration.
/// </summary>
public sealed class TriggerEventJournal
{
    private readonly TriggerEventGraph _plan;
    private readonly TriggerEventReceipt[] _events;

    private TriggerEventJournal(TriggerEventGraph plan, TriggerEventReceipt[] events)
    {
        _plan = plan;
        _events = events;
    }

    /// <summary>Begins a journal for an already validated event plan.</summary>
    public static TriggerEventJournal Start(TriggerEventGraph plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new TriggerEventJournal(plan, []);
    }

    /// <summary>Checks a stored journal and reconstructs it without guessing missing events.</summary>
    public static TriggerEventJournal Restore(TriggerEventJournalArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.Plan is null || artifact.Events is null)
            throw new ArgumentException("A journal requires a frozen plan and event list.", nameof(artifact));
        var plan = TriggerEventGraph.Restore(artifact.Plan);
        var events = artifact.Events.ToArray();
        var done = new HashSet<TriggerEventPort>();
        var deliveries = new Dictionary<string, TriggerEventPort>(StringComparer.Ordinal);
        for (var index = 0; index < events.Length; index++)
        {
            var receipt = events[index];
            if (receipt is null || receipt.Sequence != index + 1)
                throw new ArgumentException("Journal event sequences must be contiguous and ordered.", nameof(artifact));
            if (string.IsNullOrWhiteSpace(receipt.EventId))
                throw new ArgumentException("An event identity is required.", nameof(artifact));
            if (!deliveries.TryAdd(receipt.EventId, receipt.Port))
            {
                if (deliveries[receipt.EventId] != receipt.Port)
                    throw new InvalidOperationException("An event identity cannot be reused for another port.");
                throw new ArgumentException("A stored journal cannot contain duplicate deliveries.", nameof(artifact));
            }
            if (!plan.IsReady(receipt.Port, done))
                throw new InvalidOperationException("Recorded port is duplicated, out of order or outside the plan.");
            done.Add(receipt.Port);
        }
        return new TriggerEventJournal(plan, events);
    }

    /// <summary>Returns the next events whose dependencies have been satisfied.</summary>
    public IReadOnlySet<TriggerEventPort> Ready() => _plan.ReadyAfter(_events.Select(receipt => receipt.Port));

    /// <summary>Appends one ready event or returns the same journal for an exact retry.</summary>
    public TriggerEventJournal Append(string eventId, TriggerEventPort port)
    {
        if (string.IsNullOrWhiteSpace(eventId)) throw new ArgumentException("An event identity is required.", nameof(eventId));
        var existingId = _events.FirstOrDefault(receipt => string.Equals(receipt.EventId, eventId, StringComparison.Ordinal));
        if (existingId is not null)
        {
            if (existingId.Port != port) throw new InvalidOperationException("An event identity cannot be reused for another port.");
            return this;
        }
        if (_events.Any(receipt => receipt.Port == port))
            throw new InvalidOperationException("A lifecycle port cannot complete twice with different event identities.");
        if (!Ready().Contains(port))
            throw new InvalidOperationException("The event is not ready or does not belong to the selected trigger path.");
        return new TriggerEventJournal(_plan, [.. _events, new TriggerEventReceipt(_events.LongLength + 1, eventId, port)]);
    }

    /// <summary>Captures the immutable plan and ordered receipts for storage.</summary>
    public TriggerEventJournalArtifact Freeze() => new(_plan.Freeze(), _events.ToArray());
}
