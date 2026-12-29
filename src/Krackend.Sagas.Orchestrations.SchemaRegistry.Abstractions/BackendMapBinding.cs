#nullable enable
using System.Text.Json;

namespace Krackend.Sagas.Orchestrations.SchemaRegistry;

/// <summary>Immutable inventory selection recorded with a schema binding.</summary>
public sealed record BackendMapBinding(string Kind, BackendMapEntry Entry)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Serializes the selection for the designer's hidden field.</summary>
    public string Encode() => JsonSerializer.Serialize(this, Web);

    /// <summary>Decodes a previously validated selection. Empty fields preserve legacy unlinked drafts.</summary>
    public static BackendMapBinding? Decode(string? value) =>
        string.IsNullOrEmpty(value) ? null : JsonSerializer.Deserialize<BackendMapBinding>(value, Web)
            ?? throw new JsonException("An inventory selection is required.");

    /// <summary>Checks local consistency before saving a draft. Review independently reloads the target.</summary>
    public static bool Accepts(string? value, string kind, string key, string version)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (value.Length > 8192) return false;
        try { return Decode(value)?.Matches(kind, key, version) == true; }
        catch (JsonException) { return false; }
    }

    private static bool Valid(BackendMapVersion? node) =>
        node is not null && node.Id != Guid.Empty && Exact(node.Key, 100) &&
        Exact(node.Version, 64) && Exact(node.OwnerTeam, 100);

    private static bool Exact(string? text, int limit) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= limit && text == text.Trim();

    private bool Matches(string kind, string key, string version)
    {
        if (Kind != kind || kind is not ("event" or "command" or "api") || Entry is null ||
            !Valid(Entry.Target) || !Valid(Entry.Context) ||
            (Entry.Service is not null && !Valid(Entry.Service))) return false;
        if (kind == "api" && (Entry.Service is null || !Valid(Entry.RequestCommand))) return false;
        if (kind != "api" && Entry.RequestCommand is not null) return false;
        var contract = Entry.RequestCommand ?? Entry.Target;
        return contract.Key == key && contract.Version == version;
    }

    /// <summary>Rejects missing, ambiguous or changed ownership before an artifact is frozen.</summary>
    public async Task ValidateAsync(IEnumerable<IBackendMapLookup> providers, string kind, string key,
        string version, CancellationToken cancellationToken = default)
    {
        if (!Matches(kind, key, version))
            throw new InvalidOperationException("The selected inventory version does not match the node contract.");
        var candidates = providers.Take(2).ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException("An explicit inventory binding requires exactly one map provider.");
        var target = Entry.Target;
        var current = await candidates[0].FindAsync(Kind, target.Key, target.Version, target.OwnerTeam, cancellationToken);
        if (current != Entry)
            throw new InvalidOperationException("The selected inventory version, request contract or ownership has changed. Relink the node.");
    }
}
