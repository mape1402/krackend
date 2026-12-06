namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;

/// <summary>
/// Default parser for orchestration ButterMorph designer context keys.
/// </summary>
public sealed class OrchestrationButterMorphDesignerContextParser : IOrchestrationButterMorphDesignerContextParser
{
    private const string TaskTransformationPrefix = "orchestration-task-transform";
    private const string CompensationPlanTaskTransformationPrefix = "orchestration-compensation-task-transform";
    private const string TaskCompensationTransformationPrefix = "orchestration-task-compensation-transform";
    private const string TriggerCompensationTransformationPrefix = "orchestration-trigger-compensation-transform";
    private const string TaskExecutionConditionPrefix = "orchestration-task-execution-condition";
    private const string CompensationPlanTaskExecutionConditionPrefix = "orchestration-compensation-task-execution-condition";
    private const string CompensationPlanStageExecutionConditionPrefix = "orchestration-compensation-stage-execution-condition";
    private const string ParallelGroupExecutionConditionPrefix = "orchestration-parallel-group-execution-condition";
    private const string CompensationPlanParallelGroupExecutionConditionPrefix = "orchestration-compensation-parallel-group-execution-condition";
    private const string TaskCompensationExecutionConditionPrefix = "orchestration-task-compensation-execution-condition";
    private const string TriggerCompensationExecutionConditionPrefix = "orchestration-trigger-compensation-execution-condition";
    private const string StageExecutionConditionPrefix = "orchestration-stage-execution-condition";
    private const string TaskRequestValidationPrefix = "orchestration-task-request-validation";
    private const string TaskResponseValidationPrefix = "orchestration-task-response-validation";
    private const string TriggerInputValidationPrefix = "orchestration-trigger-input-validation";
    private const string CompensationPlanTaskRequestValidationPrefix = "orchestration-compensation-task-request-validation";
    private const string CompensationPlanTaskResponseValidationPrefix = "orchestration-compensation-task-response-validation";

