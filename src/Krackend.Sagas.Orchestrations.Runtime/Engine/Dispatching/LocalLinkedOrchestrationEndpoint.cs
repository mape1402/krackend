namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Run a pinned child on this node. A pending delivery is retried with the same key.</summary>
internal sealed class LocalLinkedOrchestrationEndpoint(IServiceScopeFactory scopes) : ILinkedOrchestrationEndpoint
{
    public async Task<ChildOperationReceipt> ExecuteAsync(LinkedOrchestrationCommand settings, RemoteCommand command,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var instances = services.GetRequiredService<IOrchestrationInstanceRepository>();
        var resolver = services.GetRequiredService<IRuntimeArtifactResolver>();
        var parent = await resolver.ResolveAsync(settings.ParentArtifact.ToString(), cancellationToken);
        var call = settings.Call;
        if (parent.Artifact.TriggerPathGraph?.Calls?.SingleOrDefault(c => c.Task == call.Task) != call ||
            settings.StartKey != call.StartKey(settings.ParentInstance))
            throw new UnauthorizedAccessException("Command does not match the pinned parent.");
        var child = await instances.TryGetByStartIdempotencyKey(settings.StartKey, cancellationToken);
        if (child is not null && child.Metadata["TriggerGraph.Parent"]?.Deserialize<LinkedOrchestrationCommand>() !=
            (settings with { Compensate = false }))
            throw new InvalidOperationException("Child identity belongs to another parent operation.");
        if (settings.Compensate)
        {
            // Promotion takes the parent's lease below. Once compensation owns
            // the parent state, a late start can no longer create a missing child.
            if (child is null)
            {
                var owner = await instances.GetById(settings.ParentInstance, cancellationToken);
                if (owner.Status != OrchestrationInstanceStatus.Compensating)
                    throw new InvalidOperationException("Parent is not compensating.");
                return new(settings.StartKey, true, true);
            }
            return await CascadeAsync(services, instances, child, settings, cancellationToken);
        }

        var artifactId = child?.RuntimeOrchestrationArtifactId ??
            (await services.GetRequiredService<IRuntimeArtifactRepository>().GetReady(cancellationToken))
                .Single(a => a.SourceOrchestrationVersionId == call.ChildVersion && a.Version.Equals(call.Version) &&
                    a.ArtifactChecksum.Value == call.Checksum).Id;
        var resolved = await resolver.ResolveAsync(artifactId.ToString(), cancellationToken);
        var artifact = resolved.Artifact;
        var entry = artifact.TriggerPathGraph?.CallableEntries?.SingleOrDefault(e => e.Id == call.Entry);
        if (artifact.OrchestrationVersionId != call.ChildVersion || artifact.OrchestrationDefinitionId != call.ChildDefinition ||
            !artifact.Version.Equals(call.Version) || artifact.Checksum.Value != call.Checksum ||
            entry?.AllowedCallerDefinitions?.Contains(parent.Artifact.OrchestrationDefinitionId) != true)
            throw new UnauthorizedAccessException("Pinned child command does not authorize this parent.");
        var input = command.Payload is null ? null : JsonNode.Parse(command.Payload);
        var validator = services.GetRequiredService<IOrchestrationSchemaSnapshotValidator>();
        if (!(await validator.ValidateAsync(entry.Request, input, "ChildRequest", cancellationToken)).Succeeded)
            throw new InvalidOperationException("Invalid child request.");
        if (child is null)
        {
            await using var fence = scopes.CreateAsyncScope();
            var coordinator = fence.ServiceProvider.GetRequiredService<IOrchestrationInstanceCoordinator>();
            var acquired = await coordinator.TryExecuteAsync(settings.ParentInstance, async token =>
            {
                var owner = await fence.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                    .GetById(settings.ParentInstance, token);
                if (owner.RuntimeOrchestrationArtifactId != settings.ParentArtifact ||
                    owner.Status != OrchestrationInstanceStatus.Running)
                    throw new InvalidOperationException("The parent no longer accepts child starts.");
                await services.GetRequiredService<ISagaEngine>().StartOrchestrationAsync(new StartIntent
                {
                    ArtifactId = artifactId.ToString(), IngressConfigurationKey = $"trigger:{entry.Id}",
                    StartIdempotencyKey = settings.StartKey, ParentCall = settings, Payload = input,
                    MessageMetadata = new OrchestrationMessageMetadata
                    {
                        SagaId = command.MessageMetadata.SagaId, CorrelationId = command.MessageMetadata.CorrelationId
                    },
                    PropagationMetadata = command.PropagationMetadata
                }, token);
            }, cancellationToken, waitForLease: false);
            if (!acquired) return new(settings.StartKey, false, false);
            child = await instances.TryGetByStartIdempotencyKey(settings.StartKey, cancellationToken);
        }
        if (child is null || child.Metadata["TriggerGraph.Parent"]?.Deserialize<LinkedOrchestrationCommand>() != settings ||
            child.RuntimeOrchestrationArtifactId != artifactId ||
            !JsonNode.DeepEquals(child.SnapshotPayload["trigger"]?["payload"], input))
            throw new InvalidOperationException("Missing or conflicting child promotion.");
        var success = child.Status == OrchestrationInstanceStatus.Completed;
        if (!success && child.Status is not (OrchestrationInstanceStatus.Failed or OrchestrationInstanceStatus.DeadLettered
            or OrchestrationInstanceStatus.Aborted or OrchestrationInstanceStatus.Stopped))
            return new(settings.StartKey, false, false);

        var output = success ? ReadResult(artifact, child) : null;
        if (success && !(await validator.ValidateAsync(entry.Result, output, "ChildResult", cancellationToken)).Succeeded)
            success = false;
        await using var callback = scopes.CreateAsyncScope();
        await callback.ServiceProvider.GetRequiredService<ISagaEngine>().OrchestrateAsync(new ForwardIntent
        {
            ArtifactId = settings.ParentArtifact.ToString(), MessageMetadata = command.MessageMetadata,
            PropagationMetadata = command.PropagationMetadata, Payload = output, WaitForInstanceLease = false,
            ExecutionResultMetadata = new OrchestrationExecutionResultMetadata
            {
                Succeeded = success, ErrorCode = success ? null : "LinkedChildFailed"
            }
        }, cancellationToken);
        return new(settings.StartKey, true, false);
    }

