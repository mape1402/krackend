using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;

/// <summary>Applies explicit host policies before disclosing internal operational details.</summary>
public static class OrchestratorAuthorizationExtensions
{
    /// <summary>Denies sensitive access when authentication, authorization services or the host policy is absent.</summary>
    public static async Task<bool> CanReadSensitiveDetailsAsync(
        this IAuthorizationService authorization, ClaimsPrincipal principal, string policy)
    {
        if (authorization is null || string.IsNullOrWhiteSpace(policy) ||
            principal?.Identities.Any(identity => identity.IsAuthenticated) != true)
            return false;

        return (await authorization.AuthorizeAsync(principal, null, policy)).Succeeded;
    }
}
