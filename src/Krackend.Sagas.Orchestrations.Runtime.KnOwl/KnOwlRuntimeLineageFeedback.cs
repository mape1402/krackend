using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl.Catalog;

namespace Krackend.Sagas.Orchestrations.Runtime.KnOwl;

/// <summary>Explains why a persisted child could or could not be compared.</summary>
public enum KnOwlChildLineageStatus { Compared, UnlinkedChild, MissingRuntimeReference, InconsistentRuntimeReference, MissingInventoryVersion }

/// <summary>Observed edges and their comparison. Missing provenance never becomes a successful empty comparison.</summary>
public sealed record KnOwlChildLineageReport(KnOwlChildLineageStatus Status,
    IReadOnlyList<KnOwlBackendMapEdge> Observations, KnOwlRuntimeLineageReconciliation Comparison = null);

/// <summary>Reads durable parent references and compares only verified, explicitly owned inventory versions.</summary>
public sealed class KnOwlRuntimeLineageFeedback(IOrchestrationInstanceRepository instances,
    IRuntimeArtifactRepository artifacts, IRuntimeArtifactSerializer serializer, IKnOwlBackendMapClient map)
{
    /// <summary>Reconciles an observed child without modifying runtime state or the designed map.</summary>
    public async Task<KnOwlChildLineageReport> CompareChildAsync(Id childId, string parentOwnerTeam,
        string childOwnerTeam, CancellationToken cancellationToken = default)
    {
        static bool Exact(string team) => !string.IsNullOrWhiteSpace(team) && team.Length <= 100 && team == team.Trim();
        if (!Exact(parentOwnerTeam) || !Exact(childOwnerTeam))
            throw new ArgumentException("Explicit parent and child owner teams are required.");
        static KnOwlChildLineageReport Missing(KnOwlChildLineageStatus state) => new(state, []);
        var child = await instances.GetById(childId, cancellationToken);
        if (child is null) return Missing(KnOwlChildLineageStatus.MissingRuntimeReference);
        if (child.Metadata is null || !child.Metadata.TryGetValue("TriggerGraph.Parent", out var origin) || origin is null)
            return Missing(KnOwlChildLineageStatus.UnlinkedChild);
        LinkedOrchestrationCommand link;
        try { link = origin.Deserialize<LinkedOrchestrationCommand>(); }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        { return Missing(KnOwlChildLineageStatus.InconsistentRuntimeReference); }
        if (link?.Call is null || link.ParentInstance == default || link.ParentArtifact == default || link.Compensate ||
            link.Call.Task == default || link.Call.ChildDefinition == default || link.Call.ChildVersion == default || link.Call.Entry == default ||
            link.StartKey != link.Call.StartKey(link.ParentInstance) || child.StartIdempotencyKey != link.StartKey)
            return Missing(KnOwlChildLineageStatus.InconsistentRuntimeReference);
        var parent = await instances.GetById(link.ParentInstance, cancellationToken);
        if (parent is null) return Missing(KnOwlChildLineageStatus.MissingRuntimeReference);
        if (child.Id != childId || parent.Id != link.ParentInstance || parent.RuntimeOrchestrationArtifactId != link.ParentArtifact)
            return Missing(KnOwlChildLineageStatus.InconsistentRuntimeReference);
        var parentArtifact = await artifacts.GetById(parent.RuntimeOrchestrationArtifactId, cancellationToken);
        var childArtifact = await artifacts.GetById(child.RuntimeOrchestrationArtifactId, cancellationToken);
        if (parentArtifact?.ArtifactPayload is null || childArtifact?.ArtifactPayload is null)
            return Missing(KnOwlChildLineageStatus.MissingRuntimeReference);
        var parentVersion = serializer.Deserialize(parentArtifact.ArtifactPayload.ToJsonString());
        var childVersion = serializer.Deserialize(childArtifact.ArtifactPayload.ToJsonString());
        var call = link.Call;
        var declared = parentVersion.TriggerPathGraph?.Calls?.Where(c => c.Task == call.Task).ToArray();
        if (declared?.Length != 1 || declared[0] != call ||
            childVersion.OrchestrationDefinitionId != call.ChildDefinition || childVersion.OrchestrationVersionId != call.ChildVersion ||
            !childVersion.Version.Equals(call.Version) || childVersion.Checksum.Value != call.Checksum ||
            childVersion.TriggerPathGraph?.CallableEntries?.Count(e => e.Id == call.Entry) != 1 ||
            childVersion.TriggerPathGraph.CallableEntries.Single(e => e.Id == call.Entry).AllowedCallerDefinitions?.Contains(parentVersion.OrchestrationDefinitionId) != true ||
            parentArtifact.SourceOrchestrationVersionId != parentVersion.OrchestrationVersionId ||
            childArtifact.SourceOrchestrationVersionId != childVersion.OrchestrationVersionId ||
            parent.OrchestrationDefinitionKey != parentVersion.Key || child.OrchestrationDefinitionKey != childVersion.Key)
            return Missing(KnOwlChildLineageStatus.InconsistentRuntimeReference);
        var parentMap = await map.GetExactAsync("orchestration", parentVersion.Key, parentVersion.Version.ToString(), parentOwnerTeam, cancellationToken);
        var childMap = await map.GetExactAsync("orchestration", childVersion.Key, childVersion.Version.ToString(), childOwnerTeam, cancellationToken);
        if (parentMap is null || childMap is null) return Missing(KnOwlChildLineageStatus.MissingInventoryVersion);
        KnOwlBackendMapEdge[] observations = [new(parentMap.Root.Id, 6, childMap.Root.Id)];
        var comparison = await map.ReconcileAsync("orchestration", parentVersion.Key, parentVersion.Version.ToString(),
            parentOwnerTeam, observations, cancellationToken);
        return comparison is null ? new(KnOwlChildLineageStatus.MissingInventoryVersion, observations) :
            new(KnOwlChildLineageStatus.Compared, observations, comparison);
    }
}
