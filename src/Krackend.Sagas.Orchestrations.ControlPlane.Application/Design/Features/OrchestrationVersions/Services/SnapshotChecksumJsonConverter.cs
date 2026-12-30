using System.Text.Json;
using System.Text.Json.Serialization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Preserves checksum values without using the default value-type constructor.</summary>
internal sealed class SnapshotChecksumJsonConverter : JsonConverter<Checksum>
{
    public override Checksum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("Snapshot checksum is required."));

    public override void Write(Utf8JsonWriter writer, Checksum value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.Value);
}
