using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Validates an explicit owner-team transfer and its attributed actor.</summary>
public sealed class TransferOrchestrationOwnershipCommandValidator : AbstractValidator<TransferOrchestrationOwnershipCommand>
{
    /// <summary>Initializes the transfer validation rules.</summary>
    public TransferOrchestrationOwnershipCommandValidator()
    {
        RuleFor(value => value.Id).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(value => value.OwnerTeamId).NotEmpty().Must(ValidationRules.IsUlid);
        RuleFor(value => value.Actor).NotEmpty().MaximumLength(128)
            .Must(actor => actor is not null && !actor.Any(char.IsControl) && actor is not ("web-ui" or "api"));
    }
}
