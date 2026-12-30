namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Instances;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

/// <summary>Read-only lifecycle history from a persisted journal, independent of the current design.</summary>
public sealed record TriggerExecutionTrace(Id Trigger, IReadOnlyList<TriggerEventReceipt> Events,
    IReadOnlyList<TriggerEventPort> Remaining, IReadOnlyList<TriggerExecutionTrace.Choice> Switches, Id? Parent)
{
    /// <summary>A recorded branch decision and the ports excluded by that decision.</summary>
    public sealed record Choice(Id Gate, Id Option, IReadOnlyList<TriggerEventPort> Excluded);

    /// <summary>Do not infer success or branch membership when diagnostics are missing or incomplete.</summary>
    public static TriggerExecutionTrace Read(string metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata) || !metadata.Contains("TriggerGraph.EventJournal", StringComparison.Ordinal))
            return null;
        try
        {
            var root = JsonNode.Parse(metadata)?.AsObject();
            var envelope = root?["TriggerGraph.EventJournal"]?.AsObject();
            if (envelope?["Version"]?.GetValue<int>() is not (1 or 2)) return null;
            var snapshot = envelope["Journal"]?.Deserialize<TriggerEventJournalArtifact>();
            if (snapshot is null) return null;
            var journal = TriggerEventJournal.Restore(snapshot).Freeze();
            var completed = journal.Events.Select(e => e.Port).ToHashSet();
            var remaining = journal.Plan.Ports.Where(p => !completed.Contains(p)).ToArray();
            var choices = root["TriggerGraph.Switches"]?.Deserialize<Choice[]>() ?? [];
            var receipts = journal.Events.Where(e => e.EventId.StartsWith("Switch:", StringComparison.Ordinal)).ToArray();
            if (choices.Length != receipts.Length) return null;
            for (var i = 0; i < choices.Length; i++)
            {
                var choice = choices[i];
                if (choice?.Excluded is null || receipts[i].Port != new TriggerEventPort(choice.Gate, TriggerEventPortKind.GateCompleted) ||
                    receipts[i].EventId != $"Switch:{choice.Gate}:{choice.Option}" ||
                    choice.Excluded.Any(p => journal.Plan.Ports.Contains(p))) return null;
            }
            var parent = root["TriggerGraph.Parent"]?.Deserialize<LinkedOrchestrationCommand>();
            return new(journal.Plan.Trigger, journal.Events, remaining, choices, parent?.ParentInstance);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
