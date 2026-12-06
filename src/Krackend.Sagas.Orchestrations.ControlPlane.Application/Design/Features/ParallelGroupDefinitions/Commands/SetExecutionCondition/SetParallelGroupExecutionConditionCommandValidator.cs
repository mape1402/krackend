using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Validates parallel-group execution-condition mutations.</summary>
public sealed class SetParallelGroupExecutionConditionCommandValidator
    : AbstractValidator<SetParallelGroupExecutionConditionCommand>
{
    /// <summary>Initializes the validation rules.</summary>
    public SetParallelGroupExecutionConditionCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(command => command.ExecutionCondition).Must(IsSupportedCondition);
    }

    private static bool IsSupportedCondition(ExecutionCondition condition)
        => condition is null ||
            condition.Engine == EngineType.DSL &&
            condition.Configuration is DslConditionConfiguration;
}
