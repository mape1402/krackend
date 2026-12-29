using System.Security.Claims;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Describes one host identity, permission and optional resource authorization request.</summary>
public sealed record KrackendAuthorizationRequest(
    ClaimsPrincipal Principal,
    string Permission,
    string ResourceType = null,
    string ResourceId = null);
