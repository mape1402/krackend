namespace Krackend.Sagas.Orchestrations.Runtime.Distribution;

/// <summary>
/// Configures the HTTP endpoints used to communicate with an orchestration Control Plane.
/// </summary>
public sealed class RuntimeDistributionEndpointOptions
{
    /// <summary>
    /// Gets the configuration section bound by the Runtime library.
    /// </summary>
    public const string ConfigurationSectionName = "Runtime:Distribution:Endpoints";

    /// <summary>
    /// Gets or sets whether the Control Plane communication endpoints are registered.
    /// </summary>
    public bool Enabled { get; set; } = true;
}
