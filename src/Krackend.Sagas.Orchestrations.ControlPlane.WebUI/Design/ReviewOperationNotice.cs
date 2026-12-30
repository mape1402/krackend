using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;

/// <summary>A bounded, operation-specific TempData notice; never a persisted approval or verification record.</summary>
public sealed record ReviewOperationNotice
{
    public const string TempDataKey = "Krackend.ReviewOperationDiagnostics";
    private const int MaximumEncodedLength = 1800;
    public string ReviewKey { get; init; } = string.Empty;
    public string ReviewLabel { get; init; } = string.Empty;
    public bool Applied { get; init; }
    public bool ContextKnown { get; init; } = true;
    public bool ToCatalog { get; init; }
    public bool SnapshotPreparationPerformed { get; init; }
    public bool SchemaLookupDiagnosticsAvailable { get; init; }
    public bool Truncated { get; init; }
    public BindingReferenceDiagnostic[] Diagnostics { get; init; } = [];

    /// <summary>Copies a bounded notice for the normal redirect, omitting a fully covered empty result.</summary>
    public static string Encode<T>(string reviewId, OrchestrationVersionReviewResult<T> result,
        bool deployment, bool applied = false, bool toCatalog = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Diagnostics.Count == 0 && (!deployment ||
            (result.SnapshotPreparationPerformed && result.SchemaLookupDiagnosticsAvailable))) return null;
        var valid = result.Diagnostics.Where(value => value is not null &&
            (value.FieldPath?.Length ?? 0) <= 512 && (value.Code?.Length ?? 0) <= 80).Take(4).ToArray();
        var diagnostics = valid.Select(value => value with
        {
            FieldPath = value.FieldPath ?? string.Empty, Code = value.Code ?? string.Empty,
            Message = Clip(value.Message, 240)
        }).ToArray();
        var notice = new ReviewOperationNotice
        {
            ReviewKey = Key(reviewId), ReviewLabel = Clip(reviewId, 96), Applied = applied, ToCatalog = toCatalog,
            SnapshotPreparationPerformed = result.SnapshotPreparationPerformed,
            SchemaLookupDiagnosticsAvailable = result.SchemaLookupDiagnosticsAvailable,
            Diagnostics = diagnostics, Truncated = valid.Length != result.Diagnostics.Count ||
                valid.Any(value => (value.Message?.Length ?? 0) > 240) || (reviewId?.Length ?? 0) > 96
        };
        var encoded = JsonSerializer.Serialize(notice);
        while (encoded.Length > MaximumEncodedLength && notice.Diagnostics.Length > 0)
        {
            notice = notice with { Diagnostics = notice.Diagnostics[..^1], Truncated = true };
            encoded = JsonSerializer.Serialize(notice);
        }
        return encoded;
    }

    /// <summary>Restores only the matching redirect target; malformed data yields an explicit unknown notice.</summary>
    public static ReviewOperationNotice Decode(string encoded, string reviewId = null, bool catalog = false)
    {
        if (string.IsNullOrEmpty(encoded)) return null;
        try
        {
            if (encoded.Length > MaximumEncodedLength) return Unknown();
            var notice = JsonSerializer.Deserialize<ReviewOperationNotice>(encoded);
            if (notice is null || notice.ReviewKey is null || notice.ReviewKey.Length != 64 ||
                notice.ReviewKey.Any(value => !char.IsAsciiHexDigit(value)) ||
                notice.Diagnostics is null || notice.Diagnostics.Length > 4 ||
                (notice.ReviewLabel?.Length ?? 0) > 96 || notice.Diagnostics.Any(value => value is null ||
                    (value.FieldPath?.Length ?? 0) > 512 || (value.Code?.Length ?? 0) > 80 || (value.Message?.Length ?? 0) > 240))
                return Unknown();
            return notice.ToCatalog == catalog && (catalog || notice.ReviewKey == Key(reviewId)) ? notice : null;
        }
        catch (JsonException) { return Unknown(); }
    }

    private static ReviewOperationNotice Unknown() => new()
    {
        ContextKnown = false,
        Diagnostics = [new("OrchestrationVersion", "ReviewDiagnosticsUnavailable",
            "Binding warnings could not be restored. Verify references before activation.", BindingDiagnosticSeverity.Warning)]
    };

    private static string Clip(string value, int maximum)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Length <= maximum ? value : value[..maximum];

    // Stable routing identity only; no secret or verification state is derived from this key.
    private static string Key(string reviewId)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reviewId ?? string.Empty)));
}
