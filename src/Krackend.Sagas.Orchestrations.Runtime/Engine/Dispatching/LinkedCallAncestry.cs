namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;

/// <summary>A pinned ancestor captured when the parent authorizes promotion.</summary>
internal sealed record LinkedCallAncestor(Id Instance, Id Artifact, Id Definition);

/// <summary>Validate the persisted ancestry without taking locks on other running ancestors.</summary>
internal static class LinkedCallAncestry
{
    internal const string Key = "TriggerGraph.Ancestry";

    internal static async Task<IReadOnlyList<LinkedCallAncestor>> ValidateAsync(LinkedOrchestrationCommand start,
        IOrchestrationInstanceRepository instances, IRuntimeArtifactResolver artifacts, int maximumDepth,
        CancellationToken cancellationToken)
    {
        if (maximumDepth < 1) throw new ArgumentOutOfRangeException(nameof(maximumDepth));
        if (start.Compensate) throw new InvalidOperationException("Expected a child start.");
        var instance = await instances.GetById(start.ParentInstance, cancellationToken);
        var resolved = await artifacts.ResolveAsync(start.ParentArtifact.ToString(), cancellationToken);
        var artifact = resolved.Artifact;
        if (instance.RuntimeOrchestrationArtifactId != start.ParentArtifact ||
            instance.OrchestrationVersion != artifact.Version.ToString() ||
            artifact.TriggerPathGraph?.Calls?.SingleOrDefault(c => c.Task == start.Call.Task) != start.Call ||
            start.StartKey != start.Call.StartKey(instance.Id))
            throw new InvalidOperationException("Linked call changed its pinned parent reference.");
        var ancestors = instance.Metadata.GetValueOrDefault(Key)?.Deserialize<LinkedCallAncestor[]>();
        if (instance.Metadata.TryGetValue("TriggerGraph.Parent", out var raw))
        {
            var parent = raw?.Deserialize<LinkedOrchestrationCommand>();
            if (parent is null || parent.Compensate || parent.Call.ChildDefinition != artifact.OrchestrationDefinitionId ||
                parent.Call.ChildVersion != artifact.OrchestrationVersionId || !parent.Call.Version.Equals(artifact.Version) ||
                parent.Call.Checksum != artifact.Checksum.Value || parent.StartKey != instance.StartIdempotencyKey ||
                instance.Metadata.GetValueOrDefault("TriggerBindingId")?.ToString() != parent.Call.Entry.ToString() ||
                ancestors is not { Length: > 0 } || ancestors[^1].Instance != parent.ParentInstance ||
                ancestors[^1].Artifact != parent.ParentArtifact)
                throw new InvalidOperationException("Persisted child does not match its initiating parent call.");
        }
        else if (ancestors is { Length: > 0 })
            throw new InvalidOperationException("Root instance cannot have call ancestors.");
        var path = (ancestors ?? []).Append(new LinkedCallAncestor(instance.Id, start.ParentArtifact,
            artifact.OrchestrationDefinitionId)).ToArray();
        if (path.Length > maximumDepth || path.Any(a => a is null || a.Instance == default || a.Artifact == default || a.Definition == default) ||
            path.Select(a => a.Instance).Distinct().Count() != path.Length ||
            path.Select(a => a.Definition).Append(start.Call.ChildDefinition).Distinct().Count() != path.Length + 1)
            throw new InvalidOperationException($"Linked call has a cycle or exceeds depth {maximumDepth}.");
        return path;
    }
}
