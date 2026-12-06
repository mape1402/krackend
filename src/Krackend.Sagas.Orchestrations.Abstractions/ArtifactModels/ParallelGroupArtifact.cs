namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Represents an immutable parallel-group contract.
/// </summary>
public sealed record ParallelGroupArtifact(
    Id Id,
    ParallelJoinPolicy JoinPolicy,
    int? MaxParallelAgents,
    string Name = "",
    int Order = 0,
    Id? ForwardParallelGroupId = null,
    Id? InsertBeforeForwardTaskId = null,
    ExecutionConditionArtifact ExecutionCondition = null);
