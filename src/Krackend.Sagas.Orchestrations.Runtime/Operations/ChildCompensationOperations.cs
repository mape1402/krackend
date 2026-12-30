namespace Krackend.Sagas.Orchestrations.Runtime.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

/// <summary>Explicit operator entry point. The host must authorize the authenticated actor.</summary>
public interface IChildCompensationOperations
{
    /// <summary>Requests child compensation with an actor and reason recorded under the instance lease.</summary>
    Task<bool> ForceAsync(Id childInstance, string actor, string reason, CancellationToken cancellationToken = default);
}

internal sealed class ChildCompensationOperations(IOrchestrationInstanceRepository instances,
    IExecutionTransitionRepository transitions, IOrchestrationInstanceCoordinator coordinator,
    IDecisionHandler<CompensateInstanceDecision> handler) : IChildCompensationOperations
{
    public async Task<bool> ForceAsync(Id childInstance, string actor, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new UnauthorizedAccessException("An authenticated actor is required.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A compensation reason is required.");
        return await coordinator.TryExecuteAsync(childInstance, async token =>
        {
            var instance = await instances.GetById(childInstance, token);
            var parent = instance.Metadata.GetValueOrDefault("TriggerGraph.Parent")?.Deserialize<LinkedOrchestrationCommand>()
                ?? throw new InvalidOperationException("The operation requires a linked child instance.");
            await transitions.Create(new ExecutionTransition
            {
                Id = Id.NewDistributed(), OrchestrationInstanceId = childInstance,
                TransitionType = "ChildCompensationForced", FromStatus = instance.Status.ToString(),
                ToStatus = instance.Status == OrchestrationInstanceStatus.Compensated ? instance.Status.ToString() : OrchestrationInstanceStatus.Compensating.ToString(),
                OccurredOnUtc = DateTime.UtcNow, Message = "An authorized operator requested child compensation.",
                ProducedBy = nameof(ChildCompensationOperations),
                Payload = new JsonObject { ["Actor"] = actor, ["Reason"] = reason, ["ParentInstance"] = parent.ParentInstance.ToString() }
            }, token);
            if (instance.Status == OrchestrationInstanceStatus.Compensated) return;
            instance.Metadata["TriggerGraph.CascadeAuthorized"] = JsonValue.Create(parent.StartKey);
            instance.Status = OrchestrationInstanceStatus.Compensating;
            await instances.Update(instance, token);
            await handler.HandleAsync(new(childInstance, instance.RuntimeOrchestrationArtifactId.ToString(), null), token);
        }, cancellationToken, waitForLease: false);
    }
}
