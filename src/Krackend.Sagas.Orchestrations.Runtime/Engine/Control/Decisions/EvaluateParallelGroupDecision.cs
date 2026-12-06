using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Execution;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;

/// <summary>Evaluates the condition guarding one complete parallel group.</summary>
internal sealed record EvaluateParallelGroupDecision(
    Id InstanceId,
    Id StageExecutionId,
    string StageKey,
    ParallelGroupArtifact Group,
    IReadOnlyCollection<TaskArtifact> Tasks,
    string Payload) : IDecision
{
    public string Kind => "evaluate-parallel-group";

    public OrchestrationInstance Instance { get; init; }

    public StageExecution StageExecution { get; init; }

    public OrchestrationDecisionState State { get; init; }

    public IReadOnlyCollection<MetadataDescriptorArtifact> MetadataDescriptors { get; init; } = [];

    internal static string ResultMetadataKey(Id groupId) => $"ParallelGroup.{groupId}.ConditionResult";
}
