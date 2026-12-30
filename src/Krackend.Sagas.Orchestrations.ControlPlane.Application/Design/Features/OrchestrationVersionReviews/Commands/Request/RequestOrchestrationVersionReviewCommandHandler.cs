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
public sealed class RequestOrchestrationVersionReviewCommandHandler : IRequestHandler<RequestOrchestrationVersionReviewCommand, string>,
    IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>
{
    private readonly IOrchestrationVersionRepository _versionRepository;
    private readonly IOrchestrationVersionReviewRepository _reviewRepository;
    private readonly IOrchestrationVersionTransitionPolicy _transitionPolicy;
    private readonly IOrchestrationVersionArtifactSnapshotBuilder _snapshotBuilder;
    private readonly IOrchestrationArtifactDslValidationService _dslValidationService;
    private readonly IOrchestrationCallPolicy _callPolicy;
    private readonly IControlPlaneUnitOfWork _unitOfWork;

    /// <summary>Initializes a new instance.</summary>
    public RequestOrchestrationVersionReviewCommandHandler(
        IOrchestrationVersionRepository versionRepository,
        IOrchestrationVersionReviewRepository reviewRepository,
        IOrchestrationVersionTransitionPolicy transitionPolicy,
        IOrchestrationVersionArtifactSnapshotBuilder snapshotBuilder,
        IOrchestrationArtifactDslValidationService dslValidationService,
        IControlPlaneUnitOfWork unitOfWork,
        IOrchestrationCallPolicy callPolicy = null)
    {
        _callPolicy = callPolicy;
        _versionRepository = versionRepository ?? throw new ArgumentNullException(nameof(versionRepository));
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
        _transitionPolicy = transitionPolicy ?? throw new ArgumentNullException(nameof(transitionPolicy));
        _snapshotBuilder = snapshotBuilder ?? throw new ArgumentNullException(nameof(snapshotBuilder));
        _dslValidationService = dslValidationService ?? throw new ArgumentNullException(nameof(dslValidationService));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<string> Handle(RequestOrchestrationVersionReviewCommand request, CancellationToken cancellationToken)
        => (await Execute(request, false, cancellationToken)).Value;

    /// <inheritdoc />
    Task<OrchestrationVersionReviewResult<string>>
        IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>.Handle(
        RequestOrchestrationVersionReviewWithDiagnosticsCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Command);
        return Execute(request.Command, true, cancellationToken);
    }

    private async Task<OrchestrationVersionReviewResult<string>> Execute(
        RequestOrchestrationVersionReviewCommand request, bool includeDiagnostics, CancellationToken cancellationToken)
    {
        OrchestrationReviewSnapshotPreparation preparation = null;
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
            var snapshot = includeDiagnostics
                ? (preparation = await OrchestrationReviewSnapshotPreparation.Prepare(_snapshotBuilder, version, cancellationToken)).Snapshot
                : await _snapshotBuilder.Build(version, cancellationToken);
            ValidateTriggerPaths(snapshot);
            await OrchestrationCallReview.ValidateAsync(snapshot, request.RequestedBy, _versionRepository, _snapshotBuilder, _callPolicy, cancellationToken);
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

        return new(review.Id.ToString(), preparation?.Diagnostics ?? [],
            preparation?.SnapshotPreparationPerformed ?? false,
            preparation?.SchemaLookupDiagnosticsAvailable ?? false);
    }

    private static void ValidateTriggerPaths(OrchestrationVersion snapshot)
    {
        var graph = snapshot.TriggerPathGraph;
        if (graph is null) return; // Existing linear orchestrations remain unchanged.
        if (snapshot.CompensationPlan is not null)
            throw new ArgumentException("A graph requires path-based compensation instead of a linear compensation plan.");
        var commands = graph.CallableEntries ?? [];
        if (commands.Any(e => e is null || e.Id == default || e.Result is null || e.AllowedCallerDefinitions is not { Count: > 0 } ||
            e.AllowedCallerDefinitions.Contains(default) || snapshot.TriggerBindings.Any(t => t.Id == e.Id)) ||
            commands.Select(e => e.Id).Distinct().Count() != commands.Count)
            throw new ArgumentException("Callable entries require unique command identities and authorized callers.");
        graph = graph.WithCommandPaths();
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
        graph.ValidateReferences(definitions, snapshot.TriggerBindings.Select(trigger => (trigger.Id, trigger.IsEnabled))
            .Concat(commands.Select(e => (e.Id, true))));
        var enabled = snapshot.TriggerBindings.Where(trigger => trigger.IsEnabled).Select(trigger => trigger.Id).ToHashSet();
        enabled.UnionWith(commands.Select(e => e.Id));
        var paths = graph.ToGraph();
        var reachable = graph.Entries.Where(entry => enabled.Contains(entry.Trigger))
            .SelectMany(entry => paths.ReachableFrom(entry.Trigger)).ToHashSet();
        var unreachable = graph.Nodes.Where(node => !reachable.Contains(node)).ToArray();
        if (unreachable.Length != 0)
            throw new ArgumentException($"Trigger path nodes are unreachable from enabled triggers: {string.Join(", ", unreachable.Select(id => id.ToString()))}.");
        var stages = snapshot.StageDefinitions.Select(stage => stage.Id).ToArray();
        var owners = snapshot.StageDefinitions.SelectMany(stage => stage.TaskDefinitions.Select(task => (task.Id, stage.Id))).ToArray();
        var gateIds = gates.Select(gate => gate.Id).Concat(switches.Select(gate => gate.Id)).ToArray();
        var plans = graph.Entries.Where(entry => enabled.Contains(entry.Trigger))
            .Select(entry => TriggerEventGraph.Expand(graph, entry.Trigger, stages, owners, gateIds).Freeze()).ToArray();
        graph.ValidateAuthoredLeaves();
        var runtimeStages = snapshot.StageDefinitions.Select(OrchestrationArtifactPayloadFactory.MapStage).ToArray();
        foreach (var plan in plans) TriggerGraphExecutionSupport.Validate(plan, runtimeStages, graph.Calls);
        var selectedTasks = new Dictionary<Id, MessagingTaskConfigurationArtifact>();
        foreach (var stage in snapshot.StageDefinitions)
        {
            if (!stage.IsEnabled && plans.Any(plan => plan.Ports.Any(port => port.Element == stage.Id)))
                throw new ArgumentException($"Graph stage {stage.Id} is disabled.");
            foreach (var task in stage.TaskDefinitions.Where(task => reachable.Contains(task.Id)))
            {
                if (!task.IsEnabled || task.Configuration is null ||
                    OrchestrationArtifactPayloadFactory.MapTaskConfiguration(task.Configuration) is not MessagingTaskConfigurationArtifact messaging)
                    throw new ArgumentException($"Task {task.Id} requires an enabled task and explicit request/response bindings.");
                selectedTasks.Add(task.Id, messaging);
            }
        }
        foreach (var plan in plans)
        {
            var command = commands.SingleOrDefault(e => e.Id == plan.Trigger);
            if (command is not null)
            {
                TriggerPayloadContracts.Validate(graph, plan, command.Request, selectedTasks, gates, switches, command.Result);
                continue;
            }
            var trigger = snapshot.TriggerBindings.Single(t => t.Id == plan.Trigger);
            if (trigger.TriggerChannel is null ||
                OrchestrationArtifactPayloadFactory.MapTriggerChannel(trigger.TriggerChannel) is not EventTriggerChannelArtifact channel)
                throw new InvalidOperationException($"Trigger {trigger.Id} requires a channel for payload compatibility validation.");
            TriggerPayloadContracts.Validate(graph, plan, channel.SchemaBinding, selectedTasks, gates, switches);
        }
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
