using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Requests the same guarded lifecycle operation with an explicit diagnostic result.</summary>
public sealed record RequestOrchestrationVersionReviewWithDiagnosticsCommand(
    RequestOrchestrationVersionReviewCommand Command) : IRequest<OrchestrationVersionReviewResult<string>>;
