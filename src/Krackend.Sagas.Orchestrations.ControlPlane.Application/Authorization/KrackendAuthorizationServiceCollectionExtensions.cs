using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

/// <summary>Registers host-selectable Krackend authorization services.</summary>
public static class KrackendAuthorizationServiceCollectionExtensions
{
    /// <summary>Registers a fail-closed decision service for a host or WolfAuth adapter.</summary>
    public static IServiceCollection AddKrackendAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<KrackendAuthorizationService>();
        services.TryAddScoped<IKrackendSubjectIdentityResolver, ClaimsKrackendSubjectIdentityResolver>();
        if (services.Any(descriptor => descriptor.ServiceType == typeof(ControlPlaneApplicationRegistration)))
            services.TryAddScoped<KrackendOrchestrationOwnershipService>();
        return services;
    }

    /// <summary>Registers owner-team checks only for a Control Plane host with its repositories.</summary>
    public static IServiceCollection AddKrackendControlPlaneOwnership(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddKrackendAuthorization();
        services.TryAddScoped<KrackendOrchestrationOwnershipService>();
        return services;
    }

    /// <summary>Explicitly permits authenticated requests in a development host only.</summary>
    public static IServiceCollection UseDevelopmentPermissiveKrackendAuthorization(
        this IServiceCollection services, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        if (!environment.IsDevelopment())
            throw new InvalidOperationException("Permissive Krackend authorization is limited to Development.");
        services.AddKrackendAuthorization();
        services.AddScoped<IKrackendAuthorizationAdapter, DevelopmentPermissiveKrackendAuthorizationAdapter>();
        return services;
    }
}
