#nullable enable
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Runtime.Replication;

/// <summary>Capabilities exposed by an optional replica communication provider.</summary>
[Flags]
public enum RuntimeReplicaProviderCapabilities
{
    None = 0,
    Fanout = 1,
    Resynchronization = 2,
    Membership = 4,
    Topology = 8,
    Coordinator = 16,
    ObserverAgreement = 32
}

/// <summary>Provider-neutral replica lifecycle state.</summary>
public enum RuntimeReplicaMemberStatus
{
    Unknown,
    Alive,
    Suspect,
    Dead,
    Left
}

/// <summary>One replica visible from the current provider perspective.</summary>
public sealed record RuntimeReplicaMemberSnapshot(
    string Identity,
    string? ReplicaId,
    string? ReplicaBootId,
    RuntimeReplicaMemberStatus Status,
    DateTime FirstSeenOnUtc,
    DateTime LastChangedOnUtc,
    string? Endpoint = null,
    IReadOnlyDictionary<string, string>? Metadata = null)
{
    /// <summary>Gets metadata without exposing a nullable collection.</summary>
    public IReadOnlyDictionary<string, string> Values { get; } =
        Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Latest provider-neutral view of runtime replica communication.</summary>
public sealed record RuntimeReplicaProviderSnapshot(
    string Provider,
    bool IsConfigured,
    bool IsConnected,
    RuntimeReplicaProviderCapabilities Capabilities,
    string LocalIdentity,
    string? CoordinatorIdentity,
    DateTime ObservedOnUtc,
    IReadOnlyCollection<RuntimeReplicaMemberSnapshot> Members,
    IReadOnlyDictionary<string, long>? Counters = null,
    string? Reason = null)
{
    /// <summary>Gets counters without exposing a nullable collection.</summary>
    public IReadOnlyDictionary<string, long> Metrics { get; } =
        Counters ?? new Dictionary<string, long>(StringComparer.Ordinal);
}

/// <summary>Exposes the local perspective of the selected replica provider.</summary>
public interface IRuntimeReplicaDiagnostics
{
    /// <summary>Gets the latest in-memory snapshot without remote I/O.</summary>
    RuntimeReplicaProviderSnapshot Current { get; }
}

/// <summary>Prevents a host from accidentally registering multiple replica providers.</summary>
public sealed record RuntimeReplicaProviderRegistration(string Provider)
{
    /// <summary>Registers exactly one provider in a host.</summary>
    public static void EnsureSingle(IServiceCollection services, string provider)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        var existing = services
            .Where(descriptor => descriptor.ServiceType == typeof(RuntimeReplicaProviderRegistration))
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<RuntimeReplicaProviderRegistration>()
            .FirstOrDefault();
        if (existing is not null && !string.Equals(existing.Provider, provider, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Runtime replica provider '{existing.Provider}' is already registered; '{provider}' cannot also be registered.");
        if (existing is null)
            services.AddSingleton(new RuntimeReplicaProviderRegistration(provider));
    }
}

internal sealed class LocalRuntimeReplicaDiagnostics(IRuntimeReplicaIdentity identity, TimeProvider clock)
    : IRuntimeReplicaDiagnostics
{
    private readonly DateTime _startedOnUtc = clock.GetUtcNow().UtcDateTime;

    public RuntimeReplicaProviderSnapshot Current
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return new RuntimeReplicaProviderSnapshot(
                "Local",
                false,
                true,
                RuntimeReplicaProviderCapabilities.None,
                identity.ReplicaBootId,
                null,
                now,
                new[]
                {
                    new RuntimeReplicaMemberSnapshot(
                        identity.ReplicaBootId,
                        identity.ReplicaId,
                        identity.ReplicaBootId,
                        RuntimeReplicaMemberStatus.Alive,
                        _startedOnUtc,
                        _startedOnUtc)
                },
                Reason: "No distributed replica provider is configured.");
        }
    }
}
