#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Recovery;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed record RuntimeRecoveryHealthObservation(
    DateTime ObservedOnUtc,
    RuntimeReconciliationResult Result);

internal sealed class RuntimeRecoveryHealthState
{
    private RuntimeRecoveryHealthObservation? _current;
    public RuntimeRecoveryHealthObservation? Current => Volatile.Read(ref _current);
    public void Record(RuntimeReconciliationResult result, DateTime observedOnUtc) =>
        Volatile.Write(ref _current, new RuntimeRecoveryHealthObservation(observedOnUtc, result));
}

internal sealed class RecoveryRuntimeHealthContributor(RuntimeRecoveryHealthState state)
    : IRuntimeHealthContributor
{
    public string Name => "Runtime recovery";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var observation = state.Current;
        if (observation is null)
        {
            return ValueTask.FromResult(new RuntimeHealthContribution(
            [
                new RuntimeHealthComponentSnapshot(
                    "recovery:stalled", "Stalled progress", "Recovery",
                    RuntimeHealthStatus.Starting, RuntimeHealthCriticality.Critical,
                    "Waiting for the first bounded reconciliation cycle.")
            ]));
        }

        var result = observation.Result;
        var status = result.Skipped
            ? RuntimeHealthStatus.Degraded
            : result.InstancesObserved > 0
                ? RuntimeHealthStatus.Recovering
                : RuntimeHealthStatus.Healthy;
        var summary = result.Skipped
            ? result.Reason ?? "The last reconciliation cycle was skipped."
            : result.InstancesObserved == 0
                ? "The last reconciliation cycle found no stalled instances."
                : $"Observed {result.InstancesObserved:N0} candidates and advanced {result.InstancesAdvanced:N0}.";
        return ValueTask.FromResult(new RuntimeHealthContribution(
        [
            new RuntimeHealthComponentSnapshot(
                "recovery:stalled", "Stalled progress", "Recovery", status,
                RuntimeHealthCriticality.Critical, summary,
                LastSuccessOnUtc: status == RuntimeHealthStatus.Healthy ? observation.ObservedOnUtc : null,
                LastFailureOnUtc: status == RuntimeHealthStatus.Degraded ? observation.ObservedOnUtc : null,
                Metrics:
                [
                    new RuntimeHealthMetric("candidates", "Candidates", result.InstancesObserved, "instances"),
                    new RuntimeHealthMetric("advanced", "Advanced", result.InstancesAdvanced, "instances"),
                    new RuntimeHealthMetric("timeouts", "Timeouts", result.TimeoutsProcessed, "items"),
                    new RuntimeHealthMetric("deliveries", "Deliveries", result.DeliveriesRecovered, "items"),
                    new RuntimeHealthMetric("callbacks", "Callbacks", result.CallbacksRecovered, "items"),
                    new RuntimeHealthMetric("compensations", "Compensations", result.CompensationsRecovered, "items"),
                    new RuntimeHealthMetric("cancellations", "Cancellations", result.DispatchCancellationsReconciled, "items")
                ])
        ]));
    }
}
