#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class RuntimeHealthSnapshotProvider(
    IServiceScopeFactory scopes,
    IOptionsMonitor<RuntimeHealthOptions> options,
    TimeProvider clock,
    RuntimeForegroundActivity foregroundActivity,
    RuntimeHealthHistoryBuffer historyBuffer,
    ILogger<RuntimeHealthSnapshotProvider> logger) : IRuntimeHealthSnapshotProvider
{
    private readonly object _incidentGate = new();
    private RuntimeHealthSnapshot _current = RuntimeHealthSnapshot.Starting(clock.GetUtcNow().UtcDateTime);
    private IReadOnlyDictionary<string, RuntimeHealthComponentSnapshot> _previousComponents =
        new Dictionary<string, RuntimeHealthComponentSnapshot>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, RuntimeHealthContribution> _previousContributions =
        new Dictionary<string, RuntimeHealthContribution>(StringComparer.Ordinal);
    private readonly LinkedList<RuntimeHealthIncidentSnapshot> _incidents = new();
    private readonly LinkedList<RuntimeHealthActivitySample> _activity = new();
    private readonly LinkedList<RuntimeHealthHeartbeatSample> _heartbeats = new();
    private readonly LinkedList<RuntimeHealthTrafficSample> _traffic = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public RuntimeHealthSnapshot Current => Volatile.Read(ref _current);

    public async Task<RuntimeHealthSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            var currentOptions = options.CurrentValue;
            var observedOnUtc = clock.GetUtcNow().UtcDateTime;
            var context = new RuntimeHealthCollectionContext(observedOnUtc, currentOptions);
            var components = new List<RuntimeHealthComponentSnapshot>();
            var incidents = new List<RuntimeHealthIncidentSnapshot>();
            var nextContributions = new Dictionary<string, RuntimeHealthContribution>(StringComparer.Ordinal);

            await using var scope = scopes.CreateAsyncScope();
            foreach (var contributor in scope.ServiceProvider.GetServices<IRuntimeHealthContributor>())
            {
                var foregroundSensitive = contributor is IRuntimeForegroundSensitiveHealthContributor;
                var quietPeriod = TimeSpan.FromMilliseconds(Math.Clamp(
                    currentOptions.ForegroundQuietPeriodMilliseconds, 0, 60_000));
                if (foregroundSensitive && foregroundActivity.ShouldYieldRecovery(quietPeriod))
                {
                    ReusePreviousContribution(contributor.Name, components, nextContributions);
                    continue;
                }

                using var timeout = foregroundSensitive
                    ? foregroundActivity.CreateForegroundInterruptSource(cancellationToken)
                    : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(
                    currentOptions.ContributorTimeoutSeconds, 1, 60)));
                try
                {
                    var contribution = await contributor.CollectAsync(context, timeout.Token);
                    components.AddRange(contribution.Components);
                    nextContributions[contributor.Name] = contribution;
                    if (contribution.Incidents is not null)
                        incidents.AddRange(contribution.Incidents);
                }
                catch (OperationCanceledException) when (
                    !cancellationToken.IsCancellationRequested &&
                    foregroundSensitive &&
                    foregroundActivity.ShouldYieldRecovery(quietPeriod))
                {
                    ReusePreviousContribution(contributor.Name, components, nextContributions);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    var failed = new RuntimeHealthContribution([
                        FailedContributor(contributor.Name, observedOnUtc,
                            "Health collection exceeded its configured timeout.")]);
                    components.AddRange(failed.Components);
                    nextContributions[contributor.Name] = failed;
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Runtime health contributor {Contributor} failed.", contributor.Name);
                    var failed = new RuntimeHealthContribution([
                        FailedContributor(contributor.Name, observedOnUtc, exception.Message)]);
                    components.AddRange(failed.Components);
                    nextContributions[contributor.Name] = failed;
                }
            }

            components = components
                .GroupBy(component => component.Key, StringComparer.Ordinal)
                .Select(group => group.Last())
                .OrderBy(component => component.Category, StringComparer.Ordinal)
                .ThenBy(component => component.Name, StringComparer.Ordinal)
                .ToList();

            CaptureTransitions(components, observedOnUtc, incidents, currentOptions.MaximumIncidents);
            CaptureActivity(components, observedOnUtc, currentOptions.MaximumActivitySamples);
            var status = AggregateStatus(components);
            var heartbeat = CaptureHeartbeat(components, status, observedOnUtc, currentOptions.MaximumActivitySamples);
            var traffic = CaptureTraffic(components, observedOnUtc, currentOptions.MaximumActivitySamples);
            var resources = CaptureResources(components, observedOnUtc);
            historyBuffer.Publish(heartbeat, traffic, resources);
            var reason = AggregateReason(status, components);
            var snapshot = new RuntimeHealthSnapshot(
                observedOnUtc,
                status,
                reason,
                components,
                SnapshotIncidents(currentOptions.MaximumIncidents),
                SnapshotActivity(),
                SnapshotHeartbeats(),
                SnapshotTraffic());
            Volatile.Write(ref _current, snapshot);
            _previousComponents = components.ToDictionary(component => component.Key, StringComparer.Ordinal);
            _previousContributions = nextContributions;
            return snapshot;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void ReusePreviousContribution(
        string contributorName,
        ICollection<RuntimeHealthComponentSnapshot> components,
        IDictionary<string, RuntimeHealthContribution> nextContributions)
    {
        if (!_previousContributions.TryGetValue(contributorName, out var previous))
            return;

        foreach (var component in previous.Components)
            components.Add(component);
        nextContributions[contributorName] = previous;
    }

    private void CaptureTransitions(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components,
        DateTime observedOnUtc,
        IReadOnlyCollection<RuntimeHealthIncidentSnapshot> explicitIncidents,
        int maximumIncidents)
    {
        lock (_incidentGate)
        {
            foreach (var incident in explicitIncidents.OrderBy(item => item.OccurredOnUtc))
                _incidents.AddFirst(incident);

            foreach (var component in components)
            {
                if (!_previousComponents.TryGetValue(component.Key, out var previous) ||
                    previous.Status == component.Status)
                    continue;

                _incidents.AddFirst(new RuntimeHealthIncidentSnapshot(
                    $"{component.Key}:{observedOnUtc:O}",
                    component.Status,
                    $"{component.Name} changed from {previous.Status} to {component.Status}." +
                    (string.IsNullOrWhiteSpace(component.Summary) ? string.Empty : $" {component.Summary}"),
                    observedOnUtc,
                    component.Key));
            }

            while (_incidents.Count > Math.Clamp(maximumIncidents, 1, 1_000))
                _incidents.RemoveLast();
        }
    }

    private IReadOnlyCollection<RuntimeHealthIncidentSnapshot> SnapshotIncidents(int maximumIncidents)
    {
        lock (_incidentGate)
            return _incidents.Take(Math.Clamp(maximumIncidents, 1, 1_000)).ToArray();
    }

    private void CaptureActivity(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components,
        DateTime observedOnUtc,
        int maximumSamples)
    {
        var pipeline = FindComponent(components, "pipeline:instances");
        var active = Metric(pipeline, "created") + Metric(pipeline, "running") +
            Metric(pipeline, "compensating");
        var backlog = Metric(FindComponent(components, "backlog:dispatch"), "pending") +
            Metric(FindComponent(components, "backlog:backchannel"), "pending") +
            Metric(FindComponent(components, "backlog:timeouts"), "pending") +
            Metric(FindComponent(components, "backlog:cancellation"), "pending");
        var stalled = Metric(FindComponent(components, "recovery:stalled"), "candidates");
        var p95 = NullableMetric(FindComponent(components, "performance:completion-sla"), "p95");

        _activity.AddLast(new RuntimeHealthActivitySample(
            observedOnUtc, active, backlog, stalled, p95));
        while (_activity.Count > Math.Clamp(maximumSamples, 30, 1_440))
            _activity.RemoveFirst();
    }

    private IReadOnlyCollection<RuntimeHealthActivitySample> SnapshotActivity() => _activity.ToArray();

    private RuntimeHealthHeartbeatSample CaptureHeartbeat(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components,
        RuntimeHealthStatus status,
        DateTime observedOnUtc,
        int maximumSamples)
    {
        var heartbeat = new RuntimeHealthHeartbeatSample(
            observedOnUtc,
            status,
            components.Select(component => new RuntimeHealthHeartbeatSignal(
                component.Key,
                component.Name,
                component.Category,
                component.Status)).ToArray());
        _heartbeats.AddLast(heartbeat);
        while (_heartbeats.Count > Math.Clamp(maximumSamples, 30, 1_440))
            _heartbeats.RemoveFirst();
        return heartbeat;
    }

    private IReadOnlyCollection<RuntimeHealthHeartbeatSample> SnapshotHeartbeats() =>
        _heartbeats.ToArray();

    private RuntimeHealthTrafficSample? CaptureTraffic(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components,
        DateTime observedOnUtc,
        int maximumSamples)
    {
        var traffic = FindComponent(components, "traffic:runtime");
        if (traffic is null) return null;

        var sample = new RuntimeHealthTrafficSample(
            observedOnUtc,
            Metric(traffic, "messages.trigger.received"),
            Metric(traffic, "messages.trigger.processed"),
            Metric(traffic, "messages.backchannel.received"),
            Metric(traffic, "messages.backchannel.processed"),
            Metric(traffic, "events.published"),
            Metric(traffic, "tasks.dispatched"),
            Metric(traffic, "tasks.retried"),
            Metric(traffic, "tasks.processed"),
            Metric(traffic, "tasks.failed"));
        _traffic.AddLast(sample);
        while (_traffic.Count > Math.Clamp(maximumSamples, 30, 1_440))
            _traffic.RemoveFirst();
        return sample;
    }

    private IReadOnlyCollection<RuntimeHealthTrafficSample> SnapshotTraffic() => _traffic.ToArray();

    private static RuntimeHealthResourceSample? CaptureResources(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components,
        DateTime observedOnUtc)
    {
        var resources = FindComponent(components, "resources:process");
        if (resources is null) return null;

        return new RuntimeHealthResourceSample(
            observedOnUtc,
            Metric(resources, "process.cpu"),
            (long)Metric(resources, "process.working-set"),
            (long)Metric(resources, "process.private-memory"),
            (long)Metric(resources, "gc.heap"),
            (long)Metric(resources, "gc.total-available-memory"),
            (int)Metric(resources, "threadpool.available-workers"),
            (int)Metric(resources, "threadpool.maximum-workers"),
            (int)Metric(resources, "threadpool.available-io"),
            (int)Metric(resources, "threadpool.maximum-io"),
            (long)Metric(resources, "threadpool.pending"));
    }

    private static RuntimeHealthComponentSnapshot? FindComponent(
        IEnumerable<RuntimeHealthComponentSnapshot> components,
        string key) => components.FirstOrDefault(component =>
            string.Equals(component.Key, key, StringComparison.Ordinal));

    private static double Metric(RuntimeHealthComponentSnapshot? component, string key) =>
        NullableMetric(component, key) ?? 0;

    private static double? NullableMetric(RuntimeHealthComponentSnapshot? component, string key) =>
        component?.Values.FirstOrDefault(metric => string.Equals(metric.Key, key, StringComparison.Ordinal))?.Value;

    private static RuntimeHealthComponentSnapshot FailedContributor(
        string name,
        DateTime observedOnUtc,
        string reason) => new(
        $"collector:{name}",
        name,
        "Collector",
        RuntimeHealthStatus.Degraded,
        RuntimeHealthCriticality.Optional,
        reason,
        LastFailureOnUtc: observedOnUtc);

    private static RuntimeHealthStatus AggregateStatus(
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components)
    {
        if (components.Count == 0) return RuntimeHealthStatus.Unknown;
        if (components.Any(component => component.Status == RuntimeHealthStatus.Closed))
            return RuntimeHealthStatus.Closed;
        if (components.Any(component => component.Criticality == RuntimeHealthCriticality.Critical &&
                                        component.Status == RuntimeHealthStatus.Unhealthy))
            return RuntimeHealthStatus.Unhealthy;
        if (components.Any(component => component.Status == RuntimeHealthStatus.Recovering))
            return RuntimeHealthStatus.Recovering;
        if (components.Any(component => component.Status is RuntimeHealthStatus.Degraded or RuntimeHealthStatus.Unhealthy))
            return RuntimeHealthStatus.Degraded;
        if (components.All(component => component.Status == RuntimeHealthStatus.Starting))
            return RuntimeHealthStatus.Starting;
        if (components.All(component => component.Status == RuntimeHealthStatus.Unknown ||
                                        component.Criticality == RuntimeHealthCriticality.Informational))
            return RuntimeHealthStatus.Unknown;
        return RuntimeHealthStatus.Healthy;
    }

    private static string? AggregateReason(
        RuntimeHealthStatus status,
        IReadOnlyCollection<RuntimeHealthComponentSnapshot> components)
    {
        if (status == RuntimeHealthStatus.Healthy) return null;
        var affected = components
            .Where(component => component.Status is RuntimeHealthStatus.Closed
                or RuntimeHealthStatus.Unhealthy
                or RuntimeHealthStatus.Degraded
                or RuntimeHealthStatus.Recovering)
            .Take(3)
            .Select(component => component.Name)
            .ToArray();
        return affected.Length == 0
            ? "No conclusive functional signal is available yet."
            : $"Affected components: {string.Join(", ", affected)}.";
    }
}
