using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Copies trusted design models; this private format is not a storage or artifact wire contract.</summary>
internal sealed class OrchestrationSnapshotSerialization
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    internal static T Copy<T>(T value) => Deserialize<T>(Serialize(value));
    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    internal static T Deserialize<T>(string value) => JsonSerializer.Deserialize<T>(value, Options);

    private static JsonSerializerOptions CreateOptions()
    {
        var coreTypes = typeof(OrchestrationVersion).Assembly.GetTypes();
        Type[] contracts = [typeof(ITaskConfiguration), typeof(ITriggerChannel), typeof(IConditionConfiguration),
            typeof(ITransformationConfiguration), typeof(IValidationConfiguration), typeof(IRetryStrategy), typeof(ITimeoutBehaviorPolicy)];
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (!contracts.Contains(info.Type)) return;
            info.PolymorphismOptions = new JsonPolymorphismOptions
            {
                TypeDiscriminatorPropertyName = "$snapshotType",
                UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization
            };
            foreach (var type in coreTypes.Where(type => type.IsClass && !type.IsAbstract && info.Type.IsAssignableFrom(type)))
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type, type.FullName));
        });
        var options = new JsonSerializerOptions { TypeInfoResolver = resolver };
        options.Converters.Add(new SnapshotIdJsonConverter());
        options.Converters.Add(new SnapshotChecksumJsonConverter());
        options.MakeReadOnly();
        return options;
    }
}
