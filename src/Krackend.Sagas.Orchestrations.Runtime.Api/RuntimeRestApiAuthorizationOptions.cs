namespace Krackend.Sagas.Orchestrations.Runtime.Api;

/// <summary>
/// Configures granular authorization policies for the Runtime REST API.
/// </summary>
public sealed class RuntimeRestApiAuthorizationOptions
{
    /// <summary>
    /// Gets or sets the policy required by runtime read endpoints.
    /// </summary>
    public string ReadPolicy { get; set; } = string.Empty;

    /// <summary>Gets or sets the host policy for full health diagnostics. Empty denies detailed access.</summary>
    public string DiagnosticsReadPolicy { get; set; } = string.Empty;

    /// <summary>Gets or sets the additional host policy for design-node administration and connection details. Empty denies access.</summary>
    public string ConnectionManagementPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by runtime instance diagnostics endpoints.
    /// </summary>
    public string InstancesReadPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by runtime management endpoints.
    /// </summary>
    public string ManagePolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the policy required by runtime artifact apply endpoints.
    /// </summary>
    public string ArtifactApplyPolicy { get; set; } = string.Empty;
}
