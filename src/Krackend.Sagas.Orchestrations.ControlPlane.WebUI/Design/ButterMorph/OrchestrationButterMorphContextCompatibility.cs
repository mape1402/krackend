namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;

/// <summary>Normalizes current and legacy ButterMorph orchestration context keys.</summary>
public static class OrchestrationButterMorphContextCompatibility
{
    // Supports pages already open with the previous context-versioning script.
    /// <summary>Returns the stable three-segment key when the context is recognized.</summary>
    public static string Resolve(string context, IOrchestrationButterMorphDesignerContextParser parser)
    {
        if (!parser.TryParseTaskTransformation(context, out _) &&
            !parser.TryParseTaskExecutionCondition(context, out _) &&
            !parser.TryParseTaskCompensationTransformation(context, out _) &&
            !parser.TryParseTaskCompensationExecutionCondition(context, out _) &&
            !parser.TryParseTriggerCompensationTransformation(context, out _) &&
            !parser.TryParseTriggerCompensationExecutionCondition(context, out _) &&
            !parser.TryParseStageExecutionCondition(context, out _) &&
            !parser.TryParseParallelGroupExecutionCondition(context, out _) &&
            !parser.TryParseCompensationPlanParallelGroupExecutionCondition(context, out _) &&
            !parser.TryParseTaskRequestValidation(context, out _) &&
            !parser.TryParseTaskResponseValidation(context, out _) &&
            !parser.TryParseTriggerInputValidation(context, out _))
            return null;

        return string.Join(':', context.Split(':').Take(3));
    }
}
