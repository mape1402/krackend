using Krackend.Sagas.Orchestrations.Runtime.Replication;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

internal sealed class ReplicaRuntimeHealthContributor(IRuntimeReplicaDiagnostics diagnostics)
    : IRuntimeHealthContributor
{
    public string Name => "runtime-replicas";

    public ValueTask<RuntimeHealthContribution> CollectAsync(
        RuntimeHealthCollectionContext context,
        CancellationToken cancellationToken = default)
    {
        var snapshot = diagnostics.Current;
        var membershipSupported = snapshot.Capabilities.HasFlag(RuntimeReplicaProviderCapabilities.Membership);
        var alive = snapshot.Members.Count(member => member.Status == RuntimeReplicaMemberStatus.Alive);
        var suspect = snapshot.Members.Count(member => member.Status == RuntimeReplicaMemberStatus.Suspect);
        var dead = snapshot.Members.Count(member => member.Status == RuntimeReplicaMemberStatus.Dead);
        var left = snapshot.Members.Count(member => member.Status == RuntimeReplicaMemberStatus.Left);
        var status = !snapshot.IsConfigured
            ? RuntimeHealthStatus.Healthy
            : !snapshot.IsConnected
                ? RuntimeHealthStatus.Degraded
                : suspect > 0 ? RuntimeHealthStatus.Degraded : RuntimeHealthStatus.Healthy;

        var metrics = new List<RuntimeHealthMetric>
        {
            new("replicas.alive", "Alive", alive, "replicas"),
            new("replicas.suspect", "Suspect", suspect, "replicas"),
            new("replicas.dead", "Dead", dead, "replicas"),
            new("replicas.left", "Left", left, "replicas"),
            new("replicas.membership-supported", "Membership", membershipSupported ? 1 : 0,
                "boolean", membershipSupported ? "Available" : "Unavailable")
        };
        metrics.AddRange(snapshot.Metrics.Select(metric =>
            new RuntimeHealthMetric($"replicas.{metric.Key}", metric.Key, metric.Value, "events")));

        var components = new List<RuntimeHealthComponentSnapshot>
        {
            new(
                "replicas:provider",
                $"Replica provider ({snapshot.Provider})",
                "Replicas",
                status,
                RuntimeHealthCriticality.Optional,
                snapshot.Reason,
                snapshot.IsConnected ? snapshot.ObservedOnUtc : null,
                snapshot.IsConnected ? null : snapshot.ObservedOnUtc,
                metrics)
        };

        if (membershipSupported)
        {
            components.AddRange(snapshot.Members.Select(member => new RuntimeHealthComponentSnapshot(
                $"replica:{member.Identity}",
                member.ReplicaId ?? member.Identity,
                "Replica members",
                member.Status switch
                {
                    RuntimeReplicaMemberStatus.Alive => RuntimeHealthStatus.Healthy,
                    RuntimeReplicaMemberStatus.Suspect => RuntimeHealthStatus.Degraded,
                    RuntimeReplicaMemberStatus.Dead => RuntimeHealthStatus.Unhealthy,
                    RuntimeReplicaMemberStatus.Left => RuntimeHealthStatus.Healthy,
                    _ => RuntimeHealthStatus.Unknown
                },
                RuntimeHealthCriticality.Informational,
                member.Status.ToString(),
                member.Status == RuntimeReplicaMemberStatus.Alive ? member.LastChangedOnUtc : null,
                member.Status is RuntimeReplicaMemberStatus.Suspect or RuntimeReplicaMemberStatus.Dead
                    ? member.LastChangedOnUtc
                    : null,
                new[]
                {
                    new RuntimeHealthMetric("member.age", "Member age",
                        Math.Max(0, (context.ObservedOnUtc - member.FirstSeenOnUtc).TotalSeconds), "seconds"),
                    new RuntimeHealthMetric("member.local", "Local member",
                        string.Equals(member.Identity, snapshot.LocalIdentity, StringComparison.Ordinal) ? 1 : 0,
                        "boolean")
                })));
        }

        return ValueTask.FromResult(new RuntimeHealthContribution(components));
    }
}
