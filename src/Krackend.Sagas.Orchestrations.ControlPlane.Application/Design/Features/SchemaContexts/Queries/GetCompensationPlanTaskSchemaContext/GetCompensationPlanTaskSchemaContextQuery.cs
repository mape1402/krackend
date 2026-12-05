namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Requests the schema context for an independently authored compensation task.</summary>
public sealed record GetCompensationPlanTaskSchemaContextQuery(
    string OrchestrationVersionId,
    string CompensationTaskDefinitionId);
