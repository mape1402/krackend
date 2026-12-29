namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Identifies the entry or completion event of a selected stage or task.</summary>
public enum TriggerEventPortKind { StageEntered = 1, StageCompleted = 2, TaskStarted = 3, TaskCompleted = 4, GateStarted = 5, GateCompleted = 6 }

/// <summary>A port is distinct from the element whose lifecycle it represents.</summary>
public readonly record struct TriggerEventPort(Id Element, TriggerEventPortKind Kind);

/// <summary>A persisted dependency between lifecycle events.</summary>
public sealed record TriggerEventDependency(TriggerEventPort From, TriggerEventPort To);

/// <summary>The frozen event plan for one trigger, suitable for serialization with an artifact.</summary>
public sealed record TriggerEventPlanArtifact(Id Trigger, TriggerEventPort Entry,
    IReadOnlyList<TriggerEventPort> Ports, IReadOnlyList<TriggerEventDependency> Dependencies);

/// <summary>
/// Expands a trigger-specific authored stage/task/normalization path into lifecycle dependencies.
/// Switch choices, durable execution, and event persistence are handled separately.
/// </summary>
public sealed class TriggerEventGraph
{
    private readonly HashSet<TriggerEventPort> _ports;
    private readonly HashSet<(TriggerEventPort From, TriggerEventPort To)> _edges;

    private TriggerEventGraph(Id trigger, TriggerEventPort entry, HashSet<TriggerEventPort> ports,
        HashSet<(TriggerEventPort From, TriggerEventPort To)> edges)
    {
        Trigger = trigger;
        Entry = entry;
        _ports = ports;
        _edges = edges;
        ValidateAcyclic();
        var reachable = new HashSet<TriggerEventPort>();
        var pending = new Stack<TriggerEventPort>();
        pending.Push(entry);
        while (pending.TryPop(out var port))
            if (reachable.Add(port))
                foreach (var edge in _edges.Where(edge => edge.From == port)) pending.Push(edge.To);
        if (!_ports.SetEquals(reachable))
            throw new ArgumentException("The selected path contains unreachable lifecycle events.");
    }

    /// <summary>The trigger binding whose path was selected.</summary>
    public Id Trigger { get; }

    /// <summary>The first event of the selected trigger's path.</summary>
    public TriggerEventPort Entry { get; }

    /// <summary>Returns the immutable dependency pairs in this expanded path.</summary>
    public IReadOnlyCollection<(TriggerEventPort From, TriggerEventPort To)> Dependencies => _edges.ToArray();

