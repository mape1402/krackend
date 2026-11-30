#nullable enable

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Artifacts;

/// <summary>Maps transport-specific settings to a safe operator-facing origin.</summary>
public interface IRuntimeIngressPresentationDescriptor
{
    /// <summary>Gets ordering priority; custom descriptors should use a value greater than zero.</summary>
    int Priority => 0;

    /// <summary>Returns whether this descriptor understands the projected configuration.</summary>
    bool CanDescribe(RuntimeIngressConfiguration configuration);

    /// <summary>Returns non-sensitive presentation data. Raw transport settings must never be returned.</summary>
    RuntimeIngressPresentation Describe(RuntimeIngressConfiguration configuration);
}

/// <summary>Safe transport-neutral ingress facts rendered by the runtime UI.</summary>
public sealed record RuntimeIngressPresentation(string Type, string OriginLabel, string Origin, string? OriginVersion);

public sealed class DefaultRuntimeIngressPresentationDescriptor : IRuntimeIngressPresentationDescriptor
{
    public int Priority => int.MinValue;

    public bool CanDescribe(RuntimeIngressConfiguration configuration) => configuration is not null;

    public RuntimeIngressPresentation Describe(RuntimeIngressConfiguration configuration)
    {
        if (configuration.IngressTransport == IngressTransport.Messaging)
        {
            var topic = Clean(configuration.RouteTopic) ?? ReadSafeSetting(configuration.SettingsPayload, "topic", "queue", "subject", "channel");
            var version = Clean(configuration.RouteVersion) ?? ReadSafeSetting(configuration.SettingsPayload, "version");
            return new RuntimeIngressPresentation("Messaging", "Topic", topic ?? "Not projected", version);
        }

        if (configuration.IngressTransport == IngressTransport.Http)
        {
            var route = ReadSafeSetting(configuration.SettingsPayload, "route", "path", "endpoint");
            return new RuntimeIngressPresentation("HTTP", "Endpoint", SanitizeEndpoint(route) ?? "Not projected", null);
        }

        return new RuntimeIngressPresentation(configuration.IngressTransport.ToString(), "Source", configuration.ConfigurationKey, null);
    }

    private static string? ReadSafeSetting(string payload, params string[] names)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String ||
                    !names.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) continue;
                return Clean(property.Value.GetString());
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static string? SanitizeEndpoint(string? endpoint)
    {
        endpoint = Clean(endpoint);
        if (endpoint is null) return null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return endpoint.Split('?', '#')[0];
        return $"{uri.Scheme}://{uri.Host}{(uri.IsDefaultPort ? string.Empty : $":{uri.Port}")}{uri.AbsolutePath}";
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = value.Trim();
        return clean.Length <= 512 ? clean : clean[..512];
    }
}
