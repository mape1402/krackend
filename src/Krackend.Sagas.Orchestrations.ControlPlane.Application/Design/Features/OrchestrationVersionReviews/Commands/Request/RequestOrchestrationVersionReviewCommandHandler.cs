namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Pelican.Mediator;

/// <summary>
/// Creates a review request and freezes the version in its corresponding pending state.
/// </summary>
public sealed class RequestOrchestrationVersionReviewCommandHandler : IRequestHandler<RequestOrchestrationVersionReviewCommand, string>
{
    private readonly IOrchestrationVersionRepository _versionRepository;
    private readonly IOrchestrationVersionReviewRepository _reviewRepository;
    private readonly IOrchestrationVersionTransitionPolicy _transitionPolicy;
    private readonly IOrchestrationVersionArtifactSnapshotBuilder _snapshotBuilder;
    private readonly IOrchestrationArtifactDslValidationService _dslValidationService;
    private readonly IControlPlaneUnitOfWork _unitOfWork;

    /// <summary>Initializes a new instance.</summary>
    public RequestOrchestrationVersionReviewCommandHandler(
        IOrchestrationVersionRepository versionRepository,
        IOrchestrationVersionReviewRepository reviewRepository,
        IOrchestrationVersionTransitionPolicy transitionPolicy,
        IOrchestrationVersionArtifactSnapshotBuilder snapshotBuilder,
        IOrchestrationArtifactDslValidationService dslValidationService,
        IControlPlaneUnitOfWork unitOfWork)
    {
        _versionRepository = versionRepository ?? throw new ArgumentNullException(nameof(versionRepository));
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
        _transitionPolicy = transitionPolicy ?? throw new ArgumentNullException(nameof(transitionPolicy));
        _snapshotBuilder = snapshotBuilder ?? throw new ArgumentNullException(nameof(snapshotBuilder));
        _dslValidationService = dslValidationService ?? throw new ArgumentNullException(nameof(dslValidationService));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<string> Handle(RequestOrchestrationVersionReviewCommand request, CancellationToken cancellationToken)
    {
        var version = await _versionRepository.GetById(PrimitiveParser.ParseId(request.OrchestrationVersionId), cancellationToken);
        var existing = await _reviewRepository.GetPendingForVersion(version.Id, cancellationToken);
        if (existing is not null)
        {
            throw new InvalidOperationException($"Orchestration version '{version.Id}' already has a review awaiting application.");
        }

        var transition = ResolveTransition(request.Operation);
        if (version.Status != transition.From)
        {
            throw new InvalidOperationException($"Cannot request '{request.Operation}' while the version is '{version.Status}'.");
        }

        _transitionPolicy.EnsureCanTransition(version.Status, transition.Pending);
        if (request.Operation == OrchestrationVersionReviewOperation.Deploy)
        {
            var snapshot = await _snapshotBuilder.Build(version, cancellationToken);
            ValidateTriggerPaths(snapshot);
            _dslValidationService.Validate(snapshot);
        }

        var review = new OrchestrationVersionReview
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Operation = request.Operation,
            FromStatus = transition.From,
            PendingStatus = transition.Pending,
            TargetStatus = transition.Target,
            ExpectedChecksum = version.Checksum.Value,
            RequestedBy = request.RequestedBy,
            RequestedOnUtc = DateTime.UtcNow,
        };

        await _unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            version.Status = transition.Pending;
            version.UpdatedOnUtc = DateTime.UtcNow;
            version.UpdatedBy = request.RequestedBy;
            await _versionRepository.Update(version, token);
            await _reviewRepository.Create(review, token);
        }, cancellationToken);

        return review.Id.ToString();
    }

    private static void ValidateTriggerPaths(OrchestrationVersion snapshot)
    {
        var graph = snapshot.TriggerPathGraph;
        if (graph is null) return; // Existing linear orchestrations remain unchanged.
        var gates = snapshot.NormalizationGates ?? [];
        foreach (var gate in gates)
            (gate ?? throw new ArgumentException("Normalization gate definitions cannot be null.")).Validate();
        var switches = snapshot.SwitchGates ?? [];
        foreach (var gate in switches)
        {
            (gate ?? throw new ArgumentException("Switch gate definitions cannot be null.")).ValidateConnections(graph);
        }
        var definitions = snapshot.StageDefinitions.Select(stage => stage.Id)
            .Concat(snapshot.StageDefinitions.SelectMany(stage => stage.TaskDefinitions).Select(task => task.Id))
            .Concat(gates.Select(gate => gate.Id)).Concat(switches.Select(gate => gate.Id));
        graph.ValidateReferences(definitions, snapshot.TriggerBindings.Select(trigger => (trigger.Id, trigger.IsEnabled)));
        var enabled = snapshot.TriggerBindings.Where(trigger => trigger.IsEnabled).Select(trigger => trigger.Id).ToHashSet();
        var paths = graph.ToGraph();
        var reachable = graph.Entries.Where(entry => enabled.Contains(entry.Trigger))
            .SelectMany(entry => paths.ReachableFrom(entry.Trigger)).ToHashSet();
        var unreachable = graph.Nodes.Where(node => !reachable.Contains(node)).ToArray();
        if (unreachable.Length != 0)
            throw new ArgumentException($"Trigger path nodes are unreachable from enabled triggers: {string.Join(", ", unreachable.Select(id => id.ToString()))}.");
        if (switches.Count == 0)
        {
            var stages = snapshot.StageDefinitions.Select(stage => stage.Id).ToArray();
            var owners = snapshot.StageDefinitions.SelectMany(stage => stage.TaskDefinitions.Select(task => (task.Id, stage.Id))).ToArray();
            foreach (var entry in graph.Entries.Where(entry => enabled.Contains(entry.Trigger)))
                _ = TriggerEventGraph.Expand(graph, entry.Trigger, stages, owners, gates.Select(gate => gate.Id));
        }
        // The authored graph is acyclic, so every alternative must eventually reach a declared leaf.
        graph.ValidateAuthoredLeaves();
        throw new InvalidOperationException("Trigger path Review is unavailable until payload compatibility validation is implemented.");
    }

    internal static (OrchestrationVersionStatus From, OrchestrationVersionStatus Pending, OrchestrationVersionStatus Target) ResolveTransition(
        OrchestrationVersionReviewOperation operation)
        => operation switch
        {
            OrchestrationVersionReviewOperation.Deploy => (
                OrchestrationVersionStatus.Draft,
                OrchestrationVersionStatus.PendingDeployment,
                OrchestrationVersionStatus.Deployed),
            OrchestrationVersionReviewOperation.Deprecate => (
                OrchestrationVersionStatus.Deployed,
                OrchestrationVersionStatus.PendingDeprecation,
                OrchestrationVersionStatus.Deprecated),
            OrchestrationVersionReviewOperation.Archive => (
                OrchestrationVersionStatus.Deprecated,
                OrchestrationVersionStatus.PendingArchive,
                OrchestrationVersionStatus.Archived),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported orchestration version review operation."),
        };
}
