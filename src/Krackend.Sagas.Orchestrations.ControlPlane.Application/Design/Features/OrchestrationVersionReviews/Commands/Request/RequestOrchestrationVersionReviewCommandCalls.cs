namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;

/// <summary>Reference policy applied before reading any pinned version.</summary>
public interface IOrchestrationCallPolicy
{
    /// <summary>Maximum number of parent-to-child edges.</summary>
    int MaximumDepth => 5;

    /// <summary>Checks the requester and direct caller for this reference.</summary>
    Task<bool> CanReferenceAsync(string requester, Id caller, Id child, Id version, CancellationToken cancellationToken);
}

internal static class OrchestrationCallReview
{
    internal static async Task ValidateAsync(OrchestrationVersion root, string requester,
        IOrchestrationVersionRepository versions, IOrchestrationVersionArtifactSnapshotBuilder snapshots,
        IOrchestrationCallPolicy policy, CancellationToken cancellationToken)
    {
        if (root.TriggerPathGraph?.Calls is not { Count: > 0 }) return;
        if (policy is null || string.IsNullOrWhiteSpace(requester))
            throw new UnauthorizedAccessException("Child references require an authorization policy and requester.");
        var limit = policy.MaximumDepth;
        if (limit < 1) throw new ArgumentException("The call depth limit must be positive.");
        var active = new HashSet<Id> { root.OrchestrationDefinitionId };
        var cache = new Dictionary<Id, OrchestrationVersion>();
        async Task Visit(OrchestrationVersion parent, int depth)
        {
            var graph = parent.TriggerPathGraph;
            var calls = graph.Calls ?? [];
            if (calls.Any(c => c is null) || calls.Select(c => c.Task).Distinct().Count() != calls.Count)
                throw new ArgumentException("Each call must identify a unique task.");
            foreach (var call in calls)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var task = parent.StageDefinitions.Where(s => s.IsEnabled).SelectMany(s => s.TaskDefinitions)
                    .SingleOrDefault(t => t.IsEnabled && t.Id == call.Task);
                if (!graph.Nodes.Contains(call.Task) || task?.Kind != TaskKind.Messaging ||
                    task.Configuration is not MessagingTaskConfiguration configuration ||
                    call.ChildDefinition == default || call.ChildVersion == default || call.Entry == default ||
                    string.IsNullOrWhiteSpace(call.Checksum))
                    throw new ArgumentException($"Invalid linked command at task {call.Task}.");
                if (call.WaitForCompletion
                    ? call.DetachedPolicy.HasValue || task.DispatchType != TaskDispatchType.FireAndWaitCallback
                    : call.DetachedPolicy is not { } detached || !Enum.IsDefined(detached) || task.DispatchType != TaskDispatchType.FireAndForget)
                    throw new ArgumentException($"Invalid child completion or compensation policy at task {call.Task}.");
                if (!active.Add(call.ChildDefinition))
                    throw new ArgumentException($"Call cycle at task {call.Task}.");
                if (depth >= limit) throw new ArgumentException($"Call depth exceeds {limit} at task {call.Task}.");
                if (!await policy.CanReferenceAsync(requester, parent.OrchestrationDefinitionId,
                    call.ChildDefinition, call.ChildVersion, cancellationToken))
                    throw new UnauthorizedAccessException($"Unauthorized child reference at task {call.Task}.");
                var cached = cache.TryGetValue(call.ChildVersion, out var child);
                if (!cached) child = await versions.GetById(call.ChildVersion, cancellationToken);
                if (child is null || child.Id != call.ChildVersion || child.Status != OrchestrationVersionStatus.Deployed ||
                    child.OrchestrationDefinitionId != call.ChildDefinition || !call.Version.Equals(child.Version) ||
                    child.Checksum.Value != call.Checksum)
                    throw new ArgumentException($"Pinned child version mismatch at task {call.Task}.");
                if (!cached)
                {
                    child = await snapshots.Build(child, cancellationToken);
                    cache.Add(call.ChildVersion, child);
                }
                var entry = child.TriggerPathGraph?.CallableEntries?.SingleOrDefault(e => e.Id == call.Entry);
                if (entry is null || !child.TriggerPathGraph.Nodes.Contains(entry.EntryNode) ||
                    child.TriggerBindings.Any(t => t.Id == call.Entry))
                    throw new ArgumentException($"A child call requires a command entry at task {call.Task}.");
                if (entry.AllowedCallerDefinitions?.Contains(parent.OrchestrationDefinitionId) != true)
                    throw new UnauthorizedAccessException($"Child entry denies caller at task {call.Task}.");
                var command = (MessagingTaskConfigurationArtifact)OrchestrationArtifactPayloadFactory.MapTaskConfiguration(configuration);
                Match(command.RequestSchemaBinding ?? command.SchemaBinding, entry.Request, call.Task);
                if (call.WaitForCompletion) Match(command.ResponseSchemaBinding, entry.Result, call.Task);
                else Match(command.RequestSchemaBinding ?? command.SchemaBinding, command.ResponseSchemaBinding, call.Task);
                await Visit(child, depth + 1);
                active.Remove(call.ChildDefinition);
            }
        }
        await Visit(root, 0);
    }

    private static void Match(SchemaBindingArtifact local, SchemaBindingArtifact remote, Id task)
    {
        if (local?.BackendMap != remote?.BackendMap)
            throw new ArgumentException($"Child command inventory mismatch at task {task}.");
        if (!NormalizationGateArtifact.HasIdentity(local?.Snapshot) || !NormalizationGateArtifact.HasIdentity(remote?.Snapshot) ||
            !NormalizationGateArtifact.SameIdentity(local.Snapshot, remote.Snapshot))
            throw new ArgumentException($"Child command contract mismatch at task {task}.");
    }
}
