using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Combines a Krackend action grant with membership in an orchestration's owner team.</summary>
public sealed class KrackendOrchestrationOwnershipService
{
    private readonly KrackendAuthorizationService _authorization;
    private readonly IKrackendSubjectIdentityResolver _subjects;
    private readonly ITeamMemberRepository _members;
    private readonly IOrchestrationDefinitionRepository _orchestrations;
    private readonly KrackendPermissionCatalog _permissions = new();

    /// <summary>Initializes the ownership decision with host identity and Control Plane repositories.</summary>
    public KrackendOrchestrationOwnershipService(KrackendAuthorizationService authorization,
        IKrackendSubjectIdentityResolver subjects, ITeamMemberRepository members,
        IOrchestrationDefinitionRepository orchestrations)
    {
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _subjects = subjects ?? throw new ArgumentNullException(nameof(subjects));
        _members = members ?? throw new ArgumentNullException(nameof(members));
        _orchestrations = orchestrations ?? throw new ArgumentNullException(nameof(orchestrations));
    }

    /// <summary>Denies unknown or unowned orchestration access without exposing whether it exists.</summary>
    public async ValueTask<bool> CanAsync(ClaimsPrincipal principal, string action, string orchestrationId,
        CancellationToken cancellationToken = default)
    {
        if (!await _authorization.CanAsync(new KrackendAuthorizationRequest(principal, _permissions.ForAction(action)), cancellationToken))
            return false;
        return await OwnsAsync(principal, orchestrationId, cancellationToken);
    }

    /// <summary>Checks ownership after a host has already granted the requested action.</summary>
    public async ValueTask<bool> OwnsAsync(ClaimsPrincipal principal, string orchestrationId,
        CancellationToken cancellationToken = default)
    {
        if (await HasBypassAsync(principal, cancellationToken)) return true;
        var externalId = await _subjects.ResolveExternalUserIdAsync(principal, cancellationToken);
        if (externalId is null || !Ulid.TryParse(orchestrationId, out var parsed)) return false;
        try
        {
            var orchestration = await _orchestrations.GetById(new Id(parsed), cancellationToken);
            return orchestration.OwnerTeamId is { } ownerTeamId &&
                await _members.Exists(ownerTeamId, externalId, cancellationToken);
        }
        catch (KeyNotFoundException) { return false; }
    }

    /// <summary>Requires creation permission and membership in the selected owner team.</summary>
    public async ValueTask<bool> CanCreateForOwnerTeamAsync(ClaimsPrincipal principal, string ownerTeamId,
        CancellationToken cancellationToken = default)
    {
        if (!await _authorization.CanAsync(new KrackendAuthorizationRequest(principal, _permissions.ForAction("create")), cancellationToken))
            return false;
        if (await HasBypassAsync(principal, cancellationToken)) return true;
        var externalId = await _subjects.ResolveExternalUserIdAsync(principal, cancellationToken);
        return externalId is not null && Ulid.TryParse(ownerTeamId, out var parsed) &&
            await _members.Exists(new Id(parsed), externalId, cancellationToken);
    }

    /// <summary>Gets owner teams visible to the subject, or null for an explicit bypass grant.</summary>
    public async Task<IReadOnlyCollection<Id>> VisibleOwnerTeamsAsync(ClaimsPrincipal principal,
        CancellationToken cancellationToken = default)
    {
        if (!await _authorization.CanAsync(new KrackendAuthorizationRequest(principal, _permissions.ForAction("view")), cancellationToken))
            return [];
        if (await HasBypassAsync(principal, cancellationToken)) return null;
        var externalId = await _subjects.ResolveExternalUserIdAsync(principal, cancellationToken);
        if (externalId is null) return [];
        try { return await _members.GetTeamIdsByExternalUserId(externalId, cancellationToken); }
        catch (NotSupportedException) { return []; }
    }

    private ValueTask<bool> HasBypassAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
        => _authorization.CanAsync(new KrackendAuthorizationRequest(
            principal, KrackendPermissionCatalog.OwnershipBypassKey), cancellationToken);
}