    /// <summary>
    /// Normalizes one selected trigger path. Unsupported node types must be modeled explicitly,
    /// rather than interpreted as tasks or stages.
    /// </summary>
    public static TriggerEventGraph Expand(TriggerPathGraphArtifact graph, Id trigger,
        IEnumerable<Id> stages, IEnumerable<(Id Task, Id Stage)> taskOwners, IEnumerable<Id> gates = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(taskOwners);
        var stageList = stages.ToArray();
        var ownerList = taskOwners.ToArray();
        var gateList = (gates ?? []).ToArray();
        var stageIds = stageList.ToHashSet();
        var gateIds = gateList.ToHashSet();
        if (stageIds.Count != stageList.Length || ownerList.Select(x => x.Task).Distinct().Count() != ownerList.Length ||
            gateIds.Count != gateList.Length || gateIds.Overlaps(stageIds) ||
            ownerList.Any(x => !stageIds.Contains(x.Stage) || stageIds.Contains(x.Task) || gateIds.Contains(x.Task)))
            throw new ArgumentException("Stage and task identities and task owners must be unambiguous.");
        var owners = ownerList.ToDictionary(x => x.Task, x => x.Stage);
        var selected = graph.ToGraph().ReachableFrom(trigger);
        if (selected.Any(id => !stageIds.Contains(id) && !owners.ContainsKey(id) && !gateIds.Contains(id)))
            throw new NotSupportedException("The path contains a node type this planner cannot expand.");
        var selectedEdges = graph.Edges.Where(edge => selected.Contains(edge.From) && selected.Contains(edge.To)).ToArray();
        var selectedTasks = selected.Where(owners.ContainsKey).ToArray();
        var scopes = selected.Where(stageIds.Contains).Concat(selectedTasks.Select(task => owners[task])).ToHashSet();
        var ports = new HashSet<TriggerEventPort>();
        var edges = new HashSet<(TriggerEventPort From, TriggerEventPort To)>();
        TriggerEventPort Enter(Id stage) => new(stage, TriggerEventPortKind.StageEntered);
        TriggerEventPort Finish(Id stage) => new(stage, TriggerEventPortKind.StageCompleted);
        TriggerEventPort Start(Id task) => new(task, TriggerEventPortKind.TaskStarted);
        TriggerEventPort Done(Id task) => new(task, TriggerEventPortKind.TaskCompleted);
        TriggerEventPort StartGate(Id gate) => new(gate, TriggerEventPortKind.GateStarted);
        TriggerEventPort FinishGate(Id gate) => new(gate, TriggerEventPortKind.GateCompleted);
        void Add(TriggerEventPort from, TriggerEventPort to) { ports.Add(from); ports.Add(to); edges.Add((from, to)); }

        foreach (var stage in scopes) Add(Enter(stage), Finish(stage));
        foreach (var task in selectedTasks)
        {
            Add(Enter(owners[task]), Start(task));
            Add(Start(task), Done(task));
            Add(Done(task), Finish(owners[task]));
        }
        foreach (var gate in selected.Where(gateIds.Contains)) Add(StartGate(gate), FinishGate(gate));

        foreach (var edge in selectedEdges)
        {
            var sourceIsStage = stageIds.Contains(edge.From);
            var targetIsStage = stageIds.Contains(edge.To);
            var targetIsTask = owners.ContainsKey(edge.To);
            var sameScope = targetIsTask && (sourceIsStage
                ? edge.From == owners[edge.To]
                : owners.TryGetValue(edge.From, out var sourceOwner) && sourceOwner == owners[edge.To]);
            var from = sourceIsStage && sameScope ? Enter(edge.From)
                : sourceIsStage ? Finish(edge.From) : owners.ContainsKey(edge.From) ? Done(edge.From) : FinishGate(edge.From);
            var to = targetIsStage ? Enter(edge.To) : targetIsTask ? Start(edge.To) : StartGate(edge.To);
            Add(from, to);
            if (targetIsTask && !sameScope)
            {
                var targetStage = owners[edge.To];
                var stageHasPrerequisites = selectedEdges.Any(candidate => candidate.To == targetStage);
                if (!stageHasPrerequisites) Add(from, Enter(targetStage));
            }
        }

        var first = graph.Entries.Single(entry => entry.Trigger == trigger).Entry;
        if (owners.ContainsKey(first) && selectedEdges.Any(edge => edge.To == owners[first]))
            throw new ArgumentException("A trigger cannot enter a task while bypassing its owning stage's entry prerequisites.");
        var root = stageIds.Contains(first) ? Enter(first) : owners.ContainsKey(first) ? Enter(owners[first]) : StartGate(first);
        if (edges.Any(edge => edge.To == root))
            throw new ArgumentException("The selected trigger cannot bypass its entry prerequisites.");
        return new TriggerEventGraph(trigger, root, ports, edges);
    }

    /// <summary>Captures the normalized plan in deterministic order.</summary>
    public TriggerEventPlanArtifact Freeze()
    {
        var ports = _ports.OrderBy(port => port.Element).ThenBy(port => port.Kind).ToArray();
        var edges = _edges.OrderBy(edge => edge.From.Element).ThenBy(edge => edge.From.Kind)
            .ThenBy(edge => edge.To.Element).ThenBy(edge => edge.To.Kind)
            .Select(edge => new TriggerEventDependency(edge.From, edge.To)).ToArray();
        return new TriggerEventPlanArtifact(Trigger, Entry, ports, edges);
    }

