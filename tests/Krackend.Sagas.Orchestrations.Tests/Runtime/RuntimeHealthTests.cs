using Krackend.Sagas.Orchestrations.Runtime.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

public sealed class RuntimeHealthTests
{
    [Fact]
    public async Task WarningCaptureIsSanitizedAndNeverCapturesInformationLogs()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        await using var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Tests.RuntimeComponent");

        logger.LogInformation("This message must not enter the incident projection.");
        logger.LogWarning("Dispatch failed token={Token} for {Item}", "super-secret", 42);

        var buffer = provider.GetRequiredService<RuntimeLogIncidentBuffer>();
        Assert.Equal(1, buffer.BufferedCount);
        Assert.True(buffer.Reader.TryRead(out var incident));
        buffer.MarkRead();
        Assert.Equal(RuntimeLogIncidentSeverity.Warning, incident.Severity);
        Assert.Equal("Tests.RuntimeComponent", incident.Category);
        Assert.DoesNotContain("super-secret", incident.Message, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", incident.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotProviderAggregatesContributorsAndRecordsStatusTransitions()
    {
        var contributor = new MutableContributor();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        services.AddSingleton<IRuntimeHealthContributor>(contributor);
        await using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<IRuntimeHealthSnapshotProvider>();

        var healthy = await health.RefreshAsync();
        Assert.Contains(healthy.Components, component =>
            component.Key == "test:functional" && component.Status == RuntimeHealthStatus.Healthy);

        contributor.Status = RuntimeHealthStatus.Unhealthy;
        var unhealthy = await health.RefreshAsync();
        Assert.Equal(RuntimeHealthStatus.Unhealthy, unhealthy.Status);
        Assert.Contains(unhealthy.Incidents, incident =>
            incident.ComponentKey == "test:functional" && incident.Status == RuntimeHealthStatus.Unhealthy);
    }

    [Fact]
    public async Task BackgroundRegistryIsReportedWithoutPerformingRemoteIo()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<IRuntimeBackgroundServiceHealthRegistry>();
        registry.Configure("recovery-test", "Recovery test", true);
        registry.Started("recovery-test");
        registry.Succeeded("recovery-test", 7, "Recovered seven items.");

        var snapshot = await provider.GetRequiredService<IRuntimeHealthSnapshotProvider>().RefreshAsync();
        var component = Assert.Single(snapshot.Components.Where(item => item.Key == "background:recovery-test"));
        Assert.Equal(RuntimeHealthStatus.Healthy, component.Status);
        Assert.Contains(component.Values, metric => metric.Key == "processed" && metric.Value == 7);
    }

    [Fact]
    public async Task SnapshotProviderKeepsBoundedActivitySamplesFromCollectedMetrics()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        services.AddSingleton<IRuntimeHealthContributor, ActivityContributor>();
        await using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<IRuntimeHealthSnapshotProvider>();

        await health.RefreshAsync();
        var snapshot = await health.RefreshAsync();

