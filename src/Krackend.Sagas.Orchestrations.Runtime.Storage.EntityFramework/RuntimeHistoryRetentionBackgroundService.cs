using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Krackend.Sagas.Orchestrations.Runtime.Health;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework;

internal sealed class RuntimeHistoryRetentionBackgroundService(
    IServiceScopeFactory scopes,
    IOptionsMonitor<RuntimeHistoryRetentionOptions> options,
    TimeProvider clock,
    ILogger<RuntimeHistoryRetentionBackgroundService> logger,
    IRuntimeBackgroundServiceHealthRegistry health = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        health?.Configure("history-retention", "Runtime history retention", options.CurrentValue.Enabled);
        if (!options.CurrentValue.Enabled) return;
        await Task.Delay(
            TimeSpan.FromSeconds(Math.Clamp(options.CurrentValue.InitialDelaySeconds, 1, 3_600)),
            clock,
            stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var current = options.CurrentValue;
            health?.Configure("history-retention", "Runtime history retention", current.Enabled);
            if (current.Enabled)
            {
                try
                {
                    health?.Started("history-retention");
                    await SweepAsync(current, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    health?.Failed("history-retention", exception);
                    logger.LogWarning(exception, "Runtime history retention sweep failed.");
                }
            }

            await Task.Delay(
                TimeSpan.FromSeconds(Math.Clamp(current.SweepIntervalSeconds, 10, 86_400)),
                clock,
                stoppingToken);
        }
    }

    private async Task SweepAsync(RuntimeHistoryRetentionOptions current, CancellationToken cancellationToken)
    {
        var batchSize = Math.Clamp(current.BatchSize, 1, 5_000);
        var cutoff = clock.GetUtcNow().UtcDateTime.AddHours(-Math.Clamp(current.CompletedRetentionHours, 1, 87_600));
        var removedInstances = 0;
        var removedRows = 0;
        for (var batch = 0; batch < Math.Clamp(current.MaxBatchesPerSweep, 1, 100); batch++)
        {
            using var scope = scopes.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IRuntimeHistoryRetentionProcessor>()
                .ProcessAsync(cutoff, batchSize, cancellationToken);
            removedInstances += result.RemovedInstances;
            removedRows += result.RemovedRows;
            if (result.CandidateInstances < batchSize) break;
            await Task.Yield();
        }

        if (removedInstances > 0)
        {
            logger.LogInformation(
                "Runtime history retention removed {InstanceCount} successful execution graph(s) and {RowCount} total row(s).",
                removedInstances,
                removedRows);
        }
        health?.Succeeded("history-retention", removedRows,
            $"Removed {removedInstances:N0} terminal execution graphs and {removedRows:N0} durable rows.");
    }
}
