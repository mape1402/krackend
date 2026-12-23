namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Adds explicit preparation diagnostics without replacing the existing scalar lifecycle service.</summary>
public interface IOrchestrationVersionReviewDiagnosticApplicationService : IOrchestrationVersionReviewApplicationService
{
    /// <summary>Requests a review once and returns its identifier and current preparation diagnostics.</summary>
    Task<OrchestrationVersionReviewResult<string>> RequestWithDiagnostics(
        RequestOrchestrationVersionReviewCommand command, CancellationToken cancellationToken = default);
    /// <summary>Applies a currently approved review once, preparing current deployment data before returning diagnostics.</summary>
    Task<OrchestrationVersionReviewResult<bool>> ApplyWithDiagnostics(
        ApplyOrchestrationVersionReviewCommand command, CancellationToken cancellationToken = default);
}
