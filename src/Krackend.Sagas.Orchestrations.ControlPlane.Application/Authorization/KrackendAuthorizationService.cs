namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Fails closed when no host or optional WolfAuth authorization adapter is configured.</summary>
public sealed class KrackendAuthorizationService
{
    private readonly IKrackendAuthorizationAdapter _adapter;

    /// <summary>Initializes the service with an optional adapter.</summary>
    public KrackendAuthorizationService(IKrackendAuthorizationAdapter adapter = null)
        => _adapter = adapter;

    /// <summary>Evaluates the request, denying it when no adapter is registered.</summary>
    public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Permission))
            throw new ArgumentException("Permission is required.", nameof(request));
        if (request.Principal?.Identities.All(identity => !identity.IsAuthenticated) != false)
            return ValueTask.FromResult(false);
        return _adapter?.CanAsync(request, cancellationToken) ?? ValueTask.FromResult(false);
    }
}
