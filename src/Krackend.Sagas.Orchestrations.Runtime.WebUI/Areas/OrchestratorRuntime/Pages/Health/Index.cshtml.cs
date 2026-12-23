#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Health;

/// <summary>Serves the non-blocking runtime functional-health dashboard.</summary>
public sealed class IndexModel(
    IRuntimeHealthSnapshotProvider health,
    IRuntimeHealthHistoryStore history,
    TimeProvider clock,
    IRuntimeLogIncidentStore? logIncidents = null,
    IRuntimeLogIncidentDiagnostics? logDiagnostics = null,
    IRuntimeReplicaResourceStore? replicaResources = null,
    IRuntimeReplicaIdentity? replicaIdentity = null,
    IRuntimeReplicaDiagnostics? replicaDiagnostics = null,
    IAuthorizationService? authorization = null,
    IOptions<OrchestratorRuntimeWebUIOptions>? options = null) : PageModel
{
    /// <summary>Gets whether the host policy authorizes this viewer to load diagnostic details.</summary>
    public bool CanViewDiagnostics { get; private set; }

    /// <summary>Gets basic availability without exposing internal messages or identifiers.</summary>
    public RuntimeHealthSummary Summary { get; private set; } = new(DateTime.MinValue, RuntimeHealthStatus.Unknown);

    /// <summary>Loads a safe availability view and evaluates access to the detailed dashboard.</summary>
    public async Task OnGetAsync()
    {
        var snapshot = health.Current;
        Summary = new(snapshot.ObservedOnUtc, snapshot.Status);
        CanViewDiagnostics = await CanReadDiagnostics();
    }

    private Task<bool> CanReadDiagnostics() => authorization!.CanReadSensitiveDetailsAsync(
        User, options?.Value.DiagnosticsPolicy!);

    /// <summary>Returns the latest snapshot with resource capacity aggregated across active replicas.</summary>
    public async Task<IActionResult> OnGetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanReadDiagnostics()) return StatusCode(403);
        var snapshot = health.Current;
        if (replicaResources is null || replicaIdentity is null)
            return new JsonResult(snapshot);

        try
        {
            var recent = await replicaResources.ReadLatestAsync(
                clock.GetUtcNow().UtcDateTime.AddMinutes(-3),
                cancellationToken);
            var aliveReplicaIds = replicaDiagnostics?.Current.Members
                .Where(member => member.Status == RuntimeReplicaMemberStatus.Alive)
                .Select(member => member.ReplicaId)
                .Where(replicaId => !string.IsNullOrWhiteSpace(replicaId))
                .Select(replicaId => replicaId!)
                .ToHashSet(StringComparer.Ordinal);
            var samples = recent
                .Where(sample => aliveReplicaIds is null || aliveReplicaIds.Count == 0 ||
                    aliveReplicaIds.Contains(sample.ReplicaId))
                .Where(sample => !string.Equals(
                    sample.ReplicaId,
                    replicaIdentity.ReplicaId,
                    StringComparison.Ordinal))
                .ToList();
            var local = ResourceSample(snapshot);
            if (local is not null)
                samples.Add(new RuntimeReplicaResourceSample(replicaIdentity.ReplicaId, local));
            if (samples.Count == 0)
                return new JsonResult(snapshot);

            var aggregated = AggregateResources(samples, snapshot.ObservedOnUtc);
            var components = snapshot.Components
                .Where(component => !string.Equals(component.Key, "resources:process", StringComparison.Ordinal))
                .Append(aggregated)
                .OrderBy(component => component.Category, StringComparer.Ordinal)
                .ThenBy(component => component.Name, StringComparer.Ordinal)
                .ToArray();
            return new JsonResult(snapshot with { Components = components });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Resource aggregation is diagnostic-only. The local live snapshot remains authoritative.
            return new JsonResult(snapshot);
        }
    }

    /// <summary>Returns a server-paginated warning and error projection for the selected range.</summary>
    public async Task<IActionResult> OnGetIncidentsAsync(
        int hours = 1,
        int page = 1,
        int pageSize = 25,
        string? severity = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanReadDiagnostics()) return StatusCode(403);
        var normalizedHours = NormalizeHours(hours);
        var toUtc = clock.GetUtcNow().UtcDateTime;
        var fromUtc = toUtc.AddHours(-normalizedHours);
        var parsedSeverity = Enum.TryParse<RuntimeLogIncidentSeverity>(severity, true, out var level)
            ? level
            : (RuntimeLogIncidentSeverity?)null;
        var result = logIncidents is null
            ? new RuntimeLogIncidentPage([], 1, Math.Clamp(pageSize, 10, 100), 0, 0, 0, 0)
            : await logIncidents.ReadAsync(
                fromUtc,
                toUtc,
                Math.Max(1, page),
                pageSize,
                parsedSeverity,
                search,
                cancellationToken);

        return new JsonResult(new
        {
            fromUtc,
            toUtc,
            hours = normalizedHours,
            result.Items,
            result.Page,
            result.PageSize,
            result.TotalItems,
            result.WarningOccurrences,
            result.ErrorOccurrences,
            result.CriticalOccurrences,
            buffered = logDiagnostics?.BufferedCount ?? 0,
            dropped = logDiagnostics?.DroppedCount ?? 0
        });
    }

    /// <summary>Returns compacted health and traffic history for dashboard charts.</summary>
    public async Task<IActionResult> OnGetHistoryAsync(
        int hours = 1,
        CancellationToken cancellationToken = default)
    {
        if (!await CanReadDiagnostics()) return StatusCode(403);
        var normalizedHours = NormalizeHours(hours);
        var bucketMinutes = BucketMinutes(normalizedHours);
        var toUtc = clock.GetUtcNow().UtcDateTime;
        var fromUtc = AlignMinute(toUtc.AddHours(-normalizedHours));
        var durable = await history.ReadAsync(fromUtc, toUtc, cancellationToken);
        var live = ProjectLiveMinutes(health.Current, fromUtc, toUtc);
        var latestDurable = durable.Count == 0 ? DateTime.MinValue : durable.Max(point => point.ObservedOnUtc);
        var raw = durable
            .Concat(live.Where(point => point.ObservedOnUtc > latestDurable))
            .OrderBy(point => point.ObservedOnUtc)
            .ToArray();
        var display = AggregateForDisplay(raw, fromUtc, toUtc, bucketMinutes);

        return new JsonResult(new
        {
            fromUtc,
            toUtc,
            hours = normalizedHours,
            bucketMinutes,
            coverageFromUtc = raw.Length == 0
                ? (DateTime?)null
                : DateTime.SpecifyKind(raw[0].ObservedOnUtc, DateTimeKind.Utc),
            points = display,
            incidents = FindIncidents(raw)
        });
    }

    private static int NormalizeHours(int hours) => hours switch
    {
        <= 1 => 1,
        <= 6 => 6,
        <= 24 => 24,
        <= 168 => 168,
        _ => 720
    };

    private static RuntimeHealthResourceSample? ResourceSample(RuntimeHealthSnapshot snapshot)
    {
        var component = snapshot.Components.FirstOrDefault(item =>
            string.Equals(item.Key, "resources:process", StringComparison.Ordinal));
        if (component is null) return null;

        return new RuntimeHealthResourceSample(
            snapshot.ObservedOnUtc,
            Metric(component, "process.cpu"),
            (long)Metric(component, "process.working-set"),
            (long)Metric(component, "process.private-memory"),
            (long)Metric(component, "gc.heap"),
            (long)Metric(component, "gc.total-available-memory"),
            (int)Metric(component, "threadpool.available-workers"),
            (int)Metric(component, "threadpool.maximum-workers"),
            (int)Metric(component, "threadpool.available-io"),
            (int)Metric(component, "threadpool.maximum-io"),
            (long)Metric(component, "threadpool.pending"));
    }

    private static RuntimeHealthComponentSnapshot AggregateResources(
        IReadOnlyCollection<RuntimeReplicaResourceSample> samples,
        DateTime observedOnUtc)
    {
        var values = samples.Select(sample => sample.Resources).ToArray();
        var status = values.Any(sample => sample.AvailableWorkers == 0 || sample.AvailableIo == 0)
            ? RuntimeHealthStatus.Degraded
            : RuntimeHealthStatus.Healthy;
        return new RuntimeHealthComponentSnapshot(
            "resources:process",
            "Process resources",
            "Resources",
            status,
            RuntimeHealthCriticality.Optional,
            status == RuntimeHealthStatus.Degraded
                ? "At least one replica has no immediately available .NET thread-pool capacity."
                : $"Aggregated across {values.Length} active replica{(values.Length == 1 ? string.Empty : "s")}.",
            status == RuntimeHealthStatus.Healthy ? observedOnUtc : null,
            status == RuntimeHealthStatus.Degraded ? observedOnUtc : null,
            new RuntimeHealthMetric[]
            {
                new("resources.replica-count", "Replicas represented", values.Length, "replicas"),
                new("process.cpu", "CPU", values.Sum(sample => sample.CpuPercent), "%"),
                new("process.cpu-capacity", "CPU capacity", values.Length * 100d, "%"),
                new("process.working-set", "Working set", values.Sum(sample => sample.WorkingSetBytes), "bytes"),
                new("process.private-memory", "Private memory", values.Sum(sample => sample.PrivateMemoryBytes), "bytes"),
                new("gc.heap", "Managed heap", values.Sum(sample => sample.ManagedHeapBytes), "bytes"),
                new("gc.total-available-memory", "GC memory ceiling", values.Sum(sample => sample.MemoryCeilingBytes), "bytes"),
                new("threadpool.available-workers", "Available workers", values.Sum(sample => sample.AvailableWorkers), "threads"),
                new("threadpool.maximum-workers", "Maximum workers", values.Sum(sample => sample.MaximumWorkers), "threads"),
                new("threadpool.available-io", "Available I/O", values.Sum(sample => sample.AvailableIo), "threads"),
                new("threadpool.maximum-io", "Maximum I/O", values.Sum(sample => sample.MaximumIo), "threads"),
                new("threadpool.pending", "Pending work items", values.Sum(sample => sample.PendingWorkItems), "items")
            });
    }

    private static double Metric(RuntimeHealthComponentSnapshot component, string key) =>
        component.Values.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal))?.Value ?? 0;

    private static int BucketMinutes(int hours) => hours switch
    {
        1 => 1,
        6 => 5,
        24 => 15,
        168 => 120,
        _ => 360
    };

    private static IReadOnlyCollection<RuntimeHealthHistoryPoint> ProjectLiveMinutes(
        RuntimeHealthSnapshot snapshot,
        DateTime fromUtc,
        DateTime toUtc)
    {
        var accumulators = new Dictionary<DateTime, LiveMinuteAccumulator>();
        foreach (var heartbeat in snapshot.HeartbeatSamples.Where(sample =>
                     sample.ObservedOnUtc >= fromUtc && sample.ObservedOnUtc <= toUtc))
        {
            var minute = AlignMinute(heartbeat.ObservedOnUtc);
            if (!accumulators.TryGetValue(minute, out var accumulator))
                accumulators[minute] = accumulator = new LiveMinuteAccumulator(minute);
            accumulator.AddHeartbeat(heartbeat);
        }

        RuntimeHealthTrafficSample? previous = null;
        foreach (var traffic in snapshot.TrafficSamples.OrderBy(sample => sample.ObservedOnUtc))
        {
            if (previous is not null && traffic.ObservedOnUtc >= fromUtc && traffic.ObservedOnUtc <= toUtc)
            {
                var minute = AlignMinute(traffic.ObservedOnUtc);
                if (!accumulators.TryGetValue(minute, out var accumulator))
                    accumulators[minute] = accumulator = new LiveMinuteAccumulator(minute);
                accumulator.AddTraffic(traffic, previous);
            }
            previous = traffic;
        }

        return accumulators.Values
            .Where(accumulator => accumulator.HasHeartbeat)
            .OrderBy(accumulator => accumulator.MinuteUtc)
            .Select(accumulator => accumulator.ToPoint())
            .ToArray();
    }

    private static IReadOnlyCollection<object> AggregateForDisplay(
        IReadOnlyCollection<RuntimeHealthHistoryPoint> raw,
        DateTime fromUtc,
        DateTime toUtc,
        int bucketMinutes)
    {
        var bucket = TimeSpan.FromMinutes(bucketMinutes);
        var byBucket = raw.GroupBy(point => BucketStart(point.ObservedOnUtc, fromUtc, bucket))
            .ToDictionary(group => group.Key, group => group.ToArray());
        var result = new List<object>();
        var coverageStart = raw.Count == 0 ? DateTime.MaxValue : raw.Min(point => point.ObservedOnUtc);
        var coverageEnd = raw.Count == 0 ? DateTime.MinValue : raw.Max(point => point.ObservedOnUtc).AddMinutes(1);

        for (var cursor = fromUtc; cursor <= toUtc; cursor = cursor.Add(bucket))
        {
            if (!byBucket.TryGetValue(cursor, out var points) || points.Length == 0)
            {
                result.Add(new
                {
                    observedOnUtc = cursor,
                    hasData = false,
                    hasGap = false,
                    status = RuntimeHealthStatus.Unknown,
                    signals = Array.Empty<object>(),
                    triggerMessages = 0L,
                    backchannelMessages = 0L,
                    eventsPublished = 0L,
                    tasksDispatched = 0L,
                    taskRetries = 0L,
                    tasksProcessed = 0L,
                    tasksFailed = 0L
                });
                continue;
            }

            var signals = points.SelectMany(point => point.Signals)
                .GroupBy(signal => signal.Key, StringComparer.Ordinal)
                .Select(group => group.OrderByDescending(signal => Severity(signal.Status)).First())
                .OrderBy(signal => signal.Key, StringComparer.Ordinal)
                .Select(signal => new
                {
                    signal.Key,
                    signal.Name,
                    signal.Category,
                    signal.Status
                })
                .ToArray();
            var expectedStart = cursor > coverageStart ? cursor : coverageStart;
            var bucketEnd = cursor.Add(bucket);
            var expectedEnd = bucketEnd < coverageEnd ? bucketEnd : coverageEnd;
            var expectedMinutes = Math.Max(1, (int)Math.Ceiling((expectedEnd - expectedStart).TotalMinutes));
            var actualMinutes = points.Select(point => point.ObservedOnUtc).Distinct().Count();
            var hasGap = actualMinutes < expectedMinutes;
            result.Add(new
            {
                observedOnUtc = cursor,
                hasData = true,
                hasGap,
                status = hasGap
                    ? RuntimeHealthStatus.Unknown
                    : points.Select(point => point.Status).OrderByDescending(Severity).First(),
                signals,
                triggerMessages = points.Sum(point => point.TriggerMessages),
                backchannelMessages = points.Sum(point => point.BackchannelMessages),
                eventsPublished = points.Sum(point => point.EventsPublished),
                tasksDispatched = points.Sum(point => point.TasksDispatched),
                taskRetries = points.Sum(point => point.TaskRetries),
                tasksProcessed = points.Sum(point => point.TasksProcessed),
                tasksFailed = points.Sum(point => point.TasksFailed)
            });
        }

        return result;
    }

    private static IReadOnlyCollection<object> FindIncidents(IReadOnlyList<RuntimeHealthHistoryPoint> points)
    {
        if (points.Count == 0) return [];
        var timeline = new List<(DateTime Time, RuntimeHealthStatus Status, string Kind)>();
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            if (index > 0)
            {
                var missing = (int)Math.Floor((point.ObservedOnUtc - points[index - 1].ObservedOnUtc).TotalMinutes) - 1;
                for (var offset = 1; offset <= missing; offset++)
                    timeline.Add((points[index - 1].ObservedOnUtc.AddMinutes(offset), RuntimeHealthStatus.Unknown, "no-signal"));
            }

            var kind = point.Status switch
            {
                RuntimeHealthStatus.Closed or RuntimeHealthStatus.Unhealthy => "down",
                RuntimeHealthStatus.Degraded or RuntimeHealthStatus.Recovering => "degraded",
                RuntimeHealthStatus.Unknown => "no-signal",
                _ => "healthy"
            };
            timeline.Add((point.ObservedOnUtc, point.Status, kind));
        }

        var incidents = new List<object>();
        for (var index = 0; index < timeline.Count;)
        {
            if (timeline[index].Kind == "healthy")
            {
                index++;
                continue;
            }

            var start = index;
            while (index + 1 < timeline.Count && timeline[index + 1].Kind == timeline[start].Kind &&
                   timeline[index + 1].Time - timeline[index].Time <= TimeSpan.FromMinutes(1))
                index++;
            var end = index;
            incidents.Add(new
            {
                kind = timeline[start].Kind,
                status = timeline[start].Status,
                startedOnUtc = timeline[start].Time,
                endedOnUtc = timeline[end].Time.AddMinutes(1),
                durationMinutes = Math.Max(1, end - start + 1)
            });
            index++;
        }

        return incidents;
    }

    private static DateTime AlignMinute(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Utc);

    private static DateTime BucketStart(DateTime value, DateTime origin, TimeSpan bucket)
    {
        var ticks = Math.Max(0, value.Ticks - origin.Ticks);
        return origin.AddTicks(ticks / bucket.Ticks * bucket.Ticks);
    }

    private static int Severity(RuntimeHealthStatus status) => status switch
    {
        RuntimeHealthStatus.Closed => 7,
        RuntimeHealthStatus.Unhealthy => 6,
        RuntimeHealthStatus.Degraded => 5,
        RuntimeHealthStatus.Recovering => 4,
        RuntimeHealthStatus.Starting => 3,
        RuntimeHealthStatus.Unknown => 2,
        RuntimeHealthStatus.Healthy => 1,
        _ => 0
    };

    private sealed class LiveMinuteAccumulator(DateTime minuteUtc)
    {
        private readonly Dictionary<string, RuntimeHealthHeartbeatSignal> _signals = new(StringComparer.Ordinal);
        private RuntimeHealthStatus _status;

        public DateTime MinuteUtc { get; } = minuteUtc;
        public bool HasHeartbeat { get; private set; }
        public long TriggerMessages { get; private set; }
        public long BackchannelMessages { get; private set; }
        public long EventsPublished { get; private set; }
        public long TasksDispatched { get; private set; }
        public long TaskRetries { get; private set; }
        public long TasksProcessed { get; private set; }
        public long TasksFailed { get; private set; }

        public void AddHeartbeat(RuntimeHealthHeartbeatSample heartbeat)
        {
            _status = HasHeartbeat && Severity(_status) >= Severity(heartbeat.Status) ? _status : heartbeat.Status;
            HasHeartbeat = true;
            foreach (var signal in heartbeat.Signals)
            {
                if (!_signals.TryGetValue(signal.Key, out var current) ||
                    Severity(signal.Status) > Severity(current.Status))
                    _signals[signal.Key] = signal;
            }
        }

        public void AddTraffic(RuntimeHealthTrafficSample current, RuntimeHealthTrafficSample previous)
        {
            TriggerMessages += Delta(current.TriggerMessagesProcessed, previous.TriggerMessagesProcessed);
            BackchannelMessages += Delta(current.BackchannelMessagesProcessed, previous.BackchannelMessagesProcessed);
            EventsPublished += Delta(current.EventsPublished, previous.EventsPublished);
            TasksDispatched += Delta(current.TasksDispatched, previous.TasksDispatched);
            TaskRetries += Delta(current.TaskRetries, previous.TaskRetries);
            TasksProcessed += Delta(current.TasksProcessed, previous.TasksProcessed);
            TasksFailed += Delta(current.TasksFailed, previous.TasksFailed);
        }

        public RuntimeHealthHistoryPoint ToPoint() => new(
            MinuteUtc,
            _status,
            _signals.Values.ToArray(),
            TriggerMessages,
            BackchannelMessages,
            EventsPublished,
            TasksDispatched,
            TaskRetries,
            TasksProcessed,
            TasksFailed);

        private static long Delta(double current, double previous) =>
            current >= previous ? (long)Math.Round(current - previous) : 0;
    }
}
