using FluentValidation;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Preserves existing application rules and field paths for the diagnostic command.</summary>
public sealed class ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator : AbstractValidator<ApplyOrchestrationVersionReviewWithDiagnosticsCommand>
{
    private readonly IReadOnlyList<IValidator<ApplyOrchestrationVersionReviewCommand>> _validators;

    /// <summary>Supports reflective construction with the standard legacy rules.</summary>
    public ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator()
        : this([new ApplyOrchestrationVersionReviewCommandValidator()]) { }

    /// <summary>Initializes the validator using all registered legacy validators, including host rules.</summary>
    public ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator(
        IEnumerable<IValidator<ApplyOrchestrationVersionReviewCommand>> validators)
    {
        _validators = validators?.ToArray() ?? [new ApplyOrchestrationVersionReviewCommandValidator()];
        RuleFor(value => value).Custom((value, context) =>
        {
            if (value.Command is null) context.AddFailure("Command", "A review command is required.");
        });
        RuleFor(value => value).CustomAsync(async (value, context, token) =>
        {
            foreach (var validator in _validators)
            {
                var result = await validator.ValidateAsync(value.Command, token);
                foreach (var failure in result.Errors) context.AddFailure(failure);
            }
        }).When(value => value.Command is not null);
    }
}
