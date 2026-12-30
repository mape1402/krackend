namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;

/// <summary>Port receipts share the handler's instance write and transaction with the execution row.</summary>
internal static class TriggerPortState
{
    private const string Inputs = "triggerGraphInputs";
    private const string Outputs = "triggerGraphOutputs";
    private const string TaskId = "TriggerGraph.TaskId";

    public static void Start(OrchestrationInstance instance, TriggerEventPort port, string payload, Id? source)
    {
        if (TriggerEventJournalState.Read(instance) is null) return;
        var token = new JsonObject { ["source"] = source?.ToString(), ["payload"] = payload is null ? null : JsonNode.Parse(payload) };
        Put(instance, Inputs, port, token);
    }

    public static void Track(OrchestrationInstance instance, TaskExecution task, Id id)
    {
        if (TriggerEventJournalState.Read(instance) is not null)
            task.Metadata[TaskId] = JsonValue.Create(id.ToString());
    }

    public static void CompleteTask(OrchestrationInstance instance, TaskExecution task, JsonNode response)
    {
        if (TriggerEventJournalState.Read(instance) is null) return;
        Put(instance, Outputs, new(DefinitionId(task), TriggerEventPortKind.TaskCompleted),
            new JsonObject { ["payload"] = response?.DeepClone() });
    }

    internal static Id DefinitionId(TaskExecution task)
    {
        if (!task.Metadata.TryGetValue(TaskId, out var value) || !Ulid.TryParse(value.GetValue<string>(), out var id))
            throw new InvalidOperationException("Missing graph task identity.");
        return new Id(id);
    }

    private static void Put(OrchestrationInstance instance, string collection, TriggerEventPort port, JsonObject token)
    {
        if (instance.SnapshotPayload is not JsonObject root || !root.ContainsKey("trigger"))
            throw new InvalidOperationException("Missing trigger payload envelope.");
        var snapshot = root.DeepClone();
        snapshot[collection] ??= new JsonObject();
        var key = port.Element.ToString();
        if (snapshot[collection]!.AsObject().ContainsKey(key) ||
            !TriggerEventJournalState.Record(instance, $"{port.Kind}:{key}", port))
            throw new InvalidOperationException("The port has already been consumed.");
        snapshot[collection]![key] = token;
        instance.SnapshotPayload = snapshot;
    }

    public static JsonNode Payload(OrchestrationInstance instance, Id id, bool input)
    {
        if (instance.SnapshotPayload?[input ? Inputs : Outputs]?[id.ToString()] is not JsonObject token ||
            !token.ContainsKey("payload"))
            throw new InvalidOperationException($"Missing graph payload at {id}.");
        return token["payload"]?.DeepClone();
    }
}
