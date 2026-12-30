using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Api;

/// <summary>Uses the host's existing review service once, preserving custom scalar implementations.</summary>
internal sealed class LifecycleReviewOperations(IOrchestrationVersionReviewApplicationService service)
{
    internal async Task<OrchestrationVersionReviewResult<string>> Request(
        RequestOrchestrationVersionReviewCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = service is IOrchestrationVersionReviewDiagnosticApplicationService diagnostics
            ? await diagnostics.RequestWithDiagnostics(command, cancellationToken)
            : Unknown(await service.Request(command, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    internal async Task<OrchestrationVersionReviewResult<bool>> Apply(
        ApplyOrchestrationVersionReviewCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = service is IOrchestrationVersionReviewDiagnosticApplicationService diagnostics
            ? await diagnostics.ApplyWithDiagnostics(command, cancellationToken)
            : Unknown(await service.Apply(command, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private static OrchestrationVersionReviewResult<T> Unknown<T>(T value)
        => new(value, [new("OrchestrationVersion", "ReviewDiagnosticsUnavailable",
            "This review service does not provide preparation diagnostics. Verify external references before activating the artifact.",
            BindingDiagnosticSeverity.Warning)], false, false);
}
