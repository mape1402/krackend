using System.Security.Claims;

namespace Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;

/// <summary>Resolves audit actors from the authenticated host principal.</summary>
public static class OrchestratorActorExtensions
{
    /// <summary>
    /// Returns a validated authenticated identifier, or the explicit legacy actor
    /// for hosts running without authentication. Submitted form values are never used.
    /// </summary>
    public static string GetOrchestratorActor(this ClaimsPrincipal principal)
    {
        var identity = principal?.Identities.FirstOrDefault(candidate => candidate.IsAuthenticated);
        if (identity is null)
            return "web-ui";

        var actor = identity.FindFirst("oid")?.Value
            ?? identity.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? identity.FindFirst("sub")?.Value
            ?? identity.Name;
        if (string.IsNullOrWhiteSpace(actor) || actor.Length > 128 || actor.Any(char.IsControl))
            throw new InvalidOperationException("The signed-in identity does not provide a valid audit actor.");

        return actor;
    }
}
