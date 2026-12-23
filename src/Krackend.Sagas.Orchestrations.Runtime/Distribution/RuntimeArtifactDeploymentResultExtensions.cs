using Krackend.Sagas.Orchestrations.Abstractions.Distribution;

namespace Krackend.Sagas.Orchestrations.Runtime.Distribution;

/// <summary>Projects deployment outcomes without forwarding internal diagnostic messages.</summary>
public static class RuntimeArtifactDeploymentResultExtensions
{
    /// <summary>Preserves acceptance, identity and status while leaving the original diagnostic result unchanged.</summary>
    public static RuntimeArtifactDeploymentResult ToPublicResult(this RuntimeArtifactDeploymentResult result, bool acknowledgementPending = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new RuntimeArtifactDeploymentResult
        {
            Accepted = result.Accepted,
            RuntimeArtifactId = result.RuntimeArtifactId,
            Status = result.Status,
            Message = result.Accepted
                ? acknowledgementPending ? "Release applied; confirmation is pending." : "Release request accepted."
                : "Release was rejected. Check runtime history or contact an administrator."
        };
    }
}
