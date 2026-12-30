namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>A directed entry path for stages and tasks, shared by one or more triggers.</summary>
public sealed class TriggerPathGraph
{
    private readonly Dictionary<Id, Id[]> _edges;
    private readonly Dictionary<Id, Id> _entries;

    /// <summary>Creates a graph with explicit trigger entry nodes and directed node transitions.</summary>
    public TriggerPathGraph(IEnumerable<Id> nodes, IEnumerable<(Id From, Id To)> edges,
        IEnumerable<(Id Trigger, Id Entry)> entries)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(entries);

        var nodeList = nodes.ToArray();
        var nodeSet = nodeList.ToHashSet();
        if (nodeSet.Count != nodeList.Length)
            throw new ArgumentException("Graph node identifiers must be unique.", nameof(nodes));

        var links = edges.ToArray();
        if (links.Any(link => !nodeSet.Contains(link.From) || !nodeSet.Contains(link.To)))
            throw new ArgumentException("Every edge must reference existing nodes.", nameof(edges));
        if (links.Distinct().Count() != links.Length)
            throw new ArgumentException("Graph edges must be unique.", nameof(edges));

        _edges = nodeSet.ToDictionary(node => node,
            node => links.Where(link => link.From == node).Select(link => link.To).ToArray());
        var entryList = entries.ToArray();
        if (entryList.Select(entry => entry.Trigger).Distinct().Count() != entryList.Length ||
            entryList.Any(entry => !nodeSet.Contains(entry.Entry)))
            throw new ArgumentException("Each trigger must have one existing entry node.", nameof(entries));
        _entries = entryList.ToDictionary(entry => entry.Trigger, entry => entry.Entry);

        var visiting = new HashSet<Id>();
        var visited = new HashSet<Id>();
        foreach (var node in nodeSet)
            Visit(node, visiting, visited);
    }

    /// <summary>Returns all nodes reachable from a trigger, including shared convergence nodes.</summary>
    public IReadOnlySet<Id> ReachableFrom(Id trigger)
    {
        if (!_entries.TryGetValue(trigger, out var entry))
            throw new ArgumentException("Trigger has no configured graph entry.", nameof(trigger));
        var reachable = new HashSet<Id>();
        var pending = new Stack<Id>();
        pending.Push(entry);
        while (pending.TryPop(out var node))
            if (reachable.Add(node))
                foreach (var next in _edges[node])
                    pending.Push(next);
        return reachable;
    }

    /// <summary>Returns reachable nodes whose reachable predecessors are complete.</summary>
    public IReadOnlySet<Id> ReadyFrom(Id trigger, IEnumerable<Id> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var reachable = ReachableFrom(trigger);
        var done = completed.ToHashSet();
        if (!done.IsSubsetOf(reachable))
            throw new ArgumentException("Completed nodes must belong to the selected trigger path.", nameof(completed));
        if (reachable.Any(predecessor => !done.Contains(predecessor) &&
            _edges[predecessor].Any(successor => done.Contains(successor))))
            throw new ArgumentException("A completed node cannot have incomplete reachable predecessors.", nameof(completed));

        var ready = new HashSet<Id>(reachable);
        ready.ExceptWith(done);
        foreach (var predecessor in reachable)
            if (!done.Contains(predecessor))
                foreach (var successor in _edges[predecessor])
                    ready.Remove(successor);
        return ready;
    }

    private void Visit(Id node, HashSet<Id> visiting, HashSet<Id> visited)
    {
        if (visited.Contains(node)) return;
        if (!visiting.Add(node)) throw new ArgumentException("Graph cycles are not supported.");
        foreach (var next in _edges[node]) Visit(next, visiting, visited);
        visiting.Remove(node);
        visited.Add(node);
    }
}