        Assert.Equal(2, snapshot.ActivitySamples.Count);
        var latest = snapshot.ActivitySamples.Last();
        Assert.Equal(7, latest.ActiveInstances);
        Assert.Equal(5, latest.BacklogItems);
        Assert.Equal(2, latest.StalledInstances);
        Assert.Equal(8.5, latest.CompletionP95Seconds);
    }

    [Fact]
    public async Task TrafficCountersAreSampledWithoutStorageIo()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        await using var provider = services.BuildServiceProvider();
        var counters = provider.GetRequiredService<RuntimeTrafficCounters>();

        Parallel.For(0, 1_000, _ =>
        {
            counters.RecordIngressReceived(IngressKind.Trigger, IngressTransport.Messaging);
            counters.RecordIngressProcessed(IngressKind.Trigger);
            counters.RecordEventPublished();
            counters.RecordTaskDispatched();
        });
        counters.RecordTaskRetry();
        counters.RecordIngressReceived(IngressKind.Backchannel, IngressTransport.Http);
        counters.RecordIngressProcessed(IngressKind.Backchannel);
        counters.RecordTaskProcessed(true);

        var snapshot = await provider.GetRequiredService<IRuntimeHealthSnapshotProvider>().RefreshAsync();
        var traffic = Assert.Single(snapshot.Components.Where(component => component.Key == "traffic:runtime"));
        Assert.Contains(traffic.Values, metric => metric.Key == "messages.trigger.processed" && metric.Value == 1_000);
        Assert.Contains(traffic.Values, metric => metric.Key == "messages.backchannel.processed" && metric.Value == 1);
        Assert.Contains(traffic.Values, metric => metric.Key == "events.published" && metric.Value == 1_000);
        Assert.Contains(traffic.Values, metric => metric.Key == "tasks.dispatched" && metric.Value == 1_000);
        Assert.Contains(traffic.Values, metric => metric.Key == "tasks.retried" && metric.Value == 1);
        Assert.Single(snapshot.TrafficSamples);
    }

    [Fact]
    public async Task SnapshotKeepsPulseByPulseComponentHealthHistory()
    {
        var contributor = new MutableContributor();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        services.AddSingleton<IRuntimeHealthContributor>(contributor);
        await using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<IRuntimeHealthSnapshotProvider>();

        await health.RefreshAsync();
        contributor.Status = RuntimeHealthStatus.Degraded;
        var snapshot = await health.RefreshAsync();

        Assert.Equal(2, snapshot.HeartbeatSamples.Count);
        Assert.Equal(RuntimeHealthStatus.Healthy,
            snapshot.HeartbeatSamples.First().Signals.Single(signal => signal.Key == "test:functional").Status);
        Assert.Equal(RuntimeHealthStatus.Degraded,
            snapshot.HeartbeatSamples.Last().Signals.Single(signal => signal.Key == "test:functional").Status);
    }

    [Fact]
    public async Task RunningBackgroundCycleDoesNotMakeRuntimeAppearToBeRecovering()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<IRuntimeBackgroundServiceHealthRegistry>();
        registry.Configure("projection-test", "Projection test", true);
        registry.Started("projection-test");

        var snapshot = await provider.GetRequiredService<IRuntimeHealthSnapshotProvider>().RefreshAsync();
        var component = Assert.Single(snapshot.Components.Where(item => item.Key == "background:projection-test"));
        Assert.Equal(RuntimeHealthStatus.Healthy, component.Status);
        Assert.NotEqual(RuntimeHealthStatus.Recovering, snapshot.Status);
    }

    [Fact]
    public async Task FunctionalPulseReportsFailureWithoutBlockingSnapshotReads()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        await using var provider = services.BuildServiceProvider();
        var state = provider.GetRequiredService<RuntimeFunctionalPulseState>();
        state.Set(new RuntimeFunctionalPulseSnapshot(
            true, true, false, false, DateTime.UtcNow.AddSeconds(-1), DateTime.UtcNow,
            1_100, "Synthetic orchestration failed.",
            new Dictionary<string, double> { ["dispatch"] = 450 }));

        var snapshot = await provider.GetRequiredService<IRuntimeHealthSnapshotProvider>().RefreshAsync();
        var component = Assert.Single(snapshot.Components.Where(item => item.Key == "pulse:functional"));
        Assert.Equal(RuntimeHealthStatus.Unhealthy, component.Status);
        Assert.Contains(component.Values, metric => metric.Key == "stage:dispatch" && metric.Value == 450);
    }

    [Fact]
    public void SnapshotSerializesOneCanonicalMetricCollection()
    {
        var component = new RuntimeHealthComponentSnapshot(
            "test", "Test", "Tests", RuntimeHealthStatus.Healthy,
            RuntimeHealthCriticality.Optional,
            Metrics: [new RuntimeHealthMetric("value", "Value", 1)]);

        var json = JsonSerializer.Serialize(component, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"values\"", json);
        Assert.DoesNotContain("\"metrics\"", json);
        Assert.Contains("\"status\":\"Healthy\"", json);
        Assert.Contains("\"criticality\":\"Optional\"", json);
    }

    [Fact]
    public async Task StorageContributorReusesItsSnapshotWhileForegroundWorkIsActive()
    {
        var contributor = new CountingForegroundContributor();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        services.AddSingleton<IRuntimeHealthContributor>(contributor);
        await using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<IRuntimeHealthSnapshotProvider>();
        await health.RefreshAsync();

        using (provider.GetRequiredService<RuntimeForegroundActivity>().Enter())
        {
            var snapshot = await health.RefreshAsync();
            Assert.Contains(snapshot.Components, component => component.Key == "test:storage");
        }

        Assert.Equal(1, contributor.Collections);
    }

    [Fact]
    public async Task StorageCollectionAlreadyInProgressYieldsWhenForegroundWorkStarts()
    {
        var contributor = new InterruptibleForegroundContributor();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKrackendOrchestrationsRuntime();
        services.AddSingleton<IRuntimeHealthContributor>(contributor);
        await using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<IRuntimeHealthSnapshotProvider>();
        await health.RefreshAsync();

        contributor.BlockNextCollection = true;
        var refresh = health.RefreshAsync();
        await contributor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        using (provider.GetRequiredService<RuntimeForegroundActivity>().Enter())
            await refresh.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, contributor.Collections);
        Assert.Contains(health.Current.Components, component => component.Key == "test:interruptible-storage");
    }

    private sealed class MutableContributor : IRuntimeHealthContributor
    {
        public string Name => "test";
        public RuntimeHealthStatus Status { get; set; } = RuntimeHealthStatus.Healthy;

        public ValueTask<RuntimeHealthContribution> CollectAsync(
            RuntimeHealthCollectionContext context,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(new RuntimeHealthContribution(
            [new RuntimeHealthComponentSnapshot(
                "test:functional", "Functional test", "Tests", Status,
                RuntimeHealthCriticality.Critical, "Synthetic test signal.")]));
    }

    private sealed class ActivityContributor : IRuntimeHealthContributor
    {
        public string Name => "activity";

        public ValueTask<RuntimeHealthContribution> CollectAsync(
            RuntimeHealthCollectionContext context,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(new RuntimeHealthContribution(
            [
                Component("pipeline:instances", "Pipeline", [
                    new RuntimeHealthMetric("created", "Created", 1),
                    new RuntimeHealthMetric("running", "Running", 4),
                    new RuntimeHealthMetric("compensating", "Compensating", 2)]),
                Component("backlog:dispatch", "Dispatch", [new RuntimeHealthMetric("pending", "Pending", 2)]),
                Component("backlog:backchannel", "Backchannel", [new RuntimeHealthMetric("pending", "Pending", 1)]),
                Component("backlog:timeouts", "Timeouts", [new RuntimeHealthMetric("pending", "Pending", 1)]),
                Component("backlog:cancellation", "Cancellation", [new RuntimeHealthMetric("pending", "Pending", 1)]),
                Component("recovery:stalled", "Recovery", [new RuntimeHealthMetric("candidates", "Candidates", 2)]),
                Component("performance:completion-sla", "Performance", [new RuntimeHealthMetric("p95", "p95", 8.5)])
            ]));

        private static RuntimeHealthComponentSnapshot Component(
            string key,
            string category,
            IReadOnlyCollection<RuntimeHealthMetric> metrics) => new(
            key, key, category, RuntimeHealthStatus.Healthy,
            RuntimeHealthCriticality.Optional, Metrics: metrics);
    }

    private sealed class CountingForegroundContributor : IRuntimeForegroundSensitiveHealthContributor
    {
        public string Name => "test-storage";
        public int Collections { get; private set; }

        public ValueTask<RuntimeHealthContribution> CollectAsync(
            RuntimeHealthCollectionContext context,
            CancellationToken cancellationToken = default)
        {
            Collections++;
            return ValueTask.FromResult(new RuntimeHealthContribution(
            [
                new RuntimeHealthComponentSnapshot(
                    "test:storage", "Storage", "Tests", RuntimeHealthStatus.Healthy,
                    RuntimeHealthCriticality.Optional)
            ]));
        }
    }

    private sealed class InterruptibleForegroundContributor : IRuntimeForegroundSensitiveHealthContributor
    {
        public string Name => "test-interruptible-storage";
        public int Collections { get; private set; }
        public bool BlockNextCollection { get; set; }
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<RuntimeHealthContribution> CollectAsync(
            RuntimeHealthCollectionContext context,
            CancellationToken cancellationToken = default)
        {
            Collections++;
            if (BlockNextCollection)
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return new RuntimeHealthContribution(
            [
                new RuntimeHealthComponentSnapshot(
                    "test:interruptible-storage", "Interruptible storage", "Tests",
                    RuntimeHealthStatus.Healthy, RuntimeHealthCriticality.Optional)
            ]);
        }
    }
}
