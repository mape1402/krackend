namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;

/// <summary>
/// Validates ButterMorph DSL stored in orchestration versions before artifact publication.
/// </summary>
public sealed class OrchestrationArtifactDslValidationService : IOrchestrationArtifactDslValidationService
{
    private readonly IDslParser _dslParser;
    private readonly ITransformationSemanticAnalyzer _semanticAnalyzer;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationArtifactDslValidationService"/> class.
    /// </summary>
    /// <param name="dslParser">ButterMorph DSL parser.</param>
    /// <param name="semanticAnalyzer">ButterMorph semantic analyzer.</param>
    public OrchestrationArtifactDslValidationService(
        IDslParser dslParser,
        ITransformationSemanticAnalyzer semanticAnalyzer)
    {
        ArgumentNullException.ThrowIfNull(dslParser);
        ArgumentNullException.ThrowIfNull(semanticAnalyzer);
        _dslParser = dslParser;
        _semanticAnalyzer = semanticAnalyzer;
    }

    /// <inheritdoc />
    public void Validate(OrchestrationVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (version.TriggerPathGraph is not null)
        {
            foreach (var gate in version.NormalizationGates ?? [])
                foreach (var input in gate.Inputs)
                {
                    var path = $"gate:{gate.Key}:input:{input.Key}:mapping";
                    if (input.Mapping?.Engine != EngineType.DSL || !input.Mapping.IsEnabled ||
                        input.Mapping.Configuration is not DslTransformationConfigurationArtifact mapping ||
                        string.IsNullOrWhiteSpace(mapping.Dsl))
                        throw new OrchestrationArtifactDslValidationException(path, "Missing enabled ButterMorph mapping.");
                    Analyze(mapping.Dsl, path);
                }
            foreach (var branch in version.SwitchGates ?? [])
                foreach (var option in branch.Options)
                {
                    var path = $"switch:{branch.Key}:option:{option.Key}:condition";
                    if (option.Condition?.Engine != EngineType.DSL || !option.Condition.IsEnabled ||
                        option.Condition.Configuration is not DslConditionConfigurationArtifact condition)
                        throw new OrchestrationArtifactDslValidationException(path, "Missing enabled ButterMorph condition.");
                    ValidateCondition(new ExecutionCondition
                    {
                        Engine = EngineType.DSL, Configuration = new DslConditionConfiguration { Expression = condition.Expression }
                    }, path);
                }
        }

        foreach (var trigger in version.TriggerBindings.Where(x => x.IsEnabled))
        {
            ValidateTrigger(trigger);
        }

        foreach (var stage in version.StageDefinitions.OrderBy(x => x.Order))
        {
            if (stage.HasExecutionCondition)
            {
                ValidateCondition(
                    stage.ExecutionCondition,
                    $"stage:{stage.Key}:condition");
            }

            foreach (var task in stage.TaskDefinitions.Where(x => x.IsEnabled).OrderBy(x => x.Order))
            {
                ValidateTask(stage, task);
            }

            foreach (var branchRule in stage.BranchRules)
            {
                ValidateCondition(
                    branchRule.Condition,
                    $"stage:{stage.Key}:branch:{branchRule.Id}:condition");
            }
        }
    }

    private void ValidateTrigger(TriggerBinding trigger)
    {
        if (trigger.TriggerChannel is EventTriggerChannel eventChannel &&
            (eventChannel.HasValidation || eventChannel.HasSchemaValidation))
        {
            ValidateValidation(
                eventChannel.Validation,
                $"trigger:{trigger.Key}:event-validation");
        }
    }

    private void ValidateTask(StageDefinition stage, TaskDefinition task)
    {
        if (task.HasTransformation)
        {
            ValidateTransformation(
                task.Transformation,
                $"stage:{stage.Key}:task:{task.Key}:transformation");
        }

        if (task.HasExecutionCondition)
        {
            ValidateCondition(
                task.ExecutionCondition,
                $"stage:{stage.Key}:task:{task.Key}:condition");
        }

        if (task.Configuration is MessagingTaskConfiguration messaging)
        {
            if (messaging.HasRequestValidation || messaging.HasSchemaValidation)
            {
                ValidateValidation(
                    messaging.RequestValidation,
                    $"stage:{stage.Key}:task:{task.Key}:request-validation");
            }

            if (messaging.HasResponseValidation || messaging.ResponseSchemaBinding?.IsValidationEnabled == true)
            {
                ValidateValidation(
                    messaging.ResponseValidation,
                    $"stage:{stage.Key}:task:{task.Key}:response-validation");
            }
        }

        ValidateCompensation(stage, task);
    }

