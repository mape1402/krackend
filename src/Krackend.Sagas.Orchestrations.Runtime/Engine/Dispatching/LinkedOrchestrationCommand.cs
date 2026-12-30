namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;

/// <summary>Durable addressing for a child. Compensation targets the same idempotency key as start.</summary>
public sealed record LinkedOrchestrationCommand(OrchestrationCallArtifact Call, Id ParentInstance,
    Id ParentArtifact, string StartKey, bool Compensate)
{
    /// <summary>Sticky node selection retained across task retries and compensation.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string TargetNode { get; init; }

    internal static TaskRuntimeCommandDescriptor Describe(OrchestrationInstance parent, OrchestrationCallArtifact call,
        bool compensate, string targetNode = null)
    {
        var routeKey = $"TriggerGraph.ChildNode:{call.Task}";
        if (parent.Metadata.TryGetValue(routeKey, out var selected)) targetNode = selected.GetValue<string>();
        else if (targetNode is not null) parent.Metadata[routeKey] = System.Text.Json.Nodes.JsonValue.Create(targetNode);
        var settings = new LinkedOrchestrationCommand(call, parent.Id, parent.RuntimeOrchestrationArtifactId,
            call.StartKey(parent.Id), compensate) { TargetNode = targetNode };
        return new TaskRuntimeCommandDescriptor
        {
            Transport = RemoteCommandTransport.LinkedOrchestration,
            SettingsPayload = JsonSerializer.Serialize(settings)
        };
    }

    /// <summary>Reject replay across parents, attempts with the wrong operation, and a changed child key.</summary>
    public static LinkedOrchestrationCommand Read(RemoteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.RemoteCommandTransport != RemoteCommandTransport.LinkedOrchestration ||
            string.IsNullOrWhiteSpace(command.SettingsPayload))
            throw new InvalidOperationException("A linked command requires its durable settings.");
        var settings = JsonSerializer.Deserialize<LinkedOrchestrationCommand>(command.SettingsPayload);
        if (settings?.Call is null || settings.ParentInstance.ToString() != command.OrchestrationInstanceId ||
            settings.ParentArtifact == default || settings.StartKey != settings.Call.StartKey(settings.ParentInstance) ||
            settings.Compensate != !string.IsNullOrWhiteSpace(command.MessageMetadata?.CompensationExecutionId) ||
            command.AwaitResponse == settings.Compensate)
            throw new InvalidOperationException("Inconsistent child dispatch identity.");
        return settings;
    }
}
