using System.Diagnostics;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class ProcessRuntimeHealthContributor : IRuntimeHealthContributor
{
    private readonly object _gate = new();
    private TimeSpan _lastCpu;
    private DateTime _lastObservedOnUtc;

    public string Name => "runtime-process";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        using var process = Process.GetCurrentProcess();
        var cpu = CalculateCpu(process.TotalProcessorTime, context.ObservedOnUtc);
        ThreadPool.GetAvailableThreads(out var availableWorkers, out var availableIo);
        ThreadPool.GetMaxThreads(out var maximumWorkers, out var maximumIo);
        var memoryInfo = GC.GetGCMemoryInfo();
        var pending = ThreadPool.PendingWorkItemCount;
        var status = availableWorkers == 0 || availableIo == 0
            ? RuntimeHealthStatus.Degraded
            : RuntimeHealthStatus.Healthy;

        var component = new RuntimeHealthComponentSnapshot(
            "resources:process",
            "Process resources",
            "Resources",
            status,
            RuntimeHealthCriticality.Optional,
            status == RuntimeHealthStatus.Degraded ? "The .NET thread pool has no immediately available workers." : null,
            status == RuntimeHealthStatus.Healthy ? context.ObservedOnUtc : null,
            status == RuntimeHealthStatus.Degraded ? context.ObservedOnUtc : null,
            new RuntimeHealthMetric[]
            {
                new("process.cpu", "CPU", cpu, "%"),
                new("process.working-set", "Working set", process.WorkingSet64, "bytes"),
                new("process.private-memory", "Private memory", process.PrivateMemorySize64, "bytes"),
                new("gc.heap", "Managed heap", GC.GetTotalMemory(false), "bytes"),
                new("gc.total-available-memory", "GC memory ceiling", memoryInfo.TotalAvailableMemoryBytes, "bytes"),
                new("threadpool.available-workers", "Available workers", availableWorkers, "threads"),
                new("threadpool.maximum-workers", "Maximum workers", maximumWorkers, "threads"),
                new("threadpool.available-io", "Available I/O", availableIo, "threads"),
                new("threadpool.maximum-io", "Maximum I/O", maximumIo, "threads"),
                new("threadpool.pending", "Pending work items", pending, "items"),
                new("process.uptime", "Uptime", (context.ObservedOnUtc - process.StartTime.ToUniversalTime()).TotalSeconds, "seconds")
            });
        return ValueTask.FromResult(new RuntimeHealthContribution(new[] { component }));
    }

    private double? CalculateCpu(TimeSpan totalCpu, DateTime observedOnUtc)
    {
        lock (_gate)
        {
            if (_lastObservedOnUtc == default)
            {
                _lastCpu = totalCpu;
                _lastObservedOnUtc = observedOnUtc;
                return null;
            }

            var elapsed = observedOnUtc - _lastObservedOnUtc;
            var used = totalCpu - _lastCpu;
            _lastCpu = totalCpu;
            _lastObservedOnUtc = observedOnUtc;
            if (elapsed <= TimeSpan.Zero) return null;
            return Math.Clamp(used.TotalMilliseconds /
                              (elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100d, 0d, 100d);
        }
    }
}