    /// <inheritdoc />
    public string FormatTaskTransformation(string orchestrationVersionId, string taskDefinitionId)
    {
        return Format(TaskTransformationPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));
    }

    public string FormatCompensationPlanTaskTransformation(string orchestrationVersionId, string compensationTaskDefinitionId)
        => Format(CompensationPlanTaskTransformationPrefix, orchestrationVersionId,
            compensationTaskDefinitionId, nameof(compensationTaskDefinitionId));

    /// <inheritdoc />
    public string FormatTaskCompensationTransformation(string orchestrationVersionId, string taskDefinitionId)
    {
        return Format(TaskCompensationTransformationPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));
    }

    /// <inheritdoc />
    public string FormatTriggerCompensationTransformation(string orchestrationVersionId, string triggerBindingId)
    {
        return Format(TriggerCompensationTransformationPrefix, orchestrationVersionId, triggerBindingId, nameof(triggerBindingId));
    }

    /// <inheritdoc />
    public string FormatTaskExecutionCondition(string orchestrationVersionId, string taskDefinitionId)
    {
        return Format(TaskExecutionConditionPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));
    }

    public string FormatCompensationPlanTaskExecutionCondition(string orchestrationVersionId, string compensationTaskDefinitionId)
        => Format(CompensationPlanTaskExecutionConditionPrefix, orchestrationVersionId,
            compensationTaskDefinitionId, nameof(compensationTaskDefinitionId));

    public string FormatCompensationPlanStageExecutionCondition(string orchestrationVersionId, string compensationStageDefinitionId)
        => Format(CompensationPlanStageExecutionConditionPrefix, orchestrationVersionId,
            compensationStageDefinitionId, nameof(compensationStageDefinitionId));

    public string FormatParallelGroupExecutionCondition(string orchestrationVersionId, string parallelGroupDefinitionId)
        => Format(ParallelGroupExecutionConditionPrefix, orchestrationVersionId,
            parallelGroupDefinitionId, nameof(parallelGroupDefinitionId));

    public string FormatCompensationPlanParallelGroupExecutionCondition(string orchestrationVersionId, string compensationParallelGroupDefinitionId)
        => Format(CompensationPlanParallelGroupExecutionConditionPrefix, orchestrationVersionId,
            compensationParallelGroupDefinitionId, nameof(compensationParallelGroupDefinitionId));

    /// <inheritdoc />
    public string FormatTaskCompensationExecutionCondition(string orchestrationVersionId, string taskDefinitionId)
    {
        return Format(TaskCompensationExecutionConditionPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));
    }

    /// <inheritdoc />
    public string FormatTriggerCompensationExecutionCondition(string orchestrationVersionId, string triggerBindingId)
    {
        return Format(TriggerCompensationExecutionConditionPrefix, orchestrationVersionId, triggerBindingId, nameof(triggerBindingId));
    }

    /// <inheritdoc />
    public string FormatStageExecutionCondition(string orchestrationVersionId, string stageDefinitionId)
    {
        return Format(StageExecutionConditionPrefix, orchestrationVersionId, stageDefinitionId, nameof(stageDefinitionId));
    }

    /// <inheritdoc />
    public string FormatTaskRequestValidation(string orchestrationVersionId, string taskDefinitionId)
        => Format(TaskRequestValidationPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));

    /// <inheritdoc />
    public string FormatTaskResponseValidation(string orchestrationVersionId, string taskDefinitionId)
        => Format(TaskResponseValidationPrefix, orchestrationVersionId, taskDefinitionId, nameof(taskDefinitionId));

    public string FormatCompensationPlanTaskRequestValidation(string orchestrationVersionId, string compensationTaskDefinitionId)
        => Format(CompensationPlanTaskRequestValidationPrefix, orchestrationVersionId,
            compensationTaskDefinitionId, nameof(compensationTaskDefinitionId));

    public string FormatCompensationPlanTaskResponseValidation(string orchestrationVersionId, string compensationTaskDefinitionId)
        => Format(CompensationPlanTaskResponseValidationPrefix, orchestrationVersionId,
            compensationTaskDefinitionId, nameof(compensationTaskDefinitionId));

    /// <inheritdoc />
    public string FormatTriggerInputValidation(string orchestrationVersionId, string triggerBindingId)
        => Format(TriggerInputValidationPrefix, orchestrationVersionId, triggerBindingId, nameof(triggerBindingId));

    /// <inheritdoc />
    public bool TryParseTaskTransformation(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTaskContext(contextKey, TaskTransformationPrefix, out context);
    }

    public bool TryParseCompensationPlanTaskTransformation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, CompensationPlanTaskTransformationPrefix, out context);

    /// <inheritdoc />
    public bool TryParseTaskCompensationTransformation(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTaskContext(contextKey, TaskCompensationTransformationPrefix, out context);
    }

    /// <inheritdoc />
    public bool TryParseTriggerCompensationTransformation(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTriggerContext(contextKey, TriggerCompensationTransformationPrefix, out context);
    }

    /// <inheritdoc />
    public bool TryParseTaskExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTaskContext(contextKey, TaskExecutionConditionPrefix, out context);
    }

    public bool TryParseCompensationPlanTaskExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, CompensationPlanTaskExecutionConditionPrefix, out context);

    public bool TryParseCompensationPlanStageExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        context = null;
        if (!TryParse(contextKey, CompensationPlanStageExecutionConditionPrefix, out var versionId, out var stageId))
            return false;
        context = new OrchestrationButterMorphDesignerContext
        {
            OrchestrationVersionId = versionId,
            StageDefinitionId = stageId
        };
        return true;
    }

    public bool TryParseParallelGroupExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseParallelGroupContext(contextKey, ParallelGroupExecutionConditionPrefix, out context);

    public bool TryParseCompensationPlanParallelGroupExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseParallelGroupContext(contextKey, CompensationPlanParallelGroupExecutionConditionPrefix, out context);

    /// <inheritdoc />
    public bool TryParseTaskCompensationExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTaskContext(contextKey, TaskCompensationExecutionConditionPrefix, out context);
    }

    /// <inheritdoc />
    public bool TryParseTriggerCompensationExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        return TryParseTriggerContext(contextKey, TriggerCompensationExecutionConditionPrefix, out context);
    }

    /// <inheritdoc />
    public bool TryParseStageExecutionCondition(string contextKey, out OrchestrationButterMorphDesignerContext context)
    {
        context = null;
        if (!TryParse(contextKey, StageExecutionConditionPrefix, out var versionId, out var stageId))
        {
            return false;
        }

        context = new OrchestrationButterMorphDesignerContext
        {
            OrchestrationVersionId = versionId,
            StageDefinitionId = stageId
        };
        return true;
    }

    /// <inheritdoc />
    public bool TryParseTaskRequestValidation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, TaskRequestValidationPrefix, out context);

    /// <inheritdoc />
    public bool TryParseTaskResponseValidation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, TaskResponseValidationPrefix, out context);

    public bool TryParseCompensationPlanTaskRequestValidation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, CompensationPlanTaskRequestValidationPrefix, out context);

    public bool TryParseCompensationPlanTaskResponseValidation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTaskContext(contextKey, CompensationPlanTaskResponseValidationPrefix, out context);

    /// <inheritdoc />
    public bool TryParseTriggerInputValidation(string contextKey, out OrchestrationButterMorphDesignerContext context)
        => TryParseTriggerContext(contextKey, TriggerInputValidationPrefix, out context);

    private static bool TryParseTriggerContext(
        string contextKey,
        string prefix,
        out OrchestrationButterMorphDesignerContext context)
    {
        context = null;
        if (!TryParse(contextKey, prefix, out var versionId, out var triggerId))
        {
            return false;
        }

        context = new OrchestrationButterMorphDesignerContext
        {
            OrchestrationVersionId = versionId,
            TriggerBindingId = triggerId
        };
        return true;
    }

    private static bool TryParseTaskContext(
        string contextKey,
        string prefix,
        out OrchestrationButterMorphDesignerContext context)
    {
        context = null;
        if (!TryParse(contextKey, prefix, out var versionId, out var taskId))
        {
            return false;
        }

        context = new OrchestrationButterMorphDesignerContext
        {
            OrchestrationVersionId = versionId,
            TaskDefinitionId = taskId
        };
        return true;
    }

    private static bool TryParseParallelGroupContext(
        string contextKey,
        string prefix,
        out OrchestrationButterMorphDesignerContext context)
    {
        context = null;
        if (!TryParse(contextKey, prefix, out var versionId, out var groupId)) return false;
        context = new OrchestrationButterMorphDesignerContext
        {
            OrchestrationVersionId = versionId,
            ParallelGroupDefinitionId = groupId
        };
        return true;
    }

    private static bool TryParse(
        string contextKey,
        string prefix,
        out string orchestrationVersionId,
        out string elementId)
    {
        orchestrationVersionId = string.Empty;
        elementId = string.Empty;

        if (string.IsNullOrWhiteSpace(contextKey))
        {
            return false;
        }

        var parts = contextKey.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if ((parts.Length != 3 && parts.Length != 4) || !string.Equals(parts[0], prefix, StringComparison.Ordinal) ||
            (parts.Length == 4 && (parts[3].Length != 64 || !parts[3].All(Uri.IsHexDigit))))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(parts[1]) || string.IsNullOrWhiteSpace(parts[2]))
        {
            return false;
        }

        orchestrationVersionId = parts[1];
        elementId = parts[2];
        return true;
    }

    private static string Format(
        string prefix,
        string orchestrationVersionId,
        string elementId,
        string elementParameterName)
    {
        if (string.IsNullOrWhiteSpace(orchestrationVersionId))
        {
            throw new ArgumentException("Orchestration version id is required.", nameof(orchestrationVersionId));
        }

        if (string.IsNullOrWhiteSpace(elementId))
        {
            throw new ArgumentException("Element id is required.", elementParameterName);
        }

        return $"{prefix}:{orchestrationVersionId.Trim()}:{elementId.Trim()}";
    }
}
