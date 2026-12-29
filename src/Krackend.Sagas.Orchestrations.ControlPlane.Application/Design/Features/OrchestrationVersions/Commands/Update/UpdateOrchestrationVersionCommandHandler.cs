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

        if (request.InventoryEdit is not null)
        {
            if (current.Status != OrchestrationVersionStatus.Draft || request.UpdateTriggerPathGraph || request.UpdateNormalizationGates)
                throw new InvalidOperationException("Inventory edits require a separate draft change.");
            request.InventoryEdit.Apply(current);
        }

        if (request.UpdateTriggerPathGraph || request.UpdateNormalizationGates)
        {
            if (current.Status != OrchestrationVersionStatus.Draft)
                throw new InvalidOperationException("Only a draft version can have its trigger paths or normalization gates edited.");
            var gates = request.UpdateNormalizationGates ? request.NormalizationGates : current.NormalizationGates;
            if (request.UpdateNormalizationGates && gates is not null)
            {
                if (gates.Any(gate => gate is null))
                    throw new ArgumentException("A normalization gate cannot be null.");
                foreach (var gate in gates) gate.Validate();
                if (gates.Select(gate => gate.Id).Distinct().Count() != gates.Count ||
                    gates.Select(gate => gate.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != gates.Count)
                    throw new ArgumentException("Normalization gate IDs and keys must be unique.");
            }
            var graph = request.UpdateTriggerPathGraph ? request.TriggerPathGraph : current.TriggerPathGraph;
            if (graph is not null)
            {
                var builder = _snapshotBuilder ?? throw new InvalidOperationException("Graph editing requires a complete design snapshot.");
                var snapshot = await builder.BuildForGraphEditing(current, cancellationToken);
                var nodes = snapshot.StageDefinitions.Select(stage => stage.Id)
                    .Concat(snapshot.StageDefinitions.SelectMany(stage => stage.TaskDefinitions).Select(task => task.Id))
                    .Concat((gates ?? []).Select(gate => gate.Id))
                    .Concat((snapshot.SwitchGates ?? []).Select(gate => gate.Id));
                graph.ValidateReferences(nodes, snapshot.TriggerBindings.Select(trigger => (trigger.Id, trigger.IsEnabled)),
                    requireEnabledTriggerEntries: false);
            }
            if (request.UpdateTriggerPathGraph) current.TriggerPathGraph = graph;
            if (request.UpdateNormalizationGates) current.NormalizationGates = gates;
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


