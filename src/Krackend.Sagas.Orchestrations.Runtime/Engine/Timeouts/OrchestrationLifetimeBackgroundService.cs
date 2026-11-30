using Krackend.Sagas.Orchestrations.Runtime.Operations;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;

internal sealed class OrchestrationLifetimeBackgroundService(
    IServiceScopeFactory scopes,
    IOptionsMonitor<OrchestrationTimeoutOptions> options,
    ILogger<OrchestrationLifetimeBackgroundService> logger,
    IRuntimeBackgroundServiceHealthRegistry health = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backfillComplete = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            health?.Configure("lifetime", "Instance lifetime and archive retirement", options.CurrentValue.Enabled);
            try
            {
                if (options.CurrentValue.Enabled)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var admission = scope.ServiceProvider.GetService<IRuntimeAdmissionController>();
                    if (admission is null || admission.CanAccept(RuntimeAdmissionOperation.TimeoutProcessing))
                    {
                        health?.Started("lifetime");
                        if (!backfillComplete)
                            backfillComplete = await scope.ServiceProvider.GetRequiredService<OrchestrationLifetimeBackfill>()
                                .ProcessAsync(stoppingToken);
                        var processed = await scope.ServiceProvider.GetRequiredService<OrchestrationLifetimeProcessor>()
                            .ProcessAsync(DateTime.UtcNow, stoppingToken);
                        logger.LogInformation("Orchestration lifetime scan moved {InstanceCount} instance(s) to idle.", processed);
                        var retired = await scope.ServiceProvider.GetRequiredService<ArchivedRecoveryRetirementProcessor>()
                            .ProcessAsync(stoppingToken);
                        logger.LogInformation("Archived recovery scan retired {ArtifactCount} backchannel(s).", retired);
                        health?.Succeeded("lifetime", processed + retired,
                            $"Moved {processed:N0} expired instances to idle and retired {retired:N0} archived backchannels.");
                    }
                    else health?.Deferred("lifetime", "Lifetime processing is currently rejected by admission control.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                health?.Failed("lifetime", error);
                logger.LogError(error, "Could not scan orchestration instance lifetimes.");
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.CurrentValue.InstanceLifetimeScanIntervalSeconds)), stoppingToken);
        }
    }
}
