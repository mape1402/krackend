using Krackend.Sagas.Orchestrations.Abstractions.Primitives;

namespace Krackend.Sagas.Orchestrations.Runtime.Ingress
{
    /// <summary>
    /// Stores projected ingress configurations used by runtime replicas.
    /// </summary>
    public interface IRuntimeIngressConfigurationRepository
    {
        /// <summary>
        /// Inserts or updates the ingress configurations for an artifact.
        /// </summary>
        /// <param name="runtimeOrchestrationArtifactId">Runtime artifact identifier.</param>
        /// <param name="configurations">Configurations projected from the artifact.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task that completes when the configurations have been stored.</returns>
        Task UpsertForArtifactAsync(
            Id runtimeOrchestrationArtifactId,
            IReadOnlyCollection<RuntimeIngressConfiguration> configurations,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deactivates ingress configurations that belong to the supplied artifacts.
        /// </summary>
        /// <param name="runtimeOrchestrationArtifactIds">Artifact identifiers whose ingress configurations should be deactivated.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task that completes when the configurations have been deactivated.</returns>
        Task DeactivateForArtifactsAsync(
            IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Deactivates only trigger ingress configurations for the supplied
        /// artifacts while preserving their callback backchannels.
        /// </summary>
        Task DeactivateTriggersForArtifactsAsync(
            IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads active ingress configurations using paging.
        /// </summary>
        /// <param name="skip">Number of configurations to skip.</param>
        /// <param name="take">Maximum number of configurations to return.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>The active ingress configurations.</returns>
        Task<IReadOnlyCollection<RuntimeIngressConfiguration>> ReadActiveAsync(
            int skip,
            int take,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets active ingress configurations for a runtime artifact.
        /// </summary>
        /// <param name="runtimeOrchestrationArtifactId">Runtime artifact identifier.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>The active ingress configurations for the artifact.</returns>
        Task<IReadOnlyCollection<RuntimeIngressConfiguration>> GetActiveByArtifactIdAsync(
            Id runtimeOrchestrationArtifactId,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Provides bounded, read-only ingress pages for operator-facing catalogs.
    /// Implementations must not use this contract from the runtime processing path.
    /// </summary>
    public interface IRuntimeIngressConfigurationUiCatalog
    {
        /// <summary>Returns one filtered page of projected ingress configurations for an artifact.</summary>
        Task<RuntimeIngressConfigurationPage> GetPageByArtifactIdAsync(
            Id runtimeOrchestrationArtifactId,
            int page,
            int pageSize,
            string search,
            IngressKind? kind,
            IngressTransport? transport,
            bool? isActive,
            CancellationToken cancellationToken = default);
    }

    /// <summary>One bounded page of projected ingress configurations.</summary>
    public sealed record RuntimeIngressConfigurationPage(
        IReadOnlyCollection<RuntimeIngressConfiguration> Items,
        long TotalCount,
        int PageNumber,
        int PageSize);
}

namespace Krackend.Sagas.Orchestrations.Runtime.Ingress
{
    /// <summary>Atomically restores archived callback routing after local transport preparation.</summary>
    public interface IArchivedRecoveryActivationRepository
    {
        /// <summary>
        /// Activates only backchannels for the expected retired generation, preserves archived lifecycle,
        /// and returns the new generation. Returns null when the expected state has changed or has no backchannel.
        /// The operation must participate in the runtime storage unit of work.
        /// </summary>
        Task<long?> TryActivateArchivedBackchannelsAsync(Id artifactId, long expectedGeneration, CancellationToken cancellationToken = default);
    }

    /// <summary>Supports reactivating previously projected triggers during a rollback.</summary>
    public interface IRuntimeReactivatableTriggerIngressRepository
    {
        /// <summary>Activates matching processable triggers and returns the number of matching configurations.</summary>
        Task<int> ActivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default);
    }
}

namespace Krackend.Sagas.Orchestrations.Runtime.Ingress
{
    /// <summary>Supports selecting individual triggers during a rollout handoff.</summary>
    public interface IRuntimeSelectiveTriggerIngressRepository
    {
        /// <summary>Deactivates only the specified trigger configuration keys for an artifact.</summary>
        Task DeactivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default);
    }
}
