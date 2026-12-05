namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Requests the schema sources available to one explicit compensation stage.
/// </summary>
public sealed record GetCompensationPlanStageSchemaContextQuery(
    string OrchestrationVersionId,
    string CompensationStageDefinitionId);
