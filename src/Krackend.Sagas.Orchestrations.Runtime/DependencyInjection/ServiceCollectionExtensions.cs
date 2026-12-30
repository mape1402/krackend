using Krackend.Sagas.Orchestrations.Abstractions.Distribution.Security;
using Krackend.Sagas.Orchestrations.Runtime.Buffering;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.Engine;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Branching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Handlers;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching.Messaging;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Promotion;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using Krackend.Sagas.Orchestrations.Runtime.Execution;
using Krackend.Sagas.Orchestrations.Runtime.Extensions;
using Krackend.Sagas.Orchestrations.Runtime.Gossip;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Runtime.Ingress.Http;
using Krackend.Sagas.Orchestrations.Runtime.Ingress.Messaging;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Reactive;
using Krackend.Sagas.Orchestrations.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Runtime.Operations;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Krackend.Sagas.Orchestrations.Runtime.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Storage.InMemory;
using Krackend.Sagas.Orchestrations.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Krackend.Sagas.Orchestrations.Runtime.DependencyInjection
{
    /// <summary>
    /// Provides dependency injection registration methods for the orchestration runtime.
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Registers the default orchestration runtime services.
        /// </summary>
        /// <param name="services">Service collection to configure.</param>
        /// <returns>A runtime builder that can be used by transport and storage adapters.</returns>
        public static KrackendOrchestrationsRuntimeBuilder AddKrackendOrchestrationsRuntime(this IServiceCollection services)
        {
            services.TryAddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<IIngressRegistry, IngressRegistry>();
            services.TryAddSingleton<IRuntimeIngressLocalState, RuntimeIngressLocalState>();
            services.TryAddScoped<IGetAllIngressConfigurationsAccessor, DefaultIngressConfigurationAccessor>();
            services.TryAddScoped<IGetIngressConfigurationByArtifactAccessor, DefaultIngressConfigurationAccessor>();
            services.TryAddSingleton<RuntimeIngressBackchannelOptions>();
            services.TryAddScoped<IBackchannelMessagingTopicFormatter, DefaultBackchannelMessagingTopicFormatter>();
            services.TryAddScoped<IRuntimeIngressConfigurationKeyBuilder, DefaultRuntimeIngressConfigurationKeyBuilder>();
            services.TryAddScoped<IRuntimeIngressConfigurationProjector, DefaultRuntimeIngressConfigurationProjector>();
            services.TryAddScoped<IMessagingConfigurationSerializer, DefaultMessagingConfigurationSerializer>();
            services.TryAddScoped<IMessagingIngressConfigurationSelector, DefaultMessagingIngressConfigurationSelector>();
            services.TryAddScoped<IMessagingIngressAdapter, DefaultMessagingAdapter>();
            services.TryAddScoped<IIntakeBuffer, DefaultIntakeBuffer>();
            services.AddOptions<RuntimeDistributionEndpointOptions>()
                .BindConfiguration(RuntimeDistributionEndpointOptions.ConfigurationSectionName);
            services.AddOptions<RuntimeOperationalOptions>().BindConfiguration("Runtime:Operations");
            services.AddOptions<RuntimeHealthOptions>().BindConfiguration("Runtime:Health");
            services.AddOptions<RuntimeReconciliationOptions>().BindConfiguration("Runtime:Reconciliation");
            services.TryAddSingleton<IRuntimeOperationalStateController, DefaultRuntimeOperationalStateController>();
            services.TryAddSingleton<IRuntimeOperationalStateProvider>(provider =>
                provider.GetRequiredService<IRuntimeOperationalStateController>());
            services.TryAddSingleton<IRuntimeAdmissionController, DefaultRuntimeAdmissionController>();
            services.TryAddSingleton<IRuntimeHealthSnapshotProvider, RuntimeHealthSnapshotProvider>();
            services.TryAddSingleton<IRuntimeBackgroundServiceHealthRegistry, RuntimeBackgroundServiceHealthRegistry>();
            services.TryAddSingleton<RuntimeTrafficCounters>();
            services.TryAddSingleton<RuntimeFunctionalPulseState>();
            services.TryAddSingleton<RuntimeRecoveryHealthState>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, OperationalRuntimeHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, ProcessRuntimeHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, BackgroundServicesRuntimeHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, FunctionalPulseRuntimeHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, RecoveryRuntimeHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, RuntimeTrafficHealthContributor>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeDependencyProbe, InMemoryRuntimePrimaryPersistenceProbe>());
            services.TryAddScoped<IOrchestrationRuntimeReconciler, DefaultOrchestrationRuntimeReconciler>();
            services.TryAddScoped<ISagaEngine, SagaEngine>();
            services.TryAddScoped<IPromoter, Promoter>();
            services.TryAddScoped<ITriggerPayloadValidator, DefaultTriggerPayloadValidator>();
            services.TryAddScoped<IDecisionControl, DecisionControl>();
            services.TryAddSingleton<OrchestrationDecisionStateCache>();
            services.TryAddScoped<IDecisionExecutor, DecisionExecutor>();
            services.TryAddScoped<IOrchestrationPayloadState, DefaultOrchestrationPayloadState>();
            services.TryAddScoped<IRuntimeStateTransaction, RuntimeStateTransaction>();
            services.TryAddSingleton<OrchestrationTimeoutRepairCursor>();
            services.TryAddSingleton<RuntimeForegroundActivity>();
            services.TryAddSingleton<IRuntimeHotStateStore, NoopRuntimeHotStateStore>();
            services.TryAddScoped<IOrchestrationPayloadContextFactory, DefaultOrchestrationPayloadContextFactory>();
            services.TryAddScoped<IOrchestrationConditionEvaluator, DefaultOrchestrationConditionEvaluator>();
            services.TryAddScoped<IOrchestrationBranchNavigator, DefaultOrchestrationBranchNavigator>();
            services.TryAddScoped<IOrchestrationTransformationExecutor, DefaultOrchestrationTransformationExecutor>();
            services.TryAddScoped<IOrchestrationValidationExecutor, DefaultOrchestrationValidationExecutor>();
            services.TryAddScoped<IOrchestrationRecoveryService, DefaultOrchestrationRecoveryService>();
            services.TryAddScoped<IOrchestrationReconciliationService, DefaultOrchestrationReconciliationService>();
            services.TryAddScoped<IOrchestrationDurableWorkInspector, UnknownOrchestrationDurableWorkInspector>();
            services.TryAddScoped<IOrchestrationDurableActionStateReader, UnknownOrchestrationDurableActionStateReader>();
            services.TryAddScoped<ITaskDispatchReplayService, UnsupportedTaskDispatchReplayService>();
            services.TryAddScoped<ITaskDispatchCancellationService, LogicalOnlyTaskDispatchCancellationService>();
            services.TryAddScoped<IOrchestrationDispatchCancellationCoordinator, DefaultOrchestrationDispatchCancellationCoordinator>();
            services.TryAddScoped<IOrchestrationDispatchCancellationRecoveryCoordinator, DefaultOrchestrationDispatchCancellationCoordinator>();
            services.TryAddScoped<IOrchestrationDispatchRecoveryCoordinator, DefaultOrchestrationDispatchRecoveryCoordinator>();
            services.TryAddScoped<IOrchestrationCompensationRecoveryCoordinator, DefaultOrchestrationCompensationRecoveryCoordinator>();
            services.TryAddScoped<ITaskDispatchRequestPayloadPreparer, DefaultTaskDispatchRequestPayloadPreparer>();
            services.TryAddScoped<ITaskRuntimeAdapterRegistry, TaskRuntimeAdapterRegistry>();
            services.TryAddScoped<IExecutionPolicyResolver, DefaultExecutionPolicyResolver>();
            services.TryAddScoped<IExecutionSandboxProviderRegistry, ExecutionSandboxProviderRegistry>();
            services.TryAddEnumerable(ServiceDescriptor.Scoped<IExecutionSandboxProvider, BuiltInLocalExecutionSandboxProvider>());
            services.TryAddScoped<ITaskAttemptDispatcher, TaskAttemptDispatcher>();
            services.TryAddScoped<IOrchestrationTimeoutProcessor, DefaultOrchestrationTimeoutProcessor>();
            services.TryAddScoped<OrchestrationLifetimeProcessor>();
            services.TryAddScoped<OrchestrationLifetimeBackfill>();
            services.TryAddScoped<ArchivedRecoveryRetirementProcessor>();
            services.TryAddScoped<IOrchestrationIdleProcessor, DefaultOrchestrationIdleProcessor>();
            services.TryAddScoped<ITaskResponseTimeoutDeadlineResolver, TaskResponseTimeoutDeadlineResolver>();
            services.TryAddScoped<ITaskResponseTimeoutScheduler, NoopTaskResponseTimeoutScheduler>();
            services.TryAddScoped<IDecisionHandler<StartStageDecision>, StartStageDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<EvaluateParallelGroupDecision>, EvaluateParallelGroupDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<DispatchTaskDecision>, DispatchTaskDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<CompleteStageDecision>, CompleteStageDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<CompleteInstanceDecision>, CompleteInstanceDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<CompleteCallbackDecision>, CompleteCallbackDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<CompensateInstanceDecision>, CompensateInstanceDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<DeadLetterInstanceDecision>, DeadLetterInstanceDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<EnterIdleInstanceDecision>, EnterIdleInstanceDecisionHandler>();
            services.TryAddScoped<IDecisionHandler<RetryDecision>, RetryDecisionHandler>();
            services.TryAddSingleton<IOrchestrationArtifactMigrator, DefaultOrchestrationArtifactMigrator>();
            services.TryAddSingleton<RuntimeArtifactSnapshotCache>();
            services.TryAddSingleton<RuntimeBackchannelReplyAddressCache>();
            services.TryAddScoped<IRuntimeArtifactSerializer, DefaultRuntimeArtifactSerializer>();
            services.TryAddScoped<IRuntimeArtifactResolver, DefaultRuntimeArtifactResolver>();
            services.TryAddScoped<ArchivedRecoveryIngressPreparer>();
            services.TryAddScoped<IResolvedOrchestrationArtifactAccessor, DefaultResolvedOrchestrationArtifactAccessor>();
            services.TryAddSingleton<IRuntimeReactiveEventPublisher, NoopRuntimeReactiveEventPublisher>();
            services.TryAddScoped<IRemoteCommandDispatcher, RemoteCommandDispatcher>();
            services.TryAddScoped<IMessagingCommandSerializer, DefaultMessagingCommandSerializer>();
            services.TryAddScoped<IMessagingDispatchAdapter, DefaultMessagingDispatchAdapter>();
            services.TryAddEnumerable(ServiceDescriptor.Scoped<ITaskRuntimeAdapter, MessagingTaskRuntimeAdapter>());
            services.AddOptions<RuntimeReplicaOptions>().BindConfiguration("Runtime:Replica");
            services.AddOptions<RuntimeGossipOptions>().BindConfiguration("Runtime:Gossip");
            services.AddOptions<RuntimeExecutionOptions>().BindConfiguration("Runtime:Execution");
            services.AddOptions<OrchestrationTimeoutOptions>().BindConfiguration("Runtime:Timeouts");
            services.AddOptions<OrchestrationCoordinationOptions>().BindConfiguration("Runtime:Coordination");
            services.AddOptions<LinkedOrchestrationOptions>().BindConfiguration("Runtime:LinkedOrchestrations")
                .Validate(options => options.MaximumDepth > 0, "Linked orchestration depth must be positive.")
                .Validate(options => !string.IsNullOrWhiteSpace(options.NodeKey) && options.Nodes is not null,
                    "Linked orchestration routing requires a node key and trusted node map.");
            services.TryAddSingleton<IRuntimeReplicaIdentity, DefaultRuntimeReplicaIdentity>();
            services.TryAddSingleton<IRuntimeReplicaDiagnostics, LocalRuntimeReplicaDiagnostics>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeHealthContributor, ReplicaRuntimeHealthContributor>());
            services.TryAddSingleton<OrchestrationInstanceLocalGate>();
            services.TryAddScoped<IOrchestrationInstanceCoordinator, DefaultOrchestrationInstanceCoordinator>();
            // Lease ownership follows ExecutionContext rather than a DI scope. Keeping
            // one AsyncLocal carrier allows pooled persistence contexts to observe the
            // correct mutation without capturing a request-scoped dependency.
            services.TryAddSingleton<RuntimeMutationLeaseScope>();
            services.TryAddScoped<IRuntimeArtifactProjectionScheduler, ImmediateRuntimeArtifactProjectionScheduler>();
            services.TryAddScoped<IRuntimeIngressStandupScheduler, ImmediateRuntimeIngressStandupScheduler>();
            services.TryAddScoped<IRuntimeArtifactReadyGossipHandler, RuntimeArtifactReadyGossipHandler>();
            services.TryAddScoped<IRuntimeArtifactReadyNotifier, RuntimeArtifactReadyNotifier>();
            services.TryAddSingleton<IRuntimeArtifactReadyGossipPublisher, NoopRuntimeArtifactReadyGossipPublisher>();
            services.TryAddSingleton<IDistributedCache, MemoryDistributedCache>();
            services.TryAddSingleton<IConnectionSecretHasher, Pbkdf2ConnectionSecretHasher>();
            services.TryAddSingleton<IConnectionSecretGenerator, SecureConnectionSecretGenerator>();
            services.TryAddSingleton<ITokenHashService, Sha256TokenHashService>();
            services.TryAddSingleton<IConnectionScopeFormatter, DefaultConnectionScopeFormatter>();
            services.TryAddSingleton<ConnectionTokenCacheKeyBuilder>();
            services.TryAddSingleton<ConnectionCredentialPackageSerializer>();
            services.AddDataProtection();
            services.TryAddSingleton<IRuntimeDesignNodeSecretProtector, DataProtectionRuntimeDesignNodeSecretProtector>();
            services.TryAddScoped<IControlPlaneDistributionSourceProvider, RuntimeDesignNodeDistributionSourceProvider>();
            services.TryAddScoped<IRuntimeArtifactDeploymentService, RuntimeArtifactDeploymentService>();
            services.TryAddScoped<IRuntimeArtifactRollbackService, RuntimeArtifactDeploymentService>();
            services.TryAddScoped<IRuntimeArtifactTransferService, RuntimeArtifactTransferService>();
            services.TryAddScoped<IRuntimeArtifactCompatibilityValidator, MessagingRuntimeArtifactCompatibilityValidator>();
            services.TryAddScoped<IRuntimeArtifactDeliveryEndpointAuthenticator, RuntimeArtifactDeliveryEndpointAuthenticator>();
            services.TryAddScoped<IRuntimeConnectionTokenIssuer, RuntimeConnectionTokenIssuer>();
            services.TryAddScoped<IRuntimeConnectionTokenValidator, RuntimeConnectionTokenValidator>();
            services.AddHttpClient<IControlPlaneAccessTokenProvider, ControlPlaneAccessTokenProvider>();
            services.AddHttpClient<IRuntimeDesignNodeConnectionService, RuntimeDesignNodeConnectionService>();
            services.AddHttpClient<IControlPlaneArtifactPullService, ControlPlaneArtifactPullService>();
            services.TryAddSingleton<InMemoryRuntimeStore>();
            services.TryAddScoped<IRuntimeStorageUnitOfWork, InMemoryRuntimeStorageUnitOfWork>();
            services.TryAddScoped<IRuntimeDesignNodeRepository, InMemoryRuntimeDesignNodeRepository>();
            services.TryAddScoped<IRuntimeExtensionPackageRepository, InMemoryRuntimeExtensionPackageRepository>();
            services.TryAddScoped<IRuntimeArtifactRepository, InMemoryRuntimeArtifactRepository>();
            services.TryAddScoped<IRuntimeArtifactDeploymentHistoryRepository, InMemoryRuntimeArtifactDeploymentHistoryRepository>();
            services.TryAddScoped<IRuntimeTriggerClaimRepository, InMemoryRuntimeTriggerClaimRepository>();
            services.TryAddScoped<IOrchestrationInstanceRepository, InMemoryOrchestrationInstanceRepository>();
            services.TryAddScoped<IStageExecutionRepository, InMemoryStageExecutionRepository>();
            services.TryAddScoped<ITaskExecutionRepository, InMemoryTaskExecutionRepository>();
            services.TryAddScoped<ITaskExecutionAttemptRepository, InMemoryTaskExecutionAttemptRepository>();
            services.TryAddScoped<ITaskDispatchRepository, InMemoryTaskDispatchRepository>();
            services.TryAddScoped<IExecutionTransitionRepository, InMemoryExecutionTransitionRepository>();
            services.TryAddScoped<ICompensationExecutionRepository, InMemoryCompensationExecutionRepository>();
            services.TryAddScoped<ICompensationPlanExecutionRepository, InMemoryCompensationPlanExecutionRepository>();
            services.TryAddScoped<IRuntimeIngressConfigurationRepository, InMemoryRuntimeIngressConfigurationRepository>();
            services.TryAddScoped<IRuntimeHealthHistoryStore, NoopRuntimeHealthHistoryStore>();
            services.TryAddScoped<IRuntimeReplicaResourceStore, NoopRuntimeReplicaResourceStore>();
            services.TryAddSingleton<RuntimeHealthHistoryBuffer>();
            services.TryAddSingleton<RuntimeLogIncidentBuffer>();
            services.TryAddSingleton<IRuntimeLogIncidentDiagnostics>(provider =>
                provider.GetRequiredService<RuntimeLogIncidentBuffer>());
            services.TryAddSingleton<IRuntimeLogIncidentStore, InMemoryRuntimeLogIncidentStore>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, RuntimeLogIncidentLoggerProvider>());
            services.TryAddScoped<DefaultOrchestrationMessageMetadataAccessor>();
            services.TryAddScoped<IOrchestrationMessageMetadataAccessor>(provider =>
                provider.GetRequiredService<DefaultOrchestrationMessageMetadataAccessor>());
            services.TryAddScoped<IOrchestrationMessageMetadataSetter>(provider =>
                provider.GetRequiredService<DefaultOrchestrationMessageMetadataAccessor>());
            services.TryAddScoped<DefaultOrchestrationExecutionResultMetadataAccessor>();
            services.TryAddScoped<IOrchestrationExecutionResultMetadataAccessor>(provider =>
                provider.GetRequiredService<DefaultOrchestrationExecutionResultMetadataAccessor>());
            services.TryAddScoped<IOrchestrationExecutionResultMetadataSetter>(provider =>
                provider.GetRequiredService<DefaultOrchestrationExecutionResultMetadataAccessor>());
            services.TryAddScoped<DefaultOrchestrationPropagationMetadataAccessor>();
            services.TryAddScoped<IOrchestrationPropagationMetadataAccessor>(provider =>
                provider.GetRequiredService<DefaultOrchestrationPropagationMetadataAccessor>());
            services.TryAddScoped<IOrchestrationPropagationMetadataSetter>(provider =>
                provider.GetRequiredService<DefaultOrchestrationPropagationMetadataAccessor>());
            services.TryAddScoped<IOrchestrationPropagationMetadataStore, DefaultOrchestrationPropagationMetadataStore>();
            services.AddKeyedScoped<IIngressConector, MessagingIngressConnector>(IngressTransport.Messaging);
            services.AddKeyedScoped<IIngressConector, DefaultHttpIngressConnector>(IngressTransport.Http);
            services.AddKeyedScoped<IRemoteCommandExecutor, MessagingRemoteCommandExecutor>(RemoteCommandTransport.Messaging);
            services.TryAddScoped<LocalLinkedOrchestrationEndpoint>();
            services.TryAddScoped<ILinkedOrchestrationEndpoint, RoutedLinkedOrchestrationEndpoint>();
            services.AddHttpClient(LinkedOrchestrationOptions.ClientName);
            services.AddKeyedScoped<IRemoteCommandExecutor, LinkedOrchestrationExecutor>(RemoteCommandTransport.LinkedOrchestration);
            services.TryAddScoped<IChildCompensationOperations, ChildCompensationOperations>();
            services.TryAddScoped<ILinkedOrchestrationReceiver>(provider => (ILinkedOrchestrationReceiver)
                provider.GetRequiredKeyedService<IRemoteCommandExecutor>(RemoteCommandTransport.LinkedOrchestration));
            services.AddHostedService<RuntimeOperationalMonitorBackgroundService>();
            services.AddHostedService<RuntimeHealthCollectorBackgroundService>();
            services.AddHostedService<RuntimeHealthHistoryProjectionBackgroundService>();
            services.AddHostedService<RuntimeLogIncidentProjectionBackgroundService>();
            services.AddHostedService<RuntimeFunctionalPulseBackgroundService>();
            services.AddHostedService<RuntimeReconciliationBackgroundService>();
            services.AddHostedService<OrchestrationTimeoutBackgroundService>();
            services.AddHostedService<OrchestrationLifetimeBackgroundService>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RuntimeReadyArtifactStartupService>());

            return new KrackendOrchestrationsRuntimeBuilder(services);
        }

        /// <summary>
        /// Registers a runtime execution provider that can be selected by execution policy.
        /// </summary>
        /// <typeparam name="TProvider">Provider implementation type.</typeparam>
        /// <param name="builder">Runtime builder.</param>
        /// <returns>The same runtime builder for chaining.</returns>
        public static KrackendOrchestrationsRuntimeBuilder AddExecutionSandboxProvider<TProvider>(
            this KrackendOrchestrationsRuntimeBuilder builder)
            where TProvider : class, IExecutionSandboxProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.TryAddEnumerable(
                ServiceDescriptor.Scoped<IExecutionSandboxProvider, TProvider>());
            return builder;
        }
    }
}
