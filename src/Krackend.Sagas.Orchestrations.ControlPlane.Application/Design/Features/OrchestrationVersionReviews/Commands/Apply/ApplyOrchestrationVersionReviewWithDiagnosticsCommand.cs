using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Applies the same guarded lifecycle operation with an explicit diagnostic result.</summary>
public sealed record ApplyOrchestrationVersionReviewWithDiagnosticsCommand(
    ApplyOrchestrationVersionReviewCommand Command) : IRequest<OrchestrationVersionReviewResult<bool>>;
