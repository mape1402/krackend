namespace Krackend.Sagas.Orchestrations.Runtime.ButterMorph;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using global::ButterMorph.Json;
using global::ButterMorph.Json.Schema;
using global::ButterMorph.SchemaDesign;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

/// <summary>Validates frozen JSON schema snapshots using the installed ButterMorph validator.</summary>
public sealed class ButterMorphSchemaSnapshotValidator(
    IJsonSchemaImporter importer,
    ISchemaValidator validator,
    IButterMorphDiagnosticMetadataMapper diagnostics,
    IPayloadSchemaDefinitionHydrator hydrator,
    IPayloadSchemaBuilder builder) : IOrchestrationSchemaSnapshotValidator
{
    private static readonly HashSet<string> AnnotationKeywords = new(StringComparer.Ordinal)
        { "$schema", "$id", "title", "description", "default", "examples", "key", "name", "version" };
    private static readonly HashSet<string> ValidationKeywords = new(StringComparer.Ordinal)
        { "type", "properties", "required", "items", "minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems" };

    /// <inheritdoc />
    public Task<OrchestrationValidationResult> ValidateAsync(SchemaBindingArtifact binding, JsonNode payload,
        string phase, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var label = string.IsNullOrWhiteSpace(phase) ? "Gate" : phase;
        var snapshot = binding?.Snapshot;
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.SchemaJson) || string.IsNullOrWhiteSpace(snapshot.ContentHash))
            return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaNotConfigured", "The frozen schema snapshot is missing."));
        if ((!string.IsNullOrWhiteSpace(snapshot.ContractKey) && !string.Equals(snapshot.ContractKey, binding.ContractKey, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(snapshot.RegistryProviderKey) && !string.Equals(snapshot.RegistryProviderKey, binding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(snapshot.ContractVersion) && !string.Equals(snapshot.ContractVersion, binding.ContractVersion.ToString(), StringComparison.Ordinal)))
            return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaNotConfigured", "The frozen schema snapshot does not match its binding."));

        try
        {
            var atlas = string.Equals(snapshot.SchemaFormat, "ButterMorph", StringComparison.OrdinalIgnoreCase);
            var jsonSchema = snapshot.SchemaJson;
            if (atlas)
            {
                using var definitionDocument = JsonDocument.Parse(snapshot.SchemaJson);
                var root = definitionDocument.RootElement;
                atlas = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("key", out _) && root.TryGetProperty("properties", out _);
                if (atlas && !IsSupportedButterMorphDefinition(root, true))
                    return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaUnsupported", "The ButterMorph definition contains unsupported constructs."));
                if (atlas)
                {
                    var definition = JsonSerializer.Deserialize<PayloadSchemaDefinition>(snapshot.SchemaJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (definition is null)
                        return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaImportFailed", "The ButterMorph definition is empty."));
                    var input = hydrator.Hydrate(definition);
                    if (string.IsNullOrWhiteSpace(input.Key)) input.Key = binding.ContractKey;
                    if (string.IsNullOrWhiteSpace(input.Version)) input.Version = binding.ContractVersion.ToString();
                    var built = builder.Build(input, Array.Empty<SchemaTypeCatalogItem>(), Array.Empty<FieldMetadataCatalogItem>());
                    if (!built.Succeeded || string.IsNullOrWhiteSpace(built.JsonSchema) || built.Diagnostics.Count != 0)
                        return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaImportFailed", "The ButterMorph definition could not be converted without diagnostics."));
                    jsonSchema = built.JsonSchema;
                }
            }
            else if (!string.Equals(snapshot.SchemaFormat, "JsonSchema", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(snapshot.SchemaFormat, "JSON Schema", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(snapshot.SchemaFormat, "application/schema+json", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaUnsupported", "The frozen schema format is not supported by this adapter."));

            using var document = JsonDocument.Parse(jsonSchema);
            if (!IsSupported(document.RootElement, atlas))
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaUnsupported", "The frozen schema contains unsupported or lossy constructs."));

            using var payloadDocument = JsonDocument.Parse(payload?.ToJsonString() ?? "null");
            var lengthError = FindLengthError(document.RootElement, payloadDocument.RootElement, "$");
            if (lengthError is not null)
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaValidationFailed", lengthError));

            // ButterMorph 2.1.5 counts UTF-16 code units for length. JSON Schema counts Unicode
            // code points, so validate those limits above and omit them from the imported schema.
            var schemaForImport = JsonNode.Parse(jsonSchema)!;
            RemoveStringLengthLimits(schemaForImport.AsObject());
            var imported = importer.Import(new JsonSchemaImportRequest
            {
                Name = binding.ContractKey,
                Version = binding.ContractVersion.ToString(),
                JsonSchema = schemaForImport.ToJsonString()
            });
            if (!imported.Succeeded || imported.Schema is null || imported.Diagnostics.Count != 0)
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaImportFailed", "The frozen schema could not be imported without diagnostics.", diagnostics.Map(imported.Diagnostics)));
            var graph = new JsonReader().Read(new StructureInput { Format = "json", Content = payload?.ToJsonString() ?? "null" });
            var result = validator.Validate(new ValidationRequest { Schema = imported.Schema, SourceGraph = graph });
            return Task.FromResult(result.IsValid
                ? OrchestrationValidationResult.Success()
                : OrchestrationValidationResult.Failure($"{label}SchemaValidationFailed", "The payload does not satisfy the frozen schema.", diagnostics.Map(result.Diagnostics)));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaValidationError", error.Message, diagnostics.Map(error)));
        }
    }

    private static string FindLengthError(JsonElement schema, JsonElement value, string path)
    {
        var kind = schema.GetProperty("type").GetString();
        if (kind == "string" && value.ValueKind == JsonValueKind.String)
        {
            var length = value.GetString()!.EnumerateRunes().Count();
            if (schema.TryGetProperty("minLength", out var minimum) && length < minimum.GetInt32())
                return $"Value at '{path}' is shorter than the frozen schema permits.";
            if (schema.TryGetProperty("maxLength", out var maximum) && length > maximum.GetInt32())
                return $"Value at '{path}' is longer than the frozen schema permits.";
        }
        if (kind is "integer" or "number" && value.ValueKind == JsonValueKind.Number &&
            (schema.TryGetProperty("minimum", out _) || schema.TryGetProperty("maximum", out _)) && !value.TryGetInt64(out _))
            return $"Value at '{path}' cannot be checked against the frozen numeric limits.";
        if (kind == "object" && value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties))
            foreach (var property in properties.EnumerateObject())
                if (value.TryGetProperty(property.Name, out var child))
                {
                    var error = FindLengthError(property.Value, child, $"{path}.{property.Name}");
                    if (error is not null) return error;
                }
        if (kind == "array" && value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var itemSchema))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                var error = FindLengthError(itemSchema, item, $"{path}[{index++}]");
                if (error is not null) return error;
            }
        }
        return null;
    }

    private static void RemoveStringLengthLimits(JsonObject schema)
    {
        schema.Remove("minLength");
        schema.Remove("maxLength");
        if (schema["properties"] is JsonObject properties)
            foreach (var property in properties)
                if (property.Value is JsonObject child) RemoveStringLengthLimits(child);
        if (schema["items"] is JsonObject items) RemoveStringLengthLimits(items);
    }

    private static bool IsSupported(JsonElement schema, bool atlas)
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

    private static bool IsSupportedButterMorphDefinition(JsonElement node, bool root)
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
