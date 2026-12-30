namespace Krackend.Sagas.Orchestrations.Runtime.ButterMorph;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using System.Globalization;
using System.Numerics;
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
                if (atlas && !TriggerSchemaSupport.IsSupportedButterMorphDefinition(root, true))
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
            if (!TriggerSchemaSupport.IsSupported(document.RootElement, atlas))
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaUnsupported", "The frozen schema contains unsupported or lossy constructs."));

            using var payloadDocument = JsonDocument.Parse(payload?.ToJsonString() ?? "null");
            var valueError = FindValueError(document.RootElement, payloadDocument.RootElement, "$");
            if (valueError is not null)
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaValidationFailed", valueError));

            // ButterMorph 2.1.5 counts UTF-16 code units for length. JSON Schema counts Unicode
            // code points, so validate those limits above and omit them from the imported schema.
            var schemaForImport = JsonNode.Parse(jsonSchema)!;
            RemoveManualLimits(schemaForImport.AsObject());
            var imported = importer.Import(new JsonSchemaImportRequest
            {
                Name = binding.ContractKey,
                Version = binding.ContractVersion.ToString(),
                JsonSchema = schemaForImport.ToJsonString()
            });
            if (!imported.Succeeded || imported.Schema is null || imported.Diagnostics.Count != 0)
                return Task.FromResult(OrchestrationValidationResult.Failure($"{label}SchemaImportFailed", "The frozen schema could not be imported without diagnostics.", diagnostics.Map(imported.Diagnostics)));
            // Validate numeric type, integrality and bounds exactly above. The installed
            // importer uses Int64 limits, so give it neutral numeric values only for
            // structural validation. The caller's business payload is never changed.
            var validationPayload = PrepareNumericValues(document.RootElement, payload?.DeepClone());
            var graph = new JsonReader().Read(new StructureInput { Format = "json", Content = validationPayload?.ToJsonString() ?? "null" });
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

    private static string FindValueError(JsonElement schema, JsonElement value, string path)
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
        if (kind is "integer" or "number" && value.ValueKind == JsonValueKind.Number)
        {
            var number = ExactNumber.Read(value);
            if (kind == "integer" && !number.IsInteger)
                return $"Value at '{path}' must be an integer.";
            if (schema.TryGetProperty("minimum", out var minimum) && number.CompareTo(ExactNumber.Read(minimum)) < 0 ||
                schema.TryGetProperty("maximum", out var maximum) && number.CompareTo(ExactNumber.Read(maximum)) > 0)
                return $"Value at '{path}' is outside the frozen numeric limits.";
        }
        if (kind == "object" && value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var properties))
            foreach (var property in properties.EnumerateObject())
                if (value.TryGetProperty(property.Name, out var child))
                {
                    var error = FindValueError(property.Value, child, $"{path}.{property.Name}");
                    if (error is not null) return error;
                }
        if (kind == "array" && value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var itemSchema))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                var error = FindValueError(itemSchema, item, $"{path}[{index++}]");
                if (error is not null) return error;
            }
        }
        return null;
    }

    private static void RemoveManualLimits(JsonObject schema)
    {
        schema.Remove("minLength");
        schema.Remove("maxLength");
        schema.Remove("minimum");
        schema.Remove("maximum");
        if (schema["properties"] is JsonObject properties)
            foreach (var property in properties)
                if (property.Value is JsonObject child) RemoveManualLimits(child);
        if (schema["items"] is JsonObject items) RemoveManualLimits(items);
    }

    private static JsonNode PrepareNumericValues(JsonElement schema, JsonNode value)
    {
        var kind = schema.GetProperty("type").GetString();
        if (kind is "integer" or "number" && value?.GetValueKind() == JsonValueKind.Number) return JsonValue.Create(0);
        if (kind == "object" && value is JsonObject obj && schema.TryGetProperty("properties", out var properties))
            foreach (var property in properties.EnumerateObject())
                if (obj.TryGetPropertyValue(property.Name, out var child))
                {
                    var prepared = PrepareNumericValues(property.Value, child);
                    if (!ReferenceEquals(prepared, child)) obj[property.Name] = prepared;
                }
        if (kind == "array" && value is JsonArray array && schema.TryGetProperty("items", out var items))
            for (var i = 0; i < array.Count; i++)
            {
                var prepared = PrepareNumericValues(items, array[i]);
                if (!ReferenceEquals(prepared, array[i])) array[i] = prepared;
            }
        return value;
    }

    // Compare JSON decimal coefficients and exponents without rounding, Int64
    // coercion or allocating a power of ten for large exponent spellings.
    private readonly record struct ExactNumber(int Sign, string Digits, BigInteger Scale)
    {
        public bool IsInteger => Sign == 0 || Scale.Sign >= 0;

        public static ExactNumber Read(JsonElement value)
        {
            var text = value.GetRawText();
            var sign = text[0] == '-' ? -1 : 1;
            if (sign < 0) text = text[1..];
            var exponentAt = text.IndexOfAny(['e', 'E']);
            var exponent = exponentAt < 0 ? BigInteger.Zero :
                BigInteger.Parse(text[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var coefficient = exponentAt < 0 ? text : text[..exponentAt];
            var dot = coefficient.IndexOf('.');
            var scale = exponent - (dot < 0 ? 0 : coefficient.Length - dot - 1);
            var digits = coefficient.Replace(".", "", StringComparison.Ordinal).TrimStart('0');
            if (digits.Length == 0) return new(0, "0", BigInteger.Zero);
            var end = digits.Length;
            while (digits[end - 1] == '0') end--;
            return new(sign, digits[..end], scale + digits.Length - end);
        }

        public int CompareTo(ExactNumber other)
        {
            if (Sign != other.Sign) return Sign.CompareTo(other.Sign);
            if (Sign == 0) return 0;
            var magnitude = (Scale + Digits.Length).CompareTo(other.Scale + other.Digits.Length);
            if (magnitude != 0) return Sign * magnitude;
            for (var i = 0; i < Math.Max(Digits.Length, other.Digits.Length); i++)
            {
                var a = i < Digits.Length ? Digits[i] : '0';
                var b = i < other.Digits.Length ? other.Digits[i] : '0';
                if (a != b) return Sign * a.CompareTo(b);
            }
            return 0;
        }
    }
}
