using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Allows authenticated authorization requests only in an explicitly configured development host.</summary>
public sealed class DevelopmentPermissiveKrackendAuthorizationAdapter : IKrackendAuthorizationAdapter
{
    /// <inheritdoc />
    public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(request.Principal?.Identities.Any(identity => identity.IsAuthenticated) == true);
    }
}
