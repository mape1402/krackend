using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies early, field-specific validation without imposing broker-specific naming rules.</summary>
public sealed class BindingInputValidationTests
{
    private const string ValidId = "01JMJGBJ0R7WFN9QBG3CCBEVM1";

    /// <summary>Rejects malformed task destinations at creation.</summary>
    [Theory]
    [InlineData("Orders\nCreated")]
    [InlineData("Orders\tCreated")]
    [InlineData("Orders\0Created")]
    public void CreateTaskRejectsControlCharactersInTopic(string topic)
        => AssertTopicError(new CreateTaskDefinitionCommandValidator().Validate(CreateTask(topic)), "Configuration.Topic");

    /// <summary>Rejects malformed task destinations at update.</summary>
    [Theory]
    [InlineData("Orders\nCreated")]
    [InlineData("Orders\tCreated")]
    [InlineData("Orders\0Created")]
    public void UpdateTaskRejectsControlCharactersInTopic(string topic)
        => AssertTopicError(new UpdateTaskDefinitionCommandValidator().Validate(UpdateTask(topic)), "Configuration.Topic");

    /// <summary>Rejects malformed trigger destinations at creation.</summary>
    [Theory]
    [InlineData("Orders\nCreated")]
    [InlineData("Orders\tCreated")]
    [InlineData("Orders\0Created")]
    public void CreateTriggerRejectsControlCharactersInTopic(string topic)
        => AssertTopicError(new CreateTriggerBindingCommandValidator().Validate(new CreateTriggerBindingCommand(
            ValidId, "Orders.Start", TriggerType.Event, Channel(topic), true, "")), "TriggerChannel.Topic");

    /// <summary>Rejects malformed trigger destinations at update.</summary>
    [Theory]
    [InlineData("Orders\nCreated")]
    [InlineData("Orders\tCreated")]
    [InlineData("Orders\0Created")]
    public void UpdateTriggerRejectsControlCharactersInTopic(string topic)
        => AssertTopicError(new UpdateTriggerBindingCommandValidator().Validate(new UpdateTriggerBindingCommand(
            ValidId, "Orders.Start", TriggerType.Event, Channel(topic), true, "")), "TriggerChannel.Topic");

    /// <summary>Applies the same validation to task and trigger compensation destinations.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaskCompensationRejectsControlCharacters(bool update)
    {
        var compensation = Compensation("Orders\nUndo");
        var result = update
            ? new UpdateTaskDefinitionCommandValidator().Validate(UpdateTask("Orders.Created") with { CompensationDefinition = compensation })
            : new CreateTaskDefinitionCommandValidator().Validate(CreateTask("Orders.Created") with { CompensationDefinition = compensation });
        AssertTopicError(result, "CompensationDefinition.Configuration.Topic");
    }

    /// <summary>Applies the same validation to trigger compensation destinations.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TriggerCompensationRejectsControlCharacters(bool update)
    {
        var compensation = Compensation("Orders\nUndo");
        var result = update
            ? new UpdateTriggerBindingCommandValidator().Validate(new UpdateTriggerBindingCommand(ValidId, "Orders.Start", TriggerType.Event, Channel("Orders.Created"), true, "", compensation))
            : new CreateTriggerBindingCommandValidator().Validate(new CreateTriggerBindingCommand(ValidId, "Orders.Start", TriggerType.Event, Channel("Orders.Created"), true, "", compensation));
        AssertTopicError(result, "CompensationDefinition.Configuration.Topic");
    }

    /// <summary>Preserves provider-owned names, punctuation and casing.</summary>
    [Theory]
    [InlineData("Orders-QA.Events_v1")]
    [InlineData("tenant/orders/created")]
    [InlineData("orders.*.#")]
    [InlineData("external destination")]
    public void BrokerSpecificNamesRemainAcceptedAndUnchanged(string topic)
    {
        var task = CreateTask(topic);
        Assert.True(new CreateTaskDefinitionCommandValidator().Validate(task).IsValid);
        Assert.True(new UpdateTaskDefinitionCommandValidator().Validate(UpdateTask(topic)).IsValid);
        Assert.True(new CreateTriggerBindingCommandValidator().Validate(new CreateTriggerBindingCommand(ValidId, "Orders.Start", TriggerType.Event, Channel(topic), true, "")).IsValid);
        Assert.True(new UpdateTriggerBindingCommandValidator().Validate(new UpdateTriggerBindingCommand(ValidId, "Orders.Start", TriggerType.Event, Channel(topic), true, "")).IsValid);
        Assert.Equal(topic, ((MessagingTaskConfiguration)task.Configuration).Topic);
    }

    private static void AssertTopicError(ValidationResult result, string field)
    {
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == field && error.ErrorCode == "BindingControlCharacter" && error.ErrorMessage.Contains("control", StringComparison.OrdinalIgnoreCase));
    }

    private static MessagingTaskConfiguration Messaging(string topic)
        => new() { Topic = topic, Version = new SemanticVersion(1, 0, 0) };

    private static EventTriggerChannel Channel(string topic)
        => new() { Topic = topic, Version = new SemanticVersion(1, 0, 0) };

    private static CompensationDefinition Compensation(string topic)
        => new() { CompensationTaskKind = TaskKind.Messaging, DispatchType = TaskDispatchType.FireAndForget, Configuration = Messaging(topic) };

    private static CreateTaskDefinitionCommand CreateTask(string topic)
        => new(ValidId, "Orders.Publish", "Publish", 0, "", TaskKind.Messaging, TaskExecutionMode.Sequential,
            "", null, null, Messaging(topic), null, null, OnErrorPolicy.Stop, null, TaskDispatchType.FireAndForget, true);

    private static UpdateTaskDefinitionCommand UpdateTask(string topic)
        => new(ValidId, "Orders.Publish", "Publish", 0, "", TaskKind.Messaging, TaskExecutionMode.Sequential,
            "", null, null, Messaging(topic), null, null, OnErrorPolicy.Stop, null, TaskDispatchType.FireAndForget, true);
}
