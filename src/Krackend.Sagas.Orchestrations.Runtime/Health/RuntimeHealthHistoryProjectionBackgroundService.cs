#nullable enable

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class RuntimeHealthHistoryProjectionBackgroundService(
    RuntimeHealthHistoryBuffer buffer,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptionsMonitor<RuntimeHealthOptions> options,
    ILogger<RuntimeHealthHistoryProjectionBackgroundService> logger) : BackgroundService
{
    private MinuteAccumulator? _current;
    private RuntimeHealthTrafficSample? _previousTraffic;
    private DateTime _lastTrimOnUtc;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var pulse in buffer.Reader.ReadAllAsync(stoppingToken))
            {
                var minute = AlignMinute(pulse.Heartbeat.ObservedOnUtc);
                if (_current is null || _current.MinuteUtc != minute)
                {
                    if (_current is not null)
                        await FlushAsync(_current, stoppingToken);
                    _current = new MinuteAccumulator(minute);
                }

                _current.Add(pulse, _previousTraffic);
                if (pulse.Traffic is not null)
                    _previousTraffic = pulse.Traffic;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (_current is not null)
            {
                try { await FlushAsync(_current, CancellationToken.None); }
                catch (Exception exception) { logger.LogWarning(exception, "Final runtime health history projection failed."); }
            }
        }
    }

    private async Task FlushAsync(MinuteAccumulator accumulator, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IRuntimeHealthHistoryStore>();
            await store.WriteAsync(accumulator.ToPoint(), cancellationToken);

            var now = clock.GetUtcNow().UtcDateTime;
            if (now - _lastTrimOnUtc >= TimeSpan.FromHours(6))
            {
                var retention = Math.Clamp(options.CurrentValue.HistoryRetentionDays, 1, 365);
                await store.TrimBeforeAsync(now.AddDays(-retention), cancellationToken);
                _lastTrimOnUtc = now;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Runtime health history projection failed; live health collection continues.");
        }
    }

    private static DateTime AlignMinute(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Utc);

    private sealed class MinuteAccumulator(DateTime minuteUtc)
    {
        private readonly Dictionary<string, RuntimeHealthHeartbeatSignal> _signals = new(StringComparer.Ordinal);
        private bool _hasStatus;

        public DateTime MinuteUtc { get; } = minuteUtc;
        public RuntimeHealthStatus Status { get; private set; } = RuntimeHealthStatus.Unknown;
        public long TriggerMessages { get; private set; }
        public long BackchannelMessages { get; private set; }
        public long EventsPublished { get; private set; }
        public long TasksDispatched { get; private set; }
        public long TaskRetries { get; private set; }
        public long TasksProcessed { get; private set; }
        public long TasksFailed { get; private set; }
        public RuntimeHealthResourceSample? Resources { get; private set; }

        public void Add(RuntimeHealthProjectionPulse pulse, RuntimeHealthTrafficSample? previousTraffic)
        {
            Status = _hasStatus ? Worst(Status, pulse.Heartbeat.Status) : pulse.Heartbeat.Status;
            _hasStatus = true;
            foreach (var signal in pulse.Heartbeat.Signals)
            {
                if (!_signals.TryGetValue(signal.Key, out var current) ||
                    Severity(signal.Status) > Severity(current.Status))
                    _signals[signal.Key] = signal;
            }

            if (pulse.Resources is not null)
                Resources = pulse.Resources;

            if (pulse.Traffic is null || previousTraffic is null) return;
            TriggerMessages += Delta(pulse.Traffic.TriggerMessagesProcessed, previousTraffic.TriggerMessagesProcessed);
            BackchannelMessages += Delta(pulse.Traffic.BackchannelMessagesProcessed, previousTraffic.BackchannelMessagesProcessed);
            EventsPublished += Delta(pulse.Traffic.EventsPublished, previousTraffic.EventsPublished);
            TasksDispatched += Delta(pulse.Traffic.TasksDispatched, previousTraffic.TasksDispatched);
            TaskRetries += Delta(pulse.Traffic.TaskRetries, previousTraffic.TaskRetries);
            TasksProcessed += Delta(pulse.Traffic.TasksProcessed, previousTraffic.TasksProcessed);
            TasksFailed += Delta(pulse.Traffic.TasksFailed, previousTraffic.TasksFailed);
        }

        public RuntimeHealthHistoryPoint ToPoint() => new(
            MinuteUtc,
            Status,
            _signals.Values.OrderBy(signal => signal.Key, StringComparer.Ordinal).ToArray(),
            TriggerMessages,
            BackchannelMessages,
            EventsPublished,
            TasksDispatched,
            TaskRetries,
            TasksProcessed,
            TasksFailed,
            Resources);

        private static long Delta(double current, double previous) =>
            current >= previous ? (long)Math.Round(current - previous) : 0;

        private static RuntimeHealthStatus Worst(RuntimeHealthStatus left, RuntimeHealthStatus right) =>
            Severity(right) > Severity(left) ? right : left;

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
    }
}
