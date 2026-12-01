using Krackend.Sagas.Orchestrations.Abstractions.Runtime;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Artifacts;

internal static class ArtifactRuntimeStatePresentation
{
    public static string Resolve(
        RuntimeOrchestrationArtifactStatus status,
        RuntimeOrchestrationLifecycleStatus lifecycleStatus)
        => (status, lifecycleStatus) switch
        {
            (RuntimeOrchestrationArtifactStatus.Ready, RuntimeOrchestrationLifecycleStatus.Deprecated) => "Draining",
            (RuntimeOrchestrationArtifactStatus.Ready, RuntimeOrchestrationLifecycleStatus.Archived) => "Recovery active",
            _ => status.ToString()
        };

    public static string Resolve(string status, string lifecycleStatus)
        => Enum.TryParse<RuntimeOrchestrationArtifactStatus>(status, true, out var runtime) &&
            Enum.TryParse<RuntimeOrchestrationLifecycleStatus>(lifecycleStatus, true, out var lifecycle)
                ? Resolve(runtime, lifecycle)
                : status;

    public static string Resolve(
        string status,
        string lifecycleStatus,
        bool isActive,
        int activeTriggerCount,
        int totalTriggerCount)
        => IsImplicitlyDraining(status, lifecycleStatus, isActive, activeTriggerCount, totalTriggerCount)
            ? "Draining"
            : Resolve(status, lifecycleStatus);

    public static string ResolveLifecycle(
        string status,
        string lifecycleStatus,
        bool isActive,
        int activeTriggerCount,
        int totalTriggerCount)
        => IsImplicitlyDraining(status, lifecycleStatus, isActive, activeTriggerCount, totalTriggerCount)
            ? RuntimeOrchestrationLifecycleStatus.Deprecated.ToString()
            : lifecycleStatus;

    public static string DescribeIngress(bool isActive, RuntimeOrchestrationLifecycleStatus lifecycleStatus)
        => (isActive, lifecycleStatus) switch
        {
            (false, _) => "Ingress inactive",
            (true, RuntimeOrchestrationLifecycleStatus.Deprecated) => "Callbacks active",
            (true, RuntimeOrchestrationLifecycleStatus.Archived) => "Recovery callbacks active",
            _ => "Ingress active"
        };

    public static string DescribeIngress(bool isActive, string lifecycleStatus)
        => Enum.TryParse<RuntimeOrchestrationLifecycleStatus>(lifecycleStatus, true, out var lifecycle)
            ? DescribeIngress(isActive, lifecycle)
            : isActive ? "Ingress active" : "Ingress inactive";

    private static bool IsImplicitlyDraining(
        string status,
        string lifecycleStatus,
        bool isActive,
        int activeTriggerCount,
        int totalTriggerCount)
        => isActive && totalTriggerCount > 0 && activeTriggerCount == 0 &&
            string.Equals(status, RuntimeOrchestrationArtifactStatus.Ready.ToString(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(lifecycleStatus, RuntimeOrchestrationLifecycleStatus.Active.ToString(), StringComparison.OrdinalIgnoreCase);
}
