using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Updates only the position and execution lane of one task.</summary>
public sealed record ReorderTaskDefinitionCommand(
    string Id,
    int Order,
    TaskExecutionMode ExecutionMode,
    string ParallelGroupId) : IRequest<bool>;
