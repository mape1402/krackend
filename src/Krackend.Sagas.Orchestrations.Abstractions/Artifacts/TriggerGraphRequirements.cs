namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;

/// <summary>Versioned capability that prevents older runtimes from executing graph artifacts as linear workflows.</summary>
public static class TriggerGraphRequirements
{
    /// <summary>Reserved extension key implemented by the runtime graph scheduler.</summary>
    public const string ExtensionKey = "krackend.trigger-graph";
    /// <summary>Required capability for graph control flow and persisted port receipts.</summary>
    public const string CapabilityKey = "orchestration.trigger-graph";

    /// <summary>The contract supported by this implementation.</summary>
    public static RequiredCapabilityArtifact Capability => new(ExtensionKey, CapabilityKey, new SemanticVersion(1, 0, 0), "Orchestration");

    /// <summary>Checks the complete required capability identity.</summary>
    public static bool Matches(RequiredCapabilityArtifact capability) => capability is not null &&
        capability.ExtensionKey == ExtensionKey && capability.CapabilityKey == CapabilityKey &&
        capability.Version.Equals(new SemanticVersion(1, 0, 0)) && capability.Kind == "Orchestration";
}
