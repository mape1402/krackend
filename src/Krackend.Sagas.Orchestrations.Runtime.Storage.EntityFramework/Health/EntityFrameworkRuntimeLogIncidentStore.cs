#nullable enable

using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Health;

internal sealed class EntityFrameworkRuntimeLogIncidentStore(RuntimeDbContext dbContext)
    : IRuntimeLogIncidentStore
{
    public async Task WriteAsync(
        IReadOnlyCollection<RuntimeLogIncidentWrite> incidents,
        CancellationToken cancellationToken = default)
    {
        if (incidents.Count == 0) return;

        foreach (var bootGroup in incidents.GroupBy(item => item.ReplicaBootId, StringComparer.Ordinal))
        {
            foreach (var minuteGroup in bootGroup.GroupBy(item => item.BucketOnUtc))
            {
                var fingerprints = minuteGroup.Select(item => item.Fingerprint).Distinct().ToArray();
                var existing = await dbContext.RuntimeLogIncidents
                    .Where(item => item.ReplicaBootId == bootGroup.Key &&
                                   item.BucketOnUtc == minuteGroup.Key &&
                                   fingerprints.Contains(item.Fingerprint))
                    .ToDictionaryAsync(item => item.Fingerprint, StringComparer.Ordinal, cancellationToken);

                foreach (var incident in minuteGroup)
                {
                    if (existing.TryGetValue(incident.Fingerprint, out var row))
                    {
                        row.Message = incident.Message;
                        row.FirstSeenOnUtc = Earlier(row.FirstSeenOnUtc, incident.FirstSeenOnUtc);
                        row.LastSeenOnUtc = Later(row.LastSeenOnUtc, incident.LastSeenOnUtc);
                        row.Occurrences += incident.Occurrences;
                        continue;
                    }

                    dbContext.RuntimeLogIncidents.Add(new RuntimeLogIncidentObservation
                    {
                        ReplicaBootId = incident.ReplicaBootId,
                        BucketOnUtc = incident.BucketOnUtc,
                        Fingerprint = incident.Fingerprint,
                        ReplicaId = incident.ReplicaId,
                        Severity = incident.Severity,
                        Category = incident.Category,
                        EventId = incident.EventId,
                        EventName = incident.EventName,
                        MessageTemplate = incident.MessageTemplate,
                        Message = incident.Message,
                        ExceptionType = incident.ExceptionType,
                        FirstSeenOnUtc = incident.FirstSeenOnUtc,
                        LastSeenOnUtc = incident.LastSeenOnUtc,
                        Occurrences = incident.Occurrences
                    });
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<RuntimeLogIncidentPage> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int page,
        int pageSize,
        RuntimeLogIncidentSeverity? severity = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.RuntimeLogIncidents.AsNoTracking()
            .Where(item => item.LastSeenOnUtc >= fromUtc && item.FirstSeenOnUtc <= toUtc);
        if (severity.HasValue)
            query = query.Where(item => item.Severity == severity.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(item =>
                item.Category.Contains(term) ||
                item.Message.Contains(term) ||
                item.MessageTemplate.Contains(term) ||
                item.ReplicaId.Contains(term) ||
                (item.ExceptionType != null && item.ExceptionType.Contains(term)));
        }

        var warningOccurrences = await SumAsync(query, RuntimeLogIncidentSeverity.Warning, cancellationToken);
        var errorOccurrences = await SumAsync(query, RuntimeLogIncidentSeverity.Error, cancellationToken);
        var criticalOccurrences = await SumAsync(query, RuntimeLogIncidentSeverity.Critical, cancellationToken);
        var grouped = query.GroupBy(item => new
        {
            item.Fingerprint,
            item.Severity,
            item.ReplicaId
        });
        var totalItems = await grouped.LongCountAsync(cancellationToken);
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 10, 100);
        var rows = await grouped
            .Select(group => new
            {
                group.Key.Fingerprint,
                group.Key.Severity,
                group.Key.ReplicaId,
                Category = group.Max(item => item.Category),
                EventId = group.Max(item => item.EventId),
                EventName = group.Max(item => item.EventName),
                MessageTemplate = group.Max(item => item.MessageTemplate),
                Message = group.Max(item => item.Message),
                ExceptionType = group.Max(item => item.ExceptionType),
                FirstSeenOnUtc = group.Min(item => item.FirstSeenOnUtc),
                LastSeenOnUtc = group.Max(item => item.LastSeenOnUtc),
                Occurrences = group.Sum(item => item.Occurrences)
            })
            .OrderByDescending(item => item.LastSeenOnUtc)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .ToArrayAsync(cancellationToken);
        var items = rows.Select(row => new RuntimeLogIncident(
            row.Fingerprint,
            row.Severity,
            row.Category,
            row.EventId,
            row.EventName,
            row.MessageTemplate,
            row.Message,
            row.ExceptionType,
            row.ReplicaId,
            NormalizeUtc(row.FirstSeenOnUtc),
            NormalizeUtc(row.LastSeenOnUtc),
            row.Occurrences)).ToArray();

        return new RuntimeLogIncidentPage(
            items,
            normalizedPage,
            normalizedPageSize,
            totalItems,
            warningOccurrences,
            errorOccurrences,
            criticalOccurrences);
    }

    public Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default) =>
        dbContext.RuntimeLogIncidents
            .Where(item => item.LastSeenOnUtc < beforeUtc)
            .ExecuteDeleteAsync(cancellationToken);

    private static async Task<long> SumAsync(
        IQueryable<RuntimeLogIncidentObservation> query,
        RuntimeLogIncidentSeverity severity,
        CancellationToken cancellationToken) =>
        await query.Where(item => item.Severity == severity)
            .SumAsync(item => (long?)item.Occurrences, cancellationToken) ?? 0;

    private static DateTime Earlier(DateTime left, DateTime right) => left < right ? left : right;
    private static DateTime Later(DateTime left, DateTime right) => left > right ? left : right;
    private static DateTime NormalizeUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
