using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class RuntimeHealthCollectorBackgroundService(
    IRuntimeHealthSnapshotProvider snapshots,
    IOptionsMonitor<RuntimeHealthOptions> options,
    TimeProvider clock,
    ILogger<RuntimeHealthCollectorBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var current = options.CurrentValue;
            try
            {
                // Do not compete with startup, warm-up, or the first intake burst. Health is an
                // eventually consistent diagnostic snapshot and can safely start one cadence late.
                await Task.Delay(
                    TimeSpan.FromSeconds(Math.Clamp(current.CollectionIntervalSeconds, 1, 300)),
                    clock,
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            current = options.CurrentValue;
            if (current.Enabled)
            {
                try
                {
                    await snapshots.RefreshAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Runtime health snapshot collection failed.");
                }
            }
        }
    }
}
