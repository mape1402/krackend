using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Pelican.Mediator;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Handles update orchestration version command requests.
/// </summary>
public sealed class UpdateOrchestrationVersionCommandHandler : IRequestHandler<UpdateOrchestrationVersionCommand, bool>
{
    private readonly IOrchestrationVersionRepository _repository;
    private readonly IOrchestrationVersionArtifactSnapshotBuilder _snapshotBuilder;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateOrchestrationVersionCommandHandler"/> class.
    /// </summary>
    /// <param name="repository">Repository dependency.</param>
    public UpdateOrchestrationVersionCommandHandler(IOrchestrationVersionRepository repository, IOrchestrationVersionArtifactSnapshotBuilder snapshotBuilder = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _snapshotBuilder = snapshotBuilder;
    }

    /// <summary>
    /// Handles the request.
    /// </summary>
    /// <param name="request">Request to process.</param>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>True when the operation completes successfully.</returns>
    public async Task<bool> Handle(UpdateOrchestrationVersionCommand request, CancellationToken cancellationToken)
    {
        global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.OrchestrationVersion current = await _repository.GetById(PrimitiveParser.ParseId(request.Id), cancellationToken);

        if (request.UpdateTriggerPathGraph)
        {
            if (current.Status != OrchestrationVersionStatus.Draft)
                throw new InvalidOperationException("Only a draft version can have its trigger paths edited.");
            if (request.TriggerPathGraph is not null)
            {
                var builder = _snapshotBuilder ?? throw new InvalidOperationException("Graph editing requires a complete design snapshot.");
                var snapshot = await builder.BuildForGraphEditing(current, cancellationToken);
                var nodes = snapshot.StageDefinitions.Select(stage => stage.Id)
                    .Concat(snapshot.StageDefinitions.SelectMany(stage => stage.TaskDefinitions).Select(task => task.Id))
                    .Concat((snapshot.NormalizationGates ?? []).Select(gate => gate.Id));
                request.TriggerPathGraph.ValidateReferences(nodes, snapshot.TriggerBindings.Select(trigger => (trigger.Id, trigger.IsEnabled)),
                    requireEnabledTriggerEntries: false);
            }
            current.TriggerPathGraph = request.TriggerPathGraph;
        }

        current.VersionLabel = request.VersionLabel;
        current.Description = request.Description;
        current.Checksum = new Checksum(request.Checksum);
        current.Notes = request.Notes;
        if (request.UpdateInstanceDurations)
        {
            if (request.MaxInstanceDurationSeconds is < 0 || request.IdleDurationSeconds is <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Maximum lifetime must be non-negative and idle duration must be positive.");
            current.MaxInstanceDurationSeconds = request.MaxInstanceDurationSeconds;
            current.IdleDurationSeconds = request.IdleDurationSeconds;
        }
        current.UpdatedOnUtc = DateTime.UtcNow;
        current.UpdatedBy = request.UpdatedBy;

        await _repository.Update(current, cancellationToken);
        return true;
    }
}


