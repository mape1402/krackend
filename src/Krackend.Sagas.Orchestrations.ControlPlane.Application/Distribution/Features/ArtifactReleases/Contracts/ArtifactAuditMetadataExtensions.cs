using System.Text.Json;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;

/// <summary>Reads recorded event actor provenance without inventing historical identities.</summary>
public static class ArtifactAuditMetadataExtensions
{
    /// <summary>Returns the recorded actor, or an empty value when legacy metadata cannot identify one.</summary>
    public static string GetRecordedActor(this ArtifactModel artifact)
    {
        if (string.IsNullOrWhiteSpace(artifact?.Metadata)) return string.Empty;
        try
        {
            using var document = JsonDocument.Parse(artifact.Metadata);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("actor", out var property) ||
                property.ValueKind != JsonValueKind.String) return string.Empty;
            var actor = property.GetString();
            return string.IsNullOrWhiteSpace(actor) || actor.Length > 128 || actor.Any(char.IsControl)
                ? string.Empty
                : actor;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
