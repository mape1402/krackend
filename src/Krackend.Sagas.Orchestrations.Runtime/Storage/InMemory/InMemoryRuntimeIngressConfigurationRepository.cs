using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.InMemory
{
    internal sealed class InMemoryRuntimeIngressConfigurationRepository : IRuntimeIngressConfigurationRepository, IRuntimeIngressConfigurationUiCatalog, IRuntimeSelectiveTriggerIngressRepository, IRuntimeReactivatableTriggerIngressRepository
    {
        private readonly InMemoryRuntimeStore _store;

        public InMemoryRuntimeIngressConfigurationRepository(InMemoryRuntimeStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        public Task UpsertForArtifactAsync(
            Id runtimeOrchestrationArtifactId,
            IReadOnlyCollection<RuntimeIngressConfiguration> configurations,
            CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            foreach (var configuration in configurations) configuration.ProjectMessagingRoute();
            foreach (var current in _store.IngressConfigurations.Values.Where(x =>
                         x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId &&
                         x.IsActive))
            {
                current.IsActive = false;
                current.UpdatedOnUtc = now;
                current.DeactivatedOnUtc = now;
            }

            foreach (var configuration in configurations)
            {
                var current = _store.IngressConfigurations.Values.FirstOrDefault(x =>
                    x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId &&
                    x.ConfigurationKey == configuration.ConfigurationKey);

                if (current is null)
                {
                    _store.IngressConfigurations[configuration.Id] = configuration;
                    continue;
                }

                current.IngressKind = configuration.IngressKind;
                current.MessageDisposition = configuration.MessageDisposition;
                current.IngressTransport = configuration.IngressTransport;
                current.SettingsPayload = configuration.SettingsPayload;
                current.RouteTopic = configuration.RouteTopic;
                current.RouteVersion = configuration.RouteVersion;
                current.IsActive = true;
                current.UpdatedOnUtc = configuration.UpdatedOnUtc;
                current.DeactivatedOnUtc = null;
            }

            return Task.CompletedTask;
        }

        public Task DeactivateForArtifactsAsync(
            IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
            CancellationToken cancellationToken = default)
        {
            if (runtimeOrchestrationArtifactIds is null || runtimeOrchestrationArtifactIds.Count == 0)
            {
                return Task.CompletedTask;
            }

            var now = DateTime.UtcNow;
            foreach (var configuration in _store.IngressConfigurations.Values.Where(x =>
                         runtimeOrchestrationArtifactIds.Contains(x.RuntimeOrchestrationArtifactId) &&
                         x.IsActive))
            {
                configuration.IsActive = false;
                configuration.UpdatedOnUtc = now;
                configuration.DeactivatedOnUtc = now;
            }

            return Task.CompletedTask;
        }

        public Task DeactivateTriggersForArtifactsAsync(
            IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
            CancellationToken cancellationToken = default)
        {
            if (runtimeOrchestrationArtifactIds is null || runtimeOrchestrationArtifactIds.Count == 0)
            {
                return Task.CompletedTask;
            }

            var now = DateTime.UtcNow;
            foreach (var configuration in _store.IngressConfigurations.Values.Where(x =>
                         runtimeOrchestrationArtifactIds.Contains(x.RuntimeOrchestrationArtifactId) &&
                         x.IsActive &&
                         x.IngressKind == IngressKind.Trigger))
            {
                configuration.IsActive = false;
                configuration.UpdatedOnUtc = now;
                configuration.DeactivatedOnUtc = now;
            }

            return Task.CompletedTask;
        }

        public Task DeactivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            foreach (var row in _store.IngressConfigurations.Values.Where(x => x.RuntimeOrchestrationArtifactId == artifactId &&
                x.IsActive && x.IngressKind == IngressKind.Trigger && configurationKeys.Contains(x.ConfigurationKey)))
            { row.IsActive = false; row.UpdatedOnUtc = now; row.DeactivatedOnUtc = now; }
            return Task.CompletedTask;
        }

        public Task<int> ActivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default)
        {
            var rows = _store.IngressConfigurations.Values.Where(x => x.RuntimeOrchestrationArtifactId == artifactId &&
                x.IngressKind == IngressKind.Trigger && x.MessageDisposition == IngressMessageDisposition.Process &&
                configurationKeys.Contains(x.ConfigurationKey)).ToArray();
            var now = DateTime.UtcNow;
            foreach (var row in rows) { row.IsActive = true; row.UpdatedOnUtc = now; row.DeactivatedOnUtc = null; }
            return Task.FromResult(rows.Length);
        }

        public Task<IReadOnlyCollection<RuntimeIngressConfiguration>> ReadActiveAsync(
            int skip,
            int take,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyCollection<RuntimeIngressConfiguration>>(
                _store.IngressConfigurations.Values
                    .Where(x => x.IsActive && IsReadyArtifact(x.RuntimeOrchestrationArtifactId))
                    .OrderBy(x => x.RuntimeOrchestrationArtifactId.ToString())
                    .ThenBy(x => x.ConfigurationKey)
                    .Skip(skip)
                    .Take(take)
                    .ToArray());

        public Task<IReadOnlyCollection<RuntimeIngressConfiguration>> GetActiveByArtifactIdAsync(
            Id runtimeOrchestrationArtifactId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyCollection<RuntimeIngressConfiguration>>(
                _store.IngressConfigurations.Values
                    .Where(x => x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId &&
                        x.IsActive &&
                        IsReadyArtifact(x.RuntimeOrchestrationArtifactId))
                    .OrderBy(x => x.ConfigurationKey)
                    .ToArray());

        public Task<RuntimeIngressConfigurationPage> GetPageByArtifactIdAsync(
            Id runtimeOrchestrationArtifactId,
            int page,
            int pageSize,
            string search,
            IngressKind? kind,
            IngressTransport? transport,
            bool? isActive,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);
            var query = _store.IngressConfigurations.Values.Where(x => x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId);
            if (kind.HasValue) query = query.Where(x => x.IngressKind == kind.Value);
            if (transport.HasValue) query = query.Where(x => x.IngressTransport == transport.Value);
            if (isActive.HasValue) query = query.Where(x => x.IsActive == isActive.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                if (term.Length > 512) term = term[..512];
                query = query.Where(x => x.ConfigurationKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (x.RouteTopic?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.RouteVersion?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }
            var rows = query.OrderByDescending(x => x.IsActive).ThenBy(x => x.IngressKind).ThenBy(x => x.ConfigurationKey).ToArray();
            var skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
            return Task.FromResult(new RuntimeIngressConfigurationPage(
                rows.Skip(skip).Take(pageSize).ToArray(), rows.LongLength, page, pageSize));
        }

        private bool IsReadyArtifact(Id runtimeOrchestrationArtifactId)
            => _store.Artifacts.TryGetValue(runtimeOrchestrationArtifactId, out var artifact) &&
                artifact.IsActive &&
                artifact.Status == RuntimeOrchestrationArtifactStatus.Ready;
    }
}
