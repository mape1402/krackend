namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Lets a host provide Krackend authorization decisions without a core WolfAuth dependency.</summary>
public interface IKrackendAuthorizationAdapter
{
    /// <summary>Evaluates the permission and resource without revealing resource details on denial.</summary>
    ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default);
}
