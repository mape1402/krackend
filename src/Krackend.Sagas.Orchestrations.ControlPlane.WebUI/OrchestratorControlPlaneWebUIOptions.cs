using Krackend.Sagas.Orchestrations.WebUI.Shell;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI;

/// <summary>
/// Defines route options for the orchestration control-plane Web UI.
/// </summary>
public sealed class OrchestratorControlPlaneWebUIOptions
{
    /// <summary>Host policy for runtime-node management and internal connection details. Empty denies access.</summary>
    public string ConnectionManagementPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the route prefix used by the design area.
    /// </summary>
    public string DesignRoutePrefix { get; set; } = "admin/design";

    /// <summary>
    /// Gets or sets the default schema registry provider key used when creating schema bindings from the designer UI.
    /// </summary>
    public string DefaultSchemaRegistryProviderKey { get; set; } = "knowl";

    /// <summary>
    /// Gets the visual theme and branding options used by the Control Plane Web UI.
    /// </summary>
    public OrchestratorWebUIThemeOptions Theme { get; } = new();

    /// <summary>
    /// Gets or sets the route prefix used by the distribution area.
    /// </summary>
    public string DistributionRoutePrefix { get; set; } = "admin/distribution";

    /// <summary>
    /// Gets or sets the route prefix used by the security area.
    /// </summary>
    public string SecurityRoutePrefix { get; set; } = "admin/security";
}
