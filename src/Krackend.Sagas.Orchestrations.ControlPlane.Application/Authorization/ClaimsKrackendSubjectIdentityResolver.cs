using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Resolves a host principal using its authenticated external identity claim.</summary>
public sealed class ClaimsKrackendSubjectIdentityResolver : IKrackendSubjectIdentityResolver
{
    /// <inheritdoc />
    public ValueTask<string> ResolveExternalUserIdAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var identity = principal?.Identities.FirstOrDefault(candidate => candidate.IsAuthenticated);
        var value = identity?.FindFirst("oid")?.Value
            ?? identity?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? identity?.FindFirst("sub")?.Value;
        return ValueTask.FromResult(string.IsNullOrWhiteSpace(value) || value.Length > 256 || value.Any(char.IsControl)
            ? null : value);
    }
}
