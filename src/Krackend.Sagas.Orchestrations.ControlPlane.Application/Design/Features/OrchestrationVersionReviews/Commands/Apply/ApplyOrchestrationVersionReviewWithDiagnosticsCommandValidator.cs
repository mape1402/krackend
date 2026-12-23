using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Preserves existing application rules and field paths for the diagnostic command.</summary>
public sealed class ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator : AbstractValidator<ApplyOrchestrationVersionReviewWithDiagnosticsCommand>
{
    private readonly IReadOnlyList<IValidator<ApplyOrchestrationVersionReviewCommand>> _validators;

    /// <summary>Initializes the validator using all registered legacy validators, including host rules.</summary>
    public ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator(
        IEnumerable<IValidator<ApplyOrchestrationVersionReviewCommand>> validators = null)
    {
        _validators = validators?.ToArray() ?? [new ApplyOrchestrationVersionReviewCommandValidator()];
        RuleFor(value => value).CustomAsync(async (value, context, token) =>
        {
            if (value.Command is null) { context.AddFailure("Command", "A review command is required."); return; }
            foreach (var validator in _validators)
            {
                var result = await validator.ValidateAsync(value.Command, token);
                foreach (var failure in result.Errors) context.AddFailure(failure);
            }
        });
    }
}
