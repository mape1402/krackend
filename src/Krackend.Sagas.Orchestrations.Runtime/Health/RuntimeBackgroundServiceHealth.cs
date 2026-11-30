#nullable enable

using System.Collections.Concurrent;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Immutable observation of one runtime background worker.</summary>
public sealed record RuntimeBackgroundServiceSnapshot(
    string Key,
    string Name,
    bool Enabled,
    bool IsRunning,
    DateTime? LastStartedOnUtc,
    DateTime? LastSuccessOnUtc,
    DateTime? LastFailureOnUtc,
    DateTime? LastDeferredOnUtc,
    long CompletedCycles,
    long FailedCycles,
    long DeferredCycles,
    long ProcessedItems,
    double? LastDurationMilliseconds,
    string? Summary,
    string? LastError);

/// <summary>Receives low-cost lifecycle observations from runtime background workers.</summary>
public interface IRuntimeBackgroundServiceHealthRegistry
{
    IReadOnlyCollection<RuntimeBackgroundServiceSnapshot> Current { get; }
    void Configure(string key, string name, bool enabled);
    void Started(string key);
    void Succeeded(string key, long processedItems = 0, string? summary = null);
    void Deferred(string key, string? summary = null);
    void Failed(string key, Exception exception);
}

internal sealed class RuntimeBackgroundServiceHealthRegistry(TimeProvider clock)
    : IRuntimeBackgroundServiceHealthRegistry
{
    private readonly ConcurrentDictionary<string, MutableWorker> _workers = new(StringComparer.Ordinal);

    public IReadOnlyCollection<RuntimeBackgroundServiceSnapshot> Current => _workers
        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
        .Select(pair => pair.Value.Snapshot(pair.Key))
        .ToArray();

    public void Configure(string key, string name, bool enabled)
    {
        var worker = Get(key);
        lock (worker.Gate) { worker.Name = name; worker.Enabled = enabled; }
    }

    public void Started(string key)
    {
        var worker = Get(key);
        lock (worker.Gate)
        {
            worker.IsRunning = true;
            worker.LastStartedOnUtc = clock.GetUtcNow().UtcDateTime;
            worker.LastStartedTimestamp = clock.GetTimestamp();
            worker.LastError = null;
        }
    }

    public void Succeeded(string key, long processedItems = 0, string? summary = null)
    {
        var worker = Get(key);
        lock (worker.Gate)
        {
            worker.IsRunning = false;
            worker.LastSuccessOnUtc = clock.GetUtcNow().UtcDateTime;
            worker.CompletedCycles++;
            worker.ProcessedItems += Math.Max(0, processedItems);
            worker.LastDurationMilliseconds = ElapsedMilliseconds(worker.LastStartedTimestamp);
            worker.Summary = summary;
            worker.LastError = null;
        }
    }

    public void Deferred(string key, string? summary = null)
    {
        var worker = Get(key);
        lock (worker.Gate)
        {
            worker.IsRunning = false;
            worker.LastDeferredOnUtc = clock.GetUtcNow().UtcDateTime;
            worker.DeferredCycles++;
            worker.Summary = summary;
        }
    }

    public void Failed(string key, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var worker = Get(key);
        lock (worker.Gate)
        {
            worker.IsRunning = false;
            worker.LastFailureOnUtc = clock.GetUtcNow().UtcDateTime;
            worker.FailedCycles++;
            worker.LastDurationMilliseconds = ElapsedMilliseconds(worker.LastStartedTimestamp);
            worker.LastError = exception.Message;
        }
    }

    private MutableWorker Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _workers.GetOrAdd(key, static _ => new MutableWorker());
    }

    private double? ElapsedMilliseconds(long startedTimestamp) => startedTimestamp == 0
        ? null
        : clock.GetElapsedTime(startedTimestamp).TotalMilliseconds;

    private sealed class MutableWorker
    {
        public object Gate { get; } = new();
        public string Name { get; set; } = "Background worker";
        public bool Enabled { get; set; } = true;
        public bool IsRunning { get; set; }
        public DateTime? LastStartedOnUtc { get; set; }
        public DateTime? LastSuccessOnUtc { get; set; }
        public DateTime? LastFailureOnUtc { get; set; }
        public DateTime? LastDeferredOnUtc { get; set; }
        public long CompletedCycles { get; set; }
        public long FailedCycles { get; set; }
        public long DeferredCycles { get; set; }
        public long ProcessedItems { get; set; }
        public long LastStartedTimestamp { get; set; }
        public double? LastDurationMilliseconds { get; set; }
        public string? Summary { get; set; }
        public string? LastError { get; set; }

        public RuntimeBackgroundServiceSnapshot Snapshot(string key)
        {
            lock (Gate)
                return new(key, Name, Enabled, IsRunning, LastStartedOnUtc, LastSuccessOnUtc,
                    LastFailureOnUtc, LastDeferredOnUtc, CompletedCycles, FailedCycles,
                    DeferredCycles, ProcessedItems, LastDurationMilliseconds, Summary, LastError);
        }
    }
}

internal sealed class BackgroundServicesRuntimeHealthContributor(
    IRuntimeBackgroundServiceHealthRegistry registry) : IRuntimeHealthContributor
{
    public string Name => "Background services";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var components = registry.Current.Select(worker =>
        {
            var status = ResolveStatus(worker);
            var summary = !worker.Enabled
                ? "Disabled by host configuration."
                : worker.IsRunning
                    ? "Cycle is currently running."
                    : worker.LastError ?? worker.Summary ?? "Waiting for the first cycle.";
            return new RuntimeHealthComponentSnapshot(
                $"background:{worker.Key}", worker.Name, "Background services", status,
                RuntimeHealthCriticality.Optional, summary, worker.LastSuccessOnUtc,
                worker.LastFailureOnUtc,
                [
                    new RuntimeHealthMetric("cycles", "Completed cycles", worker.CompletedCycles, "cycles"),
                    new RuntimeHealthMetric("failures", "Failed cycles", worker.FailedCycles, "cycles"),
                    new RuntimeHealthMetric("deferred", "Deferred cycles", worker.DeferredCycles, "cycles"),
                    new RuntimeHealthMetric("processed", "Processed items", worker.ProcessedItems, "items"),
                    new RuntimeHealthMetric("duration", "Last duration", worker.LastDurationMilliseconds, "ms")
                ]);
        }).ToArray();
        return ValueTask.FromResult(new RuntimeHealthContribution(components));
    }

    private static RuntimeHealthStatus ResolveStatus(RuntimeBackgroundServiceSnapshot worker)
    {
        if (!worker.Enabled) return RuntimeHealthStatus.Unknown;
        // A normal worker cycle must not make the aggregate health flicker to Recovering.
        // Recovery itself is reported by the storage/reconciliation contributors.
        if (worker.IsRunning) return RuntimeHealthStatus.Healthy;
        if (worker.LastFailureOnUtc is { } failure &&
            (worker.LastSuccessOnUtc is null || failure > worker.LastSuccessOnUtc))
            return RuntimeHealthStatus.Degraded;
        if (worker.LastSuccessOnUtc is null) return RuntimeHealthStatus.Starting;
        // Workers have different configured cadences. A fixed stale threshold would
        // incorrectly degrade retention and projection jobs that intentionally run rarely.
        return RuntimeHealthStatus.Healthy;
    }
}
