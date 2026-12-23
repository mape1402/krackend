using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Validation;

/// <summary>Maps application validation failures to the submitted form without replacing its values.</summary>
public static class ModelStateValidationExtensions
{
    /// <summary>Adds field failures under the form prefix and unscoped failures to the validation summary.</summary>
    public static void AddValidationFailures(this ModelStateDictionary modelState,
        IEnumerable<ValidationFailure> failures, string prefix)
    {
        ArgumentNullException.ThrowIfNull(modelState);
        ArgumentNullException.ThrowIfNull(failures);
        ArgumentNullException.ThrowIfNull(prefix);

        foreach (var failure in failures)
        {
            var property = failure.PropertyName ?? string.Empty;
            var key = property.Length == 0 || prefix.Length == 0 ||
                property.Equals(prefix, StringComparison.Ordinal) ||
                property.StartsWith(prefix + ".", StringComparison.Ordinal) ||
                property.StartsWith(prefix + "[", StringComparison.Ordinal)
                ? property
                : prefix + "." + property;
            modelState.AddModelError(key, failure.ErrorMessage);
        }
    }
}
