namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;

/// <summary>
/// Projects lifecycle receipts into the existing instance state without storing business payloads.
/// The caller must persist the instance in the same runtime transaction as the associated transition.
/// </summary>
internal static class TriggerEventJournalState
{
    private const string MetadataKey = "TriggerGraph.EventJournal";
    private const int CurrentVersion = 2;

    /// <summary>Returns null for an old instance; historical events are never inferred.</summary>
    public static TriggerEventJournal Read(OrchestrationInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Metadata is null || !instance.Metadata.TryGetValue(MetadataKey, out var raw)) return null;
        try
        {
            if (raw is not JsonObject envelope || envelope["Version"]?.GetValue<int>() is not (1 or CurrentVersion) || envelope["Journal"] is null)
                throw new InvalidOperationException("The trigger event journal has an unsupported or incomplete format.");
            if (envelope["Version"]!.GetValue<int>() == CurrentVersion)
            {
                if (!JsonNode.DeepEquals(envelope["Origin"], Origin(instance)))
                    throw new InvalidOperationException("The journal belongs to another instance or artifact version.");
            }
            else if (envelope.ContainsKey("Origin"))
                throw new InvalidOperationException("A legacy journal cannot contain a versioned origin.");
            var artifact = envelope["Journal"]!.Deserialize<TriggerEventJournalArtifact>()
                ?? throw new InvalidOperationException("The trigger event journal is empty.");
            return TriggerEventJournal.Restore(artifact);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidOperationException("The trigger event journal cannot be restored.", error);
        }
    }

    /// <summary>Initializes a journal once, or verifies that an existing plan is identical.</summary>
    public static bool Initialize(OrchestrationInstance instance, TriggerEventGraph plan)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(plan);
        var existing = Read(instance);
        if (existing is not null)
        {
            if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(existing.Freeze().Plan), JsonSerializer.SerializeToNode(plan.Freeze())))
                throw new InvalidOperationException("A trigger event journal cannot change its frozen plan.");
            return false;
        }
        Write(instance, TriggerEventJournal.Start(plan));
        return true;
    }

    /// <summary>Stages an idempotent receipt; the caller commits it with the runtime state transition.</summary>
    public static bool Record(OrchestrationInstance instance, string eventId, TriggerEventPort port)
    {
        if (port.Kind == TriggerEventPortKind.GateCompleted)
            throw new InvalidOperationException("Gate completion requires its canonical output.");
        var journal = Read(instance) ?? throw new InvalidOperationException("The trigger event journal has not been initialized.");
        var next = journal.Append(eventId, port);
        if (ReferenceEquals(journal, next)) return false;
        // A legacy journal has no evidence of its original version. Do not invent it on replay.
        Write(instance, next, instance.Metadata[MetadataKey]["Version"]!.GetValue<int>());
        return true;
    }

    internal static void ApplySelection(OrchestrationInstance instance, TriggerEventJournal journal)
        => Write(instance, journal, instance.Metadata[MetadataKey]["Version"]!.GetValue<int>());

    private const string Outputs = "normalizationOutputs";

    /// <summary>Stages a validated result and its receipt for one revision-checked instance save.</summary>
    public static bool CompleteGate(OrchestrationInstance instance, string eventId, Id gate,
        NormalizationGateExecutionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.InputKey) ||
            string.IsNullOrWhiteSpace(result.OutputContract?.ContentHash) ||
            string.IsNullOrWhiteSpace(result.OutputContract.ContractVersion))
            throw new InvalidOperationException("A successful normalization with a frozen contract is required.");
        var journal = Read(instance) ?? throw new InvalidOperationException("Missing trigger journal.");
        var next = journal.Append(eventId, new(gate, TriggerEventPortKind.GateCompleted));
        if (instance.SnapshotPayload is not JsonObject root || !root.ContainsKey("trigger"))
            throw new InvalidOperationException("Missing original trigger snapshot.");
        var token = new JsonObject
        {
            ["EventId"] = eventId,
            ["InputKey"] = result.InputKey,
            ["Contract"] = JsonSerializer.SerializeToNode(result.OutputContract),
            ["Payload"] = result.OutputPayload?.DeepClone()
        };
        var key = gate.ToString();
        var existing = root[Outputs]?[key];
        if (ReferenceEquals(next, journal))
        {
            if (!JsonNode.DeepEquals(existing, token))
                throw new InvalidOperationException("A replay cannot replace the recorded gate output.");
            return false;
        }
        if (existing is not null) throw new InvalidOperationException("Gate output has no matching receipt.");
        var snapshot = root.DeepClone();
        snapshot[Outputs] ??= new JsonObject();
        snapshot[Outputs]![key] = token;
        Write(instance, next, instance.Metadata[MetadataKey]["Version"]!.GetValue<int>());
        instance.SnapshotPayload = snapshot;
        return true;
    }

    /// <summary>Resumes a completed gate without repeating its mapping or sharing mutable payload nodes.</summary>
    public static NormalizationGateExecutionResult ReadGate(OrchestrationInstance instance, Id gate)
    {
        var journal = Read(instance) ?? throw new InvalidOperationException("Missing trigger journal.");
        var receipt = journal.Freeze().Events.SingleOrDefault(item =>
            item.Port == new TriggerEventPort(gate, TriggerEventPortKind.GateCompleted));
        var token = instance.SnapshotPayload?[Outputs]?[gate.ToString()];
        if (receipt is null && token is null) return null;
        if (receipt is null || token is not JsonObject output || !output.ContainsKey("Payload") ||
            output["EventId"]?.GetValue<string>() != receipt.EventId ||
            string.IsNullOrWhiteSpace(output["InputKey"]?.GetValue<string>()) ||
            output["Contract"]?.Deserialize<SchemaContractSnapshotArtifact>() is not { } contract ||
            string.IsNullOrWhiteSpace(contract.ContentHash) || string.IsNullOrWhiteSpace(contract.ContractVersion))
            throw new InvalidOperationException("Gate output and journal receipt are inconsistent.");
        return new NormalizationGateExecutionResult
        {
            Succeeded = true, InputKey = output["InputKey"]!.GetValue<string>(),
            OutputPayload = output["Payload"]?.DeepClone(), OutputContract = contract
        };
    }

    private static JsonObject Origin(OrchestrationInstance instance) => new()
    {
        ["InstanceId"] = instance.Id.ToString(),
        ["ArtifactId"] = instance.RuntimeOrchestrationArtifactId.ToString(),
        ["OrchestrationVersion"] = instance.OrchestrationVersion
    };

    private static void Write(OrchestrationInstance instance, TriggerEventJournal journal, int version = CurrentVersion)
    {
        var next = new JsonObject
        {
            ["Version"] = version,
            ["Journal"] = JsonSerializer.SerializeToNode(journal.Freeze())
        };
        if (version == CurrentVersion) next["Origin"] = Origin(instance);
        (instance.Metadata ??= new Dictionary<string, JsonNode>())[MetadataKey] = next;
    }
}
