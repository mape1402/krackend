#nullable enable

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Severity retained by the operational incident projection.</summary>
public enum RuntimeLogIncidentSeverity
{
    Warning = 1,
    Error = 2,
    Critical = 3
}

/// <summary>One grouped warning or error displayed by the runtime health dashboard.</summary>
public sealed record RuntimeLogIncident(
    string Fingerprint,
    RuntimeLogIncidentSeverity Severity,
    string Category,
    int EventId,
    string? EventName,
    string MessageTemplate,
    string Message,
    string? ExceptionType,
    string ReplicaId,
    DateTime FirstSeenOnUtc,
    DateTime LastSeenOnUtc,
    long Occurrences);

/// <summary>A server-paginated incident result for one dashboard range.</summary>
public sealed record RuntimeLogIncidentPage(
    IReadOnlyCollection<RuntimeLogIncident> Items,
    int Page,
    int PageSize,
    long TotalItems,
    long WarningOccurrences,
    long ErrorOccurrences,
    long CriticalOccurrences);

/// <summary>One compact minute-level write produced outside the orchestration hot path.</summary>
public sealed record RuntimeLogIncidentWrite(
    DateTime BucketOnUtc,
    string Fingerprint,
    RuntimeLogIncidentSeverity Severity,
    string Category,
    int EventId,
    string? EventName,
    string MessageTemplate,
    string Message,
    string? ExceptionType,
    string ReplicaId,
    string ReplicaBootId,
    DateTime FirstSeenOnUtc,
    DateTime LastSeenOnUtc,
    long Occurrences);

/// <summary>Persists and queries compacted runtime log incidents.</summary>
public interface IRuntimeLogIncidentStore
{
    Task WriteAsync(
        IReadOnlyCollection<RuntimeLogIncidentWrite> incidents,
        CancellationToken cancellationToken = default);

    Task<RuntimeLogIncidentPage> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int page,
        int pageSize,
        RuntimeLogIncidentSeverity? severity = null,
        string? search = null,
        CancellationToken cancellationToken = default);

    Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default);
}

/// <summary>Non-blocking capture diagnostics shown beside the incident grid.</summary>
public interface IRuntimeLogIncidentDiagnostics
{
    long BufferedCount { get; }
    long DroppedCount { get; }
}

internal sealed record RuntimeLogIncidentEntry(
    DateTime ObservedOnUtc,
    string Fingerprint,
    RuntimeLogIncidentSeverity Severity,
    string Category,
    int EventId,
    string? EventName,
    string MessageTemplate,
    string Message,
    string? ExceptionType,
    string ReplicaId,
    string ReplicaBootId);

internal sealed class RuntimeLogIncidentBuffer : IRuntimeLogIncidentDiagnostics
{
    private readonly Channel<RuntimeLogIncidentEntry> _channel;
    private long _buffered;
    private long _dropped;

    public RuntimeLogIncidentBuffer(IOptions<RuntimeHealthOptions> options)
    {
        var capacity = Math.Clamp(options.Value.LogIncidentBufferCapacity, 128, 65_536);
        _channel = Channel.CreateBounded<RuntimeLogIncidentEntry>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public ChannelReader<RuntimeLogIncidentEntry> Reader => _channel.Reader;
    public long BufferedCount => Interlocked.Read(ref _buffered);
    public long DroppedCount => Interlocked.Read(ref _dropped);

    public void Publish(RuntimeLogIncidentEntry incident)
    {
        if (_channel.Writer.TryWrite(incident))
            Interlocked.Increment(ref _buffered);
        else
            Interlocked.Increment(ref _dropped);
    }

    public void MarkRead() => Interlocked.Decrement(ref _buffered);
}

internal sealed class RuntimeLogIncidentLoggerProvider(
    RuntimeLogIncidentBuffer buffer,
    TimeProvider clock,
    IRuntimeReplicaIdentity replica,
    IOptionsMonitor<RuntimeHealthOptions> options) : ILoggerProvider
{
    private const string ProjectionCategory =
        "Krackend.Sagas.Orchestrations.Runtime.Health.RuntimeLogIncidentProjectionBackgroundService";

    public ILogger CreateLogger(string categoryName) =>
        new RuntimeLogIncidentLogger(categoryName, buffer, clock, replica, options);

    public void Dispose() { }

    private sealed class RuntimeLogIncidentLogger(
        string category,
        RuntimeLogIncidentBuffer buffer,
        TimeProvider clock,
        IRuntimeReplicaIdentity replica,
        IOptionsMonitor<RuntimeHealthOptions> options) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) =>
            options.CurrentValue.CaptureLogIncidents &&
            logLevel >= LogLevel.Warning &&
            !string.Equals(category, ProjectionCategory, StringComparison.Ordinal);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            try
            {
                var template = OriginalFormat(state) ?? formatter(state, exception);
                var maximumLength = Math.Clamp(options.CurrentValue.LogIncidentMaximumMessageLength, 256, 16_384);
                var message = RuntimeLogIncidentSanitizer.Sanitize(formatter(state, exception), maximumLength);
                template = RuntimeLogIncidentSanitizer.Sanitize(template, maximumLength);
                var exceptionType = exception?.GetType().FullName;
                var severity = logLevel switch
                {
                    LogLevel.Critical => RuntimeLogIncidentSeverity.Critical,
                    LogLevel.Error => RuntimeLogIncidentSeverity.Error,
                    _ => RuntimeLogIncidentSeverity.Warning
                };
                var fingerprint = Fingerprint(category, severity, eventId, template, exceptionType);
                buffer.Publish(new RuntimeLogIncidentEntry(
                    clock.GetUtcNow().UtcDateTime,
                    fingerprint,
                    severity,
                    category,
                    eventId.Id,
                    eventId.Name,
                    template,
                    message,
                    exceptionType,
                    replica.ReplicaId,
                    replica.ReplicaBootId));
            }
            catch
            {
                // Operational capture must never interfere with the log call or runtime work.
            }
        }

        private static string? OriginalFormat<TState>(TState state)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> values) return null;
            foreach (var value in values)
            {
                if (string.Equals(value.Key, "{OriginalFormat}", StringComparison.Ordinal))
                    return value.Value?.ToString();
            }

            return null;
        }

        private static string Fingerprint(
            string category,
            RuntimeLogIncidentSeverity severity,
            EventId eventId,
            string template,
            string? exceptionType)
        {
            var input = $"{category}\n{severity}\n{eventId.Id}\n{eventId.Name}\n{exceptionType}\n{template}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(hash.AsSpan(0, 16));
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();
        public void Dispose() { }
    }
}

