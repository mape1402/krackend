using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Rejects malformed messaging destinations in hydrated artifact snapshots, including legacy stored records.
/// This format guard does not establish broker existence or replace provider-resolution warnings.
/// </summary>
public sealed class OrchestrationMessagingBindingValidationService
{
    /// <summary>
    /// Validates enabled forward and compensation bindings and throws field-specific failures before publication.
    /// </summary>
    /// <param name="version">The complete, hydrated orchestration snapshot.</param>
    /// <exception cref="ValidationException">An enabled messaging destination is missing or contains control characters.</exception>
    public void EnsureValid(OrchestrationVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var failures = new List<ValidationFailure>();
        var validator = new MessagingBindingCommandValidation();

        for (var index = 0; index < version.TriggerBindings.Count; index++)
        {
            var trigger = version.TriggerBindings[index];
            if (!trigger.IsEnabled)
            {
                continue;
            }

            var path = $"TriggerBindings[{index}]";
            if (trigger.TriggerChannel is EventTriggerChannel channel)
            {
                validator.ValidateTopic(channel.Topic, $"{path}.TriggerChannel.Topic", failures.Add);
            }

            validator.Validate(
                trigger.CompensationDefinition?.Configuration, $"{path}.CompensationDefinition.Configuration.Topic", failures.Add);
        }

        for (var stageIndex = 0; stageIndex < version.StageDefinitions.Count; stageIndex++)
        {
            var stage = version.StageDefinitions[stageIndex];
            if (!stage.IsEnabled)
            {
                continue;
            }

            for (var taskIndex = 0; taskIndex < stage.TaskDefinitions.Count; taskIndex++)
            {
                var task = stage.TaskDefinitions[taskIndex];
                if (!task.IsEnabled)
                {
                    continue;
                }

                var path = $"StageDefinitions[{stageIndex}].TaskDefinitions[{taskIndex}]";
                validator.Validate(task.Configuration, $"{path}.Configuration.Topic", failures.Add);
                validator.Validate(
                    task.CompensationDefinition?.Configuration, $"{path}.CompensationDefinition.Configuration.Topic", failures.Add);
            }
        }

        var compensationStages = version.CompensationPlan?.StageDefinitions;
        for (var stageIndex = 0; stageIndex < (compensationStages?.Count ?? 0); stageIndex++)
        {
            var stage = compensationStages[stageIndex];
            if (!stage.IsEnabled)
            {
                continue;
            }

            for (var taskIndex = 0; taskIndex < (stage.TaskDefinitions?.Count ?? 0); taskIndex++)
            {
                var task = stage.TaskDefinitions[taskIndex];
                if (!task.IsEnabled)
                {
                    continue;
                }

                validator.Validate(task.Configuration,
                    $"CompensationPlan.StageDefinitions[{stageIndex}].TaskDefinitions[{taskIndex}].Configuration.Topic", failures.Add);
            }
        }

        if (failures.Count != 0)
        {
            throw new ValidationException(failures);
        }
    }
}
