using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Validates deactivate orchestration definition command inputs.
/// </summary>
public sealed class DeactivateOrchestrationDefinitionCommandValidator : AbstractValidator<DeactivateOrchestrationDefinitionCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DeactivateOrchestrationDefinitionCommandValidator"/> class.
    /// </summary>
    public DeactivateOrchestrationDefinitionCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(x => x.Actor).NotEmpty().MaximumLength(128)
            .Must(actor => actor is not null && !actor.Any(char.IsControl));
    }
}


