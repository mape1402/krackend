namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;

/// <summary>
/// Represents team member interaction data.
/// </summary>
public sealed class TeamMemberModel
{
    /// <summary>Gets the identity assurance of external references without a directory verification provider.</summary>
    public string IdentityStatus => "ExternalUnverified";

    /// <summary>Gets the explicit member identity assurance shown to operators.</summary>
    public string IdentityStatusLabel => "External / unverified";

    /// <summary>
    /// Gets or sets team member id.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets team id.
    /// </summary>
    public string TeamId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets external user id.
    /// </summary>
    public string ExternalUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets created timestamp text.
    /// </summary>
    public string CreatedOnUtc { get; set; } = string.Empty;
}
