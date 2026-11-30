using Krackend.Sagas.Orchestrations.Runtime.Operations;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class OperationalRuntimeHealthContributor(
    IRuntimeOperationalStateProvider state,
    IRuntimeAdmissionController admission) : IRuntimeHealthContributor
{
    public string Name => "runtime-operations";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var operational = state.Current;
        var components = new List<RuntimeHealthComponentSnapshot>
        {
            new(
                "runtime:operations",
                "Runtime operations",
                "Overall",
                Map(operational.State),
                RuntimeHealthCriticality.Critical,
                operational.Reason,
                operational.State == RuntimeOperationalState.Closed ? null : operational.ObservedOnUtc,
                operational.State == RuntimeOperationalState.Closed ? operational.ObservedOnUtc : null,
                Enum.GetValues<RuntimeAdmissionOperation>()
                    .Select(operation => new RuntimeHealthMetric(
                        $"admission.{operation}",
                        operation.ToString(),
                        admission.CanAccept(operation) ? 1 : 0,
                        "boolean",
                        admission.CanAccept(operation) ? "Open" : "Closed"))
                    .ToArray())
        };

        components.AddRange(operational.Dependencies.Select(dependency => new RuntimeHealthComponentSnapshot(
            $"dependency:{dependency.Name}",
            dependency.Name,
            "Dependencies",
            dependency.IsAvailable ? RuntimeHealthStatus.Healthy : RuntimeHealthStatus.Unhealthy,
            dependency.Kind == RuntimeDependencyKind.Critical
                ? RuntimeHealthCriticality.Critical
                : RuntimeHealthCriticality.Optional,
            dependency.Reason,
            dependency.IsAvailable ? operational.ObservedOnUtc : null,
            dependency.IsAvailable ? null : operational.ObservedOnUtc)));

        return ValueTask.FromResult(new RuntimeHealthContribution(components));
    }

    private static RuntimeHealthStatus Map(RuntimeOperationalState state) => state switch
    {
        RuntimeOperationalState.Healthy => RuntimeHealthStatus.Healthy,
        RuntimeOperationalState.Degraded => RuntimeHealthStatus.Degraded,
        RuntimeOperationalState.Recovering => RuntimeHealthStatus.Recovering,
        RuntimeOperationalState.Closed => RuntimeHealthStatus.Closed,
        _ => RuntimeHealthStatus.Unknown
    };
}
