using CrowCast.Configuration;
using CrowCast.DependencyInjection;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Reactive;
using Krackend.Sagas.Orchestrations.Runtime.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Gossip;
using Krackend.Sagas.Orchestrations.Runtime.Operations;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast;

/// <summary>Registers CrowCast as the host-selected runtime replica provider.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds CrowCast membership, artifact gossip and coalesced UI invalidation fanout.
    /// The host remains responsible for selecting an Akka transport and discovery strategy.
    /// </summary>
    public static KrackendOrchestrationsRuntimeBuilder AddCrowCastGossip(
        this KrackendOrchestrationsRuntimeBuilder builder,
        Action<CrowCastOptions>? configureCrowCast,
        Action<CrowCastBuilder> configureProvider,
        Action<CrowCastRuntimeGossipOptions>? configureRuntime = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configureProvider);
        RuntimeReplicaProviderRegistration.EnsureSingle(builder.Services, "CrowCast");

        var crowCastBuilder = builder.Services.AddCrowCast(configureCrowCast);
        configureProvider(crowCastBuilder);
        crowCastBuilder
            .AddMessageHandler<RuntimeArtifactReadyGossipMessage, CrowCastRuntimeArtifactReadyHandler>(
                "krackend.runtime.artifact-ready.v1")
            .AddMessageHandler<RuntimeViewInvalidated, CrowCastRuntimeInvalidationHandler>(
                "krackend.runtime.view-invalidated.v1")
            .AddMessageHandler<RuntimeStatisticsInvalidated, CrowCastRuntimeInvalidationHandler>(
                "krackend.runtime.statistics-invalidated.v1")
            .AddMessageHandler<RuntimeResyncRequested, CrowCastRuntimeInvalidationHandler>(
                "krackend.runtime.resync-requested.v1");

        builder.Services.AddOptions<CrowCastRuntimeGossipOptions>()
            .BindConfiguration("Runtime:Gossip:CrowCast");
        if (configureRuntime is not null)
            builder.Services.Configure(configureRuntime);
        builder.Services.AddOptions<CrowCastOptions>()
            .Configure<IRuntimeReplicaIdentity>((options, identity) =>
            {
                options.Metadata["krackend.replica.id"] = identity.ReplicaId;
                options.Metadata["krackend.replica.boot-id"] = identity.ReplicaBootId;
            });

        builder.Services.TryAddSingleton<CrowCastRuntimeFanout>();
        crowCastBuilder.AddEventHandler<CrowCastRuntimeFanout>();
        builder.Services.Replace(ServiceDescriptor.Singleton<IRuntimeReactiveFanout>(provider =>
            provider.GetRequiredService<CrowCastRuntimeFanout>()));
        builder.Services.Replace(ServiceDescriptor.Singleton<IRuntimeStatisticsFanout>(provider =>
            provider.GetRequiredService<CrowCastRuntimeFanout>()));
        builder.Services.Replace(ServiceDescriptor.Singleton<IRuntimeReplicaDiagnostics>(provider =>
            provider.GetRequiredService<CrowCastRuntimeFanout>()));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeDependencyProbe, CrowCastRuntimeDependencyProbe>());
        builder.Services.Replace(ServiceDescriptor.Singleton<IRuntimeArtifactReadyGossipPublisher,
            CrowCastRuntimeArtifactReadyGossipPublisher>());
        builder.Services.AddHostedService(provider =>
            provider.GetRequiredService<CrowCastRuntimeFanout>());
        return builder;
    }
}
