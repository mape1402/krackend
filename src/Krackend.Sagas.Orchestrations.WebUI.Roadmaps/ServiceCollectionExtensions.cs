using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Registers the shared orchestration roadmap renderer and artifact mapper.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Adds the shared roadmap Razor component and builders.</summary>
    public static IServiceCollection AddOrchestrationRoadmaps(this IServiceCollection services)
    {
        services.AddRazorPages().AddApplicationPart(typeof(ServiceCollectionExtensions).Assembly);
        services.TryAddSingleton<ArtifactRoadmapBuilder>();
        services.TryAddSingleton<ArtifactRoadmapSetBuilder>();
        return services;
    }
}
