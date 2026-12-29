namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>A command entry owned by a child version. It has no domain event topic.</summary>
public sealed record CallableEntryArtifact(Id Id, Id EntryNode, SchemaBindingArtifact Request,
    SchemaBindingArtifact Result, IReadOnlyList<Id> AllowedCallerDefinitions);

/// <summary>Policy for a child that outlives the forward parent call.</summary>
public enum DetachedChildPolicy { Cascade = 1, LeaveRunning = 2 }

/// <summary>Links a task to a specific command entry and immutable version of another definition.</summary>
public sealed record OrchestrationCallArtifact(Id Task, Id ChildDefinition, Id ChildVersion,
    SemanticVersion Version, string Checksum, Id Entry, bool WaitForCompletion = true,
    DetachedChildPolicy? DetachedPolicy = null, bool AllowCrossNode = true)
{
    /// <summary>Retries of one task in a parent instance address the same child.</summary>
    public string StartKey(Id parentInstance)
    {
        if (parentInstance == default || Task == default || ChildVersion == default || Entry == default)
            throw new ArgumentException("A child start requires stable parent, task, version and entry identifiers.");
        return $"call:{parentInstance}:{Task}:{ChildVersion}:{Entry}";
    }
}
