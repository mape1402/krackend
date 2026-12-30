using System.Text.Json;
using System.Text.Json.Serialization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Preserves identifiers in the private owned-snapshot representation.</summary>
internal sealed class SnapshotIdJsonConverter : JsonConverter<Id>
{
    public override Id Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(Ulid.Parse(reader.GetString() ?? throw new JsonException("Snapshot identifier is required.")));

    public override void Write(Utf8JsonWriter writer, Id value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
