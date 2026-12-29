using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.WolfAuth;

/// <summary>Maps a resolved WolfAuth subject to the external id used by Krackend owner teams.</summary>
public sealed class WolfAuthKrackendSubjectIdentityResolver : IKrackendSubjectIdentityResolver
{
    private readonly global::WolfAuth.IWolfAuthSubjectResolver _subjects;

    /// <summary>Initializes the resolver from the host's WolfAuth subject service.</summary>
    public WolfAuthKrackendSubjectIdentityResolver(global::WolfAuth.IWolfAuthSubjectResolver subjects)
        => _subjects = subjects ?? throw new ArgumentNullException(nameof(subjects));

    /// <inheritdoc />
    public async ValueTask<string> ResolveExternalUserIdAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        if (principal?.Identities.Any(identity => identity.IsAuthenticated) != true) return null;
        var result = await _subjects.ResolveAsync(principal, cancellationToken);
        return result.Succeeded ? result.Subject?.ExternalUserId.Value : null;
    }
}
