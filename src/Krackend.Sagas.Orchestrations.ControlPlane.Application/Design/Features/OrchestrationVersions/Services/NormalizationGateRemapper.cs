namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>Copies gates into a new version while preserving schema contracts and remapping local identities.</summary>
internal static class NormalizationGateRemapper
{
    public static (IReadOnlyList<NormalizationGateArtifact> Gates, IReadOnlyDictionary<Id, Id> GateIds) Copy(
        IReadOnlyList<NormalizationGateArtifact> gates, IReadOnlyDictionary<Id, Id> localIds)
    {
        var source = gates ?? [];
        var gateIds = source.ToDictionary(gate => gate.Id, _ => Id.New());
        SchemaBindingArtifact CopyBinding(SchemaBindingArtifact binding) => binding is null ? null : binding with
        {
            Id = Id.New(),
            ElementId = gateIds.TryGetValue(binding.ElementId, out var gateId) ? gateId
                : localIds.TryGetValue(binding.ElementId, out var mapped) ? mapped : binding.ElementId
        };
        return (source.Select(gate => gate with
        {
            Id = gateIds[gate.Id],
            CanonicalOutput = CopyBinding(gate.CanonicalOutput),
            Inputs = gate.Inputs?.Select(input => input with { InputSchema = CopyBinding(input.InputSchema) }).ToArray()
        }).ToArray(), gateIds);
    }
}
