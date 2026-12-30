namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Control;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Control.Decisions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Transformations;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;

internal partial class DecisionControl
{
    private readonly Conditions.IOrchestrationConditionEvaluator _switchConditions;
    private readonly IOrchestrationSchemaSnapshotValidator _graphValidator;
    private readonly IOrchestrationNormalizationGateExecutor _gateExecutor;

    private async Task<IReadOnlyCollection<IDecision>> DecideGraphAsync(DecisionRequest request,
        ResolvedOrchestrationArtifact resolved, OrchestrationDecisionState state, CancellationToken cancellationToken)
    {
        try
        {
            return await AdvanceGraphAsync(request, resolved, state, cancellationToken);
        }
        catch (InvalidJoinPayloadException error)
        {
            var instance = state.Instance;
            instance.ErrorSummary = error.Message;
            instance.FailedOnUtc = DateTime.UtcNow;
            instance.Status = OrchestrationInstanceStatus.Compensating;
            await _instanceRepository.Update(instance, cancellationToken);
            return [new CompensateInstanceDecision(instance.Id, request.ArtifactId,
                _payloadState.GetDispatchPayload(instance, request.Payload)?.ToJsonString())];
        }
    }

    private async Task<IReadOnlyCollection<IDecision>> AdvanceGraphAsync(DecisionRequest request,
        ResolvedOrchestrationArtifact resolved, OrchestrationDecisionState state, CancellationToken cancellationToken)
    {
        var instance = state.Instance;
        if (instance.Status == OrchestrationInstanceStatus.Failed) return [];
        if (instance.RuntimeOrchestrationArtifactId != resolved.RuntimeArtifact.Id ||
            instance.OrchestrationVersion != resolved.RuntimeArtifact.Version.ToString())
            throw new InvalidOperationException("Graph instance resolved to another artifact version.");
        var artifact = resolved.Artifact;
        var journal = TriggerEventJournalState.Read(instance) ?? throw new InvalidOperationException("Missing graph journal.");
        var frozen = journal.Freeze().Plan;
        var plan = TriggerSwitchPath.Restore(artifact, instance, journal.Freeze());
        var metadata = artifact.MetadataDescriptors ?? [];
        StageExecution Execution(StageArtifact stage) => state.StageExecutions.Single(x => x.StageKey == stage.Key);
        CompensateInstanceDecision Compensate() => new(instance.Id, request.ArtifactId,
            _payloadState.GetDispatchPayload(instance, request.Payload)?.ToJsonString());

        // Completion ports for tasks are observations. Only callbacks may satisfy them.
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ready = journal.Ready().OrderBy(p => p.Kind).ThenBy(p => p.Element).ToArray();
            if (ready.Length == 0)
            {
                if (journal.Freeze().Events.Count != frozen.Ports.Count)
                    throw new InvalidOperationException("Unsettled graph has no ready ports.");
                if (plan.HasFailure) return [Compensate()];
                return [new CompleteInstanceDecision(instance.Id) { Instance = instance, State = state }];
            }

            foreach (var port in ready.Where(p => p.Kind == TriggerEventPortKind.TaskCompleted))
            {
                var (stage, task) = plan.Tasks[port.Element];
                var scope = Execution(stage);
                if (!state.TryGetTasks(scope.Id, out var rows))
                {
                    var loaded = await _taskRepository.GetByInstanceId(instance.Id, cancellationToken);
                    state.SetTasks(scope.Id, loaded.Where(t => t.StageExecutionId == scope.Id).ToArray());
                    state.TryGetTasks(scope.Id, out rows);
                }
                var row = rows.Single(t => t.TaskKey == task.Key);
                if (row.Status == TaskExecutionStatus.Completed)
                    throw new InvalidOperationException("Completed task lacks a matching graph receipt.");
                if (row.Status is not (TaskExecutionStatus.Failed or TaskExecutionStatus.TimedOut)) continue;
                if (await ShouldRetryAsync(row, task, request, cancellationToken))
                    return [new RetryDecision(instance.Id, scope.Id, row.Id, stage.Key, task,
                        TriggerPortState.Payload(instance, task.Id, true)?.ToJsonString())
                    {
                        MetadataDescriptors = metadata, StageExecutionPolicy = stage.ExecutionPolicy,
                        OrchestrationExecutionPolicy = artifact.ExecutionPolicy
                    }];
                if (task.OnErrorPolicy == OnErrorPolicy.StopAndCompensate) return [Compensate()];
                if (row.Status == TaskExecutionStatus.TimedOut)
                    return [new EnterIdleInstanceDecision(instance.Id, scope.Id, row.Id, ResolveDeadLetterReason(instance, row))];
                return [new DeadLetterInstanceDecision(instance.Id, scope.Id, row.Id, ResolveDeadLetterReason(instance, row))];
            }

            var decisions = new List<IDecision>();
            foreach (var port in ready.Where(p => p.Kind is TriggerEventPortKind.StageEntered or TriggerEventPortKind.StageCompleted))
            {
                var stage = plan.Stages[port.Element];
                if (port.Kind == TriggerEventPortKind.StageEntered)
                {
                    if (state.StageExecutions.Any(x => x.StageKey == stage.Key))
                        throw new InvalidOperationException("A graph stage cannot reopen.");
                    var input = await plan.InputAsync(instance, stage.Id, _graphValidator, cancellationToken);
                    decisions.Add(new StartStageDecision(instance.Id, stage, input.Payload?.ToJsonString())
                    {
                        GraphSource = input.Source, Instance = instance, State = state, MetadataDescriptors = metadata
                    });
                }
                else
                {
                    var scope = Execution(stage);
                    decisions.Add(new CompleteStageDecision(instance.Id, scope.Id, stage, artifact.StageDefinitions)
                    {
                        StageExecution = scope, Instance = instance, State = state, MetadataDescriptors = metadata
                    });
                }
            }
            if (decisions.Count > 0) return decisions;

            var gatePort = ready.FirstOrDefault(p => p.Kind is TriggerEventPortKind.GateStarted or TriggerEventPortKind.GateCompleted);
            if (gatePort != default)
            {
                if (gatePort.Kind == TriggerEventPortKind.GateStarted)
                {
                    var input = await plan.InputAsync(instance, gatePort.Element, _graphValidator, cancellationToken);
                    TriggerPortState.Start(instance, gatePort, input.Payload?.ToJsonString(), input.Source);
                }
                else if (plan.Switches.TryGetValue(gatePort.Element, out var branch))
                {
                    if (_switchConditions is null || _graphValidator is null)
                        throw new InvalidOperationException("Missing switch evaluator or contract validator.");
                    var payload = TriggerPortState.Payload(instance, branch.Id, true);
                    var context = new Payloads.DefaultOrchestrationPayloadContextFactory()
                        .Create(instance, string.Empty, branch.Key, metadata);
                    context.ContextPayload["input"] = payload?.DeepClone();
                    var choice = await new Branching.SwitchGateEvaluator(_switchConditions)
                        .EvaluateAsync(branch, context, cancellationToken);
                    if (choice.SelectedOption is null ||
                        !(await _graphValidator.ValidateAsync(choice.SelectedOption.PayloadSchema, payload,
                            "Switch", cancellationToken)).Succeeded)
                    {
                        instance.ErrorSummary = choice.ErrorCode ?? "SwitchInvalidPayload";
                        instance.FailedOnUtc = DateTime.UtcNow;
                        instance.Status = OrchestrationInstanceStatus.Compensating;
                        await _instanceRepository.Update(instance, cancellationToken);
                        return [Compensate()];
                    }
                    TriggerSwitchPath.Commit(artifact, instance, plan, branch, choice.SelectedOption);
                }
                else
                {
                    if (_gateExecutor is null) throw new InvalidOperationException("Missing normalization executor.");
                    var gate = plan.Gates[gatePort.Element];
                    var result = await _gateExecutor.ExecuteAsync(new NormalizationGateExecutionRequest
                    {
                        Gate = gate, IncomingContract = plan.Incoming(gate.Id),
                        InputPayload = TriggerPortState.Payload(instance, gate.Id, true)
                    }, cancellationToken);
                    if (!result.Succeeded || result.OutputContract != gate.CanonicalOutput.Snapshot ||
                        result.InputKey != gate.SelectInput(plan.Incoming(gate.Id)).Key)
                    {
                        instance.ErrorSummary = result.ErrorCode ?? "NormalizationFailed";
                        instance.FailedOnUtc = DateTime.UtcNow;
                        instance.Status = OrchestrationInstanceStatus.Compensating;
                        await _instanceRepository.Update(instance, cancellationToken);
                        return [Compensate()];
                    }
                    TriggerEventJournalState.CompleteGate(instance, $"GateCompleted:{gate.Id}", gate.Id, result);
                }
                await _instanceRepository.Update(instance, cancellationToken);
                journal = TriggerEventJournalState.Read(instance);
                frozen = journal.Freeze().Plan;
                plan = TriggerSwitchPath.Restore(artifact, instance, journal.Freeze());
                continue;
            }

            foreach (var port in ready.Where(p => p.Kind == TriggerEventPortKind.TaskStarted))
            {
                var (stage, task) = plan.Tasks[port.Element];
                var scope = Execution(stage);
                if (scope.Status != StageExecutionStatus.Running)
                    throw new InvalidOperationException("Task requires an active scope.");
                var input = await plan.InputAsync(instance, task.Id, _graphValidator, cancellationToken);
                decisions.Add(new DispatchTaskDecision(instance.Id, scope.Id, stage.Key, task, input.Payload?.ToJsonString())
                {
                    GraphSource = input.Source, Instance = instance, State = state, MetadataDescriptors = metadata,
                    OrchestrationExecutionPolicy = artifact.ExecutionPolicy, StageExecutionPolicy = stage.ExecutionPolicy
                });
            }
            return decisions;
        }
    }
}
