namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution;

/// <summary>Configures distribution routes and privileged node-management access.</summary>
public sealed class OrchestratorDistributionWebUIOptions
{
    /// <summary>Gets or sets the distribution UI route prefix.</summary>
    public string RoutePrefix { get; set; } = "admin/distribution";

    /// <summary>Host policy required for the runtime-node management page and every handler. Empty denies access.</summary>
    public string ConnectionManagementPolicy { get; set; } = string.Empty;
}
