namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Execution;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Default runtime artifact migrator that normalizes legacy linear artifacts to the extension-ready schema.
/// </summary>
public sealed class DefaultOrchestrationArtifactMigrator : IOrchestrationArtifactMigrator
{
    private sealed record CommandChannel(SchemaBindingArtifact SchemaBinding) : ITriggerChannelArtifact
    {
        public TriggerType TriggerType => TriggerType.Custom;
    }

    /// <inheritdoc />
    public OrchestrationArtifact Migrate(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);

        return ValidateAndMigrate(artifact);
    }

    internal static OrchestrationArtifact ValidateAndMigrate(OrchestrationArtifact artifact)
    {
        if (artifact.TriggerPathGraph is { } graph)
        {
            if (graph.CallableEntries is { Count: > 0 } commands)
            {
                if (commands.Any(e => e is null || e.Id == default || e.Result is null ||
                    e.AllowedCallerDefinitions is not { Count: > 0 } || artifact.TriggerBindings.Any(t => t.Id == e.Id)))
                    throw new ArgumentException("Invalid command-only entry.");
                graph = graph.WithCommandPaths();
                artifact = artifact with
                {
                    TriggerPathGraph = graph,
                    TriggerBindings = [.. artifact.TriggerBindings, .. commands.Select(e =>
                        new TriggerBindingArtifact(e.Id, TriggerType.Custom, new CommandChannel(e.Request), true))]
                };
            }
            if (artifact.CompensationPlan is not null)
                throw new NotSupportedException("A graph requires path-based compensation instead of a linear compensation plan.");
            if (artifact.TriggerEventPlans is not { Count: > 0 } plans)
                throw new NotSupportedException("Graph execution requires complete event plans.");
            graph.ValidateReferences(artifact);
            var enabled = artifact.TriggerBindings.Where(t => t.IsEnabled).Select(t => t.Id).ToHashSet();
            if (plans.Count != enabled.Count || !enabled.SetEquals(plans.Select(plan => plan.Trigger)))
                throw new ArgumentException("Each enabled trigger requires exactly one frozen plan.");
            var paths = graph.ToGraph();
            if (!enabled.SelectMany(paths.ReachableFrom).ToHashSet().SetEquals(graph.Nodes))
                throw new ArgumentException("Graph nodes must be reachable from enabled triggers.");
            foreach (var plan in plans)
            {
                var path = new Control.TriggerPortPlan(artifact, plan);
                var trigger = artifact.TriggerBindings.Single(t => t.Id == plan.Trigger);
                var tasks = plan.Ports.Where(p => p.Kind == TriggerEventPortKind.TaskStarted)
                    .ToDictionary(p => p.Element, p => path.Tasks[p.Element].Task.Configuration as MessagingTaskConfigurationArtifact
                        ?? throw new NotSupportedException($"No graph payload contract for task {p.Element}."));
                TriggerPayloadContracts.Validate(graph, plan,
                    trigger.TriggerChannel?.SchemaBinding, tasks, artifact.NormalizationGates ?? [],
                    artifact.SwitchGates ?? [], graph.CallableEntries?.SingleOrDefault(e => e.Id == plan.Trigger)?.Result);
            }
        }
        else if (artifact.NormalizationGates is { Count: > 0 } || artifact.TriggerEventPlans is { Count: > 0 })
            throw new NotSupportedException("Normalization gates and frozen plans require a trigger graph.");
        else if (artifact.SwitchGates is { Count: > 0 })
            throw new NotSupportedException("Switch gates require a trigger graph.");

        var migratedStages = (artifact.StageDefinitions ?? Array.Empty<StageArtifact>())
            .Select(MigrateStage)
            .ToArray();
        if (artifact.TriggerPathGraph?.Calls is { Count: > 0 } calls)
        {
            var linked = calls.ToDictionary(call => call.Task);
            var tasks = migratedStages.Where(s => s.IsEnabled).SelectMany(s => s.TaskDefinitions)
                .Where(t => t.IsEnabled).ToDictionary(t => t.Id);
            foreach (var call in calls)
            {
                if (!tasks.TryGetValue(call.Task, out var task) || !artifact.TriggerPathGraph.Nodes.Contains(call.Task) ||
                    task.Kind != TaskKind.Messaging || task.Compensation is not null ||
                    (call.WaitForCompletion ? task.DispatchType != TaskDispatchType.FireAndWaitCallback || call.DetachedPolicy.HasValue :
                        task.DispatchType != TaskDispatchType.FireAndForget || call.DetachedPolicy is not { } policy || !Enum.IsDefined(policy)) ||
                    call.ChildDefinition == default ||
                    call.ChildDefinition == artifact.OrchestrationDefinitionId || call.ChildVersion == default ||
                    call.Entry == default || string.IsNullOrWhiteSpace(call.Checksum))
                    throw new ArgumentException($"Unsupported or unpinned child call at task {call.Task}.");
            }
            migratedStages = migratedStages.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { LinkedCall = linked.GetValueOrDefault(t.Id) }).ToArray()
            }).ToArray();
        }
        var requiredCapabilities = MergeRequiredCapabilities(
            artifact,
            migratedStages,
            artifact.TriggerBindings ?? Array.Empty<TriggerBindingArtifact>());

        return artifact with
        {
            ArtifactSchemaVersion = OrchestrationArtifactSchemaVersions.Current,
            ExecutionPolicy = artifact.ExecutionPolicy ?? ExecutionPolicyArtifact.Empty,
            RequiredCapabilities = requiredCapabilities,
            StageDefinitions = migratedStages
        };
    }

    private static StageArtifact MigrateStage(StageArtifact stage)
        => stage with
        {
            ExecutionPolicy = stage.ExecutionPolicy ?? ExecutionPolicyArtifact.Empty,
            TaskDefinitions = (stage.TaskDefinitions ?? Array.Empty<TaskArtifact>())
                .Select(MigrateTask)
                .ToArray()
        };

    private static TaskArtifact MigrateTask(TaskArtifact task)
    {
        var extensionKey = string.IsNullOrWhiteSpace(task.ExtensionKey)
            ? ExtensionConstants.BuiltInExtensionKey
            : task.ExtensionKey.Trim();
        var capabilityKey = string.IsNullOrWhiteSpace(task.CapabilityKey)
            ? ResolveBuiltInTaskCapability(task.Kind)
            : task.CapabilityKey.Trim();

        return task with
        {
            LinkedCall = null,
            ExtensionKey = extensionKey,
            CapabilityKey = capabilityKey,
            CapabilityVersion = string.IsNullOrWhiteSpace(task.CapabilityVersion)
                ? "1.0.0"
                : task.CapabilityVersion.Trim(),
            ExecutionPolicy = task.ExecutionPolicy ?? ExecutionPolicyArtifact.Empty,
            RuntimeRequirements = task.RuntimeRequirements ?? ExecutionRuntimeRequirementsArtifact.Empty
        };
    }

    private static IReadOnlyList<RequiredCapabilityArtifact> MergeRequiredCapabilities(
        OrchestrationArtifact artifact,
        IReadOnlyCollection<StageArtifact> stages,
        IReadOnlyCollection<TriggerBindingArtifact> triggers)
    {
        var capabilities = new Dictionary<string, RequiredCapabilityArtifact>(StringComparer.OrdinalIgnoreCase);
        if (artifact.TriggerPathGraph is not null)
            capabilities[BuildCapabilityKey(TriggerGraphRequirements.ExtensionKey, TriggerGraphRequirements.CapabilityKey)] = TriggerGraphRequirements.Capability;

        foreach (var capability in artifact.RequiredCapabilities ?? Array.Empty<RequiredCapabilityArtifact>())
        {
            if (string.IsNullOrWhiteSpace(capability.ExtensionKey) ||
                string.IsNullOrWhiteSpace(capability.CapabilityKey))
            {
                continue;
            }

            capabilities[BuildCapabilityKey(capability.ExtensionKey, capability.CapabilityKey)] = capability;
        }

        foreach (var trigger in triggers.Where(trigger => trigger.IsEnabled))
        {
            if (trigger.TriggerType == TriggerType.Event)
            {
                AddCapability(
                    capabilities,
                    ExtensionConstants.BuiltInExtensionKey,
                    BuiltInCapabilityKeys.EventTrigger,
                    artifact.Version,
                    "Trigger");
            }
        }

        foreach (var task in stages.SelectMany(stage => stage.TaskDefinitions ?? Array.Empty<TaskArtifact>()))
        {
            AddCapability(
                capabilities,
                string.IsNullOrWhiteSpace(task.ExtensionKey) ? ExtensionConstants.BuiltInExtensionKey : task.ExtensionKey,
                string.IsNullOrWhiteSpace(task.CapabilityKey) ? ResolveBuiltInTaskCapability(task.Kind) : task.CapabilityKey,
                TryParseVersion(task.CapabilityVersion) ?? artifact.Version,
                "Task");

            if (task.Compensation is not null)
            {
                AddCapability(
                    capabilities,
                    ExtensionConstants.BuiltInExtensionKey,
                    ResolveBuiltInTaskCapability(task.Compensation.CompensationTaskKind),
                    artifact.Version,
                    "Compensation");
            }
        }

        return capabilities.Values
            .OrderBy(capability => capability.ExtensionKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(capability => capability.CapabilityKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void AddCapability(
        IDictionary<string, RequiredCapabilityArtifact> capabilities,
        string extensionKey,
        string capabilityKey,
        SemanticVersion version,
        string kind)
    {
        if (string.IsNullOrWhiteSpace(extensionKey) || string.IsNullOrWhiteSpace(capabilityKey))
        {
            return;
        }

        var key = BuildCapabilityKey(extensionKey, capabilityKey);
        capabilities.TryAdd(key, new RequiredCapabilityArtifact(
            extensionKey.Trim(),
            capabilityKey.Trim(),
            version,
            kind));
    }

    private static string BuildCapabilityKey(string extensionKey, string capabilityKey)
        => $"{extensionKey.Trim()}::{capabilityKey.Trim()}";

    private static string ResolveBuiltInTaskCapability(TaskKind kind)
        => kind switch
        {
            TaskKind.Messaging => BuiltInCapabilityKeys.MessagingTask,
            TaskKind.Http => BuiltInCapabilityKeys.HttpTask,
            TaskKind.Plugin => BuiltInCapabilityKeys.PluginTask,
            TaskKind.HumanApproval => BuiltInCapabilityKeys.HumanApprovalTask,
            _ => $"task.{kind.ToString().ToLowerInvariant()}"
        };

    private static SemanticVersion? TryParseVersion(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Split('.', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var major) ||
            !int.TryParse(parts[1], out var minor) ||
            !int.TryParse(parts[2], out var patch))
        {
            return null;
        }

        return new SemanticVersion(major, minor, patch);
    }
}
