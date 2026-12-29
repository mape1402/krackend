#nullable enable
namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Exact, typed identity of a backend-map version.</summary>
public sealed record KnOwlBackendMapId(int Kind, Guid Id);

/// <summary>Explicitly owned backend-map version.</summary>
public sealed record KnOwlBackendMapNode(KnOwlBackendMapId Id, string Key, string VersionNumber, string OwnerTeam, Guid? ContractDefinitionId);

/// <summary>Directed relationship between exact backend-map versions.</summary>
public sealed record KnOwlBackendMapEdge(KnOwlBackendMapId From, int Relation, KnOwlBackendMapId To);

/// <summary>Backend-map response containing a root and its recorded relations.</summary>
public sealed record KnOwlBackendMapDocument(KnOwlBackendMapNode Root, IReadOnlyList<KnOwlBackendMapNode> Nodes, IReadOnlyList<KnOwlBackendMapEdge> Edges);