internal static partial class RuntimeLogIncidentSanitizer
{
    [GeneratedRegex("(?i)\\b(password|pwd|secret|token|authorization|api[-_]?key)\\b\\s*[:=]\\s*([^\\s;,]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveValueRegex();

    [GeneratedRegex("(?i)\\bBearer\\s+[A-Za-z0-9._~+\\-/]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    public static string Sanitize(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "No log message was provided.";
        var sanitized = BearerTokenRegex().Replace(value, "Bearer [REDACTED]");
        sanitized = SensitiveValueRegex().Replace(sanitized, "$1=[REDACTED]");
        return sanitized.Length <= maximumLength
            ? sanitized
            : string.Concat(sanitized.AsSpan(0, maximumLength), "…");
    }
}

internal sealed class InMemoryRuntimeLogIncidentStore : IRuntimeLogIncidentStore
{
    private readonly ConcurrentDictionary<string, RuntimeLogIncidentWrite> _items = new(StringComparer.Ordinal);

    public Task WriteAsync(
        IReadOnlyCollection<RuntimeLogIncidentWrite> incidents,
        CancellationToken cancellationToken = default)
    {
        foreach (var incident in incidents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = $"{incident.ReplicaBootId}|{incident.BucketOnUtc.Ticks}|{incident.Fingerprint}";
            _items.AddOrUpdate(key, incident, (_, current) => current with
            {
                Message = incident.Message,
                FirstSeenOnUtc = current.FirstSeenOnUtc < incident.FirstSeenOnUtc
                    ? current.FirstSeenOnUtc
                    : incident.FirstSeenOnUtc,
                LastSeenOnUtc = current.LastSeenOnUtc > incident.LastSeenOnUtc
                    ? current.LastSeenOnUtc
                    : incident.LastSeenOnUtc,
                Occurrences = current.Occurrences + incident.Occurrences
            });
        }

        return Task.CompletedTask;
    }

    public Task<RuntimeLogIncidentPage> ReadAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int page,
        int pageSize,
        RuntimeLogIncidentSeverity? severity = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var query = _items.Values.Where(item =>
            item.LastSeenOnUtc >= fromUtc && item.FirstSeenOnUtc <= toUtc);
        if (severity.HasValue) query = query.Where(item => item.Severity == severity);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(item =>
                item.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Message.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.MessageTemplate.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.ReplicaId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (item.ExceptionType?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var rows = query.ToArray();
        var grouped = rows
            .GroupBy(item => new
            {
                item.Fingerprint,
                item.Severity,
                item.Category,
                item.EventId,
                item.EventName,
                item.MessageTemplate,
                item.ExceptionType,
                item.ReplicaId
            })
            .Select(group => new RuntimeLogIncident(
                group.Key.Fingerprint,
                group.Key.Severity,
                group.Key.Category,
                group.Key.EventId,
                group.Key.EventName,
                group.Key.MessageTemplate,
                group.OrderByDescending(item => item.LastSeenOnUtc).First().Message,
                group.Key.ExceptionType,
                group.Key.ReplicaId,
                group.Min(item => item.FirstSeenOnUtc),
                group.Max(item => item.LastSeenOnUtc),
                group.Sum(item => item.Occurrences)))
            .OrderByDescending(item => item.LastSeenOnUtc)
            .ToArray();
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 10, 100);
        var items = grouped.Skip((normalizedPage - 1) * normalizedPageSize).Take(normalizedPageSize).ToArray();
        return Task.FromResult(new RuntimeLogIncidentPage(
            items,
            normalizedPage,
            normalizedPageSize,
            grouped.LongLength,
            rows.Where(item => item.Severity == RuntimeLogIncidentSeverity.Warning).Sum(item => item.Occurrences),
            rows.Where(item => item.Severity == RuntimeLogIncidentSeverity.Error).Sum(item => item.Occurrences),
            rows.Where(item => item.Severity == RuntimeLogIncidentSeverity.Critical).Sum(item => item.Occurrences)));
    }

    public Task TrimBeforeAsync(DateTime beforeUtc, CancellationToken cancellationToken = default)
    {
        foreach (var item in _items.Where(item => item.Value.LastSeenOnUtc < beforeUtc).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            _items.TryRemove(item.Key, out _);
        }

        return Task.CompletedTask;
    }
}
