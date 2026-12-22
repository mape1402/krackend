using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;

/// <summary>Preserves the UTC contract when providers return audit dates without a DateTime kind.</summary>
internal sealed class UtcAuditTimestampConverter : ValueConverter<DateTime, DateTime>
{
    /// <summary>Creates an audit timestamp converter without changing the stored UTC clock value.</summary>
    public UtcAuditTimestampConverter()
        : base(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc)) { }
}
