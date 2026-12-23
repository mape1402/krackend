namespace Krackend.Sagas.Orchestrations.ControlPlane.Api;

/// <summary>
/// Configures granular authorization policies for the Control Plane REST API.
/// </summary>
public sealed class ControlPlaneRestApiAuthorizationOptions
{
    /// <summary>
    /// Gets or sets the policy required by control-plane read endpoints.
    /// </summary>
    public string ReadPolicy { get; set; } = string.Empty;

    /// <summary>Gets or sets the additional policy for runtime-node administration and connection details. Empty denies access.</summary>
    public string ConnectionManagementPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by orchestration design write endpoints.
    /// </summary>
    public string DesignWritePolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by release and distribution execution endpoints.
    /// </summary>
    public string ReleaseExecutePolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by control-plane security management endpoints.
    /// </summary>
    public string SecurityManagePolicy { get; set; } = string.Empty;
}
