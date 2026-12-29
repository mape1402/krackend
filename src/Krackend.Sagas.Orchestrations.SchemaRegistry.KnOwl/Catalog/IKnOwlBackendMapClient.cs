#nullable enable
namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Reads an exact backend-map version without selecting an implicit owner or version.</summary>
public interface IKnOwlBackendMapClient
{
    /// <summary>Returns null only for a missing exact version; other failures remain explicit.</summary>
    Task<KnOwlBackendMapDocument?> GetExactAsync(string kind, string key, string version, string ownerTeam, CancellationToken cancellationToken = default);
}
