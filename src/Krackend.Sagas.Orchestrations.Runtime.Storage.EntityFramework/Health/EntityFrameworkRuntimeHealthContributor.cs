#nullable enable

using System.Data;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Health;

/// <summary>
/// Collects bounded, indexed functional signals from the durable runtime store.
/// </summary>
internal sealed class EntityFrameworkRuntimeHealthContributor(
    RuntimeDbContext dbContext,
    IIngressRegistry? ingressRegistry = null) : IRuntimeForegroundSensitiveHealthContributor
{
    public string Name => "Durable runtime state";

    public async ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var now = context.ObservedOnUtc;
        var components = new List<RuntimeHealthComponentSnapshot>(12);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadUncommitted,
            cancellationToken);

        var artifactTopology = await dbContext.RuntimeOrchestrationArtifacts.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new ArtifactTopologyObservation(
                group.Count(),
                group.Count(artifact => artifact.IsActive),
                group.Count(artifact => artifact.Status == RuntimeOrchestrationArtifactStatus.Ready),
                group.Count(artifact => artifact.IsActive && artifact.Status == RuntimeOrchestrationArtifactStatus.Ready),
                group.Count(artifact => artifact.Status == RuntimeOrchestrationArtifactStatus.Failed),
                group.Count(artifact => artifact.Status == RuntimeOrchestrationArtifactStatus.Retired)))
            .SingleOrDefaultAsync(cancellationToken)
            ?? new ArtifactTopologyObservation(0, 0, 0, 0, 0, 0);
        var artifactStatus = artifactTopology.Failed > 0 ||
                             artifactTopology.ActiveReady < artifactTopology.Active
            ? RuntimeHealthStatus.Degraded
            : RuntimeHealthStatus.Healthy;
        components.Add(new RuntimeHealthComponentSnapshot(
            "topology:artifacts",
            "Runtime artifacts",
            "Topology",
            artifactStatus,
            RuntimeHealthCriticality.Optional,
            $"{artifactTopology.Active:N0} of {artifactTopology.Total:N0} artifacts are active; " +
            $"{artifactTopology.ActiveReady:N0} active artifacts are ready.",
            LastSuccessOnUtc: artifactStatus == RuntimeHealthStatus.Healthy ? now : null,
            LastFailureOnUtc: artifactStatus == RuntimeHealthStatus.Degraded ? now : null,
            Metrics:
            [
                CountMetric("artifacts.total", "Total artifacts", artifactTopology.Total),
                CountMetric("artifacts.active", "Active artifacts", artifactTopology.Active),
                CountMetric("artifacts.ready", "Ready artifacts", artifactTopology.Ready),
                CountMetric("artifacts.active-ready", "Active and ready", artifactTopology.ActiveReady),
                CountMetric("artifacts.failed", "Failed artifacts", artifactTopology.Failed),
                CountMetric("artifacts.retired", "Retired artifacts", artifactTopology.Retired)
            ]));

        var ingressTopologyRows = await dbContext.RuntimeIngressConfigurations.AsNoTracking()
            .GroupBy(ingress => new { ingress.IsActive, ingress.IngressKind, ingress.IngressTransport })
            .Select(group => new IngressTopologyRow(
                group.Key.IsActive,
                group.Key.IngressKind,
                group.Key.IngressTransport,
                group.Count()))
            .ToArrayAsync(cancellationToken);
        var ingressTopology = new IngressTopologyObservation(
            ingressTopologyRows.Sum(row => row.Count),
            ingressTopologyRows.Where(row => row.IsActive).Sum(row => row.Count),
            ingressTopologyRows.Where(row => row.IsActive && row.Kind == IngressKind.Trigger).Sum(row => row.Count),
            ingressTopologyRows.Where(row => row.IsActive && row.Kind == IngressKind.Backchannel).Sum(row => row.Count));
        var localIngress = (ingressRegistry as IRuntimeIngressDiagnostics)?.GetSnapshot();
        var ingressStatus = localIngress is null
            ? RuntimeHealthStatus.Unknown
            : localIngress.Connectors < ingressTopology.Active
                ? RuntimeHealthStatus.Degraded
                : RuntimeHealthStatus.Healthy;
        var ingressMetrics = new List<RuntimeHealthMetric>
        {
            CountMetric("ingresses.total", "Total configurations", ingressTopology.Total),
            CountMetric("ingresses.active", "Active configurations", ingressTopology.Active),
            CountMetric("ingresses.trigger", "Trigger ingresses", ingressTopology.Triggers),
            CountMetric("ingresses.backchannel", "Backchannels", ingressTopology.Backchannels),
            CountMetric("ingresses.connected", "Connected locally", localIngress?.Connectors ?? 0),
            CountMetric("ingresses.connected-artifacts", "Artifacts connected locally", localIngress?.Artifacts ?? 0),
            CountMetric("ingresses.connected-trigger", "Triggers connected locally", localIngress?.Triggers ?? 0),
            CountMetric("ingresses.connected-backchannel", "Backchannels connected locally", localIngress?.Backchannels ?? 0)
        };
        var configuredTransports = ingressTopologyRows
            .Where(row => row.IsActive)
            .GroupBy(row => row.Transport.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Count), StringComparer.OrdinalIgnoreCase);
        var transportNames = configuredTransports.Keys
            .Concat(localIngress?.Transports.Keys ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
        foreach (var transportName in transportNames)
        {
            var key = MetricKey(transportName);
            ingressMetrics.Add(CountMetric(
                $"ingresses.{key}",
                $"{transportName} ingresses",
                configuredTransports.GetValueOrDefault(transportName)));
            ingressMetrics.Add(CountMetric(
                $"ingresses.connected-{key}",
                $"{transportName} connected locally",
                localIngress?.Transports.GetValueOrDefault(transportName) ?? 0));
        }

        components.Add(new RuntimeHealthComponentSnapshot(
            "topology:ingresses",
            "Ingress connectors",
            "Topology",
            ingressStatus,
            RuntimeHealthCriticality.Optional,
            localIngress is null
                ? $"{ingressTopology.Active:N0} active ingress configurations; local connector diagnostics are unavailable."
                : $"{localIngress.Connectors:N0} local connectors are running for {ingressTopology.Active:N0} active configurations.",
            LastSuccessOnUtc: ingressStatus == RuntimeHealthStatus.Healthy ? now : null,
            LastFailureOnUtc: ingressStatus == RuntimeHealthStatus.Degraded ? now : null,
            Metrics: ingressMetrics));

        var active = await dbContext.OrchestrationInstances.AsNoTracking()
            .Where(instance => instance.Status == OrchestrationInstanceStatus.Created ||
                               instance.Status == OrchestrationInstanceStatus.Running ||
                               instance.Status == OrchestrationInstanceStatus.Idle ||
                               instance.Status == OrchestrationInstanceStatus.Compensating)
            .GroupBy(instance => instance.Status)
            .Select(group => new ActiveInstanceObservation(
                group.Key,
                group.Count(),
                group.Min(instance => instance.StartedOnUtc)))
            .ToArrayAsync(cancellationToken);
        var activeCounts = active.ToDictionary(row => row.Status, row => row.Count);
        var created = GetCount(activeCounts, OrchestrationInstanceStatus.Created);
        var running = GetCount(activeCounts, OrchestrationInstanceStatus.Running);
        var idle = GetCount(activeCounts, OrchestrationInstanceStatus.Idle);
        var compensating = GetCount(activeCounts, OrchestrationInstanceStatus.Compensating);
        var oldestUnresolved = active
            .OrderBy(row => row.OldestStartedOnUtc)
            .FirstOrDefault();
        var oldestUnresolvedAge = oldestUnresolved is null
            ? (double?)null
            : Math.Max(0, (now - oldestUnresolved.OldestStartedOnUtc).TotalSeconds);
        components.Add(new RuntimeHealthComponentSnapshot(
            "pipeline:instances",
            "Orchestration pipeline",
            "Pipeline",
            RuntimeHealthStatus.Healthy,
            RuntimeHealthCriticality.Critical,
            $"{created + running + idle + compensating:N0} active instances are represented in durable state.",
            LastSuccessOnUtc: now,
            Metrics:
            [
                Metric("created", "Created", created, "instances"),
                Metric("running", "Running", running, "instances"),
                Metric("idle", "Idle", idle, "instances"),
                Metric("compensating", "Compensating", compensating, "instances"),
                new RuntimeHealthMetric(
                    "oldest-unresolved-age",
                    "Oldest unresolved age",
                    oldestUnresolvedAge,
                    "s",
                    oldestUnresolved is null
                        ? "No unresolved instances"
                        : $"{oldestUnresolved.Status} · {oldestUnresolvedAge:N1}s")
            ]));

        components.Add(await ObserveBacklogAsync(
            "backlog:dispatch",
            "Dispatch backlog",
            "Dispatch",
            dbContext.TaskDispatches.AsNoTracking()
                .Where(dispatch => dispatch.DispatchStatus == "QueuePending")
                .Select(dispatch => dispatch.ScheduledOnUtc),
            now,
            context.Options,
            RuntimeHealthCriticality.Critical,
            cancellationToken));

        components.Add(await ObserveBacklogAsync(
            "backlog:backchannel",
            "Backchannel backlog",
            "Backchannel",
            dbContext.TaskDispatches.AsNoTracking()
                .Where(dispatch => dispatch.CallbackPending)
                .Select(dispatch => dispatch.CallbackAcceptedOnUtc),
            now,
            context.Options,
            RuntimeHealthCriticality.Critical,
            cancellationToken));

        components.Add(await ObserveBacklogAsync(
            "backlog:timeouts",
            "Overdue response timeouts",
            "Recovery",
            dbContext.TaskExecutions.AsNoTracking()
                .Where(task => task.Status == TaskExecutionStatus.WaitingResponse &&
                               task.ResponseDeadlineUtc != null &&
                               task.ResponseDeadlineUtc <= now)
                .Select(task => task.ResponseDeadlineUtc),
            now,
            context.Options,
            RuntimeHealthCriticality.Critical,
            cancellationToken));

        components.Add(await ObserveBacklogAsync(
            "backlog:cancellation",
            "Physical cancellation backlog",
            "Recovery",
            dbContext.TaskDispatches.AsNoTracking()
                .Where(dispatch => dispatch.PhysicalCancellationPending)
                .Select(dispatch => dispatch.PhysicalCancellationLastAttemptOnUtc),
            now,
            context.Options,
            RuntimeHealthCriticality.Optional,
            cancellationToken));

        components.Add(await ObserveCompletionSlaAsync(now, context.Options, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new RuntimeHealthContribution(components);
    }

    private async Task<RuntimeHealthComponentSnapshot> ObserveCompletionSlaAsync(
        DateTime now,
        RuntimeHealthOptions options,
        CancellationToken cancellationToken)
    {
        var since = now - TimeSpan.FromMinutes(Math.Clamp(options.EvaluationWindowMinutes, 1, 1_440));
        var sampleLimit = Math.Clamp(options.MaximumSampleSize, 1, 10_000);
        var rows = await dbContext.OrchestrationInstances.AsNoTracking()
            .Where(instance => instance.StartedOnUtc >= since &&
                (instance.Status == OrchestrationInstanceStatus.Completed ||
                 instance.Status == OrchestrationInstanceStatus.CompletedWithErrors ||
                 instance.Status == OrchestrationInstanceStatus.Compensated ||
                 instance.Status == OrchestrationInstanceStatus.Failed ||
                 instance.Status == OrchestrationInstanceStatus.DeadLettered ||
                 instance.Status == OrchestrationInstanceStatus.Aborted ||
                 instance.Status == OrchestrationInstanceStatus.Stopped))
            .OrderByDescending(instance => instance.StartedOnUtc)
            .ThenByDescending(instance => instance.Id)
            .Select(instance => new CompletionRow(
                instance.Status,
                instance.StartedOnUtc,
                instance.CompletedOnUtc,
                instance.FailedOnUtc,
                instance.CompensatedOnUtc,
                instance.StoppedOnUtc))
            .Take(sampleLimit)
            .ToArrayAsync(cancellationToken);

        var durations = rows
            .Select(row => row.EndedOnUtc is { } ended ? (ended - row.StartedOnUtc).TotalSeconds : -1)
            .Where(seconds => seconds >= 0)
            .OrderBy(seconds => seconds)
            .ToArray();
        var outcomeMetrics = new RuntimeHealthMetric[]
        {
            Metric("window-minutes", "Evaluation window", options.EvaluationWindowMinutes, "min"),
            Metric("outcomes.sample", "Terminal outcomes", rows.Length, "instances"),
            Metric("outcomes.completed", "Completed", rows.Count(row => row.Status == OrchestrationInstanceStatus.Completed), "instances"),
            Metric("outcomes.completed-with-errors", "Completed with errors", rows.Count(row => row.Status == OrchestrationInstanceStatus.CompletedWithErrors), "instances"),
            Metric("outcomes.compensated", "Compensated", rows.Count(row => row.Status == OrchestrationInstanceStatus.Compensated), "instances"),
            Metric("outcomes.dead-lettered", "Dead-lettered", rows.Count(row => row.Status == OrchestrationInstanceStatus.DeadLettered), "instances"),
            Metric("outcomes.failed", "Failed", rows.Count(row => row.Status == OrchestrationInstanceStatus.Failed), "instances"),
            Metric("outcomes.stopped-aborted", "Stopped or aborted", rows.Count(row => row.Status is OrchestrationInstanceStatus.Stopped or OrchestrationInstanceStatus.Aborted), "instances")
        };
        if (durations.Length == 0)
        {
            return new RuntimeHealthComponentSnapshot(
                "performance:completion-sla",
                "Completion SLA",
                "Performance",
                RuntimeHealthStatus.Unknown,
                RuntimeHealthCriticality.Informational,
                $"No terminal instance was observed in the last {options.EvaluationWindowMinutes:N0} minutes.",
                Metrics: outcomeMetrics);
        }

        var sla = Math.Max(0.1, options.CompletionSlaSeconds);
        var withinSla = durations.Count(seconds => seconds <= sla);
        var slaPercent = 100d * withinSla / durations.Length;
        var minimum = durations[0];
        var average = durations.Average();
        var p50 = Percentile(durations, 0.50);
        var p95 = Percentile(durations, 0.95);
        var p99 = Percentile(durations, 0.99);
        var status = p95 <= sla
            ? RuntimeHealthStatus.Healthy
            : p95 <= sla * 1.2
                ? RuntimeHealthStatus.Degraded
                : RuntimeHealthStatus.Unhealthy;
        return new RuntimeHealthComponentSnapshot(
            "performance:completion-sla",
            "Completion SLA",
            "Performance",
            status,
            RuntimeHealthCriticality.Critical,
            $"p95 is {p95:N2}s across {durations.Length:N0} recent terminal instances; target is {sla:N2}s.",
            LastSuccessOnUtc: status == RuntimeHealthStatus.Healthy ? now : null,
            LastFailureOnUtc: status is RuntimeHealthStatus.Degraded or RuntimeHealthStatus.Unhealthy ? now : null,
            Metrics: outcomeMetrics.Concat(new RuntimeHealthMetric[]
            {
                Metric("sample", "Sample", durations.Length, "instances"),
                Metric("minimum", "Minimum", minimum, "s"),
                Metric("average", "Average", average, "s"),
                Metric("p50", "p50", p50, "s"),
                Metric("p95", "p95", p95, "s"),
                Metric("p99", "p99", p99, "s"),
                Metric("maximum", "Maximum", durations[^1], "s"),
                Metric("within-sla", "Within SLA", slaPercent, "%")
            }).ToArray());
    }

    private static async Task<RuntimeHealthComponentSnapshot> ObserveBacklogAsync(
        string key,
        string name,
        string category,
        IQueryable<DateTime?> timestamps,
        DateTime now,
        RuntimeHealthOptions options,
        RuntimeHealthCriticality criticality,
        CancellationToken cancellationToken)
    {
        var observation = await timestamps
            .GroupBy(_ => 1)
            .Select(group => new BacklogObservation(group.Count(), group.Min()))
            .SingleOrDefaultAsync(cancellationToken);
        var count = observation?.Count ?? 0;
        var oldest = observation?.OldestOnUtc;
        var ageSeconds = oldest is null ? 0 : Math.Max(0, (now - oldest.Value).TotalSeconds);
        var status = count == 0 || ageSeconds < options.AttentionAfterSeconds
            ? RuntimeHealthStatus.Healthy
            : ageSeconds < options.CriticalAfterSeconds
                ? RuntimeHealthStatus.Degraded
                : RuntimeHealthStatus.Unhealthy;
        var summary = count == 0
            ? "No pending work was observed."
            : $"{count:N0} pending items; oldest age is {ageSeconds:N1}s.";
        return new RuntimeHealthComponentSnapshot(
            key,
            name,
            category,
            status,
            criticality,
            summary,
            LastSuccessOnUtc: status == RuntimeHealthStatus.Healthy ? now : null,
            LastFailureOnUtc: status is RuntimeHealthStatus.Degraded or RuntimeHealthStatus.Unhealthy ? now : null,
            Metrics:
            [
                Metric("pending", "Pending", count, "items"),
                Metric("oldest-age", "Oldest age", ageSeconds, "s")
            ]);
    }

    private static int GetCount(
        IReadOnlyDictionary<OrchestrationInstanceStatus, int> counts,
        OrchestrationInstanceStatus status) => counts.TryGetValue(status, out var count) ? count : 0;

    private static RuntimeHealthMetric Metric(string key, string label, double value, string unit) =>
        new(key, label, value, unit, unit == "%" ? $"{value:N1}%" : $"{value:N2} {unit}");

    private static RuntimeHealthMetric CountMetric(string key, string label, int value) =>
        new(key, label, value, "items", value.ToString("N0"));

    private static string MetricKey(string value)
    {
        var normalized = new string(value
            .Select(character => char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-')
            .ToArray())
            .Trim('-');
        return string.IsNullOrWhiteSpace(normalized) ? "transport" : normalized;
    }

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 1) return sorted[0];
        var position = (sorted.Count - 1) * percentile;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper) return sorted[lower];
        var fraction = position - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }

    private sealed record BacklogObservation(int Count, DateTime? OldestOnUtc);

    private sealed record ArtifactTopologyObservation(
        int Total,
        int Active,
        int Ready,
        int ActiveReady,
        int Failed,
        int Retired);

    private sealed record IngressTopologyObservation(
        int Total,
        int Active,
        int Triggers,
        int Backchannels);

    private sealed record IngressTopologyRow(
        bool IsActive,
        IngressKind Kind,
        IngressTransport Transport,
        int Count);

    private sealed record ActiveInstanceObservation(
        OrchestrationInstanceStatus Status,
        int Count,
        DateTime OldestStartedOnUtc);

    private sealed record CompletionRow(
        OrchestrationInstanceStatus Status,
        DateTime StartedOnUtc,
        DateTime? CompletedOnUtc,
        DateTime? FailedOnUtc,
        DateTime? CompensatedOnUtc,
        DateTime? StoppedOnUtc)
    {
        public DateTime? EndedOnUtc => CompletedOnUtc ?? CompensatedOnUtc ?? FailedOnUtc ?? StoppedOnUtc;
    }
}
