using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Updates only the position of one stage.</summary>
public sealed record ReorderStageDefinitionCommand(string Id, int Order) : IRequest<bool>;
