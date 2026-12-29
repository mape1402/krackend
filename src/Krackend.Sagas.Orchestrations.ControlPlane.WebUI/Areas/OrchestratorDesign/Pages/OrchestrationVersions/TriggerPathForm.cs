namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Edits control flow while resolving canonical bindings from the server's draft.</summary>
public static class TriggerPathForm
{
    /// <summary>Existing binding identities are retained when the same target is saved again.</summary>
    public static IReadOnlyList<SchemaBindingArtifact> Bindings(TriggerPathGraphArtifact graph,
        IReadOnlyList<NormalizationGateArtifact> gates, IReadOnlyList<SwitchGateArtifact> switches)
        => (graph?.Joins ?? []).Select(j => j.CanonicalPayload)
            .Concat((gates ?? []).Select(g => g.CanonicalOutput))
            .Concat((switches ?? []).SelectMany(g => g.Options.Select(o => o.PayloadSchema)))
            .DistinctBy(b => b.Id).ToArray();

    /// <summary>Parse the two optional sections without accepting client-supplied schema snapshots.</summary>
    public static TriggerPathGraphArtifact Apply(TriggerPathGraphArtifact graph, TriggerPathGraphArtifact previous,
        IReadOnlyList<SchemaBindingArtifact> bindings, string terminals, string joins)
    {
        static IEnumerable<string[]> Rows(string text) => (text ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(',', StringSplitOptions.TrimEntries));
        static Id Parse(string text) => Ulid.TryParse(text, out var id) ? new Id(id)
            : throw new ArgumentException($"Invalid graph identifier '{text}'.");
        static T Name<T>(string value) where T : struct, Enum =>
            Enum.TryParse<T>(value, true, out var parsed) && Enum.IsDefined(parsed) &&
                string.Equals(value, parsed.ToString(), StringComparison.OrdinalIgnoreCase)
                ? parsed : throw new ArgumentException($"Invalid graph setting '{value}'.");

        var outcomes = Rows(terminals).Select(row => row.Length == 2
            ? new TriggerPathTerminalArtifact(Parse(row[0]), Name<TriggerPathTerminalOutcome>(row[1]))
            : throw new ArgumentException("A terminal requires a node ID and outcome.")).ToArray();
        var declarations = Rows(joins).Select(row =>
        {
            if (row.Length is not (4 or 5)) throw new ArgumentException("A join requires four or five fields.");
            var target = new TriggerEventPort(Parse(row[0]), Name<TriggerEventPortKind>(row[1]));
            if (target.Kind is not (TriggerEventPortKind.StageEntered or TriggerEventPortKind.TaskStarted or TriggerEventPortKind.GateStarted))
                throw new ArgumentException("Choose a stage, task or gate entry port.");
            var mode = Name<TriggerJoinMode>(row[2]);
            var bindingId = Parse(row[3]);
            var binding = bindings.SingleOrDefault(b => b.Id == bindingId)
                ?? throw new ArgumentException("Select an existing canonical binding.");
            var inputs = graph.Edges.Where(e => e.To == target.Element).Select(e => e.From).ToArray();
            Id? source = row.Length == 5 ? Parse(row[4]) : null;
            if (inputs.Length < 2 || (mode == TriggerJoinMode.AllActive ? source is null || !inputs.Contains(source.Value) : source.HasValue))
                throw new ArgumentException("A join needs two inputs. Only AllActive requires one incoming payload source.");
            if (previous?.Joins?.Any(j => j.Target == target && j.CanonicalPayload.Id == bindingId) != true)
                binding = binding with { Id = Id.New(), ElementId = target.Element,
                    ElementType = target.Kind == TriggerEventPortKind.TaskStarted ? ElementType.Task :
                        target.Kind == TriggerEventPortKind.StageEntered ? ElementType.Stage : ElementType.Orchestration };
            return new TriggerJoinArtifact(target, inputs, mode, binding, source);
        }).ToArray();
        if (declarations.Select(j => j.Target.Element).Distinct().Count() != declarations.Length)
            throw new ArgumentException("Only one join can be declared per node.");
        var result = graph with
        {
            CallableEntries = previous?.CallableEntries,
            Calls = previous?.Calls,
            Terminals = outcomes.Length == 0 ? null : outcomes,
            Joins = declarations.Length == 0 ? null : declarations
        };
        result.ValidateTerminalDeclarations();
        return result;
    }
}
