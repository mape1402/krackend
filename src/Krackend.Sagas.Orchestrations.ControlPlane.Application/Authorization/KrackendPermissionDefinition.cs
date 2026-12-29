namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Names one Krackend action permission for host registry configuration.</summary>
public sealed record KrackendPermissionDefinition(string Action, string Key);
