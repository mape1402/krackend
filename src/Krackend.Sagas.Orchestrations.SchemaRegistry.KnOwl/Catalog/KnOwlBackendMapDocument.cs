#nullable enable
using System.Text.Json.Serialization;

namespace Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

/// <summary>Exact, typed identity of a backend-map version.</summary>
public sealed record KnOwlBackendMapId([property: JsonRequired] int Kind, Guid Id);

/// <summary>Explicitly owned backend-map version.</summary>
public sealed record KnOwlBackendMapNode(KnOwlBackendMapId Id, string Key, string VersionNumber, string OwnerTeam, Guid? ContractDefinitionId)
{
    /// <summary>Explicit API request contract, independent of response and other dependencies.</summary>
    public KnOwlBackendMapId? RequestContractId { get; init; }
}

/// <summary>Directed relationship between exact backend-map versions.</summary>
public sealed record KnOwlBackendMapEdge(KnOwlBackendMapId From, [property: JsonRequired] int Relation, KnOwlBackendMapId To);

/// <summary>Backend-map response containing a root and its recorded relations.</summary>
public sealed record KnOwlBackendMapDocument(KnOwlBackendMapNode Root, IReadOnlyList<KnOwlBackendMapNode> Nodes, IReadOnlyList<KnOwlBackendMapEdge> Edges);

/// <summary>One observed edge and the reasons it differs from the designed map.</summary>
public sealed record KnOwlRuntimeLineageDrift(KnOwlBackendMapEdge Observation, IReadOnlyList<int> Reasons);

/// <summary>Matched and unmatched observations; the designed map is not changed.</summary>
public sealed record KnOwlRuntimeLineageReconciliation(IReadOnlyList<KnOwlBackendMapEdge> Matched, IReadOnlyList<KnOwlRuntimeLineageDrift> Drift);
