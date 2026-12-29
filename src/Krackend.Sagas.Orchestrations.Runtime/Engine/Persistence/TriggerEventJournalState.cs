namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

using System.Text.Json;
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
    private const int CurrentVersion = 1;

    /// <summary>Returns null for an old instance; historical events are never inferred.</summary>
    public static TriggerEventJournal Read(OrchestrationInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Metadata is null || !instance.Metadata.TryGetValue(MetadataKey, out var raw)) return null;
        try
        {
            if (raw is not JsonObject envelope || envelope["Version"]?.GetValue<int>() != CurrentVersion || envelope["Journal"] is null)
                throw new InvalidOperationException("The trigger event journal has an unsupported or incomplete format.");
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
        var journal = Read(instance) ?? throw new InvalidOperationException("The trigger event journal has not been initialized.");
        var next = journal.Append(eventId, port);
        if (ReferenceEquals(journal, next)) return false;
        Write(instance, next);
        return true;
    }

    private static void Write(OrchestrationInstance instance, TriggerEventJournal journal)
    {
        var next = new JsonObject
        {
            ["Version"] = CurrentVersion,
            ["Journal"] = JsonSerializer.SerializeToNode(journal.Freeze())
        };
        (instance.Metadata ??= new Dictionary<string, JsonNode>())[MetadataKey] = next;
    }
}