    /// <summary>Restores and validates an explicitly frozen event plan.</summary>
    public static TriggerEventGraph Restore(TriggerEventPlanArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.Ports is null || artifact.Dependencies is null ||
            artifact.Ports.Any(port => !Enum.IsDefined(port.Kind)) ||
            artifact.Dependencies.Any(edge => edge is null))
            throw new ArgumentException("A frozen plan requires valid ports and dependencies.", nameof(artifact));
        var ports = artifact.Ports.ToHashSet();
        var edges = artifact.Dependencies.Select(edge => (edge.From, edge.To)).ToHashSet();
        if (ports.Count != artifact.Ports.Count || edges.Count != artifact.Dependencies.Count ||
            artifact.Entry.Kind is not (TriggerEventPortKind.StageEntered or TriggerEventPortKind.GateStarted) || !ports.Contains(artifact.Entry) ||
            edges.Any(edge => !ports.Contains(edge.From) || !ports.Contains(edge.To)) ||
            edges.Any(edge => edge.To == artifact.Entry))
            throw new ArgumentException("The frozen event plan contains invalid references or duplicate elements.", nameof(artifact));
        foreach (var element in ports.Select(port => port.Element).Distinct())
        {
            var enter = new TriggerEventPort(element, TriggerEventPortKind.StageEntered);
            var finish = new TriggerEventPort(element, TriggerEventPortKind.StageCompleted);
            var start = new TriggerEventPort(element, TriggerEventPortKind.TaskStarted);
            var done = new TriggerEventPort(element, TriggerEventPortKind.TaskCompleted);
            var gateStart = new TriggerEventPort(element, TriggerEventPortKind.GateStarted);
            var gateDone = new TriggerEventPort(element, TriggerEventPortKind.GateCompleted);
            var isStage = ports.Contains(enter) && ports.Contains(finish) && !ports.Contains(start) && !ports.Contains(done) && !ports.Contains(gateStart) && !ports.Contains(gateDone) && edges.Contains((enter, finish));
            var isTask = ports.Contains(start) && ports.Contains(done) && !ports.Contains(enter) && !ports.Contains(finish) && !ports.Contains(gateStart) && !ports.Contains(gateDone) && edges.Contains((start, done));
            var isGate = ports.Contains(gateStart) && ports.Contains(gateDone) && !ports.Contains(enter) && !ports.Contains(finish) && !ports.Contains(start) && !ports.Contains(done) && edges.Contains((gateStart, gateDone));
            if (!isStage && !isTask && !isGate)
                throw new ArgumentException("Every frozen element needs one complete lifecycle pair.", nameof(artifact));
        }
        var reachable = new HashSet<TriggerEventPort>();
        var pending = new Stack<TriggerEventPort>();
        pending.Push(artifact.Entry);
        while (pending.TryPop(out var port))
            if (reachable.Add(port))
                foreach (var edge in edges.Where(edge => edge.From == port)) pending.Push(edge.To);
        if (!ports.SetEquals(reachable))
            throw new ArgumentException("The frozen event plan contains unreachable events.", nameof(artifact));
        return new TriggerEventGraph(artifact.Trigger, artifact.Entry, ports, edges);
    }

    /// <summary>Returns ports whose predecessor events have all been recorded.</summary>
    public IReadOnlySet<TriggerEventPort> ReadyAfter(IEnumerable<TriggerEventPort> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var done = completed.ToHashSet();
        if (!done.IsSubsetOf(_ports) || _edges.Any(edge => done.Contains(edge.To) && !done.Contains(edge.From)))
            throw new ArgumentException("Recorded events must belong to this path and satisfy their prerequisites.", nameof(completed));
        return _ports.Where(port => !done.Contains(port) &&
            _edges.Where(edge => edge.To == port).All(edge => done.Contains(edge.From))).ToHashSet();
    }

    private void ValidateAcyclic()
    {
        var visiting = new HashSet<TriggerEventPort>();
        var visited = new HashSet<TriggerEventPort>();
        void Visit(TriggerEventPort port)
        {
            if (visited.Contains(port)) return;
            if (!visiting.Add(port)) throw new ArgumentException("The expanded stage/task event graph contains a cycle.");
            foreach (var edge in _edges.Where(edge => edge.From == port)) Visit(edge.To);
            visiting.Remove(port);
            visited.Add(port);
        }
        foreach (var port in _ports) Visit(port);
    }
}