    private static JsonNode ReadResult(OrchestrationArtifact artifact, OrchestrationInstance child)
    {
        var journal = TriggerEventJournalState.Read(child).Freeze();
        var path = TriggerSwitchPath.Restore(artifact, child, journal);
        var selected = path.Graph.ToGraph().ReachableFrom(journal.Plan.Trigger);
        var terminal = path.Graph.Terminals.Single(t => selected.Contains(t.Node) &&
            t.Outcome == TriggerPathTerminalOutcome.Success).Node;
        return path.Gates.ContainsKey(terminal)
            ? TriggerEventJournalState.ReadGate(child, terminal).OutputPayload?.DeepClone()
            : TriggerPortState.Payload(child, terminal, !path.Tasks.ContainsKey(terminal));
    }

    private static async Task<ChildOperationReceipt> CascadeAsync(IServiceProvider services,
        IOrchestrationInstanceRepository instances, OrchestrationInstance child,
        LinkedOrchestrationCommand settings, CancellationToken cancellationToken)
    {
        var acquired = await services.GetRequiredService<IOrchestrationInstanceCoordinator>().TryExecuteAsync(child.Id,
            async token =>
            {
                var current = await instances.GetById(child.Id, token);
                if (current.Status == OrchestrationInstanceStatus.Compensated) return;
                current.Metadata["TriggerGraph.CascadeAuthorized"] = JsonValue.Create(settings.StartKey);
                current.Status = OrchestrationInstanceStatus.Compensating;
                await instances.Update(current, token);
                await services.GetRequiredService<IDecisionHandler<CompensateInstanceDecision>>().HandleAsync(
                    new(current.Id, current.RuntimeOrchestrationArtifactId.ToString(), null), token);
            }, cancellationToken, waitForLease: false);
        var settled = acquired && (await instances.GetById(child.Id, cancellationToken)).Status == OrchestrationInstanceStatus.Compensated;
        return new(settings.StartKey, acquired, settled);
    }
}
