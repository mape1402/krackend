using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Validates stage reorder inputs without revalidating unrelated stage configuration.</summary>
public sealed class ReorderStageDefinitionCommandValidator : AbstractValidator<ReorderStageDefinitionCommand>
{
    public ReorderStageDefinitionCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(x => x.Order).GreaterThanOrEqualTo(0);
    }
}