    private void ValidateCompensation(StageDefinition stage, TaskDefinition task)
    {
        var compensation = task.CompensationDefinition;
        if (compensation is null)
        {
            return;
        }

        if (compensation.HasTransformation)
        {
            ValidateTransformation(
                compensation.Transformation,
                $"stage:{stage.Key}:task:{task.Key}:compensation-transformation");
        }

        if (compensation.HasExecutionCondition)
        {
            ValidateCondition(
                compensation.ExecutionCondition,
                $"stage:{stage.Key}:task:{task.Key}:compensation-condition");
        }

        if (compensation.Configuration is not MessagingTaskConfiguration messaging)
        {
            return;
        }

        if (messaging.HasRequestValidation || messaging.HasSchemaValidation)
        {
            ValidateValidation(
                messaging.RequestValidation,
                $"stage:{stage.Key}:task:{task.Key}:compensation-request-validation");
        }

        if (messaging.HasResponseValidation || messaging.ResponseSchemaBinding?.IsValidationEnabled == true)
        {
            ValidateValidation(
                messaging.ResponseValidation,
                $"stage:{stage.Key}:task:{task.Key}:compensation-response-validation");
        }
    }

    private void ValidateTransformation(TransformationDefinition transformation, string path)
    {
        if (transformation?.Configuration is not DslTransformationConfiguration configuration)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Transformation '{path}' must use ButterMorph DSL configuration.");
        }

        if (string.IsNullOrWhiteSpace(configuration.Dsl))
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Transformation '{path}' is enabled but does not contain DSL.");
        }

        Analyze(configuration.Dsl, path);
    }

    private void ValidateValidation(ValidationDefinition validation, string path)
    {
        if (validation?.Configuration is not DslValidationConfiguration configuration)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Validation '{path}' must use ButterMorph DSL configuration.");
        }

        if (string.IsNullOrWhiteSpace(configuration.Dsl))
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Validation '{path}' is enabled but does not contain DSL.");
        }

        ParseValidation(configuration.Dsl, path);
    }

    private void ParseValidation(string dsl, string path)
    {
        try
        {
            var document = _dslParser.Parse(new DslDefinition { Content = dsl });
            if (document is not IValidationDocument)
            {
                throw new OrchestrationArtifactDslValidationException(
                    path,
                    $"DSL at '{path}' is not a validation document.");
            }
        }
        catch (OrchestrationArtifactDslValidationException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"DSL at '{path}' could not be parsed or analyzed: {exception.Message}",
                SerializeException(exception));
        }
    }

    private void ValidateCondition(ExecutionCondition condition, string path)
    {
        if (condition?.Configuration is not DslConditionConfiguration configuration)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Condition '{path}' must use ButterMorph DSL configuration.");
        }

        var expression = configuration.Expression.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"Condition '{path}' is enabled but does not contain an expression.");
        }

        if (bool.TryParse(expression, out _))
        {
            return;
        }

        if (IsValidationDsl(expression))
        {
            ParseValidationDsl(expression, path);
            return;
        }

        Analyze(BuildConditionDsl(expression), path);
    }

    private void ParseValidationDsl(string dsl, string path)
    {
        try
        {
            _dslParser.Parse(new DslDefinition { Content = dsl });
        }
        catch (Exception exception)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"DSL at '{path}' could not be parsed: {exception.Message}",
                SerializeException(exception));
        }
    }

    private void Analyze(string dsl, string path)
    {
        try
        {
            var document = _dslParser.Parse(new DslDefinition { Content = dsl });
            if (document is not ITransformationDocument transformationDocument)
            {
                throw new OrchestrationArtifactDslValidationException(
                    path,
                    $"DSL at '{path}' is not a transformation document.");
            }

            if (ContainsExternalSourceReference(dsl))
            {
                return;
            }

            var result = _semanticAnalyzer.Analyze(transformationDocument);
            if (!result.Succeeded)
            {
                throw new OrchestrationArtifactDslValidationException(
                    path,
                    $"DSL at '{path}' has semantic errors.",
                    SerializeDiagnostics(result.Diagnostics));
            }
        }
        catch (OrchestrationArtifactDslValidationException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new OrchestrationArtifactDslValidationException(
                path,
                $"DSL at '{path}' could not be parsed or analyzed: {exception.Message}",
                SerializeException(exception));
        }
    }

    private static string SerializeDiagnostics(IReadOnlyCollection<DiagnosticEntry> diagnostics)
        => JsonSerializer.Serialize((diagnostics ?? Array.Empty<DiagnosticEntry>()).Select(x => new
        {
            x.Code,
            x.Message,
            x.Path,
            x.Severity
        }));

    private static string SerializeException(Exception exception)
        => JsonSerializer.Serialize(new
        {
            ExceptionType = exception.GetType().FullName,
            exception.Message
            });

    private static string BuildConditionDsl(string expression)
        => $$"""
           target {
             Result: {{expression}}
           }
           """;

    private static bool IsValidationDsl(string expression)
        => expression.TrimStart().StartsWith("validate", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsExternalSourceReference(string dsl)
    {
        for (var index = 0; index < dsl.Length - 1; index++)
        {
            if (dsl[index] == '$' && (char.IsLetter(dsl[index + 1]) || dsl[index + 1] == '_'))
            {
                return true;
            }
        }

        return false;
    }
}
