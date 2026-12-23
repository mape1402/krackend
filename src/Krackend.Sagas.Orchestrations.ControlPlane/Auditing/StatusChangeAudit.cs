namespace Krackend.Sagas.Orchestrations.ControlPlane.Auditing;

/// <summary>Identifies the actor and UTC time of an explicit status transition.</summary>
public sealed record StatusChangeAudit
{
    /// <summary>Creates a validated status attribution without inferring an account or timestamp.</summary>
    public StatusChangeAudit(string actor, DateTime occurredOnUtc)
    {
        if (string.IsNullOrWhiteSpace(actor) || actor.Length > 128 || actor.Any(char.IsControl))
            throw new ArgumentException("A valid status change actor is required.", nameof(actor));
        if (occurredOnUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A UTC status change timestamp is required.", nameof(occurredOnUtc));
        Actor = actor;
        OccurredOnUtc = occurredOnUtc;
    }

    /// <summary>Gets the recorded actor; caller authentication is owned by the application boundary.</summary>
    public string Actor { get; }

    /// <summary>Gets the explicitly supplied UTC transition time.</summary>
    public DateTime OccurredOnUtc { get; }
}
