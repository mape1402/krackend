namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Branching;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Conditions;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Payloads;

/// <summary>Evaluates all switch conditions and requires exactly one matching option.</summary>
internal sealed class SwitchGateEvaluator(IOrchestrationConditionEvaluator conditionEvaluator)
{
    private readonly IOrchestrationConditionEvaluator _conditionEvaluator = conditionEvaluator ?? throw new ArgumentNullException(nameof(conditionEvaluator));
    public async Task<SwitchGateEvaluationResult> EvaluateAsync(SwitchGateArtifact gate, OrchestrationPayloadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(context);
        gate.Validate();
        SwitchOptionArtifact selected = null;
        foreach (var option in gate.Options)
        {
            var result = await _conditionEvaluator.EvaluateAsync(new OrchestrationConditionEvaluationRequest
            { Condition = option.Condition, PayloadContext = context, ElementKey = option.Key, Phase = "Switch" }, cancellationToken);
            if (!result.Succeeded)
                return new SwitchGateEvaluationResult(null, string.IsNullOrWhiteSpace(result.ErrorCode) ? "SwitchConditionFailed" : result.ErrorCode,
                    result.ErrorMessage);
            if (!result.ShouldExecute) continue;
            if (selected is not null)
                return new SwitchGateEvaluationResult(null, "SwitchMultipleMatches", $"Switch '{gate.Key}' matched multiple options.");
            selected = option;
        }
        return selected is null
            ? new SwitchGateEvaluationResult(null, "SwitchNoMatch", $"Switch '{gate.Key}' matched no option.")
            : new SwitchGateEvaluationResult(selected, null, null);
    }
}

/// <summary>The selected option or an evaluation failure, without applying a decision.</summary>
internal sealed record SwitchGateEvaluationResult(SwitchOptionArtifact SelectedOption, string ErrorCode, string ErrorMessage);
