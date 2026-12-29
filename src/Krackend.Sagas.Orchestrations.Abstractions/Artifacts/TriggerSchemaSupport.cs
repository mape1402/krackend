namespace Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

using System.Text.Json;

/// <summary>Schema constructs accepted by both Review and the ButterMorph runtime adapter.</summary>
public static class TriggerSchemaSupport
{
    /// <summary>Rejects unknown formats and malformed or unsupported frozen definitions.</summary>
    public static bool Supports(SchemaContractSnapshotArtifact snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot?.SchemaJson)) return false;
        try
        {
            using var document = JsonDocument.Parse(snapshot.SchemaJson);
            var root = document.RootElement;
            var atlas = string.Equals(snapshot.SchemaFormat, "ButterMorph", StringComparison.OrdinalIgnoreCase);
            if (atlas && root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("key", out _) && root.TryGetProperty("properties", out _))
                return IsSupportedButterMorphDefinition(root, true);
            return (atlas || string.Equals(snapshot.SchemaFormat, "JsonSchema", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(snapshot.SchemaFormat, "JSON Schema", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(snapshot.SchemaFormat, "application/schema+json", StringComparison.OrdinalIgnoreCase)) &&
                IsSupported(root, false);
        }
        catch (JsonException) { return false; }
    }

    private static readonly HashSet<string> AnnotationKeywords = new(StringComparer.Ordinal)
        { "$schema", "$id", "title", "description", "default", "examples", "key", "name", "version" };
    private static readonly HashSet<string> ValidationKeywords = new(StringComparer.Ordinal)
        { "type", "properties", "required", "items", "minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems" };

    /// <summary>Checks a JSON Schema document against the runtime importer subset.</summary>
    public static bool IsSupported(JsonElement schema, bool atlas)
    {
        if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String || type.GetString() is not ("object" or "array" or "string" or "integer" or "number" or "boolean"))
            return false;
        var names = schema.EnumerateObject().Select(property => property.Name).ToArray();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) return false;
        var kind = type.GetString();
        foreach (var property in schema.EnumerateObject())
        {
            if (atlas && property.Name is "metadata" or "$defs" or "$metadataDefs")
            {
                if (property.Value.ValueKind != JsonValueKind.Object || property.Value.EnumerateObject().Any()) return false;
                continue;
            }
            if (AnnotationKeywords.Contains(property.Name))
            {
                if (property.Name == "$schema" && (property.Value.ValueKind != JsonValueKind.String ||
                    property.Value.GetString() is not ("https://json-schema.org/draft/2020-12/schema" or "http://json-schema.org/draft-07/schema#"))) return false;
                continue;
            }
            if (!ValidationKeywords.Contains(property.Name)) return false;
            if (property.Name == "properties")
            {
                if (kind != "object" || property.Value.ValueKind != JsonValueKind.Object) return false;
                var children = property.Value.EnumerateObject().ToArray();
                if (children.Select(child => child.Name).Distinct(StringComparer.Ordinal).Count() != children.Length || children.Any(child => !IsSupported(child.Value, atlas))) return false;
            }
            else if (property.Name == "required")
            {
                if (atlas && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) continue;
                if (kind != "object" || property.Value.ValueKind != JsonValueKind.Array ||
                    !schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object ||
                    property.Value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String || !properties.TryGetProperty(item.GetString()!, out _))) return false;
            }
            else if (property.Name == "items")
            {
                if (kind != "array" || !IsSupported(property.Value, atlas)) return false;
            }
            else if (property.Name is "minLength" or "maxLength" or "minItems" or "maxItems")
            {
                if ((property.Name.EndsWith("Length", StringComparison.Ordinal) ? kind != "string" : kind != "array") ||
                    property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var limit) || limit < 0) return false;
            }
            else if (property.Name is "minimum" or "maximum")
            {
                if (kind is not ("integer" or "number") || property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out _)) return false;
            }
        }
        if (kind == "array" && !schema.TryGetProperty("items", out _)) return false;
        return true;
    }

    /// <summary>Checks a ButterMorph definition before hydration.</summary>
    public static bool IsSupportedButterMorphDefinition(JsonElement node, bool root)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            type.GetString() is not ("object" or "string" or "integer" or "number" or "boolean")) return false;
        var fields = node.EnumerateObject().ToArray();
        if (fields.Select(field => field.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != fields.Length) return false;
        foreach (var field in fields)
        {
            if (field.Name is "type" or "name" or "description") continue;
            if (root && field.Name is "key" or "version") continue;
            if (!root && field.Name == "required" && field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) continue;
            if (field.Name == "properties" && type.GetString() == "object" && field.Value.ValueKind == JsonValueKind.Object)
            {
                var children = field.Value.EnumerateObject().ToArray();
                if (children.Select(child => child.Name).Distinct(StringComparer.Ordinal).Count() != children.Length ||
                    children.Any(child => !IsSupportedButterMorphDefinition(child.Value, false))) return false;
                continue;
            }
            return false;
        }
        return true;
    }
}
