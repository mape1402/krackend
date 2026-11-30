using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Repositories;

internal sealed class RuntimeIngressConfigurationRepository : RuntimeRepositoryBase, IRuntimeIngressConfigurationRepository, IRuntimeIngressConfigurationUiCatalog, IRuntimeSelectiveTriggerIngressRepository, IRuntimeReactivatableTriggerIngressRepository
{
    public RuntimeIngressConfigurationRepository(RuntimeDbContext dbContext, IRuntimeStorageUnitOfWork unitOfWork)
        : base(dbContext, unitOfWork)
    {
    }

    public async Task UpsertForArtifactAsync(
        Id runtimeOrchestrationArtifactId,
        IReadOnlyCollection<RuntimeIngressConfiguration> configurations,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        foreach (var configuration in configurations) configuration.ProjectMessagingRoute();
        var currentConfigurations = await DbContext.RuntimeIngressConfigurations
            .Where(x => x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId)
            .ToArrayAsync(cancellationToken);
        var configurationsByKey = configurations.ToDictionary(x => x.ConfigurationKey, StringComparer.OrdinalIgnoreCase);

        foreach (var current in currentConfigurations)
        {
            if (!configurationsByKey.TryGetValue(current.ConfigurationKey, out var next))
            {
                current.IsActive = false;
                current.UpdatedOnUtc = now;
                current.DeactivatedOnUtc = now;
                continue;
            }

            current.IngressKind = next.IngressKind;
            current.MessageDisposition = next.MessageDisposition;
            current.IngressTransport = next.IngressTransport;
            current.SettingsPayload = next.SettingsPayload;
            current.RouteTopic = next.RouteTopic;
            current.RouteVersion = next.RouteVersion;
            current.IsActive = true;
            current.UpdatedOnUtc = next.UpdatedOnUtc;
            current.DeactivatedOnUtc = null;
            configurationsByKey.Remove(current.ConfigurationKey);
        }

        foreach (var configuration in configurationsByKey.Values)
        {
            DbContext.RuntimeIngressConfigurations.Add(configuration);
        }

        await SaveChanges(cancellationToken);
    }

    public async Task DeactivateForArtifactsAsync(
        IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
        CancellationToken cancellationToken = default)
    {
        if (runtimeOrchestrationArtifactIds is null || runtimeOrchestrationArtifactIds.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var configurations = await DbContext.RuntimeIngressConfigurations
            .Where(x => runtimeOrchestrationArtifactIds.Contains(x.RuntimeOrchestrationArtifactId) && x.IsActive)
            .ToArrayAsync(cancellationToken);

        foreach (var configuration in configurations)
        {
            configuration.IsActive = false;
            configuration.UpdatedOnUtc = now;
            configuration.DeactivatedOnUtc = now;
        }

        await SaveChanges(cancellationToken);
    }

    public async Task DeactivateTriggersForArtifactsAsync(
        IReadOnlyCollection<Id> runtimeOrchestrationArtifactIds,
        CancellationToken cancellationToken = default)
    {
        if (runtimeOrchestrationArtifactIds is null || runtimeOrchestrationArtifactIds.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var configurations = await DbContext.RuntimeIngressConfigurations
            .Where(x => runtimeOrchestrationArtifactIds.Contains(x.RuntimeOrchestrationArtifactId) &&
                x.IsActive &&
                x.IngressKind == IngressKind.Trigger)
            .ToArrayAsync(cancellationToken);

        foreach (var configuration in configurations)
        {
            configuration.IsActive = false;
            configuration.UpdatedOnUtc = now;
            configuration.DeactivatedOnUtc = now;
        }

        await SaveChanges(cancellationToken);
    }

    public async Task DeactivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default)
    {
        if (configurationKeys is null || configurationKeys.Count == 0) return;
        var rows = await DbContext.RuntimeIngressConfigurations.Where(x => x.RuntimeOrchestrationArtifactId == artifactId &&
            x.IsActive && x.IngressKind == IngressKind.Trigger && configurationKeys.Contains(x.ConfigurationKey)).ToArrayAsync(cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var row in rows) { row.IsActive = false; row.UpdatedOnUtc = now; row.DeactivatedOnUtc = now; }
        await SaveChanges(cancellationToken);
    }

    public async Task<int> ActivateTriggersAsync(Id artifactId, IReadOnlyCollection<string> configurationKeys, CancellationToken cancellationToken = default)
    {
        if (configurationKeys is null || configurationKeys.Count == 0) return 0;
        var rows = await DbContext.RuntimeIngressConfigurations.Where(x => x.RuntimeOrchestrationArtifactId == artifactId &&
            x.IngressKind == IngressKind.Trigger && x.MessageDisposition == IngressMessageDisposition.Process &&
            configurationKeys.Contains(x.ConfigurationKey)).ToArrayAsync(cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var row in rows) { row.IsActive = true; row.UpdatedOnUtc = now; row.DeactivatedOnUtc = null; }
        await SaveChanges(cancellationToken);
        return rows.Length;
    }

    public async Task<IReadOnlyCollection<RuntimeIngressConfiguration>> ReadActiveAsync(
        int skip,
        int take,
        CancellationToken cancellationToken = default)
        => await DbContext.RuntimeIngressConfigurations.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.RuntimeOrchestrationArtifactId)
            .ThenBy(x => x.ConfigurationKey)
            .Skip(skip)
            .Take(take)
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyCollection<RuntimeIngressConfiguration>> GetActiveByArtifactIdAsync(
        Id runtimeOrchestrationArtifactId,
        CancellationToken cancellationToken = default)
        => await DbContext.RuntimeIngressConfigurations.AsNoTracking()
            .Where(x => x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId && x.IsActive)
            .OrderBy(x => x.ConfigurationKey)
            .ToArrayAsync(cancellationToken);

    public async Task<RuntimeIngressConfigurationPage> GetPageByArtifactIdAsync(
        Id runtimeOrchestrationArtifactId,
        int page,
        int pageSize,
        string search,
        IngressKind? kind,
        IngressTransport? transport,
        bool? isActive,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = DbContext.RuntimeIngressConfigurations.AsNoTracking()
            .Where(x => x.RuntimeOrchestrationArtifactId == runtimeOrchestrationArtifactId);
        if (kind.HasValue) query = query.Where(x => x.IngressKind == kind.Value);
        if (transport.HasValue) query = query.Where(x => x.IngressTransport == transport.Value);
        if (isActive.HasValue) query = query.Where(x => x.IsActive == isActive.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 512) term = term[..512];
            query = query.Where(x => x.ConfigurationKey.Contains(term) ||
                (x.RouteTopic != null && x.RouteTopic.Contains(term)) ||
                (x.RouteVersion != null && x.RouteVersion.Contains(term)));
        }

        var skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.IngressKind)
            .ThenBy(x => x.ConfigurationKey)
            .Skip(skip)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);
        return new RuntimeIngressConfigurationPage(rows, total, page, pageSize);
    }
}
