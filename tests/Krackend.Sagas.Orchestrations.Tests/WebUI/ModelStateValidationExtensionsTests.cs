using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Validation;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks field-path mapping and preservation of submitted form values.</summary>
public sealed class ModelStateValidationExtensionsTests
{
    /// <summary>Application paths are scoped once and summary failures remain unscoped.</summary>
    [Theory]
    [InlineData("Key", "Input", "Input.Key")]
    [InlineData("Input.Key", "Input", "Input.Key")]
    [InlineData("Items[2].Key", "Input", "Input.Items[2].Key")]
    [InlineData("Input[2].Key", "Input", "Input[2].Key")]
    [InlineData("", "Input", "")]
    [InlineData("Key", "", "Key")]
    public void FailureUsesSubmittedFieldPath(string property, string prefix, string expected)
    {
        var state = new ModelStateDictionary();

        state.AddValidationFailures([new ValidationFailure(property, "Invalid value.")], prefix);

        Assert.Equal("Invalid value.", Assert.Single(state[expected]!.Errors).ErrorMessage);
        Assert.Single(state);
    }

    /// <summary>A validation error preserves the binder's original attempted and raw values.</summary>
    [Fact]
    public void FailurePreservesAttemptedValue()
    {
        var state = new ModelStateDictionary();
        state.SetModelValue("Input.Key", " submitted ", " submitted ");

        state.AddValidationFailures([new ValidationFailure("Key", "Duplicate key.")], "Input");

        Assert.Equal(" submitted ", state["Input.Key"]!.AttemptedValue);
        Assert.Equal(" submitted ", state["Input.Key"]!.RawValue);
    }
}
