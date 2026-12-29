namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Names one default Krackend role and its action permissions.</summary>
public sealed record KrackendRoleDefinition(string Key, IReadOnlyList<string> PermissionKeys);
