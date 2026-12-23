using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>Applies the shared portable format errors to command fields without claiming remote resolution.</summary>
internal sealed class MessagingBindingCommandValidation
{
    private readonly IBindingReferenceValidator _validator = new BindingReferenceValidator();

    /// <summary>Reports malformed messaging destinations at their specific command field.</summary>
    public void Validate(ITaskConfiguration configuration, string fieldPath, Action<ValidationFailure> addFailure)
    {
        if (configuration is MessagingTaskConfiguration messaging)
        {
            ValidateTopic(messaging.Topic, fieldPath, addFailure);
        }
    }

    /// <summary>Reports portable errors; warnings remain available through the public validation contract.</summary>
    public void ValidateTopic(string topic, string fieldPath, Action<ValidationFailure> addFailure)
    {
        foreach (var diagnostic in _validator.Validate(new(fieldPath, topic)))
        {
            if (diagnostic.Severity == BindingDiagnosticSeverity.Error)
            {
                addFailure(new ValidationFailure(diagnostic.FieldPath, diagnostic.Message) { ErrorCode = diagnostic.Code });
            }
        }
    }
}
