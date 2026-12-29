using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.SchemaRegistry;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>One graph location, independent of schema IDs reused across graph ports.</summary>
public sealed record GraphInventoryPort(string Location, SchemaBindingArtifact Binding, SchemaContractKind RequiredRole);

/// <summary>Edits exactly one draft port without replacing the rest of the graph.</summary>
public sealed record GraphInventoryEdit(string Location, string BindingId, string Key, string Version,
    SchemaContractKind Role, BackendMapBinding Link)
{
    /// <summary>Enumerates schema locations offered by the designer.</summary>
    public static IEnumerable<GraphInventoryPort> Ports(TriggerPathGraphArtifact graph,
        IReadOnlyList<NormalizationGateArtifact> gates, IReadOnlyList<SwitchGateArtifact> switches)
    {
        foreach (var gate in gates ?? [])
        {
            yield return new($"Gate {gate.Key} output", gate.CanonicalOutput, SchemaContractKind.Unspecified);
            foreach (var input in gate.Inputs)
                yield return new($"Gate {gate.Key} input {input.Key}", input.InputSchema, SchemaContractKind.Unspecified);
        }
        foreach (var gate in switches ?? [])
            foreach (var option in gate.Options)
                yield return new($"Switch {gate.Key} option {option.Key}", option.PayloadSchema, SchemaContractKind.Unspecified);
        foreach (var join in graph?.Joins ?? [])
            yield return new($"Join {join.Target.Element} {join.Target.Kind}", join.CanonicalPayload, SchemaContractKind.Unspecified);
        foreach (var entry in graph?.CallableEntries ?? [])
        {
            yield return new($"Child {entry.Id} request", entry.Request, SchemaContractKind.CommandRequest);
            yield return new($"Child {entry.Id} result", entry.Result, SchemaContractKind.CommandResponse);
        }
    }

    /// <summary>Maps an explicit payload role to its inventory type.</summary>
    public static string InventoryKind(SchemaContractKind role) => role switch
    {
        SchemaContractKind.Event => "event",
        SchemaContractKind.CommandRequest or SchemaContractKind.CommandResponse => "command",
        _ => throw new ArgumentException("Choose an explicit event, command request or command response.")
    };

    internal void Apply(OrchestrationVersion current)
    {
        var graph = current.TriggerPathGraph;
        var matches = Ports(graph, current.NormalizationGates, current.SwitchGates)
            .Where(p => p.Location == Location && p.Binding.Id.ToString() == BindingId).Take(2).ToArray();
        if (matches.Length != 1 || matches[0].Binding.ContractKey != Key ||
            matches[0].Binding.ContractVersion.ToString() != Version)
            throw new ArgumentException("The graph binding changed or is ambiguous. Reload the draft.");
        var port = matches[0];
        if (Link is not null && ((port.RequiredRole != SchemaContractKind.Unspecified && port.RequiredRole != Role) ||
            !BackendMapBinding.Accepts(Link.Encode(), InventoryKind(Role), Key, Version)))
            throw new ArgumentException("The selected inventory contract does not match this graph port.");

        SchemaBindingArtifact Replace(string location, SchemaBindingArtifact binding)
        {
            if (location != Location || binding.Id != port.Binding.Id) return binding;
            var role = Link is null ? binding.ContractKind : Role;
            return binding with { BackendMap = Link, ContractKind = role, Snapshot = null };
        }
        current.NormalizationGates = current.NormalizationGates?.Select(g => g with
        {
            CanonicalOutput = Replace($"Gate {g.Key} output", g.CanonicalOutput),
            Inputs = g.Inputs.Select(i => i with { InputSchema = Replace($"Gate {g.Key} input {i.Key}", i.InputSchema) }).ToArray()
        }).ToArray();
        current.SwitchGates = current.SwitchGates?.Select(g => g with
        {
            Options = g.Options.Select(o => o with { PayloadSchema = Replace($"Switch {g.Key} option {o.Key}", o.PayloadSchema) }).ToArray()
        }).ToArray();
        if (graph is not null) current.TriggerPathGraph = graph with
        {
            Joins = graph.Joins?.Select(j => j with
            {
                CanonicalPayload = Replace($"Join {j.Target.Element} {j.Target.Kind}", j.CanonicalPayload)
            }).ToArray(),
            CallableEntries = graph.CallableEntries?.Select(e => e with
            {
                Request = Replace($"Child {e.Id} request", e.Request),
                Result = Replace($"Child {e.Id} result", e.Result)
            }).ToArray()
        };
    }
}
