#nullable enable

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Result returned by a host-specific end-to-end runtime pulse.</summary>
public sealed record RuntimeFunctionalPulseResult(
    bool Succeeded,
    string? Summary = null,
    IReadOnlyDictionary<string, double>? TimingsMilliseconds = null);

/// <summary>
/// Executes a synthetic end-to-end orchestration selected by the host. Implementations should tag
/// generated instances as health pulses and give them short retention so business metrics remain clean.
/// </summary>
public interface IRuntimeFunctionalPulseExecutor
{
    ValueTask<RuntimeFunctionalPulseResult> ExecuteAsync(CancellationToken cancellationToken = default);
}

internal sealed class RuntimeFunctionalPulseState
{
    private RuntimeFunctionalPulseSnapshot _current = RuntimeFunctionalPulseSnapshot.Disabled;
    public RuntimeFunctionalPulseSnapshot Current => Volatile.Read(ref _current);
    public void Set(RuntimeFunctionalPulseSnapshot snapshot) => Volatile.Write(ref _current, snapshot);
}

internal sealed record RuntimeFunctionalPulseSnapshot(
    bool Enabled,
    bool ExecutorAvailable,
    bool IsRunning,
    bool? LastSucceeded,
    DateTime? LastStartedOnUtc,
    DateTime? LastCompletedOnUtc,
    double? LastDurationMilliseconds,
    string? Summary,
    IReadOnlyDictionary<string, double> Timings)
{
    public static RuntimeFunctionalPulseSnapshot Disabled { get; } = new(
        false, false, false, null, null, null, null,
        "Functional pulse is disabled by host configuration.",
        new Dictionary<string, double>(StringComparer.Ordinal));
}

internal sealed class RuntimeFunctionalPulseBackgroundService(
    IServiceScopeFactory scopes,
    RuntimeFunctionalPulseState state,
    IOptionsMonitor<RuntimeHealthOptions> options,
    TimeProvider clock,
    ILogger<RuntimeFunctionalPulseBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var current = options.CurrentValue;
            if (!current.FunctionalPulseEnabled)
            {
                state.Set(RuntimeFunctionalPulseSnapshot.Disabled);
            }
            else
            {
                await RunAsync(current, stoppingToken);
            }

            await Task.Delay(
                TimeSpan.FromSeconds(Math.Clamp(current.FunctionalPulseIntervalSeconds, 5, 86_400)),
                clock,
                stoppingToken);
        }
    }

    private async Task RunAsync(RuntimeHealthOptions options, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetService<IRuntimeFunctionalPulseExecutor>();
        if (executor is null)
        {
            state.Set(new RuntimeFunctionalPulseSnapshot(
                true, false, false, null, null, null, null,
                "Functional pulse is enabled but the host did not register an executor.",
                new Dictionary<string, double>(StringComparer.Ordinal)));
            return;
        }

        var started = clock.GetUtcNow().UtcDateTime;
        var timestamp = clock.GetTimestamp();
        state.Set(new RuntimeFunctionalPulseSnapshot(
            true, true, true, state.Current.LastSucceeded, started,
            state.Current.LastCompletedOnUtc, state.Current.LastDurationMilliseconds,
            "Functional pulse is running.", state.Current.Timings));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.FunctionalPulseTimeoutSeconds, 1, 300)));
        try
        {
            var result = await executor.ExecuteAsync(timeout.Token);
            state.Set(new RuntimeFunctionalPulseSnapshot(
                true, true, false, result.Succeeded, started, clock.GetUtcNow().UtcDateTime,
                clock.GetElapsedTime(timestamp).TotalMilliseconds,
                result.Summary,
                result.TimingsMilliseconds ?? new Dictionary<string, double>(StringComparer.Ordinal)));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            state.Set(new RuntimeFunctionalPulseSnapshot(
                true, true, false, false, started, clock.GetUtcNow().UtcDateTime,
                clock.GetElapsedTime(timestamp).TotalMilliseconds,
                "Functional pulse exceeded its timeout.",
                new Dictionary<string, double>(StringComparer.Ordinal)));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Runtime functional pulse failed.");
            state.Set(new RuntimeFunctionalPulseSnapshot(
                true, true, false, false, started, clock.GetUtcNow().UtcDateTime,
                clock.GetElapsedTime(timestamp).TotalMilliseconds,
                exception.Message,
                new Dictionary<string, double>(StringComparer.Ordinal)));
        }
    }
}

internal sealed class FunctionalPulseRuntimeHealthContributor(
    RuntimeFunctionalPulseState state) : IRuntimeHealthContributor
{
    public string Name => "Functional pulse";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var pulse = state.Current;
        var status = !pulse.Enabled
            ? RuntimeHealthStatus.Unknown
            : !pulse.ExecutorAvailable
                ? RuntimeHealthStatus.Degraded
                : pulse.IsRunning
                    ? pulse.LastSucceeded == true
                        ? RuntimeHealthStatus.Healthy
                        : RuntimeHealthStatus.Starting
                    : pulse.LastSucceeded switch
                    {
                        true => RuntimeHealthStatus.Healthy,
                        false => RuntimeHealthStatus.Unhealthy,
                        _ => RuntimeHealthStatus.Starting
                    };
        var metrics = new List<RuntimeHealthMetric>
        {
            new("duration", "End-to-end duration", pulse.LastDurationMilliseconds, "ms")
        };
        metrics.AddRange(pulse.Timings.Select(timing =>
            new RuntimeHealthMetric($"stage:{timing.Key}", timing.Key, timing.Value, "ms")));
        var component = new RuntimeHealthComponentSnapshot(
            "pulse:functional",
            "End-to-end functional pulse",
            "Functional pulse",
            status,
            RuntimeHealthCriticality.Optional,
            pulse.Summary,
            pulse.LastSucceeded == true ? pulse.LastCompletedOnUtc : null,
            pulse.LastSucceeded == false ? pulse.LastCompletedOnUtc : null,
            metrics);
        return ValueTask.FromResult(new RuntimeHealthContribution([component]));
    }
}
