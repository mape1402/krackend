namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;

/// <summary>
/// Configures the HTTP endpoints used to communicate with orchestration runtimes.
/// </summary>
public sealed class ArtifactDeliveryEndpointOptions
{
    /// <summary>
    /// Gets the configuration section bound by the Control Plane application library.
    /// </summary>
    public const string ConfigurationSectionName = "ControlPlane:Distribution:Endpoints";

    /// <summary>
    /// Gets or sets whether the runtime communication endpoints are registered.
    /// </summary>
    public bool Enabled { get; set; } = true;
}
