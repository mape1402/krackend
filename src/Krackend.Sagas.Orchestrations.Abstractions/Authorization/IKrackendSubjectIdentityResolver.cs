using System.Security.Claims;

namespace Krackend.Sagas.Orchestrations.Abstractions.Authorization;

/// <summary>Maps an authenticated subject to the external user identifier stored in team memberships.</summary>
public interface IKrackendSubjectIdentityResolver
{
    /// <summary>Returns a stable external identifier or null when the subject cannot be resolved.</summary>
    ValueTask<string> ResolveExternalUserIdAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
}
