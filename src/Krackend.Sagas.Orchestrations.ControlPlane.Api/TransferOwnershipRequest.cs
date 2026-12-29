namespace Krackend.Sagas.Orchestrations.ControlPlane.Api;

/// <summary>Names the destination owner team for an explicit transfer.</summary>
public sealed record TransferOwnershipRequest(string OwnerTeamId, string Actor);
