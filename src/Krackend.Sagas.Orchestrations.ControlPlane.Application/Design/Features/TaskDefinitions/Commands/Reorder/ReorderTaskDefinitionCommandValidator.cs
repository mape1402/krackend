using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Validates task reorder inputs without revalidating unrelated task configuration.</summary>
public sealed class ReorderTaskDefinitionCommandValidator : AbstractValidator<ReorderTaskDefinitionCommand>
{
    public ReorderTaskDefinitionCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(x => x.Order).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ExecutionMode).IsInEnum();
        RuleFor(x => x.ParallelGroupId).Must(x => string.IsNullOrWhiteSpace(x) || ValidationRules.IsUlid(x));
    }
}
