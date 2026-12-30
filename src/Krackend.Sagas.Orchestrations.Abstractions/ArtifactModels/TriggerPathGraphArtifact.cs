namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json.Serialization;

/// <summary>Serializable trigger entry points and directed stage or task transitions.</summary>
public sealed record TriggerPathGraphArtifact(
    IReadOnlyList<Id> Nodes,
    IReadOnlyList<TriggerPathEdgeArtifact> Edges,
    IReadOnlyList<TriggerPathEntryArtifact> Entries)
{
    /// <summary>Command-only child entries, independent of external event bindings.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CallableEntryArtifact> CallableEntries { get; init; }

    /// <summary>Task calls to pinned child commands.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OrchestrationCallArtifact> Calls { get; init; }

    /// <summary>Explicit outcomes on node completion; null is retained for legacy draft graphs.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TriggerPathTerminalArtifact> Terminals { get; init; }

    /// <summary>Explicit payload selection for authored convergence points.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TriggerJoinArtifact> Joins { get; init; }

    /// <summary>Project command paths for planning without creating event trigger bindings.</summary>
    public TriggerPathGraphArtifact WithCommandPaths() => CallableEntries is not { Count: > 0 } ? this : this with
    {
        Entries = [.. Entries, .. CallableEntries.Select(e => new TriggerPathEntryArtifact(e.Id, e.EntryNode))]
    };

    /// <summary>Checks declared terminal references and prevents outgoing control-flow edges.</summary>
    public void ValidateTerminalDeclarations()
    {
        _ = ToGraph();
        var terminals = Terminals ?? Array.Empty<TriggerPathTerminalArtifact>();
        if (terminals.Any(terminal => terminal is null || !Nodes.Contains(terminal.Node) ||
            !Enum.IsDefined(terminal.Outcome)))
            throw new ArgumentException("Terminals must reference existing nodes and specify a valid outcome.");
        if (terminals.Select(terminal => terminal.Node).Distinct().Count() != terminals.Count)
            throw new ArgumentException("A node may have only one terminal declaration.");
        if (terminals.Any(terminal => Edges.Any(edge => edge.From == terminal.Node)))
            throw new ArgumentException("A terminal cannot have outgoing graph edges.");
    }

    /// <summary>Checks authored leaves only; composite-stage validation also requires expanded event ports.</summary>
    public void ValidateAuthoredLeaves()
    {
        ValidateTerminalDeclarations();
        var terminals = Terminals ?? Array.Empty<TriggerPathTerminalArtifact>();
        var successors = Edges.Select(edge => edge.From).ToHashSet();
        var declared = terminals.Select(terminal => terminal.Node).ToHashSet();
        foreach (var node in Nodes)
            if (!successors.Contains(node) && !declared.Contains(node))
                throw new ArgumentException($"Every graph leaf must declare a terminal outcome. Missing node: {node}.");
    }

    /// <summary>Builds and validates the graph for traversal.</summary>
    public TriggerPathGraph ToGraph() => new(
        Nodes,
        Edges.Select(edge => (edge.From, edge.To)),
        Entries.Select(entry => (entry.Trigger, entry.Entry)));

    /// <summary>Validates graph references against the orchestration's trigger, stage and task definitions.</summary>
    public void ValidateReferences(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var gates = artifact.NormalizationGates ?? Array.Empty<NormalizationGateArtifact>();
        foreach (var gate in gates)
        {
            if (gate is null) throw new ArgumentException("Normalization gate definitions cannot be null.");
            gate.Validate();
        }
        var switches = artifact.SwitchGates ?? Array.Empty<SwitchGateArtifact>();
        foreach (var gate in switches)
        {
            if (gate is null) throw new ArgumentException("Switch gate definitions cannot be null.");
            gate.ValidateConnections(this);
        }
        var stages = artifact.StageDefinitions ?? Array.Empty<StageArtifact>();
        var definitions = stages.Select(stage => stage.Id)
            .Concat(stages.SelectMany(stage => stage.TaskDefinitions ?? Array.Empty<TaskArtifact>())
                .Select(task => task.Id))
            .Concat(gates.Select(gate => gate.Id)).Concat(switches.Select(gate => gate.Id)).ToArray();
        var triggers = artifact.TriggerBindings ?? Array.Empty<TriggerBindingArtifact>();
        ValidateReferences(definitions, triggers.Select(trigger => (trigger.Id, trigger.IsEnabled)));
    }

    /// <summary>Validates references against a design snapshot before an artifact exists.</summary>
    public void ValidateReferences(IEnumerable<Id> definitionIds, IEnumerable<(Id Id, bool IsEnabled)> triggers,
        bool requireEnabledTriggerEntries = true)
    {
        ArgumentNullException.ThrowIfNull(definitionIds);
        ArgumentNullException.ThrowIfNull(triggers);
        _ = ToGraph();
        var definitions = definitionIds.ToArray();
        if (definitions.Distinct().Count() != definitions.Length || Nodes.Any(node => !definitions.Contains(node)))
            throw new ArgumentException("Graph nodes must reference unique stage, task or gate definitions.");
        var triggerList = triggers.ToArray();
        var triggerIds = triggerList.Select(trigger => trigger.Id).ToHashSet();
        var entryIds = Entries.Select(entry => entry.Trigger).ToHashSet();
        if (Entries.Any(entry => !triggerIds.Contains(entry.Trigger)) ||
            (requireEnabledTriggerEntries && triggerList.Any(trigger => trigger.IsEnabled && !entryIds.Contains(trigger.Id))))
            throw new ArgumentException("Every enabled trigger needs an entry and every entry must reference a trigger.");
    }
}

/// <summary>A directed connection between two stage or task identifiers.</summary>
public sealed record TriggerPathEdgeArtifact(Id From, Id To);

/// <summary>The first node to execute for a trigger binding.</summary>
public sealed record TriggerPathEntryArtifact(Id Trigger, Id Entry);

/// <summary>Outcome produced after a terminal node completes.</summary>
public enum TriggerPathTerminalOutcome { Success = 1, Failure = 2 }

/// <summary>Declares the completion outcome for a terminal graph node.</summary>
public sealed record TriggerPathTerminalArtifact(Id Node, TriggerPathTerminalOutcome Outcome);
