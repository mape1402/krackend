#nullable enable
namespace Krackend.Sagas.Orchestrations.SchemaRegistry;

/// <summary>An exact inventory version with its declared owner.</summary>
public sealed record BackendMapVersion(Guid Id, string Key, string Version, string OwnerTeam);

/// <summary>A resolved inventory entry. Context-owned contracts have no service.</summary>
public sealed record BackendMapEntry(BackendMapVersion Target, BackendMapVersion Context, BackendMapVersion? Service)
{
    /// <summary>Exact command accepted by the operation, when explicitly declared.</summary>
    public BackendMapVersion? RequestCommand { get; init; }
}

/// <summary>Optional read-only inventory lookup for designers.</summary>
public interface IBackendMapLookup
{
    /// <summary>Resolves an event, command or API operation. Returns null for an unknown version.</summary>
    Task<BackendMapEntry?> FindAsync(string kind, string key, string version, string ownerTeam,
        CancellationToken cancellationToken = default);
}
