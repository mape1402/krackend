#nullable enable

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class RuntimeLogIncidentProjectionBackgroundService(
    RuntimeLogIncidentBuffer buffer,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptionsMonitor<RuntimeHealthOptions> options,
    ILogger<RuntimeLogIncidentProjectionBackgroundService> logger) : BackgroundService
{
    private readonly Dictionary<string, RuntimeLogIncidentWrite> _pending = new(StringComparer.Ordinal);
    private DateTime _lastTrimOnUtc;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var interval = Math.Clamp(options.CurrentValue.LogIncidentFlushIntervalSeconds, 2, 60);
                await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken);
                Drain();
                await FlushAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            Drain();
            try { await FlushAsync(CancellationToken.None); }
            catch { /* Normal log sinks already report the earlier projection failure. */ }
        }
    }

    private void Drain()
    {
        while (buffer.Reader.TryRead(out var incident))
        {
            buffer.MarkRead();
            var minute = AlignMinute(incident.ObservedOnUtc);
            var key = $"{incident.ReplicaBootId}|{minute.Ticks}|{incident.Fingerprint}";
            if (_pending.TryGetValue(key, out var current))
            {
                _pending[key] = current with
                {
                    Message = incident.Message,
                    FirstSeenOnUtc = current.FirstSeenOnUtc < incident.ObservedOnUtc
                        ? current.FirstSeenOnUtc
                        : incident.ObservedOnUtc,
                    LastSeenOnUtc = current.LastSeenOnUtc > incident.ObservedOnUtc
                        ? current.LastSeenOnUtc
                        : incident.ObservedOnUtc,
                    Occurrences = current.Occurrences + 1
                };
                continue;
            }

            _pending[key] = new RuntimeLogIncidentWrite(
                minute,
                incident.Fingerprint,
                incident.Severity,
                incident.Category,
                incident.EventId,
                incident.EventName,
                incident.MessageTemplate,
                incident.Message,
                incident.ExceptionType,
                incident.ReplicaId,
                incident.ReplicaBootId,
                incident.ObservedOnUtc,
                incident.ObservedOnUtc,
                1);
        }
    }

    private async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (_pending.Count == 0) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IRuntimeLogIncidentStore>();
            await store.WriteAsync(_pending.Values.ToArray(), cancellationToken);
            _pending.Clear();

            var now = clock.GetUtcNow().UtcDateTime;
            if (now - _lastTrimOnUtc >= TimeSpan.FromHours(6))
            {
                var retention = Math.Clamp(options.CurrentValue.LogIncidentRetentionDays, 1, 365);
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
            logger.LogWarning(exception, "Runtime log incident projection failed; log capture remains non-blocking.");
        }
    }

    private static DateTime AlignMinute(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Utc);
}
