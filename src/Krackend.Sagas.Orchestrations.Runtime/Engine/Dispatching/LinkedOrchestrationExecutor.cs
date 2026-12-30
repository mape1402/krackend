namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

/// <summary>Result of a durable child operation, correlated to the parent call.</summary>
public sealed record ChildOperationReceipt(string StartKey, bool Accepted, bool CompensationComplete);

/// <summary>Host boundary for a command-only child runtime, local or remote.</summary>
public interface ILinkedOrchestrationEndpoint
{
    /// <summary>
    /// Authorize and deduplicate a start by StartKey, then return the result through the parent dispatch.
    /// For cancellation, fence the key against late starts and confirm only after all child undo work settles.
    /// </summary>
    Task<ChildOperationReceipt> ExecuteAsync(LinkedOrchestrationCommand settings, RemoteCommand command,
        CancellationToken cancellationToken);
}

internal sealed class LinkedOrchestrationExecutor(
    IRuntimeArtifactResolver artifacts,
    IOrchestrationInstanceRepository instances,
    ITaskExecutionRepository tasks,
    ITaskExecutionAttemptRepository attempts,
    ICompensationExecutionRepository compensations,
    ILinkedOrchestrationEndpoint endpoint = null, LocalLinkedOrchestrationEndpoint local = null,
    Microsoft.Extensions.Options.IOptions<LinkedOrchestrationOptions> options = null) : IRemoteCommandExecutor, ILinkedOrchestrationReceiver
{
    public async Task ExecuteAsync(RemoteCommand command, CancellationToken cancellationToken = default)
    {
        if (endpoint is null)
            throw new RemoteCommandConfigurationException("No linked orchestration endpoint is configured.");
        var settings = await ValidateAsync(command, cancellationToken);
        var receipt = await endpoint.ExecuteAsync(settings, command, cancellationToken);
        if (receipt is null || receipt.StartKey != settings.StartKey || !receipt.Accepted ||
            (settings.Compensate && !receipt.CompensationComplete))
            throw new RemoteCommandDeliveryUncertainException("Child operation has not settled.",
                new InvalidOperationException("Missing or inconsistent child receipt."));
    }

    public async Task<ChildOperationReceipt> ReceiveAsync(RemoteCommand command, CancellationToken cancellationToken = default)
    {
        var settings = await ValidateAsync(command, cancellationToken);
        if (local is null || options is null || !settings.Call.AllowCrossNode || settings.TargetNode != options.Value.NodeKey)
            throw new UnauthorizedAccessException("The child command addresses a different runtime node.");
        return await local.ExecuteAsync(settings, command, cancellationToken);
    }

    private async Task<LinkedOrchestrationCommand> ValidateAsync(RemoteCommand command, CancellationToken cancellationToken)
    {
        var settings = LinkedOrchestrationCommand.Read(command);
        var parent = await instances.GetById(settings.ParentInstance, cancellationToken);
        var task = await tasks.GetById(new Id(Ulid.Parse(command.TaskExecutionId)), cancellationToken);
        if (parent.RuntimeOrchestrationArtifactId != settings.ParentArtifact ||
            task.OrchestrationInstanceId != parent.Id || task.TaskKey != command.TaskKey ||
            task.StageExecutionId.ToString() != command.StageExecutionId ||
            TriggerPortState.DefinitionId(task) != settings.Call.Task)
            throw new InvalidOperationException("The parent or task does not own this child operation.");
        var resolved = await artifacts.ResolveAsync(settings.ParentArtifact.ToString(), cancellationToken);
        if (parent.Metadata.TryGetValue($"TriggerGraph.ChildNode:{settings.Call.Task}", out var route) &&
            route.GetValue<string>() != settings.TargetNode)
            throw new InvalidOperationException("The child command changed its persisted runtime node.");
        var binding = resolved.Artifact.TriggerPathGraph?.Calls?.SingleOrDefault(c => c.Task == settings.Call.Task);
        if (binding != settings.Call || parent.OrchestrationVersion != resolved.RuntimeArtifact.Version.ToString())
            throw new InvalidOperationException("The pinned child or parent version changed.");
        if (settings.Compensate)
        {
            var row = await compensations.TryGetById(new Id(Ulid.Parse(command.MessageMetadata.CompensationExecutionId)), cancellationToken);
            if (parent.Status != OrchestrationInstanceStatus.Compensating || row is null ||
                row.OrchestrationInstanceId != parent.Id || row.SourceTaskExecutionId != task.Id ||
                row.Status is not ("Pending" or "Dispatching"))
                throw new InvalidOperationException("Child compensation is no longer actionable.");
        }
        else
        {
            var attempt = await attempts.GetById(new Id(Ulid.Parse(command.TaskExecutionAttemptId)), cancellationToken);
            if (parent.Status != OrchestrationInstanceStatus.Running ||
                task.Status is not (TaskExecutionStatus.Running or TaskExecutionStatus.WaitingResponse) ||
                attempt.TaskExecutionId != task.Id || attempt.AttemptNumber != task.LastAttemptNumber ||
                attempt.DispatchId?.ToString() != command.DispatchId ||
                !JsonNode.DeepEquals(attempt.RequestPayload, command.Payload is null ? null : JsonNode.Parse(command.Payload)))
                throw new InvalidOperationException("Child start is stale or does not match the prepared request.");
        }
        return settings;
    }
}
