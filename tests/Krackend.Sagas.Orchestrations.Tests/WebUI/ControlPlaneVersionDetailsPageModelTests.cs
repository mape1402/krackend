using System.ComponentModel.DataAnnotations;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Reflection;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using VersionDetailsModel = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Verifies version designer mutations and bounded save response contracts.</summary>
public sealed class ControlPlaneVersionDetailsPageModelTests
{
    /// <summary>Applies standalone placement using the relations submitted by this save.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    public async Task CompensationTaskPlacementUsesTheSavedRelationSet(bool editing, bool previousRelation, bool submittedRelation)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var forwardTask = Id.New(); var before = Id.New();
        if (previousRelation)
            plan.Relations.Add(new CompensationRelation
            {
                Id = Id.New(), CompensationPlanId = plan.Id, CompensationTaskId = task!.Id,
                ForwardElementType = ForwardElementType.Task, ForwardElementId = forwardTask
            });
        var context = CreateCompensationContext(plan);
        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.placement", Topic = "commands.recover",
            InsertBeforeForwardTaskId = before.ToString(),
            Relations = submittedRelation ? new List<string> { $"Task:{forwardTask}" } : new List<string>()
        }));
        var saved = Assert.Single(stage.TaskDefinitions);
        Assert.Equal(submittedRelation ? null : (Id?)before, saved.InsertBeforeForwardTaskId);
        Assert.Equal(submittedRelation ? 1 : 0, plan.Relations.Count(relation => relation.CompensationTaskId == saved.Id));
    }

    /// <summary>Changing one task's links preserves another task's standalone placement.</summary>
    [Fact]
    public async Task CompensationTaskPlacementDoesNotChangeAnotherTask()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "changed");
        var other = CreateCompensationTask(stage, "unchanged");
        var before = Id.New(); other.InsertBeforeForwardTaskId = before;
        var context = CreateCompensationContext(plan);
        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task.Id.ToString(), Key = "changed", Topic = "commands.recover", InsertBeforeForwardTaskId = Id.New().ToString(),
            Relations = new List<string> { $"Task:{Id.New()}" }
        }));
        Assert.Null(task.InsertBeforeForwardTaskId);
        Assert.Equal(before, other.InsertBeforeForwardTaskId);
    }

    /// <summary>Reports the built schema key with the existing .NET trimming and case semantics.</summary>
    [Theory]
    [InlineData(" Commands.UnDo ", "Commands.UnDo", true, true, false)]
    [InlineData("\u0085commands.undo\u0085", "commands.undo", false, true, true)]
    [InlineData("\t\n\v\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000key\t\n\v\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000", "key", true, true, true)]
    [InlineData("\ufeffkey\ufeff", "\ufeffkey\ufeff", false, true, false)]
    [InlineData("\u180ekey\u200b", "\u180ekey\u200b", true, true, true)]
    [InlineData("I\u0130\u0131i\u212a\ud83d\ude00", "I\u0130\u0131i\u212a\ud83d\ude00", true, true, false)]
    [InlineData("key \u0085 mid", "key \u0085 mid", true, true, true)]
    [InlineData("", "", true, true, false)]
    [InlineData("\u0085", "", true, true, true)]
    [InlineData("", null, false, false, false)]
    [InlineData("\u0085", null, false, false, true)]
    public async Task CompensationTaskDeclaresItsBuiltSchemaKey(string key, string? expected, bool enabled, bool hasBinding, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        if (task?.Configuration is MessagingTaskConfiguration previous)
            previous.SchemaBinding = new SchemaBinding { ElementType = ElementType.Task, ElementId = task.Id,
                ContractId = Id.New(), ContractKey = "previous", ContractVersion = new SemanticVersion(1, 0, 0) };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover",
            HasMessagingSchemaValidation = enabled, MessagingSchemaContractKey = key
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("schemaKeyApplied");
        Assert.Equal(6, applied.EnumerateObject().Count());
        Assert.Equal("compensation-task-schema-key-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(hasBinding, applied.GetProperty("hasSchemaBinding").GetBoolean());
        Assert.Equal(expected, applied.GetProperty("contractKey").GetString());
    }

    /// <summary>Copies the built key before repository awaits can mutate the request or binding.</summary>
    [Fact]
    public async Task CompensationTaskSchemaKeyRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasMessagingSchemaValidation = true,
            MessagingSchemaContractKey = " Commands.UnDo "
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.MessagingSchemaContractKey = "request.changed"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
            configuration.SchemaBinding.ContractKey = "binding.changed"; configuration.SchemaBinding = null;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal("Commands.UnDo", document.RootElement.GetProperty("schemaKeyApplied").GetProperty("contractKey").GetString());
    }

    /// <summary>Declares the actual schema contract version, including unchanged legacy parsing and fallback.</summary>
    [Theory]
    [InlineData("2.4.6", "2.4.6", false)]
    [InlineData("02.004.006", "2.4.6", true)]
    [InlineData("", "1.0.0", false)]
    [InlineData("broken", "1.0.0", true)]
    [InlineData("1..2.3", "1.2.3", false)]
    [InlineData("-2.3.-4", "0.3.0", true)]
    [InlineData("2147483647.0.1", "2147483647.0.1", false)]
    [InlineData("2147483648.0.1", "1.0.0", true)]
    [InlineData(" +1 . 2 . 3 ", "1.2.3", false)]
    public async Task CompensationTaskDeclaresItsBuiltSchemaVersion(string selection, string expected, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover",
            HasMessagingSchemaValidation = true, MessagingSchemaContractKey = "commands.undo", MessagingSchemaContractVersion = selection
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("schemaVersionApplied");
        Assert.Equal(6, applied.EnumerateObject().Count());
        Assert.Equal("compensation-task-schema-version-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasSchemaBinding").GetBoolean());
        Assert.Equal(expected, applied.GetProperty("contractVersion").GetString());
    }

    /// <summary>Does not acknowledge an unused raw schema version when the saved task has no binding.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompensationTaskWithoutBindingHasNoEffectiveSchemaVersion(bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        if (task?.Configuration is MessagingTaskConfiguration previous)
            previous.SchemaBinding = new SchemaBinding { ElementType = ElementType.Task, ElementId = task.Id,
                ContractId = Id.New(), ContractKey = "previous", ContractVersion = new SemanticVersion(9, 0, 0) };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover",
            HasMessagingSchemaValidation = false, MessagingSchemaContractKey = "", MessagingSchemaContractVersion = "unused"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("schemaVersionApplied");
        Assert.False(applied.GetProperty("hasSchemaBinding").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("contractVersion").ValueKind);
    }

    /// <summary>Copies the actual schema version before request and binding mutation across repository awaits.</summary>
    [Fact]
    public async Task CompensationTaskSchemaVersionRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasMessagingSchemaValidation = true,
            MessagingSchemaContractKey = "commands.undo", MessagingSchemaContractVersion = "02.004.006"
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.MessagingSchemaContractVersion = "9.9.9"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
            configuration.SchemaBinding.ContractVersion = new SemanticVersion(9, 9, 9); configuration.SchemaBinding = null;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal("2.4.6", document.RootElement.GetProperty("schemaVersionApplied").GetProperty("contractVersion").GetString());
    }

    /// <summary>Declares actual messaging schema presence, validation and strictness without acknowledging other binding fields.</summary>
    [Theory]
    [InlineData(false, "", false, false, false)]
    [InlineData(false, "", true, false, true)]
    [InlineData(true, "commands.undo", true, true, true)]
    [InlineData(false, "commands.undo", true, true, false)]
    [InlineData(true, "", false, true, true)]
    [InlineData(false, "\u0085", true, false, false)]
    [InlineData(false, "\ufeff", true, true, true)]
    public async Task CompensationTaskDeclaresItsBuiltSchemaControls(bool enabled, string contractKey, bool strict, bool hasBinding, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        if (task?.Configuration is MessagingTaskConfiguration previous)
        {
            previous.HasSchemaValidation = true;
            previous.SchemaBinding = new SchemaBinding { Id = Id.New(), ElementType = ElementType.Task, ElementId = task.Id,
                ContractId = Id.New(), ContractKey = "previous", StrictMode = true, IsValidationEnabled = true };
        }
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover",
            HasMessagingSchemaValidation = enabled, MessagingSchemaContractKey = contractKey, MessagingSchemaStrictMode = strict
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("schemaControlsApplied");
        Assert.Equal(8, applied.EnumerateObject().Count());
        Assert.Equal("compensation-task-schema-controls-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(enabled, applied.GetProperty("hasSchemaValidation").GetBoolean());
        Assert.Equal(hasBinding, applied.GetProperty("hasSchemaBinding").GetBoolean());
        if (hasBinding)
        {
            Assert.Equal(enabled, applied.GetProperty("isValidationEnabled").GetBoolean());
            Assert.Equal(strict, applied.GetProperty("strictMode").GetBoolean());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, applied.GetProperty("isValidationEnabled").ValueKind);
            Assert.Equal(JsonValueKind.Null, applied.GetProperty("strictMode").ValueKind);
        }
    }

    /// <summary>Copies schema control values before callers, binding objects and repositories mutate across awaits.</summary>
    [Fact]
    public async Task CompensationTaskSchemaControlReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasMessagingSchemaValidation = true,
            MessagingSchemaContractKey = "commands.undo", MessagingSchemaStrictMode = true
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.HasMessagingSchemaValidation = false; request.MessagingSchemaContractKey = ""; request.MessagingSchemaStrictMode = false;
            return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
            configuration.HasSchemaValidation = false; configuration.SchemaBinding.StrictMode = false;
            configuration.SchemaBinding.IsValidationEnabled = false; configuration.SchemaBinding = null;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("schemaControlsApplied");
        foreach (var field in new[] { "hasSchemaValidation", "hasSchemaBinding", "isValidationEnabled", "strictMode" })
            Assert.True(applied.GetProperty(field).GetBoolean());
    }

    /// <summary>Declares actual ordered targets for the saved task and excludes unrelated relation rows.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompensationTaskDeclaresItsBuiltRelationTargets(bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var other = CreateCompensationTask(stage, "other");
        var unrelated = new CompensationRelation { Id = Id.New(), CompensationPlanId = plan.Id, CompensationTaskId = other.Id,
            ForwardElementType = ForwardElementType.Task, ForwardElementId = Id.New() };
        plan.Relations.Add(unrelated);
        if (task is not null) plan.Relations.Add(new CompensationRelation { Id = Id.New(), CompensationPlanId = plan.Id,
            CompensationTaskId = task.Id, ForwardElementType = ForwardElementType.Task, ForwardElementId = Id.New() });
        var targets = new[] { $"Trigger:{Id.New()}", $"Task:{Id.New()}" };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover", Relations = [.. targets]
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("relationTargetsApplied");
        Assert.Equal(5, applied.EnumerateObject().Count());
        Assert.Equal("compensation-task-targets-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(targets, applied.GetProperty("targets").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Contains(unrelated, plan.Relations);
        Assert.Equal(3, plan.Relations.Count);
    }

    /// <summary>Declares an empty target collection for new standalone tasks or removal of existing links.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompensationTaskWithoutRelationsDeclaresNoTargets(bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        if (task is not null) plan.Relations.Add(new CompensationRelation { Id = Id.New(), CompensationPlanId = plan.Id,
            CompensationTaskId = task.Id, ForwardElementType = ForwardElementType.Task, ForwardElementId = Id.New() });
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover", Relations = []
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Empty(document.RootElement.GetProperty("relationTargetsApplied").GetProperty("targets").EnumerateArray());
        Assert.Empty(plan.Relations);
    }

    /// <summary>Reports actual legacy type parsing and distinct filtering rather than echoing submitted strings.</summary>
    [Theory]
    [InlineData("task", "Task")]
    [InlineData(" Trigger ", "Trigger")]
    [InlineData("999", "999")]
    public async Task CompensationTaskTargetReceiptPreservesLegacyParsing(string submittedType, string effectiveType)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0); var targetId = Id.New();
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", Relations = ["unparsed", $"{submittedType}:{targetId}", $"{submittedType}:{targetId}"]
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var target = Assert.Single(document.RootElement.GetProperty("relationTargetsApplied").GetProperty("targets").EnumerateArray());
        Assert.Equal($"{effectiveType}:{targetId}", target.GetString());
        Assert.Single(plan.Relations);
    }

    /// <summary>Reports the existing generated-ID fallback instead of falsely acknowledging malformed target IDs.</summary>
    [Fact]
    public async Task CompensationTaskTargetReceiptReportsTheActualFallbackIdentifier()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", Relations = ["Task:not-a-ulid"]
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var target = Assert.Single(document.RootElement.GetProperty("relationTargetsApplied").GetProperty("targets").EnumerateArray());
        Assert.Equal($"Task:{Assert.Single(plan.Relations).ForwardElementId}", target.GetString());
        Assert.NotEqual("Task:not-a-ulid", target.GetString());
    }

    /// <summary>Copies target identities before request, relation and collection mutation across repository awaits.</summary>
    [Fact]
    public async Task CompensationTaskTargetReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var targets = new[] { $"Trigger:{Id.New()}", $"Task:{Id.New()}" };
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", Relations = [.. targets]
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.Relations.Clear(); return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            foreach (var relation in plan.Relations) { relation.ForwardElementType = ForwardElementType.Task; relation.ForwardElementId = Id.New(); }
            plan.Relations.Clear(); return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(targets, document.RootElement.GetProperty("relationTargetsApplied").GetProperty("targets")
            .EnumerateArray().Select(value => value.GetString()).ToArray());
    }

    /// <summary>Declares the built group and execution mode when creating, moving or ungrouping a task.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompensationTaskDeclaresItsBuiltGroup(bool editing, bool grouped)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var previous = new CompensationParallelGroupDefinition { Id = Id.New(), CompensationStageDefinitionId = stage.Id };
        var selected = new CompensationParallelGroupDefinition { Id = Id.New(), CompensationStageDefinitionId = stage.Id };
        stage.ParallelGroups.AddRange([previous, selected]);
        var task = editing ? CreateCompensationTask(stage, "old", previous.Id) : null;
        var other = CreateCompensationTask(stage, "other", previous.Id);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            TaskId = task?.Id.ToString() ?? "", Key = "recovery.key", Topic = "commands.recover",
            ParallelGroupId = grouped ? selected.Id.ToString() : ""
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("groupApplied");
        Assert.Equal(6, applied.EnumerateObject().Count());
        Assert.Equal("compensation-task-group-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(grouped ? selected.Id.ToString() : "", applied.GetProperty("parallelGroupId").GetString());
        Assert.Equal(grouped ? "Parallel" : "Sequential", applied.GetProperty("executionMode").GetString());
        var saved = Assert.Single(stage.TaskDefinitions.Where(item => item.Key == "recovery.key"));
        Assert.Equal(grouped ? selected.Id : (Id?)null, saved.ParallelGroupId);
        Assert.Equal(grouped ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential, saved.ExecutionMode);
        Assert.Equal(previous.Id, other.ParallelGroupId);
    }

    /// <summary>Retains captured group membership when the request and repository mutate after an await.</summary>
    [Fact]
    public async Task CompensationTaskGroupReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var group = new CompensationParallelGroupDefinition { Id = Id.New(), CompensationStageDefinitionId = stage.Id };
        stage.ParallelGroups.Add(group);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", ParallelGroupId = group.Id.ToString()
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.ParallelGroupId = ""; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var task = Assert.Single(stage.TaskDefinitions);
            task.ParallelGroupId = null; task.ExecutionMode = TaskExecutionMode.Sequential;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("groupApplied");
        Assert.Equal(group.Id.ToString(), applied.GetProperty("parallelGroupId").GetString());
        Assert.Equal("Parallel", applied.GetProperty("executionMode").GetString());
    }

    /// <summary>Does not issue a group receipt for a missing group or one owned by another stage.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompensationTaskRejectsAGroupOutsideItsStage(bool groupExistsElsewhere)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var otherStage = CreateCompensationStage(plan, "other", 1);
        var group = new CompensationParallelGroupDefinition { Id = Id.New(), CompensationStageDefinitionId = otherStage.Id };
        if (groupExistsElsewhere) otherStage.ParallelGroups.Add(group);
        var context = CreateCompensationContext(plan);
        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", ParallelGroupId = group.Id.ToString()
        }));
        await context.CompensationPlanRepository.DidNotReceive().Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Declares the built activation policy for every relation owned by the saved task.</summary>
    [Theory]
    [InlineData("AnyCompleted", "AnyCompleted", false)]
    [InlineData("AllCompleted", "AllCompleted", true)]
    [InlineData("allcompleted", "AllCompleted", false)]
    [InlineData("unknown", "AnyCompleted", true)]
    [InlineData("999", "999", false)]
    [InlineData("AnyCompleted", "AnyCompleted", true)]
    public async Task CompensationTaskDeclaresItsBuiltActivationPolicies(string selection, string expected, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", ActivationPolicy = selection,
            Relations = [$"Task:{Id.New()}", $"Trigger:{Id.New()}"]
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("activationApplied");
        Assert.Equal("compensation-task-activation-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasRelations").GetBoolean());
        Assert.Equal(2, applied.GetProperty("relationCount").GetInt32());
        Assert.Equal(new[] { expected, expected }, applied.GetProperty("policies").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.All(plan.Relations, relation => Assert.Equal(expected, relation.ActivationPolicy.ToString()));
    }

    /// <summary>Does not acknowledge an unused activation selection for a standalone recovery task.</summary>
    [Fact]
    public async Task CompensationTaskWithoutRelationsHasNoEffectiveActivationPolicy()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", ActivationPolicy = "unused"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("activationApplied");
        Assert.False(applied.GetProperty("hasRelations").GetBoolean());
        Assert.Equal(0, applied.GetProperty("relationCount").GetInt32());
        Assert.Empty(applied.GetProperty("policies").EnumerateArray());
    }

    /// <summary>Declares removal of activation rows when an existing task becomes standalone.</summary>
    [Fact]
    public async Task CompensationTaskRemovingRelationsHasNoEffectiveActivationPolicy()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0); var task = CreateCompensationTask(stage, "old");
        plan.Relations.Add(new CompensationRelation { Id = Id.New(), CompensationPlanId = plan.Id, CompensationTaskId = task.Id,
            ForwardElementType = ForwardElementType.Task, ForwardElementId = Id.New(), ActivationPolicy = CompensationActivationPolicy.AllCompleted });
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", ActivationPolicy = "unused", Relations = []
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("activationApplied");
        Assert.False(applied.GetProperty("hasRelations").GetBoolean()); Assert.Equal(0, applied.GetProperty("relationCount").GetInt32());
        Assert.Empty(applied.GetProperty("policies").EnumerateArray()); Assert.Empty(plan.Relations);
    }

    /// <summary>Excludes other tasks' activation rows from the saved task's receipt.</summary>
    [Fact]
    public async Task CompensationTaskActivationReceiptExcludesOtherTasks()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old"); var other = CreateCompensationTask(stage, "other");
        plan.Relations.Add(new CompensationRelation { Id = Id.New(), CompensationPlanId = plan.Id, CompensationTaskId = other.Id,
            ForwardElementType = ForwardElementType.Task, ForwardElementId = Id.New(), ActivationPolicy = CompensationActivationPolicy.AllCompleted });
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", Relations = [$"Task:{Id.New()}"], ActivationPolicy = "AnyCompleted"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("activationApplied");
        Assert.Equal(1, applied.GetProperty("relationCount").GetInt32());
        Assert.Equal("AnyCompleted", Assert.Single(applied.GetProperty("policies").EnumerateArray()).GetString());
        Assert.Equal(2, plan.Relations.Count);
    }

    /// <summary>Copies built activation rows before repositories or callers mutate their collections.</summary>
    [Fact]
    public async Task CompensationTaskActivationRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", ActivationPolicy = "AllCompleted", Relations = [$"Task:{Id.New()}", $"Trigger:{Id.New()}"]
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.ActivationPolicy = "AnyCompleted"; request.Relations.Clear(); return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            foreach (var relation in plan.Relations) relation.ActivationPolicy = CompensationActivationPolicy.AnyCompleted;
            plan.Relations.Clear(); return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("activationApplied");
        Assert.True(applied.GetProperty("hasRelations").GetBoolean()); Assert.Equal(2, applied.GetProperty("relationCount").GetInt32());
        Assert.Equal(new[] { "AllCompleted", "AllCompleted" }, applied.GetProperty("policies").EnumerateArray().Select(value => value.GetString()).ToArray());
    }

    /// <summary>Declares literal built reconcile delay ticks without JSON numeric precision loss.</summary>
    [Theory]
    [InlineData(-3d, 0L, false)]
    [InlineData(0d, 0L, true)]
    [InlineData(0.00000001d, 0L, false)]
    [InlineData(0.00000015d, 1L, true)]
    [InlineData(1.23456789d, 12345678L, false)]
    [InlineData(100000000000.00002d, 1000000000000000128L, true)]
    [InlineData(922337203685.4775d, long.MaxValue, false)]
    public async Task CompensationTaskDeclaresItsBuiltReconcileDelayTicks(double seconds, long expectedTicks, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Reconcile", TimeoutReconcileDelaySeconds = seconds
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileDelayApplied");
        Assert.Equal("compensation-task-timeout-reconcile-delay-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal(expectedTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), applied.GetProperty("delayTicks").GetString());
        var retry = Assert.IsType<ReconcileTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).RetryPolicy;
        Assert.Equal(expectedTicks, Assert.IsType<FixedRetryStrategy>(retry.Strategy).Delay.Value.Ticks);
    }

    /// <summary>Returns no effective reconcile delay for inactive timeout modes or removed policies.</summary>
    [Theory]
    [InlineData(true, "Fail")]
    [InlineData(true, "Wait")]
    [InlineData(false, "Reconcile")]
    public async Task CompensationTaskInactiveReconcileDelayIsNull(bool enabled, string mode)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = enabled, TimeoutBehavior = mode, TimeoutReconcileDelaySeconds = double.MaxValue
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileDelayApplied");
        Assert.False(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("delayTicks").ValueKind);
    }

    /// <summary>Retains captured reconcile delay ticks when callers and repositories mutate their inputs.</summary>
    [Fact]
    public async Task CompensationTaskReconcileDelayRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Reconcile", TimeoutReconcileDelaySeconds = 3.125
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.TimeoutReconcileDelaySeconds = 99; request.TimeoutBehavior = "Wait"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var retry = Assert.IsType<ReconcileTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).RetryPolicy;
            Assert.IsType<FixedRetryStrategy>(retry.Strategy).Delay = Duration.FromSeconds(77);
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileDelayApplied");
        Assert.True(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal("31250000", applied.GetProperty("delayTicks").GetString());
    }

    /// <summary>Declares the built reconcile retry controls for both new and existing tasks.</summary>
    [Theory]
    [InlineData(-3, 0, false)]
    [InlineData(0, 0, true)]
    [InlineData(3, 3, false)]
    [InlineData(int.MaxValue, int.MaxValue, true)]
    public async Task CompensationTaskDeclaresItsBuiltReconcileRetryControls(int requested, int expected, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Reconcile", TimeoutReconcileRetries = requested
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileApplied");
        Assert.Equal("compensation-task-timeout-reconcile-controls-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal(expected, applied.GetProperty("maxRetries").GetInt32());
        Assert.Equal("Fixed", applied.GetProperty("strategyType").GetString());
        Assert.False(applied.GetProperty("stopOnNonRetryableError").GetBoolean());
        var built = Assert.IsType<ReconcileTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).RetryPolicy;
        Assert.Equal(expected, built.MaxRetries); Assert.Equal(RetryStrategyType.Fixed, built.StrategyType);
        Assert.False(built.StopOnNonRetryableError);
    }

    /// <summary>Leaves reconcile controls unacknowledged when the built mode does not use them.</summary>
    [Theory]
    [InlineData(true, "Fail")]
    [InlineData(true, "Wait")]
    [InlineData(false, "Reconcile")]
    public async Task CompensationTaskInactiveReconcileControlsAreNull(bool enabled, string mode)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = enabled, TimeoutBehavior = mode, TimeoutReconcileRetries = 17
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileApplied");
        Assert.False(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("maxRetries").ValueKind);
        Assert.Equal("", applied.GetProperty("strategyType").GetString());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("stopOnNonRetryableError").ValueKind);
    }

    /// <summary>Preserves captured reconcile controls across request and repository model mutation.</summary>
    [Fact]
    public async Task CompensationTaskReconcileControlsRetainTheirCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Reconcile", TimeoutReconcileRetries = 3
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.TimeoutReconcileRetries = 17; request.TimeoutBehavior = "Wait"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var retry = Assert.IsType<ReconcileTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).RetryPolicy;
            retry.MaxRetries = 99; retry.StrategyType = (RetryStrategyType)999; retry.StopOnNonRetryableError = true;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutReconcileApplied");
        Assert.True(applied.GetProperty("hasReconcilePolicy").GetBoolean());
        Assert.Equal(3, applied.GetProperty("maxRetries").GetInt32());
        Assert.Equal("Fixed", applied.GetProperty("strategyType").GetString());
        Assert.False(applied.GetProperty("stopOnNonRetryableError").GetBoolean());
    }

    /// <summary>Confirms built timeout actions, including unsupported legacy selections, and wait scope.</summary>
    [Theory]
    [InlineData("Wait", "Block", "Block", false)]
    [InlineData("Wait", "Continue", "Continue", true)]
    [InlineData("Wait", "Compensate", "Block", false)]
    [InlineData("Reconcile", "Block", "Block", true)]
    [InlineData("Reconcile", "Continue", "Continue", false)]
    [InlineData("Reconcile", "Compensate", "Block", true)]
    [InlineData("Fail", "Block", "", false)]
    [InlineData("Fail", "Continue", "", true)]
    [InlineData("Fail", "Compensate", "", false)]
    public async Task CompensationTaskDeclaresItsBuiltTimeoutResponse(string mode, string action, string expectedAction, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = mode, TimeoutAction = action, TimeoutWaitSeconds = 20
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutResponseApplied");
        Assert.Equal("compensation-task-timeout-response-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal(mode, applied.GetProperty("behavior").GetString());
        if (mode == "Fail") Assert.Equal(JsonValueKind.Null, applied.GetProperty("action").ValueKind);
        else Assert.Equal(expectedAction, applied.GetProperty("action").GetString());
        if (mode == "Wait") Assert.Equal("200000000", applied.GetProperty("waitTicks").GetString());
        else Assert.Equal(JsonValueKind.Null, applied.GetProperty("waitTicks").ValueKind);
    }

    /// <summary>Retains existing unknown and numeric action parsing for legacy server callers.</summary>
    [Theory]
    [InlineData("unknown", "Block")]
    [InlineData("999", "999")]
    public async Task CompensationTaskTimeoutResponsePreservesLegacyActionParsing(string selection, string expected)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Wait", TimeoutAction = selection
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(expected, document.RootElement.GetProperty("timeoutResponseApplied").GetProperty("action").GetString());
    }

    /// <summary>Confirms the built wait duration with independent literal expected ticks.</summary>
    [Theory]
    [InlineData(-3d, 10000000L)]
    [InlineData(0d, 10000000L)]
    [InlineData(1.23456789d, 12345678L)]
    [InlineData(100000000000.00002d, 1000000000000000128L)]
    [InlineData(922337203685.4775d, long.MaxValue)]
    public async Task CompensationTaskDeclaresItsBuiltTimeoutWaitTicks(double seconds, long expectedTicks)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Wait", TimeoutWaitSeconds = seconds
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(expectedTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), document.RootElement.GetProperty("timeoutResponseApplied").GetProperty("waitTicks").GetString());
        Assert.Equal(expectedTicks, Assert.IsType<WaitTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).WaitingTime.Value.Ticks);
    }

    /// <summary>Leaves an inactive wait field unacknowledged in Reconcile mode.</summary>
    [Fact]
    public async Task CompensationTaskReconcileResponseHasNoEffectiveWaitTicks()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Reconcile", TimeoutWaitSeconds = double.MaxValue
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("timeoutResponseApplied").GetProperty("waitTicks").ValueKind);
    }

    /// <summary>Distinguishes policy removal from inactive response configuration.</summary>
    [Fact]
    public async Task CompensationTaskDisabledTimeoutHasNoEffectiveResponse()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old"); task.TimeoutPolicy = new TimeoutPolicy { Timeout = Duration.FromSeconds(5) };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = false, TimeoutAction = "inactive", TimeoutWaitSeconds = double.MaxValue
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutResponseApplied");
        Assert.False(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal("", applied.GetProperty("behavior").GetString());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("action").ValueKind);
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("waitTicks").ValueKind);
        Assert.Null(task.TimeoutPolicy);
    }

    /// <summary>Preserves the selected action and built wait duration across caller and model mutation.</summary>
    [Fact]
    public async Task CompensationTaskTimeoutResponseRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Wait", TimeoutAction = "Continue", TimeoutWaitSeconds = 3.125
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.TimeoutAction = "Compensate"; request.TimeoutWaitSeconds = 99; request.HasTimeoutPolicy = false; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var response = Assert.IsType<WaitTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy);
            response.OrchestrationAction = OrchestrationActionOnTimeout.Block; response.WaitingTime = Duration.FromSeconds(77);
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutResponseApplied");
        Assert.Equal("Continue", applied.GetProperty("action").GetString());
        Assert.Equal("31250000", applied.GetProperty("waitTicks").GetString());
    }

    /// <summary>Confirms built timeout mode and its applicable failure-code scope across create and edit.</summary>
    [Theory]
    [InlineData("Fail", "Fail", false)]
    [InlineData("Wait", "Wait", true)]
    [InlineData("Reconcile", "Reconcile", false)]
    [InlineData("unknown", "Fail", true)]
    [InlineData("999", "Fail", false)]
    public async Task CompensationTaskDeclaresItsBuiltTimeoutBehavior(string selection, string expected, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = selection, TimeoutFailErrorCode = " explicit code "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutBehaviorApplied");
        Assert.Equal("compensation-task-timeout-behavior-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal(expected, applied.GetProperty("behavior").GetString());
        Assert.Equal(expected, Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehavior.ToString());
        if (expected == "Fail") Assert.Equal(" explicit code ", applied.GetProperty("failureCode").GetString());
        else Assert.Equal(JsonValueKind.Null, applied.GetProperty("failureCode").ValueKind);
    }

    /// <summary>Preserves explicit failure text and the existing .NET whitespace fallback.</summary>
    [Theory]
    [InlineData("", "TIMEOUT")]
    [InlineData(" ", "TIMEOUT")]
    [InlineData("\u0085\t", "TIMEOUT")]
    [InlineData(" \u3000 ", "TIMEOUT")]
    [InlineData("\uFEFF", "\uFEFF")]
    [InlineData(" explicit code ", " explicit code ")]
    public async Task CompensationTaskTimeoutReceiptConfirmsTheBuiltFailureCode(string code, string expected)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Fail", TimeoutFailErrorCode = code
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(expected, document.RootElement.GetProperty("timeoutBehaviorApplied").GetProperty("failureCode").GetString());
        Assert.Equal(expected, Assert.IsType<FailTimeoutBehaviorPolicy>(Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.TimeoutBehaviorPolicy).ErrorCode);
    }

    /// <summary>Leaves inactive timeout mode and failure-code inputs unacknowledged after policy removal.</summary>
    [Fact]
    public async Task CompensationTaskDisabledTimeoutHasNoEffectiveBehaviorOrFailureCode()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old"); task.TimeoutPolicy = new TimeoutPolicy { Timeout = Duration.FromSeconds(5) };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = false, TimeoutBehavior = "inactive", TimeoutFailErrorCode = "retained raw"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutBehaviorApplied");
        Assert.False(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal("", applied.GetProperty("behavior").GetString());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("failureCode").ValueKind);
        Assert.Null(task.TimeoutPolicy);
    }

    /// <summary>Retains the captured built mode and failure text across caller and repository changes.</summary>
    [Fact]
    public async Task CompensationTaskTimeoutBehaviorReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutBehavior = "Fail", TimeoutFailErrorCode = " original "
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.TimeoutBehavior = "Wait"; request.TimeoutFailErrorCode = "changed"; request.HasTimeoutPolicy = false; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var policy = Assert.Single(stage.TaskDefinitions).TimeoutPolicy!;
            policy.TimeoutBehavior = TimeoutBehavior.Reconcile;
            Assert.IsType<FailTimeoutBehaviorPolicy>(policy.TimeoutBehaviorPolicy).ErrorCode = "repository-mutation";
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutBehaviorApplied");
        Assert.Equal("Fail", applied.GetProperty("behavior").GetString());
        Assert.Equal(" original ", applied.GetProperty("failureCode").GetString());
    }

    /// <summary>Confirms built timeout ticks after the existing minimum and duration conversion.</summary>
    [Theory]
    [InlineData(-3d, 10000000L)]
    [InlineData(0d, 10000000L)]
    [InlineData(1.23456789d, 12345678L)]
    [InlineData(100000000000.00002d, 1000000000000000128L)]
    [InlineData(922337203685.4775d, long.MaxValue)]
    public async Task CompensationTaskDeclaresItsBuiltTimeoutTicks(double seconds, long expectedTicks)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutSeconds = seconds
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutApplied");
        Assert.Equal("compensation-task-timeout-duration-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal(expectedTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), applied.GetProperty("timeoutTicks").GetString());
        Assert.Equal(expectedTicks, Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.Timeout.Value.Ticks);
    }

    /// <summary>Leaves inactive timeout controls unacknowledged when removing an existing policy.</summary>
    [Fact]
    public async Task CompensationTaskDisabledTimeoutHasNoEffectiveTicks()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old"); task.TimeoutPolicy = new TimeoutPolicy { Timeout = Duration.FromSeconds(5) };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = false, TimeoutSeconds = double.MaxValue
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("timeoutApplied");
        Assert.False(applied.GetProperty("hasTimeoutPolicy").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("timeoutTicks").ValueKind);
        Assert.Null(task.TimeoutPolicy);
    }

    /// <summary>Retains the original timeout selection and built snapshot across repository awaits.</summary>
    [Fact]
    public async Task CompensationTaskTimeoutReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasTimeoutPolicy = true, TimeoutSeconds = 3.125
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.TimeoutSeconds = 99; request.HasTimeoutPolicy = false; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        { Assert.Single(stage.TaskDefinitions).TimeoutPolicy!.Timeout = Duration.FromSeconds(77); return Task.CompletedTask; });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal("31250000", document.RootElement.GetProperty("timeoutApplied").GetProperty("timeoutTicks").GetString());
    }

    /// <summary>Confirms the built ordered code selection with the server's existing normalization.</summary>
    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("", new string[0])]
    [InlineData(" , \t,\r\n", new string[0])]
    [InlineData(" transient,PERMANENT,TRANSIENT,, permanent,final ", new[] { "transient", "PERMANENT", "final" })]
    [InlineData("\u0085 recover\u00a0, recover,\u2003next\u3000", new[] { "recover", "next" })]
    [InlineData("\uFEFFrecover, recover", new[] { "\uFEFFrecover", "recover" })]
    [InlineData("å,Å,ß,SS,ss", new[] { "å", "ß", "SS" })]
    public async Task CompensationTaskDeclaresItsBuiltOrderedRetryCodes(string? selection, string[] expected)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryableErrorCodes = selection!
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryCodesApplied");
        Assert.Equal("compensation-task-retry-codes-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(expected, applied.GetProperty("codes").EnumerateArray().Select(code => code.GetString()));
        Assert.Equal(expected, Assert.Single(stage.TaskDefinitions).RetryPolicy!.RetryableErrorCodes);
    }

    /// <summary>Distinguishes a removed policy from an enabled empty code selection.</summary>
    [Fact]
    public async Task CompensationTaskDisabledRetryCodesHaveNoEffectiveSelection()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old");
        task.RetryPolicy = new RetryPolicy { StrategyType = RetryStrategyType.Fixed, RetryableErrorCodes = new List<string> { "old" } };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = false, RetryableErrorCodes = "inactive,selection"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryCodesApplied");
        Assert.False(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("codes").ValueKind);
        Assert.Null(task.RetryPolicy);
    }

    /// <summary>Preserves the captured list when caller and repository inputs change across awaits.</summary>
    [Fact]
    public async Task CompensationTaskRetryCodesReceiptCopiesTheBuiltListBeforeUpsert()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryableErrorCodes = "first,FIRST, second"
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.RetryableErrorCodes = "changed"; request.HasRetryPolicy = false; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var codes = Assert.Single(stage.TaskDefinitions).RetryPolicy!.RetryableErrorCodes;
            codes.Clear(); codes.Add("repository-mutation");
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryCodesApplied");
        Assert.True(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(new[] { "first", "second" }, applied.GetProperty("codes").EnumerateArray().Select(code => code.GetString()));
    }

    [Theory]
    [InlineData(-3d, 0L)]
    [InlineData(0.00000001d, 0L)]
    [InlineData(0.00000015d, 1L)]
    [InlineData(0.1d, 1000000L)]
    [InlineData(1.23456789d, 12345678L)]
    [InlineData(100000000000.00002d, 1000000000000000128L)]
    [InlineData(922337203685.4775d, long.MaxValue)]
    public async Task CompensationTaskDeclaresItsActualFixedRetryDelayTicks(double seconds, long expectedTicks)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasRetryPolicy = true, RetryDelaySeconds = seconds
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryDelayApplied");
        Assert.Equal("compensation-task-retry-delay-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(expectedTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), applied.GetProperty("delayTicks").GetString());
        Assert.Equal(expectedTicks, Assert.IsType<FixedRetryStrategy>(Assert.Single(stage.TaskDefinitions).RetryPolicy!.Strategy).Delay.Value.Ticks);
    }

    [Fact]
    public async Task CompensationTaskDisabledRetryDelayHasNoEffectiveTicks()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = CreateCompensationTask(stage, "old");
        task.RetryPolicy = new RetryPolicy { StrategyType = RetryStrategyType.Fixed, Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(5) } };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = false, RetryDelaySeconds = double.MaxValue
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryDelayApplied");
        Assert.False(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("delayTicks").ValueKind);
        Assert.Null(task.RetryPolicy);
    }

    [Fact]
    public async Task CompensationTaskRetryDelayReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryDelaySeconds = 3.125
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.RetryDelaySeconds = 99; request.HasRetryPolicy = false; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Assert.IsType<FixedRetryStrategy>(Assert.Single(stage.TaskDefinitions).RetryPolicy!.Strategy).Delay = Duration.FromSeconds(77);
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal("31250000", document.RootElement.GetProperty("retryDelayApplied").GetProperty("delayTicks").GetString());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task CompensationTaskDeclaresItsAppliedRetryControls(bool enabled, bool stop, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        if (task is not null) task.RetryPolicy = new RetryPolicy { StrategyType = RetryStrategyType.Fixed, MaxRetries = 9, StopOnNonRetryableError = true };
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = enabled, RetryMaxRetries = 3, RetryStopOnNonRetryableError = stop
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryApplied");
        Assert.Equal("compensation-task-retry-controls-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(enabled, applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(enabled ? "Fixed" : "", applied.GetProperty("strategyType").GetString());
        if (enabled)
        {
            Assert.Equal(3, applied.GetProperty("maxRetries").GetInt32());
            Assert.Equal(stop, applied.GetProperty("stopOnNonRetryableError").GetBoolean());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, applied.GetProperty("maxRetries").ValueKind);
            Assert.Equal(JsonValueKind.Null, applied.GetProperty("stopOnNonRetryableError").ValueKind);
            Assert.Null(Assert.Single(stage.TaskDefinitions).RetryPolicy);
        }
    }

    [Fact]
    public async Task CompensationTaskRetryControlsReceiptRetainsTheNonnegativeRetryCount()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryMaxRetries = -5
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal(0, document.RootElement.GetProperty("retryApplied").GetProperty("maxRetries").GetInt32());
    }

    [Fact]
    public async Task CompensationTaskRetryControlsReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryMaxRetries = 3, RetryStopOnNonRetryableError = true
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.HasRetryPolicy = false; request.RetryMaxRetries = 8; request.RetryStopOnNonRetryableError = false;
            return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var retry = Assert.Single(stage.TaskDefinitions).RetryPolicy!;
            retry.MaxRetries = 99; retry.StopOnNonRetryableError = false; retry.StrategyType = (RetryStrategyType)99;
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("retryApplied");
        Assert.True(applied.GetProperty("hasRetryPolicy").GetBoolean());
        Assert.Equal(3, applied.GetProperty("maxRetries").GetInt32());
        Assert.Equal("Fixed", applied.GetProperty("strategyType").GetString());
        Assert.True(applied.GetProperty("stopOnNonRetryableError").GetBoolean());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompensationTaskDeclaresItsEffectiveMessagingDestination(bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = " commands.recover ", RoutingScope = " original-scope ", MessagingVersion = "002.03.0004"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("messagingApplied");
        Assert.Equal("compensation-task-messaging-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal("commands.recover", applied.GetProperty("topic").GetString());
        Assert.Equal("original-scope", applied.GetProperty("routingScope").GetString());
        Assert.Equal("2.3.4", applied.GetProperty("messagingVersion").GetString());
    }

    [Theory]
    [InlineData(null, "1.0.0")]
    [InlineData("invalid", "1.0.0")]
    [InlineData("-1.2.3", "0.2.3")]
    public async Task CompensationTaskMessagingReceiptRetainsLegacyVersionAndBlankScopeRules(string? version, string expected)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", RoutingScope = " ", MessagingVersion = version
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("messagingApplied");
        Assert.Equal(JsonValueKind.Null, applied.GetProperty("routingScope").ValueKind);
        Assert.Equal(expected, applied.GetProperty("messagingVersion").GetString());
    }

    [Fact]
    public async Task CompensationTaskMessagingReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = " commands.original ", RoutingScope = " original-scope ", MessagingVersion = "2.3.4"
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.Topic = "commands.later"; request.RoutingScope = "later-scope"; request.MessagingVersion = "5.0.0";
            return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
            configuration.Topic = "commands.upsert"; configuration.RoutingScope = "upsert-scope"; configuration.Version = new SemanticVersion(9, 0, 0);
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("messagingApplied");
        Assert.Equal("commands.original", applied.GetProperty("topic").GetString());
        Assert.Equal("original-scope", applied.GetProperty("routingScope").GetString());
        Assert.Equal("2.3.4", applied.GetProperty("messagingVersion").GetString());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public async Task CompensationTaskDeclaresItsEffectivePayloadValidation(bool requestEnabled, bool responseEnabled, bool editing)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover",
            HasRequestValidation = requestEnabled, RequestValidationDsl = " request original ", RequestValidationErrorCode = " REQUEST_INVALID ",
            HasResponseValidation = responseEnabled, ResponseValidationDsl = " response original ", ResponseValidationErrorCode = " RESPONSE_INVALID "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("validationApplied");
        Assert.Equal("compensation-task-validation-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(requestEnabled, applied.GetProperty("hasRequestValidation").GetBoolean());
        Assert.Equal(requestEnabled ? " request original " : "", applied.GetProperty("requestValidationDsl").GetString());
        Assert.Equal(requestEnabled ? "REQUEST_INVALID" : "", applied.GetProperty("requestValidationErrorCode").GetString());
        Assert.Equal(responseEnabled, applied.GetProperty("hasResponseValidation").GetBoolean());
        Assert.Equal(responseEnabled ? " response original " : "", applied.GetProperty("responseValidationDsl").GetString());
        Assert.Equal(responseEnabled ? "RESPONSE_INVALID" : "", applied.GetProperty("responseValidationErrorCode").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task CompensationTaskPayloadValidationRetainsBlankDslAndLegacyErrorFallback(string? dsl)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasRequestValidation = true, RequestValidationDsl = dsl, RequestValidationErrorCode = " ",
            HasResponseValidation = true, ResponseValidationDsl = dsl, ResponseValidationErrorCode = null
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("validationApplied");
        Assert.Equal(dsl ?? "", applied.GetProperty("requestValidationDsl").GetString());
        Assert.Equal(dsl ?? "", applied.GetProperty("responseValidationDsl").GetString());
        Assert.Equal("TriggerValidationFailed", applied.GetProperty("requestValidationErrorCode").GetString());
        Assert.Equal("TriggerValidationFailed", applied.GetProperty("responseValidationErrorCode").GetString());
        var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
        Assert.NotNull(configuration.RequestValidation); Assert.NotNull(configuration.ResponseValidation);
    }

    [Fact]
    public async Task CompensationTaskPayloadValidationReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasRequestValidation = true, RequestValidationDsl = " request original ", RequestValidationErrorCode = " REQUEST_ORIGINAL ",
            HasResponseValidation = true, ResponseValidationDsl = " response original ", ResponseValidationErrorCode = " RESPONSE_ORIGINAL "
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.HasRequestValidation = false; request.RequestValidationDsl = "request later"; request.RequestValidationErrorCode = "REQUEST_LATER";
            request.HasResponseValidation = false; request.ResponseValidationDsl = "response later"; request.ResponseValidationErrorCode = "RESPONSE_LATER";
            return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
            configuration.HasRequestValidation = false; configuration.RequestValidation!.ErrorCode = "REQUEST_UPSERT";
            Assert.IsType<DslValidationConfiguration>(configuration.RequestValidation.Configuration).Dsl = "request upsert";
            configuration.HasResponseValidation = false; configuration.ResponseValidation!.ErrorCode = "RESPONSE_UPSERT";
            Assert.IsType<DslValidationConfiguration>(configuration.ResponseValidation.Configuration).Dsl = "response upsert";
            return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("validationApplied");
        Assert.True(applied.GetProperty("hasRequestValidation").GetBoolean());
        Assert.True(applied.GetProperty("hasResponseValidation").GetBoolean());
        Assert.Equal(" request original ", applied.GetProperty("requestValidationDsl").GetString());
        Assert.Equal(" response original ", applied.GetProperty("responseValidationDsl").GetString());
        Assert.Equal("REQUEST_ORIGINAL", applied.GetProperty("requestValidationErrorCode").GetString());
        Assert.Equal("RESPONSE_ORIGINAL", applied.GetProperty("responseValidationErrorCode").GetString());
    }

    [Fact]
    public async Task CompensationTaskConfigurationRetainsTheRequestCapturedBeforeLookup()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = " commands.original ", RoutingScope = " original-scope ", MessagingVersion = "2.0.0" };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.Topic = "commands.later"; request.RoutingScope = "later-scope"; request.MessagingVersion = "3.0.0"; return Task.FromResult(plan); });
        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        var configuration = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(stage.TaskDefinitions).Configuration);
        Assert.Equal("commands.original", configuration.Topic);
        Assert.Equal("original-scope", configuration.RoutingScope);
        Assert.Equal(new SemanticVersion(2, 0, 0), configuration.Version);
    }

    [Fact]
    public async Task CompensationTaskRelationsRetainTheCopiedSelectionAcrossLookup()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var original = Id.New(); var later = Id.New();
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover", Relations = [$"Task:{original}"] };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.Relations.Clear(); request.Relations.Add($"Stage:{later}"); return Task.FromResult(plan); });
        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        var relation = Assert.Single(plan.Relations);
        Assert.Equal(ForwardElementType.Task, relation.ForwardElementType);
        Assert.Equal(original, relation.ForwardElementId);
        Assert.Equal($"Stage:{later}", Assert.Single(request.Relations));
    }

    [Fact]
    public async Task CompensationTaskRetryPolicyRetainsItsCapturedInputAcrossLookup()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover", HasRetryPolicy = true, RetryMaxRetries = 2, RetryStopOnNonRetryableError = true };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.HasRetryPolicy = false; request.RetryMaxRetries = 9; request.RetryStopOnNonRetryableError = false; return Task.FromResult(plan); });
        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        var retry = Assert.Single(stage.TaskDefinitions).RetryPolicy;
        Assert.NotNull(retry); Assert.Equal(2, retry.MaxRetries); Assert.True(retry.StopOnNonRetryableError);
    }

    [Theory]
    [InlineData(false, "FireAndForget", "Stop")]
    [InlineData(true, "FireAndForget", "Continue")]
    [InlineData(false, "FireAndWaitCallback", "Stop")]
    [InlineData(true, "FireAndWaitCallback", "Continue")]
    public async Task CompensationTaskDeclaresItsAppliedDispatchAndErrorPolicy(bool editing, string dispatch, string onError)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = "recovery.key", Topic = "commands.recover", DispatchType = dispatch, OnErrorPolicy = onError
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("executionApplied");
        Assert.Equal("compensation-task-execution-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(dispatch, applied.GetProperty("dispatchType").GetString());
        Assert.Equal(onError, applied.GetProperty("onErrorPolicy").GetString());
        Assert.Equal(dispatch, Assert.Single(stage.TaskDefinitions).DispatchType.ToString());
        Assert.Equal(onError, Assert.Single(stage.TaskDefinitions).OnErrorPolicy.ToString());
    }

    [Fact]
    public async Task CompensationTaskDispatchReceiptRetainsLegacyEnumFallbacks()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", DispatchType = "Unknown", OnErrorPolicy = "Unknown"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("executionApplied");
        Assert.Equal("FireAndForget", applied.GetProperty("dispatchType").GetString());
        Assert.Equal("Stop", applied.GetProperty("onErrorPolicy").GetString());
    }

    [Fact]
    public async Task CompensationTaskDispatchReceiptRetainsItsCapturedScopeAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            Key = "recovery.key", Topic = "commands.recover", DispatchType = "FireAndWaitCallback", OnErrorPolicy = "Continue"
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.DispatchType = "FireAndForget"; request.OnErrorPolicy = "Stop"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var task = Assert.Single(stage.TaskDefinitions); task.DispatchType = TaskDispatchType.FireAndForget;
            task.OnErrorPolicy = OnErrorPolicy.Stop; return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("executionApplied");
        Assert.Equal("FireAndWaitCallback", applied.GetProperty("dispatchType").GetString());
        Assert.Equal("Continue", applied.GetProperty("onErrorPolicy").GetString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompensationTaskDeclaresItsEffectiveConditionAndTransformation(bool conditioned, bool transformed)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasExecutionCondition = conditioned, ConditionExpression = " payload.ok ", HasTransformation = transformed, TransformationDsl = " map original "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("gateApplied");
        Assert.Equal("compensation-task-gates-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal(conditioned, applied.GetProperty("hasExecutionCondition").GetBoolean());
        Assert.Equal(conditioned ? " payload.ok " : "", applied.GetProperty("conditionExpression").GetString());
        Assert.Equal(transformed, applied.GetProperty("hasTransformation").GetBoolean());
        Assert.Equal(transformed ? " map original " : "", applied.GetProperty("transformationDsl").GetString());
    }

    [Fact]
    public async Task CompensationTaskGateReceiptRetainsExistingBlankDslSemantics()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasExecutionCondition = true, ConditionExpression = " ", HasTransformation = true, TransformationDsl = " "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("gateApplied");
        Assert.Equal("true", applied.GetProperty("conditionExpression").GetString());
        Assert.True(applied.GetProperty("hasTransformation").GetBoolean());
        Assert.Equal("", applied.GetProperty("transformationDsl").GetString());
        Assert.Null(Assert.Single(stage.TaskDefinitions).Transformation);
    }

    [Fact]
    public async Task CompensationTaskGateReceiptRetainsItsScopeAcrossRequestAndModelMutation()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover",
            HasExecutionCondition = true, ConditionExpression = " payload.ok ", HasTransformation = true, TransformationDsl = " map original "
        };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.HasExecutionCondition = false; request.ConditionExpression = "false";
            request.HasTransformation = false; request.TransformationDsl = "map later"; return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var task = Assert.Single(stage.TaskDefinitions); task.HasExecutionCondition = false; task.ExecutionCondition = null;
            task.HasTransformation = false; task.Transformation = null; return Task.CompletedTask;
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("gateApplied");
        Assert.True(applied.GetProperty("hasExecutionCondition").GetBoolean());
        Assert.Equal(" payload.ok ", applied.GetProperty("conditionExpression").GetString());
        Assert.True(applied.GetProperty("hasTransformation").GetBoolean());
        Assert.Equal(" map original ", applied.GetProperty("transformationDsl").GetString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompensationTaskDeclaresItsAppliedOverview(bool editing, bool enabled)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var task = editing ? CreateCompensationTask(stage, "old") : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), TaskId = task?.Id.ToString() ?? "",
            Key = " recovery.key ", Name = enabled ? " " : " Recovery ", Notes = " Notes ", IsEnabled = enabled, Topic = "commands.recover"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("compensation-task-overview-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(Assert.Single(stage.TaskDefinitions).Id.ToString(), applied.GetProperty("id").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal("recovery.key", applied.GetProperty("key").GetString());
        Assert.Equal(enabled ? "recovery.key" : "Recovery", applied.GetProperty("name").GetString());
        Assert.Equal("Notes", applied.GetProperty("notes").GetString());
        Assert.Equal("Messaging", applied.GetProperty("taskKind").GetString());
        Assert.Equal(enabled, applied.GetProperty("isEnabled").GetBoolean());
        await context.CompensationPlanRepository.Received(1).Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationTaskOverviewSurvivesRequestAndRepositoryMutationAcrossAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationTaskRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = " original.key ", Name = " Original ", Notes = " Notes ", Topic = "commands.recover" };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.StageId = "wrong-stage"; request.TaskId = "wrong-task"; request.Key = "later.key";
            request.Name = "Later"; request.Notes = "Later notes"; request.IsEnabled = false; return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        { Assert.Single(stage.TaskDefinitions).Name = "Later repository model"; return Task.CompletedTask; });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("original.key", applied.GetProperty("key").GetString());
        Assert.Equal("Original", applied.GetProperty("name").GetString());
        Assert.Equal("Notes", applied.GetProperty("notes").GetString());
        Assert.True(applied.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
    }

    [Fact]
    public async Task CompensationTaskUpsertFailureCannotReturnASuccessReceipt()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("failure")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Page.OnPostSaveCompensationTaskAsync(new VersionDetailsModel.SaveCompensationTaskRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Key = "recovery.key", Topic = "commands.recover" }));
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(false, true, "001.02.3")]
    [InlineData(true, false, "2.0.1")]
    [InlineData(true, true, "1.0.0")]
    public async Task TriggerEditorDeclaresItsAppliedEventSource(bool editing, bool validation, string version)
    {
        var context = CreateContext();
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerId = editing ? "trigger-1" : "", Key = "sales.created", EventTopic = " events.sales.created ", EventVersion = version,
            HasEventValidation = validation, EventValidationDsl = " payload.ok ", EventValidationErrorCode = " Rejected "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("eventApplied");
        Assert.Equal("forward-trigger-event-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal("version-1", applied.GetProperty("versionId").GetString());
        Assert.Equal("events.sales.created", applied.GetProperty("topic").GetString());
        Assert.Equal(version == "" ? "1.0.0" : version == "001.02.3" ? "1.2.3" : version, applied.GetProperty("eventVersion").GetString());
        Assert.Equal(validation, applied.GetProperty("hasValidation").GetBoolean());
        Assert.Equal(validation ? " payload.ok " : "", applied.GetProperty("validationDsl").GetString());
        Assert.Equal(validation ? "Rejected" : "", applied.GetProperty("validationErrorCode").GetString());
    }

    [Fact]
    public async Task TriggerEventReceiptUsesCapturedChannelValuesAcrossServiceAwaits()
    {
        var context = CreateContext(); var existing = CreateTrigger();
        var request = new VersionDetailsModel.UpsertTriggerInput
        { TriggerId = "trigger-1", Key = "original.key", EventTopic = " events.original ", EventVersion = "2.0.0", HasEventValidation = true, EventValidationDsl = " payload.ok ", EventValidationErrorCode = " " };
        context.TriggerService.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { request.EventTopic = "later"; request.EventVersion = "3.0.0"; request.HasEventValidation = false; request.EventValidationDsl = "false"; return Task.FromResult(existing); });
        context.TriggerService.Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var channel = Assert.IsType<EventTriggerChannel>(call.Arg<UpdateTriggerBindingCommand>().TriggerChannel);
            Assert.Equal("events.original", channel.Topic); Assert.Equal("2.0.0", channel.Version.ToString()); Assert.True(channel.HasValidation);
            channel.Topic = "later-model"; channel.Version = new SemanticVersion(4, 0, 0);
            channel.Validation.ErrorCode = "Later";
            Assert.IsType<DslValidationConfiguration>(channel.Validation.Configuration).Dsl = "false";
            return Task.FromResult(true);
        });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("eventApplied");
        Assert.Equal("events.original", applied.GetProperty("topic").GetString());
        Assert.Equal("2.0.0", applied.GetProperty("eventVersion").GetString());
        Assert.True(applied.GetProperty("hasValidation").GetBoolean());
        Assert.Equal(" payload.ok ", applied.GetProperty("validationDsl").GetString());
        Assert.Equal("TriggerValidationFailed", applied.GetProperty("validationErrorCode").GetString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TriggerEditorDeclaresItsAppliedOverviewScope(bool editing, bool enabled)
    {
        var context = CreateContext();
        context.TriggerService.Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult("created-trigger"));
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerId = editing ? "trigger-1" : "", Key = "sales.created", TriggerType = "Event",
            Description = " Description ", IsEnabled = enabled, EventTopic = "events.sales.created", EventVersion = "1.0.0"
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("forward-trigger-overview-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(editing ? "trigger-1" : "created-trigger", applied.GetProperty("id").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal("version-1", applied.GetProperty("versionId").GetString());
        Assert.Equal("sales.created", applied.GetProperty("key").GetString());
        Assert.Equal("Event", applied.GetProperty("triggerType").GetString());
        Assert.Equal(" Description ", applied.GetProperty("description").GetString());
        Assert.Equal(enabled, applied.GetProperty("isEnabled").GetBoolean());
        if (editing)
            await context.TriggerService.Received(1).Update(Arg.Is<UpdateTriggerBindingCommand>(command =>
                command.Key == "sales.created" && command.Description == " Description " && command.IsEnabled == enabled), Arg.Any<CancellationToken>());
        else
            await context.TriggerService.Received(1).Create(Arg.Is<CreateTriggerBindingCommand>(command =>
                command.Key == "sales.created" && command.Description == " Description " && command.IsEnabled == enabled), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TriggerEditorCapturesOverviewBeforeLookupAndUpdateAwaits()
    {
        var context = CreateContext(); var existing = CreateTrigger();
        var request = new VersionDetailsModel.UpsertTriggerInput
        { TriggerId = "trigger-1", Key = "original.key", Description = " Original ", EventTopic = "events.original" };
        context.TriggerService.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.TriggerId = "later-trigger"; request.Key = "later.key"; request.Description = "Later";
            request.IsEnabled = false; request.TriggerType = "Unknown"; return Task.FromResult(existing);
        });
        context.TriggerService.Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(_ =>
        { existing.Id = "later-model-id"; return Task.FromResult(true); });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("trigger-1", applied.GetProperty("id").GetString());
        Assert.Equal("original.key", applied.GetProperty("key").GetString());
        Assert.Equal(" Original ", applied.GetProperty("description").GetString());
        Assert.True(applied.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("Event", applied.GetProperty("triggerType").GetString());
        await context.TriggerService.Received(1).Update(Arg.Is<UpdateTriggerBindingCommand>(command =>
            command.Id == "trigger-1" && command.Key == "original.key" && command.Description == " Original "
            && command.IsEnabled && command.TriggerType == TriggerType.Event), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TriggerEditorRejectsAnEditedRecordFromAnotherVersionBeforeMutation()
    {
        var context = CreateContext(); var existing = CreateTrigger(); existing.OrchestrationVersionId = "other-version";
        context.TriggerService.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(existing));
        Assert.IsType<NotFoundResult>(await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", new VersionDetailsModel.UpsertTriggerInput
        { TriggerId = "trigger-1", Key = "sales.created", EventTopic = "events.sales.created" }));
        await context.TriggerService.DidNotReceive().Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>());
        await context.TriggerService.DidNotReceive().Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, false, " ignored ")]
    [InlineData(false, true, " ")]
    [InlineData(true, false, " ignored ")]
    [InlineData(true, true, " payload.ok ")]
    public async Task CompensationStageDeclaresItsAppliedEditableFields(bool editing, bool conditioned, string expression)
    {
        var plan = CreateCompensationPlan();
        var stage = editing ? CreateCompensationStage(plan, "old", 0) : null;
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationStageAsync(new VersionDetailsModel.SaveCompensationStageRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage?.Id.ToString() ?? "",
            Key = " recovery.key ", Name = conditioned ? " " : " Recovery ", Description = " Description ",
            IsEnabled = false, HasExecutionCondition = conditioned, ConditionExpression = expression
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("compensation-stage-fields-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(Assert.Single(plan.StageDefinitions).Id.ToString(), applied.GetProperty("id").GetString());
        Assert.Equal(document.RootElement.GetProperty("id").GetString(), applied.GetProperty("id").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal("recovery.key", applied.GetProperty("key").GetString());
        Assert.Equal(conditioned ? "recovery.key" : "Recovery", applied.GetProperty("name").GetString());
        Assert.Equal("Description", applied.GetProperty("description").GetString());
        Assert.False(applied.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(conditioned, applied.GetProperty("hasExecutionCondition").GetBoolean());
        Assert.Equal(conditioned ? string.IsNullOrWhiteSpace(expression) ? "true" : expression : "", applied.GetProperty("conditionExpression").GetString());
        await context.CompensationPlanRepository.Received(1).Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationStageReceiptRetainsTheSubmittedScopeAcrossRepositoryAwaits()
    {
        var plan = CreateCompensationPlan();
        var request = new VersionDetailsModel.SaveCompensationStageRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), Key = " original.key ", Name = " Original " };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.StageId = "wrong-stage"; request.VersionId = "wrong-version"; request.Key = "later.key"; request.Name = "Later request";
            request.IsEnabled = false; request.HasExecutionCondition = true; request.ConditionExpression = "false";
            return Task.FromResult(plan);
        });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        { Assert.Single(plan.StageDefinitions).Name = "Later repository model"; return Task.CompletedTask; });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationStageAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("Original", applied.GetProperty("name").GetString());
        Assert.Equal("original.key", applied.GetProperty("key").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.True(applied.GetProperty("isEnabled").GetBoolean());
        Assert.False(applied.GetProperty("hasExecutionCondition").GetBoolean());
    }

    [Fact]
    public async Task CompensationStageUpsertFailureCannotReturnASuccessReceipt()
    {
        var plan = CreateCompensationPlan(); var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("failure")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Page.OnPostSaveCompensationStageAsync(new VersionDetailsModel.SaveCompensationStageRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), Key = "recovery.key" }));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, 3)]
    [InlineData(true, null)]
    [InlineData(true, 3)]
    public async Task CompensationGroupDeclaresItsAppliedFieldScope(bool editing, int? limit)
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var group = new CompensationParallelGroupDefinition { Id = Id.New(), CompensationStageDefinitionId = stage.Id };
        if (editing) stage.ParallelGroups.Add(group);
        var context = CreateCompensationContext(plan);
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationParallelGroupAsync(new VersionDetailsModel.SaveCompensationParallelGroupRequest
        {
            OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(),
            GroupId = editing ? group.Id.ToString() : "", Name = " Recovery group ", JoinPolicy = "WaitAll", MaxParallelAgents = limit
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("compensation-group-fields-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(Assert.Single(stage.ParallelGroups).Id.ToString(), applied.GetProperty("id").GetString());
        Assert.Equal(stage.Id.ToString(), applied.GetProperty("stageId").GetString());
        Assert.Equal(plan.OrchestrationVersionId.ToString(), applied.GetProperty("versionId").GetString());
        Assert.Equal("Recovery group", applied.GetProperty("name").GetString());
        Assert.Equal("WaitAll", applied.GetProperty("joinPolicy").GetString());
        Assert.Equal(limit, applied.GetProperty("maxParallelAgents").Deserialize<int?>());
        await context.CompensationPlanRepository.Received(1).Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationGroupReceiptRetainsTheSubmittedScopeAcrossRepositoryAwaits()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var request = new VersionDetailsModel.SaveCompensationParallelGroupRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Name = " Original " };
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.GetByVersionId(plan.OrchestrationVersionId, Arg.Any<CancellationToken>()).Returns(_ =>
        { request.Name = "Later request"; return Task.FromResult(plan); });
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(_ =>
        { Assert.Single(stage.ParallelGroups).Name = "Later repository model"; return Task.CompletedTask; });
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationParallelGroupAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        Assert.Equal("Original", document.RootElement.GetProperty("applied").GetProperty("name").GetString());
    }

    [Fact]
    public async Task CompensationGroupUpsertFailureCannotReturnASuccessReceipt()
    {
        var plan = CreateCompensationPlan(); var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);
        context.CompensationPlanRepository.Upsert(plan, Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("failure")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Page.OnPostSaveCompensationParallelGroupAsync(new VersionDetailsModel.SaveCompensationParallelGroupRequest
        { OrchestrationId = "orch-1", VersionId = plan.OrchestrationVersionId.ToString(), StageId = stage.Id.ToString(), Name = "Group" }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StageSaveDeclaresItsConfirmedNormalizedFieldScope(bool editing, bool conditioned)
    {
        var context = CreateContext();
        context.StageService.Create(Arg.Any<CreateStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult("stage-receipt"));
        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageAsync(new VersionDetailsModel.SaveStageRequest
        {
            VersionId = "version-1", StageId = editing ? "stage-0" : "", Key = " stage.key ", Name = " Stage name ",
            Description = " Description ", IsEnabled = false, HasExecutionCondition = conditioned, ConditionExpression = " "
        }));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("forward-stage-fields-v1", applied.GetProperty("contract").GetString());
        Assert.Equal(editing ? "stage-0" : "stage-receipt", applied.GetProperty("id").GetString());
        Assert.Equal("version-1", applied.GetProperty("versionId").GetString());
        Assert.Equal("stage.key", applied.GetProperty("key").GetString());
        Assert.Equal("Stage name", applied.GetProperty("name").GetString());
        Assert.Equal("Description", applied.GetProperty("description").GetString());
        Assert.False(applied.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(conditioned, applied.GetProperty("hasExecutionCondition").GetBoolean());
        Assert.Equal(conditioned ? "true" : "", applied.GetProperty("conditionExpression").GetString());
        if (editing)
            await context.StageService.Received(1).Update(Arg.Is<UpdateStageDefinitionCommand>(command =>
                command.Key == "stage.key" && command.Name == "Stage name" && command.Description == "Description"), Arg.Any<CancellationToken>());
        else
            await context.StageService.Received(1).Create(Arg.Is<CreateStageDefinitionCommand>(command =>
                command.Key == "stage.key" && command.Name == "Stage name" && command.Description == "Description"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageSaveRejectsAnEditedRecordFromAnotherVersionBeforeMutation()
    {
        var context = CreateContext();
        var stage = CreateStage("stage-0", 0);
        stage.OrchestrationVersionId = "different-version";
        context.StageService.GetById(Arg.Any<GetStageDefinitionByIdQuery>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(stage));

        Assert.IsType<NotFoundResult>(await context.Page.OnPostSaveStageAsync(new VersionDetailsModel.SaveStageRequest
        { VersionId = "version-1", StageId = stage.Id, Key = "stage.key", Name = "Stage" }));

        await context.StageService.DidNotReceive().Update(Arg.Any<UpdateStageDefinitionCommand>(), Arg.Any<CancellationToken>());
        await context.StageService.DidNotReceive().Enable(Arg.Any<EnableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
        await context.StageService.DidNotReceive().Disable(Arg.Any<DisableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageReceiptAndAvailabilityRetainTheCommandSnapshotAcrossAwait()
    {
        var context = CreateContext();
        var request = new VersionDetailsModel.SaveStageRequest
        { VersionId = "version-1", StageId = "stage-0", Key = " original.key ", Name = " Original ", IsEnabled = false };
        context.StageService.Update(Arg.Any<UpdateStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            request.Key = "later.key"; request.Name = "Later"; request.VersionId = "later-version"; request.IsEnabled = true;
            return Task.FromResult(true);
        });

        var result = Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageAsync(request));
        using var document = JsonSerializer.SerializeToDocument(result.Value);
        var applied = document.RootElement.GetProperty("applied");
        Assert.Equal("original.key", applied.GetProperty("key").GetString());
        Assert.Equal("Original", applied.GetProperty("name").GetString());
        Assert.Equal("version-1", applied.GetProperty("versionId").GetString());
        Assert.False(applied.GetProperty("isEnabled").GetBoolean());
        await context.StageService.Received(1).Disable(Arg.Any<DisableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
        await context.StageService.DidNotReceive().Enable(Arg.Any<EnableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("create-empty")]
    [InlineData("update-false")]
    [InlineData("enable-false")]
    [InlineData("disable-false")]
    public async Task StageEditorRejectsUnconfirmedSaveResults(string outcome)
    {
        var context = CreateContext();
        if (outcome == "create-empty") context.StageService.Create(Arg.Any<CreateStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(""));
        if (outcome == "update-false") context.StageService.Update(Arg.Any<UpdateStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        if (outcome == "enable-false") context.StageService.Enable(Arg.Any<EnableStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        if (outcome == "disable-false") context.StageService.Disable(Arg.Any<DisableStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var result = await context.Page.OnPostSaveStageAsync(new VersionDetailsModel.SaveStageRequest
        {
            VersionId = "version-1", StageId = outcome == "create-empty" ? "" : "stage-0",
            Key = "stage.0", Name = "Edited stage", IsEnabled = outcome != "disable-false"
        });

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.False(JsonSerializer.SerializeToDocument(conflict.Value).RootElement.GetProperty("success").GetBoolean());
        Assert.False(JsonSerializer.SerializeToDocument(conflict.Value).RootElement.TryGetProperty("applied", out _));
        if (outcome is "create-empty" or "update-false")
        {
            await context.StageService.DidNotReceive().Enable(Arg.Any<EnableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
            await context.StageService.DidNotReceive().Disable(Arg.Any<DisableStageDefinitionCommand>(), Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TriggerEditorRejectsUnconfirmedSaveResults(bool editing)
    {
        var context = CreateContext();
        context.TriggerService.Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(""));
        context.TriggerService.Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var result = await context.Page.OnPostSaveTriggerAsync("orch-1", "version-1", new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerId = editing ? "trigger-1" : "", Key = "sales.created", TriggerType = "Event",
            EventTopic = "events.sales.created", EventVersion = "1.0.0", IsEnabled = true
        });

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.False(JsonSerializer.SerializeToDocument(conflict.Value).RootElement.GetProperty("success").GetBoolean());
        Assert.False(JsonSerializer.SerializeToDocument(conflict.Value).RootElement.TryGetProperty("applied", out _));
        Assert.False(JsonSerializer.SerializeToDocument(conflict.Value).RootElement.TryGetProperty("eventApplied", out _));
    }

    [Theory]
    [InlineData("RequestDeployment")]
    [InlineData("RequestDeprecation")]
    [InlineData("RequestArchive")]
    public async Task VersionEditorRequestsReviewAsTheAuthenticatedActor(string action)
    {
        var context = CreateContext();
        context.Page.PageContext = new PageContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "hydra-admin")], "host"))
            }
        };

        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostTransitionVersionAsync("orch-1", "version-1", action));

        await context.ReviewService.Received(1).Request(Arg.Is<RequestOrchestrationVersionReviewCommand>(x => x.RequestedBy == "hydra-admin"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ConditionExpressionHandlesMissingUnsupportedAndDslConfigurations()
    {
        var unsupported = new ExecutionCondition
        {
            Engine = EngineType.DSL,
            Configuration = new NonDslConditionConfiguration()
        };
        var dsl = new ExecutionCondition
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration
            {
                Expression = new Expression("payload.accepted == true")
            }
        };

        Assert.Empty(VersionDetailsModel.ConditionExpression(null!));
        Assert.Empty(VersionDetailsModel.ConditionExpression(unsupported));
        Assert.Equal("payload.accepted == true", VersionDetailsModel.ConditionExpression(dsl));
    }

    [Fact]
    public async Task OnGetRedirectsWhenRouteValuesAreMissing()
    {
        var context = CreateContext();

        var result = await context.Page.OnGetAsync("", "version-1");

        Assert.IsType<RedirectToPageResult>(result);
    }

    [Fact]
    public async Task OnGetLoadsDefinitionVersionStagesTaskCountsAndTriggers()
    {
        var context = CreateContext();

        var result = await context.Page.OnGetAsync("orch-1", "version-1");

        Assert.IsType<PageResult>(result);
        Assert.True(context.Page.CanEdit);
        Assert.Equal("Sale Created", context.Page.Orchestration.Name);
        Assert.Equal("1.0.0", context.Page.SelectedVersion.Version);
        Assert.Equal(["stage-0", "stage-1"], context.Page.Stages.Select(x => x.Id));
        Assert.Equal(2, context.Page.StageTaskCounts["stage-0"]);
        Assert.Single(context.Page.TriggerBindings);
    }

    [Fact]
    public void SelectionListsExposeOnlySupportedTriggerAndCompensationValues()
    {
        var page = CreateContext().Page;

        Assert.Equal([TriggerType.Event.ToString()], page.TriggerTypes.Select(x => x.Value));
        Assert.Equal([TaskKind.Messaging.ToString()], page.CompensationTaskKinds.Select(x => x.Value));
        Assert.Equal([TaskDispatchType.FireAndForget.ToString()], page.CompensationDispatchTypes.Select(x => x.Value));
        Assert.Equal([OnErrorPolicy.Stop.ToString(), OnErrorPolicy.Continue.ToString()], page.CompensationOnErrorPolicies.Select(x => x.Value));
        Assert.Equal([RetryStrategyType.Fixed.ToString()], page.RetryStrategyTypes.Select(x => x.Value));
        Assert.NotEmpty(page.TimeoutBehaviors);
        Assert.NotEmpty(page.TimeoutActions);
    }

    [Fact]
    public async Task ConstructorRejectsMissingServicesAndUsesFallbackProviderKey()
    {
        var orchestrationService = Substitute.For<IOrchestrationApplicationService>();
        var versionService = Substitute.For<IOrchestrationVersionApplicationService>();
        var reviewService = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        var stageService = Substitute.For<IStageApplicationService>();
        var taskService = Substitute.For<ITaskApplicationService>();
        var triggerService = Substitute.For<ITriggerBindingApplicationService>();
        var catalog = Substitute.For<ISchemaContractCatalog>();
        catalog.SearchAsync(Arg.Any<SchemaContractCatalogSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<SchemaContractCatalogItem>>([]));
        var options = Options.Create(new OrchestratorDesignWebUIOptions());

        Assert.Equal("orchestrationService", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            null!,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            catalog,
            options)).ParamName);
        Assert.Equal("versionService", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            orchestrationService,
            null!,
            reviewService,
            stageService,
            taskService,
            triggerService,
            catalog,
            options)).ParamName);
        Assert.Equal("stageService", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            null!,
            taskService,
            triggerService,
            catalog,
            options)).ParamName);
        Assert.Equal("taskService", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            null!,
            triggerService,
            catalog,
            options)).ParamName);
        Assert.Equal("triggerBindingService", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            null!,
            catalog,
            options)).ParamName);
        Assert.Equal("schemaContractCatalog", Assert.Throws<ArgumentNullException>(() => new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            null!,
            options)).ParamName);

        var nullOptionsPage = new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            catalog,
            null!);
        await nullOptionsPage.OnGetSchemaContractsAsync("Command", null!, 7, CancellationToken.None);

        await catalog.Received(1).SearchAsync(
            Arg.Is<SchemaContractCatalogSearchRequest>(request =>
                request.ProviderKey == "knowl" &&
                request.ContractKind == SchemaContractKind.Command &&
                request.SearchText == string.Empty &&
                request.Take == 7),
            Arg.Any<CancellationToken>());

        var nullValueOptions = Substitute.For<IOptions<OrchestratorDesignWebUIOptions>>();
        nullValueOptions.Value.Returns((OrchestratorDesignWebUIOptions)null!);
        var nullValuePage = new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            catalog,
            nullValueOptions);
        await nullValuePage.OnGetSchemaContractsAsync("Event", "sale", 3, CancellationToken.None);

        await catalog.Received(1).SearchAsync(
            Arg.Is<SchemaContractCatalogSearchRequest>(request =>
                request.ProviderKey == "knowl" &&
                request.ContractKind == SchemaContractKind.Event &&
                request.SearchText == "sale" &&
                request.Take == 3),
            Arg.Any<CancellationToken>());

        var customProviderPage = new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            catalog,
            Options.Create(new OrchestratorDesignWebUIOptions
            {
                DefaultSchemaRegistryProviderKey = " custom-provider "
            }));
        await customProviderPage.OnGetSchemaContractsAsync("Event", "sale", 9, CancellationToken.None);

        await catalog.Received(1).SearchAsync(
            Arg.Is<SchemaContractCatalogSearchRequest>(request =>
                request.ProviderKey == "custom-provider" &&
                request.ContractKind == SchemaContractKind.Event &&
                request.SearchText == "sale" &&
                request.Take == 9),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnGetReturnsNotFoundWhenVersionCannotBeLoaded()
    {
        var context = CreateContext();
        context.VersionService.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<OrchestrationVersionModel>(null!));

        var result = await context.Page.OnGetAsync("orch-1", "missing");

        Assert.IsType<NotFoundResult>(result);
        Assert.False(context.Page.CanEdit);
    }

    [Fact]
    public async Task OnGetReturnsNotFoundWhenOrchestrationCannotBeLoaded()
    {
        var context = CreateContext();
        context.OrchestrationService.GetById(Arg.Any<GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<OrchestrationDefinitionModel>(null!));

        var result = await context.Page.OnGetAsync("missing-orch", "version-1");

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task TransitionVersionRequestsLifecycleReviewsAndAbandonsDrafts()
    {
        var context = CreateContext();

        foreach (var action in new[] { "RequestDeployment", "RequestDeprecation", "RequestArchive" })
        {
            var result = await context.Page.OnPostTransitionVersionAsync("orch-1", "version-1", action);
            Assert.Equal("/Reviews/Details", Assert.IsType<RedirectToPageResult>(result).PageName);
        }
        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostTransitionVersionAsync("orch-1", "version-1", "Abandon"));

        await context.ReviewService.Received(1).Request(Arg.Is<RequestOrchestrationVersionReviewCommand>(x => x.Operation == OrchestrationVersionReviewOperation.Deploy), Arg.Any<CancellationToken>());
        await context.ReviewService.Received(1).Request(Arg.Is<RequestOrchestrationVersionReviewCommand>(x => x.Operation == OrchestrationVersionReviewOperation.Deprecate), Arg.Any<CancellationToken>());
        await context.ReviewService.Received(1).Request(Arg.Is<RequestOrchestrationVersionReviewCommand>(x => x.Operation == OrchestrationVersionReviewOperation.Archive), Arg.Any<CancellationToken>());
        await context.VersionService.Received(1).Abandon(Arg.Any<AbandonOrchestrationVersionCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransitionVersionSurfacesFriendlyDslErrors()
    {
        var context = CreateContext();
        context.ReviewService.Request(Arg.Any<RequestOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new OrchestrationArtifactDslValidationException(
                "stage:inventories:task:discountstock:transformation",
                "DSL has semantic errors.")));

        var result = await context.Page.OnPostTransitionVersionAsync("orch-1", "version-1", "RequestDeployment", CancellationToken.None);

        Assert.IsType<PageResult>(result);
        Assert.Contains("cannot be published", context.Page.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("stage:inventories:task:discountstock:transformation", context.Page.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransitionVersionSurfacesInvalidOperationAndGenericErrors()
    {
        var invalidOperation = CreateContext();
        invalidOperation.ReviewService.Request(Arg.Any<RequestOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidOperationException("Runtime node credentials are not ready.")));

        var invalidOperationResult = await invalidOperation.Page.OnPostTransitionVersionAsync(
            "orch-1",
            "version-1",
            "RequestDeployment",
            CancellationToken.None);

        var generic = CreateContext();
        generic.ReviewService.Request(Arg.Any<RequestOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new Exception("hidden")));

        var genericResult = await generic.Page.OnPostTransitionVersionAsync(
            "orch-1",
            "version-1",
            "RequestDeployment",
            CancellationToken.None);

        Assert.IsType<PageResult>(invalidOperationResult);
        Assert.Equal("Runtime node credentials are not ready.", invalidOperation.Page.ErrorMessage);
        Assert.IsType<PageResult>(genericResult);
        Assert.Equal("The operation could not be completed. Review the captured data and try again.", generic.Page.ErrorMessage);
    }

    [Fact]
    public async Task UpsertStageCreatesUpdatesAndHandlesInvalidInput()
    {
        var context = CreateContext();
        context.Page.NewStage = new VersionDetailsModel.CreateStageInput
        {
            Key = "fulfillment",
            Name = "Fulfillment",
            Description = "First stage"
        };

        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostUpsertStageAsync("orch-1", "version-1"));
        await context.StageService.Received(1).Create(Arg.Is<CreateStageDefinitionCommand>(x => x.Order == 2), Arg.Any<CancellationToken>());

        context.Page.NewStage = new VersionDetailsModel.CreateStageInput
        {
            StageId = "stage-0",
            Key = "validated",
            Name = "Validated",
            Description = "Updated",
            HasExecutionCondition = false
        };

        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostUpsertStageAsync("orch-1", "version-1"));
        await context.StageService.Received(1).Update(
            Arg.Is<UpdateStageDefinitionCommand>(x =>
                x.Key == "validated" &&
                x.ExecutionCondition != null &&
                x.HasExecutionCondition == false),
            Arg.Any<CancellationToken>());

        var invalid = CreateContext();
        invalid.Page.ModelState.AddModelError("NewStage.Key", "required");
        Assert.IsType<PageResult>(await invalid.Page.OnPostUpsertStageAsync("orch-1", "version-1"));
    }

    [Fact]
    public async Task UpsertStageIgnoresTriggerModelStateErrors()
    {
        var context = CreateContext();
        context.Page.NewStage = new VersionDetailsModel.CreateStageInput
        {
            Key = "capture",
            Name = "Capture"
        };
        context.Page.ModelState.AddModelError("TriggerInput.Key", "The Key field is required.");
        context.Page.ModelState.AddModelError("TriggerInput.EventTopic", "The EventTopic field is required.");

        var result = await context.Page.OnPostUpsertStageAsync("orch-1", "version-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.StageService.Received(1).Create(
            Arg.Is<CreateStageDefinitionCommand>(command => command.Key == "capture"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageEditorConditionDeleteAndReorderHandlersUseApplicationServices()
    {
        var context = CreateContext();

        Assert.IsType<BadRequestResult>(await context.Page.OnGetStageForEditAsync(""));
        Assert.IsType<JsonResult>(await context.Page.OnGetStageForEditAsync("stage-0"));
        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostDeleteStageAsync("orch-1", "version-1", "stage-1"));
        Assert.IsType<BadRequestResult>(await context.Page.OnPostReorderStagesAsync(null!));
        Assert.IsType<JsonResult>(await context.Page.OnPostReorderStagesAsync(new VersionDetailsModel.ReorderStagesRequest
        {
            VersionId = "version-1",
            StageIds = ["stage-1", "stage-0", "missing"]
        }));

        await context.StageService.Received(1).Delete(Arg.Any<DeleteStageDefinitionCommand>(), Arg.Any<CancellationToken>());
        await context.StageService.Received().Reorder(Arg.Is<ReorderStageDefinitionCommand>(x => x.Id == "stage-1" && x.Order == 0), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageEnabledToggleUsesStageLifecycleCommands()
    {
        var context = CreateContext();

        Assert.IsType<BadRequestResult>(await context.Page.OnPostSetStageEnabledAsync(null!));
        Assert.IsType<BadRequestResult>(await context.Page.OnPostSetStageEnabledAsync(new VersionDetailsModel.SetStageEnabledRequest()));
        Assert.IsType<JsonResult>(await context.Page.OnPostSetStageEnabledAsync(new VersionDetailsModel.SetStageEnabledRequest
        {
            StageId = "stage-1",
            IsEnabled = true
        }));
        Assert.IsType<JsonResult>(await context.Page.OnPostSetStageEnabledAsync(new VersionDetailsModel.SetStageEnabledRequest
        {
            StageId = "stage-0",
            IsEnabled = false
        }));

        await context.StageService.Received(1).Enable(
            Arg.Is<EnableStageDefinitionCommand>(command => command.Id == "stage-1"),
            Arg.Any<CancellationToken>());
        await context.StageService.Received(1).Disable(
            Arg.Is<DisableStageDefinitionCommand>(command => command.Id == "stage-0"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageHandlersNormalizeOrderAndRedirectWhenEditedStageIsMissing()
    {
        var context = CreateContext();
        context.StageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>(
            [
                CreateStage("stage-late", 20),
                CreateStage("stage-early", 10)
            ]));

        await InvokePrivateTaskAsync(context.Page, "NormalizeStageOrderAsync", "version-1", CancellationToken.None);

        await context.StageService.Received(1).Update(
            Arg.Is<UpdateStageDefinitionCommand>(command => command.Id == "stage-early" && command.Order == 0),
            Arg.Any<CancellationToken>());
        await context.StageService.Received(1).Update(
            Arg.Is<UpdateStageDefinitionCommand>(command => command.Id == "stage-late" && command.Order == 1),
            Arg.Any<CancellationToken>());

        var alreadyOrdered = CreateContext();
        alreadyOrdered.StageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>(
            [
                CreateStage("stage-0", 0),
                CreateStage("stage-1", 1)
            ]));
        await InvokePrivateTaskAsync(alreadyOrdered.Page, "NormalizeStageOrderAsync", "version-1", CancellationToken.None);
        await alreadyOrdered.StageService.DidNotReceive().Update(
            Arg.Any<UpdateStageDefinitionCommand>(),
            Arg.Any<CancellationToken>());

        context.Page.NewStage = new VersionDetailsModel.CreateStageInput
        {
            StageId = "missing-stage",
            Key = "missing",
            Name = "Missing"
        };
        var result = await context.Page.OnPostUpsertStageAsync("orch-1", "version-1", CancellationToken.None);

        Assert.IsType<RedirectToPageResult>(result);
    }

    [Fact]
    public async Task TriggerHandlersCreateUpdateToggleDeleteAndValidateInput()
    {
        var context = CreateContext();
        context.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "Events.Sales-Sale_Created",
            EventVersion = "1.1.0",
            HasEventSchemaValidation = true,
            EventSchemaContractKey = "sales.sale.created",
            EventSchemaContractVersion = "2.0.0",
            EventSchemaRegistryProviderId = "01JMJGBJ0R7WFN9QBG3CCBEVM1",
            EventSchemaStrictMode = true,
            HasEventValidation = true,
            EventValidationDsl = "$payload.saleId != null",
            EventValidationErrorCode = "SaleInvalid"
        };

        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1"));
        await context.TriggerService.Received(1).Create(
            Arg.Is<CreateTriggerBindingCommand>(x => IsExpectedTriggerCreateCommand(x)),
            Arg.Any<CancellationToken>());

        context.Page.TriggerInput.TriggerId = "trigger-1";
        context.Page.TriggerInput.Description = "updated";
        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1"));
        await context.TriggerService.Received(1).Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>());

        Assert.IsType<RedirectToPageResult>(await context.Page.OnPostDeleteTriggerAsync("orch-1", "version-1", "trigger-1"));
        Assert.IsType<BadRequestResult>(await context.Page.OnPostSetTriggerEnabledAsync(null!));
        Assert.IsType<JsonResult>(await context.Page.OnPostSetTriggerEnabledAsync(new VersionDetailsModel.SetTriggerEnabledRequest { TriggerId = "trigger-1", IsEnabled = false }));
        Assert.IsType<JsonResult>(await context.Page.OnPostSetTriggerEnabledAsync(new VersionDetailsModel.SetTriggerEnabledRequest { TriggerId = "trigger-1", IsEnabled = true }));
        Assert.IsType<BadRequestResult>(await context.Page.OnGetTriggerForEditAsync(""));
        Assert.IsType<JsonResult>(await context.Page.OnGetTriggerForEditAsync("trigger-1"));

        var invalid = CreateContext();
        invalid.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "",
            HasEventSchemaValidation = true,
            EventSchemaContractKey = "",
            EventValidationDsl = ""
        };
        Assert.IsType<PageResult>(await invalid.Page.OnPostUpsertTriggerAsync("orch-1", "version-1"));
        Assert.False(invalid.Page.ModelState.IsValid);
    }

    [Fact]
    public async Task TriggerValidationCapturesOptionalDslCompensationAndProviderErrors()
    {
        var invalid = CreateContext();
        invalid.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "",
            HasEventValidation = true,
            EventValidationDsl = "",
            HasCompensation = true,
            CompensationMessagingTopic = "",
            EventSchemaRegistryProviderId = "not-a-ulid",
            CompensationSchemaRegistryProviderId = "also-not-a-ulid"
        };

        var result = await invalid.Page.OnPostUpsertTriggerAsync("orch-1", "version-1");

        Assert.IsType<PageResult>(result);
        Assert.False(invalid.Page.ModelState.IsValid);
        Assert.True(invalid.Page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventTopic)));
        Assert.True(invalid.Page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventValidationDsl)));
        Assert.True(invalid.Page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.CompensationMessagingTopic)));
        Assert.True(invalid.Page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventSchemaRegistryProviderId)));
        Assert.True(invalid.Page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.CompensationSchemaRegistryProviderId)));
    }

    [Fact]
    public async Task TriggerHandlersCreateCompensationDefinitionWithConditionTransformationAndSchema()
    {
        var context = CreateContext();
        context.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "events.sales.sale.created",
            EventVersion = "1.0.0",
            HasCompensation = true,
            CompensationOnErrorPolicy = OnErrorPolicy.Continue.ToString(),
            CompensationMessagingTopic = "commands.sales.cancel",
            CompensationMessagingVersion = "1.0.0",
            HasCompensationSchemaValidation = true,
            CompensationSchemaContractKey = "commands.sales.cancel",
            CompensationSchemaContractVersion = "1.0.0",
            CompensationSchemaRegistryProviderId = "01JMJGBJ0R7WFN9QBG3CCBEVM1",
            CompensationSchemaStrictMode = true,
            HasCompensationExecutionCondition = true,
            CompensationConditionDslExpression = "",
            HasCompensationTransformation = true,
            CompensationTransformationDsl = "map compensation",
            HasCompensationRetryPolicy = true,
            CompensationRetryMaxRetries = 2,
            CompensationRetryDelaySeconds = 4,
            CompensationRetryableErrorCodes = "TEMP,LOCKED",
            CompensationRetryStopOnNonRetryableError = true,
            HasCompensationTimeoutPolicy = true,
            CompensationTimeoutSeconds = 45,
            CompensationTimeoutBehavior = TimeoutBehavior.Reconcile.ToString(),
            CompensationTimeoutAction = OrchestrationActionOnTimeout.Block.ToString(),
            CompensationTimeoutReconcileRetries = 3,
            CompensationTimeoutReconcileDelaySeconds = 8,
            CompensationTimeoutReconcileRetryableErrorCodes = "TIMEOUT",
            CompensationTimeoutReconcileStopOnNonRetryableError = true
        };

        var result = await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1", CancellationToken.None);

        Assert.IsType<RedirectToPageResult>(result);
        await context.TriggerService.Received(1).Create(
            Arg.Is<CreateTriggerBindingCommand>(command => IsExpectedCompensatingTriggerCreateCommand(command)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpsertTriggerPreservesButterMorphCompensationDefinitionsWhenEditingPolicies()
    {
        var context = CreateContext();
        var existing = CreateTrigger();
        existing.Id = "trigger-preserve";
        existing.CompensationDefinition = new CompensationDefinition
        {
            CompensationTaskKind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndForget,
            OnErrorPolicy = OnErrorPolicy.Stop,
            HasExecutionCondition = true,
            ExecutionCondition = new ExecutionCondition
            {
                Engine = EngineType.DSL,
                Configuration = new DslConditionConfiguration { Expression = new Expression("payload.canUndo") }
            },
            HasTransformation = true,
            Transformation = new TransformationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslTransformationConfiguration { Dsl = "map existing compensation" }
            },
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "commands.old.undo",
                Version = new SemanticVersion(1, 0, 0)
            }
        };
        context.TriggerService.GetById(
                Arg.Is<GetTriggerBindingByIdQuery>(query => query.Id == "trigger-preserve"),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(existing));
        context.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerId = "trigger-preserve",
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "events.sales.sale.created",
            EventVersion = "1.0.0",
            HasCompensation = true,
            CompensationOnErrorPolicy = OnErrorPolicy.Continue.ToString(),
            CompensationMessagingTopic = "commands.sales.cancel",
            CompensationMessagingVersion = "1.0.0",
            HasCompensationExecutionCondition = true,
            CompensationConditionDslExpression = "posted value must not win",
            HasCompensationTransformation = true,
            CompensationTransformationDsl = "posted transform must not win",
            HasCompensationRetryPolicy = true,
            CompensationRetryMaxRetries = 1,
            CompensationRetryDelaySeconds = 2,
            CompensationRetryableErrorCodes = "TEMP"
        };

        var result = await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1", CancellationToken.None);

        Assert.IsType<RedirectToPageResult>(result);
        await context.TriggerService.Received(1).Update(
            Arg.Is<UpdateTriggerBindingCommand>(command => IsExpectedPreservedCompensationUpdate(command)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpsertTriggerIgnoresStageModelStateErrors()
    {
        var context = CreateContext();
        context.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = "events.sales.sale.created",
            EventVersion = "1.0.0",
            EventSchemaContractKey = "events.sales.sale.created",
            EventSchemaContractVersion = "1.0.0"
        };
        context.Page.ModelState.AddModelError("NewStage.Key", "The Key field is required.");
        context.Page.ModelState.AddModelError("NewStage.Name", "The Name field is required.");

        var result = await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1");

        Assert.IsType<RedirectToPageResult>(result);
        await context.TriggerService.Received(1).Create(
            Arg.Is<CreateTriggerBindingCommand>(command => command.Key == "sales.sale.created"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SchemaContractsEndpointReturnsCatalogMatchesForTriggerAutocomplete()
    {
        var context = CreateContext();

        var result = await context.Page.OnGetSchemaContractsAsync("Event", "sale", cancellationToken: CancellationToken.None);

        var document = SerializeJsonResult(result);
        var item = document.RootElement.EnumerateArray().Single();
        Assert.Equal("sales.sale.created", item.GetProperty("contractKey").GetString());
        Assert.Equal("1.0.0", item.GetProperty("contractVersion").GetString());
        Assert.Equal("Event", item.GetProperty("contractKind").GetString());
        await context.SchemaContractCatalog.Received(1).SearchAsync(
            Arg.Is<SchemaContractCatalogSearchRequest>(request =>
                request.ProviderKey == "knowl" &&
                request.ContractKind == SchemaContractKind.Event &&
                request.SearchText == "sale"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SchemaContractsEndpointUsesFallbackDisplayNameAndNullSearchText()
    {
        var context = CreateContext();
        context.SchemaContractCatalog.SearchAsync(Arg.Any<SchemaContractCatalogSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<SchemaContractCatalogItem>>(
            [
                new SchemaContractCatalogItem
                {
                    ProviderKey = "knowl",
                    ContractId = "event-artifact",
                    ContractKey = "events.no.display",
                    ContractVersion = "2.0.0",
                    ContractKind = SchemaContractKind.Event,
                    ContentHash = "event-hash",
                    DisplayName = " "
                }
            ]));

        var result = await context.Page.OnGetSchemaContractsAsync(term: null!, cancellationToken: CancellationToken.None);

        var document = SerializeJsonResult(result);
        var item = document.RootElement.EnumerateArray().Single();
        Assert.Equal("events.no.display v2.0.0", item.GetProperty("displayName").GetString());
        await context.SchemaContractCatalog.Received(1).SearchAsync(
            Arg.Is<SchemaContractCatalogSearchRequest>(request =>
                request.ContractKind == SchemaContractKind.Event &&
                request.SearchText == string.Empty),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TriggerHandlersUseFallbacksAndRedirectWhenEditedTriggerIsMissing()
    {
        var context = CreateContext();
        var triggerTypes = context.Page.TriggerTypes.ToArray();

        Assert.Equal(TriggerType.Event.ToString(), triggerTypes.Single().Value);

        context.Page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerId = "missing-trigger",
            Key = "sales.sale.created",
            TriggerType = "Unknown",
            EventTopic = " events.sales.sale.created ",
            EventVersion = "bad",
            EventSchemaRegistryProviderId = "",
            EventSchemaContractKey = " sales.sale.created ",
            EventSchemaContractVersion = "bad",
            HasEventSchemaValidation = false,
            HasEventValidation = false
        };
        context.TriggerService.GetById(
                Arg.Is<GetTriggerBindingByIdQuery>(query => query.Id == "missing-trigger"),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((TriggerBindingModel)null!));

        var result = await context.Page.OnPostUpsertTriggerAsync("orch-1", "version-1", CancellationToken.None);

        Assert.IsType<RedirectToPageResult>(result);

        var fallbackChannel = InvokePrivateStatic<ITriggerChannel>(
            "BuildTriggerChannel",
            (TriggerType)999,
            context.Page.TriggerInput,
            "not-a-ulid",
            string.Empty);
        var fallbackSchema = InvokePrivateStatic<SchemaBinding>(
            "CreateSchemaBinding",
            " contract ",
            "not-semver",
            "not-a-ulid",
            true,
            true,
            "not-a-ulid",
            " provider ",
            SchemaContractKind.Event);

        var eventChannel = Assert.IsType<EventTriggerChannel>(fallbackChannel);
        Assert.Equal("events.sales.sale.created", eventChannel.Topic);
        Assert.Equal("1.0.0", eventChannel.Version.ToString());
        Assert.Equal("contract", fallbackSchema.ContractKey);
        Assert.Equal("1.0.0", fallbackSchema.ContractVersion.ToString());
        Assert.Equal(" provider ", fallbackSchema.RegistryProviderKey);
    }

    [Fact]
    public void TriggerEditPayloadAndPrivateBuildersCoverNullAndDefaultBranches()
    {
        var emptyPayload = JsonSerializer.SerializeToDocument(InvokePrivateStatic<object>(
            "BuildTriggerEditPayload",
            new TriggerBindingModel
            {
                Id = "trigger-empty",
                OrchestrationVersionId = "version-1",
                Key = null!,
                TriggerType = TriggerType.Event,
                Description = null!,
                TriggerChannel = null!,
                CompensationDefinition = null
            }));
        var partialPayload = JsonSerializer.SerializeToDocument(InvokePrivateStatic<object>(
            "BuildTriggerEditPayload",
            new TriggerBindingModel
            {
                Id = "trigger-partial",
                OrchestrationVersionId = "version-1",
                Key = "trigger.partial",
                TriggerType = TriggerType.Event,
                Description = null!,
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = null!,
                    Version = new SemanticVersion(0, 0, 0),
                    HasSchemaValidation = true,
                    SchemaBinding = new SchemaBinding
                    {
                        ElementType = ElementType.Orchestration,
                        ContractId = Id.New(),
                        ContractKey = "event.partial",
                        ContractVersion = new SemanticVersion(2, 0, 0),
                        RegistryProviderId = default,
                        RegistryProviderKey = "knowl",
                        StrictMode = false
                    },
                    HasValidation = true,
                    Validation = new ValidationDefinition
                    {
                        Engine = EngineType.DSL,
                        ErrorCode = null!,
                        Configuration = null!
                    }
                },
                CompensationDefinition = new CompensationDefinition
                {
                    CompensationTaskKind = TaskKind.Messaging,
                    DispatchType = TaskDispatchType.FireAndForget,
                    HasExecutionCondition = true,
                    ExecutionCondition = null!,
                    HasTransformation = true,
                    Transformation = null!,
                    Configuration = new MessagingTaskConfiguration
                    {
                        Topic = null,
                        Version = new SemanticVersion(0, 0, 0),
                        HasSchemaValidation = true,
                        SchemaBinding = new SchemaBinding
                        {
                            ElementType = ElementType.Orchestration,
                            ContractId = Id.New(),
                            ContractKey = "command.partial",
                            ContractVersion = new SemanticVersion(3, 0, 0),
                            RegistryProviderId = default,
                            RegistryProviderKey = "knowl",
                            StrictMode = true
                        }
                    }
                }
            }));
        var fullPayload = JsonSerializer.SerializeToDocument(InvokePrivateStatic<object>(
            "BuildTriggerEditPayload",
            new TriggerBindingModel
            {
                Id = "trigger-full",
                OrchestrationVersionId = "version-1",
                Key = "trigger.full",
                TriggerType = TriggerType.Event,
                Description = "Full trigger",
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = "events.full",
                    Version = new SemanticVersion(4, 5, 6),
                    HasSchemaValidation = true,
                    SchemaBinding = new SchemaBinding
                    {
                        ElementType = ElementType.Orchestration,
                        ContractId = Id.New(),
                        ContractKey = "event.full",
                        ContractVersion = new SemanticVersion(4, 0, 0),
                        RegistryProviderId = Id.New(),
                        RegistryProviderKey = "knowl",
                        StrictMode = true
                    },
                    HasValidation = true,
                    Validation = new ValidationDefinition
                    {
                        Engine = EngineType.DSL,
                        ErrorCode = "EventRejected",
                        Configuration = new DslValidationConfiguration { Dsl = "$.id != null" }
                    }
                },
                CompensationDefinition = new CompensationDefinition
                {
                    CompensationTaskKind = TaskKind.Messaging,
                    DispatchType = TaskDispatchType.FireAndForget,
                    HasExecutionCondition = true,
                    ExecutionCondition = new ExecutionCondition
                    {
                        Engine = EngineType.DSL,
                        Configuration = new DslConditionConfiguration { Expression = new Expression("payload.ok") }
                    },
                    HasTransformation = true,
                    Transformation = new TransformationDefinition
                    {
                        Engine = EngineType.DSL,
                        Configuration = new DslTransformationConfiguration { Dsl = "map undo" }
                    },
                    Configuration = new MessagingTaskConfiguration
                    {
                        Topic = "commands.full.undo",
                        Version = new SemanticVersion(7, 8, 9),
                        HasSchemaValidation = true,
                        SchemaBinding = new SchemaBinding
                        {
                            ElementType = ElementType.Orchestration,
                            ContractId = Id.New(),
                            ContractKey = "command.full.undo",
                            ContractVersion = new SemanticVersion(7, 0, 0),
                            RegistryProviderId = Id.New(),
                            RegistryProviderKey = "knowl",
                            StrictMode = true
                        }
                    }
                }
            }));
        var disabledCompensation = InvokePrivateStatic<CompensationDefinition?>(
            "BuildTriggerCompensationDefinition",
            new VersionDetailsModel.UpsertTriggerInput { HasCompensation = false },
            "orch-1",
            "knowl");
        var compensationWithoutSchema = InvokePrivateStatic<CompensationDefinition?>(
            "BuildTriggerCompensationDefinition",
            new VersionDetailsModel.UpsertTriggerInput
            {
                HasCompensation = true,
                CompensationMessagingTopic = " commands.undo ",
                CompensationMessagingRoutingScope = " undo-commands ",
                CompensationMessagingVersion = "bad",
                CompensationOnErrorPolicy = OnErrorPolicy.StopAndCompensate.ToString(),
                HasCompensationSchemaValidation = false,
                CompensationSchemaContractKey = "",
                HasCompensationExecutionCondition = true,
                CompensationConditionDslExpression = " ",
                HasCompensationTransformation = true,
                CompensationTransformationDsl = " "
            },
            "orch-1",
            "knowl");
        var compensationWithValidationOnlySchema = InvokePrivateStatic<CompensationDefinition?>(
            "BuildTriggerCompensationDefinition",
            new VersionDetailsModel.UpsertTriggerInput
            {
                HasCompensation = true,
                CompensationMessagingTopic = " commands.validated ",
                CompensationMessagingVersion = "3.2.1",
                CompensationOnErrorPolicy = OnErrorPolicy.Continue.ToString(),
                HasCompensationSchemaValidation = true,
                CompensationSchemaContractKey = " commands.validated ",
                CompensationSchemaContractVersion = "3.2.1",
                CompensationSchemaStrictMode = true,
                HasCompensationExecutionCondition = false,
                HasCompensationTransformation = false
            },
            "orch-1",
            "knowl");
        var validation = InvokePrivateStatic<ValidationDefinition>("BuildValidation", null!, " ");
        var condition = InvokePrivateStatic<ExecutionCondition>("BuildExecutionCondition", " ");
        var resolvedTriggerType = InvokePrivateStatic<TriggerType>("ResolveTriggerType", (TriggerType)999);
        var emptyProvider = InvokePrivateStatic<string>("NormalizeProviderKey", (object?)null!);
        var trimmedProvider = InvokePrivateStatic<string>("NormalizeProviderKey", " custom ");
        var negativeVersion = InvokePrivateStatic<SemanticVersion>(
            "ParseSemanticVersion",
            "-1.2.-3",
            new SemanticVersion(9, 9, 9));

        Assert.Equal(string.Empty, emptyPayload.RootElement.GetProperty("Key").GetString());
        Assert.Equal(string.Empty, emptyPayload.RootElement.GetProperty("Description").GetString());
        Assert.Equal(string.Empty, emptyPayload.RootElement.GetProperty("EventTopic").GetString());
        Assert.Equal("1.0.0", emptyPayload.RootElement.GetProperty("EventVersion").GetString());
        Assert.False(emptyPayload.RootElement.GetProperty("HasEventSchemaValidation").GetBoolean());
        Assert.Equal(string.Empty, emptyPayload.RootElement.GetProperty("EventSchemaRegistryProviderId").GetString());
        Assert.Equal("TriggerValidationFailed", emptyPayload.RootElement.GetProperty("EventValidationErrorCode").GetString());
        Assert.False(emptyPayload.RootElement.GetProperty("HasCompensation").GetBoolean());
        Assert.Equal(OnErrorPolicy.Stop.ToString(), emptyPayload.RootElement.GetProperty("CompensationOnErrorPolicy").GetString());
        Assert.Equal(string.Empty, emptyPayload.RootElement.GetProperty("CompensationMessagingTopic").GetString());
        Assert.Equal("1.0.0", emptyPayload.RootElement.GetProperty("CompensationMessagingVersion").GetString());
        Assert.Equal("event.partial", partialPayload.RootElement.GetProperty("EventSchemaContractKey").GetString());
        Assert.Equal(string.Empty, partialPayload.RootElement.GetProperty("EventSchemaRegistryProviderId").GetString());
        Assert.Equal(string.Empty, partialPayload.RootElement.GetProperty("EventValidationDsl").GetString());
        Assert.Equal("TriggerValidationFailed", partialPayload.RootElement.GetProperty("EventValidationErrorCode").GetString());
        Assert.Equal("command.partial", partialPayload.RootElement.GetProperty("CompensationSchemaContractKey").GetString());
        Assert.Equal(string.Empty, partialPayload.RootElement.GetProperty("CompensationSchemaRegistryProviderId").GetString());
        Assert.Equal("true", partialPayload.RootElement.GetProperty("CompensationConditionDslExpression").GetString());
        Assert.Equal(string.Empty, partialPayload.RootElement.GetProperty("CompensationTransformationDsl").GetString());
        Assert.NotEqual(string.Empty, fullPayload.RootElement.GetProperty("EventSchemaRegistryProviderId").GetString());
        Assert.Equal("$.id != null", fullPayload.RootElement.GetProperty("EventValidationDsl").GetString());
        Assert.Equal("EventRejected", fullPayload.RootElement.GetProperty("EventValidationErrorCode").GetString());
        Assert.NotEqual(string.Empty, fullPayload.RootElement.GetProperty("CompensationSchemaRegistryProviderId").GetString());
        Assert.Equal("payload.ok", fullPayload.RootElement.GetProperty("CompensationConditionDslExpression").GetString());
        Assert.Equal("map undo", fullPayload.RootElement.GetProperty("CompensationTransformationDsl").GetString());
        Assert.Null(disabledCompensation);
        Assert.NotNull(compensationWithoutSchema);
        var messaging = Assert.IsType<MessagingTaskConfiguration>(compensationWithoutSchema!.Configuration);
        Assert.Equal("commands.undo", messaging.Topic);
        Assert.Equal("undo-commands", messaging.RoutingScope);
        Assert.Equal(new SemanticVersion(1, 0, 0), messaging.Version);
        Assert.Null(messaging.SchemaBinding);
        Assert.Equal(OnErrorPolicy.Stop, compensationWithoutSchema.OnErrorPolicy);
        var validationOnlyMessaging = Assert.IsType<MessagingTaskConfiguration>(compensationWithValidationOnlySchema!.Configuration);
        Assert.NotNull(validationOnlyMessaging.SchemaBinding);
        Assert.Equal(OnErrorPolicy.Continue, compensationWithValidationOnlySchema.OnErrorPolicy);
        Assert.Equal("commands.validated", validationOnlyMessaging.SchemaBinding!.ContractKey);
        Assert.True(validationOnlyMessaging.SchemaBinding.StrictMode);
        Assert.True(validationOnlyMessaging.SchemaBinding.IsValidationEnabled);
        Assert.True(compensationWithoutSchema.HasExecutionCondition);
        Assert.Equal("true", ((DslConditionConfiguration)compensationWithoutSchema.ExecutionCondition!.Configuration).Expression.ToString());
        Assert.True(compensationWithoutSchema.HasTransformation);
        Assert.NotNull(compensationWithoutSchema.Transformation);
        Assert.Equal(string.Empty, ((DslTransformationConfiguration)compensationWithoutSchema.Transformation!.Configuration).Dsl);
        Assert.Equal("TriggerValidationFailed", validation.ErrorCode);
        Assert.Equal(string.Empty, ((DslValidationConfiguration)validation.Configuration).Dsl);
        Assert.Equal("true", ((DslConditionConfiguration)condition.Configuration).Expression.ToString());
        Assert.Equal(TriggerType.Event, resolvedTriggerType);
        Assert.Equal("knowl", emptyProvider);
        Assert.Equal("custom", trimmedProvider);
        Assert.Equal(new SemanticVersion(0, 2, 0), negativeVersion);
    }

    [Fact]
    public void AllowedActionsFollowVersionLifecycle()
    {
        var page = CreateContext().Page;

        Assert.Equal(["RequestDeployment", "Abandon"], page.GetAllowedActions(OrchestrationVersionStatus.Draft));
        Assert.Equal(["OpenReview"], page.GetAllowedActions(OrchestrationVersionStatus.PendingDeployment));
        Assert.Equal(["OpenReview"], page.GetAllowedActions(OrchestrationVersionStatus.PendingDeprecation));
        Assert.Equal(["OpenReview"], page.GetAllowedActions(OrchestrationVersionStatus.PendingArchive));
        Assert.Equal(["RequestDeprecation"], page.GetAllowedActions(OrchestrationVersionStatus.Deployed));
        Assert.Equal(["RequestArchive"], page.GetAllowedActions(OrchestrationVersionStatus.Deprecated));
        Assert.Empty(page.GetAllowedActions(OrchestrationVersionStatus.Archived));
    }

    [Fact]
    public void PrivateFallbackHelpersHandleModelLevelErrorsAndSemanticVersionEdges()
    {
        var page = CreateContext().Page;
        InvokePrivateGenericVoid(page, "ValidateInputModel", typeof(ModelLevelInvalidInput), new ModelLevelInvalidInput(), "ModelLevel");

        var blankVersion = InvokePrivateStatic<SemanticVersion>(
            "ParseSemanticVersion",
            "",
            new SemanticVersion(9, 9, 9));
        var invalidVersion = InvokePrivateStatic<SemanticVersion>(
            "ParseSemanticVersion",
            "x.y.z",
            new SemanticVersion(8, 8, 8));
        var blankTransformation = InvokePrivateStatic<TransformationDefinition?>("BuildTransformation", " ");
        var mappedTransformation = InvokePrivateStatic<TransformationDefinition?>("BuildTransformation", "map payload");

        Assert.True(page.ModelState.ContainsKey("ModelLevel"));
        Assert.Equal("9.9.9", blankVersion.ToString());
        Assert.Equal("8.8.8", invalidVersion.ToString());
        Assert.Null(blankTransformation);
        Assert.NotNull(mappedTransformation);
        Assert.IsType<DslTransformationConfiguration>(mappedTransformation!.Configuration);
    }

    [Fact]
    public void PrivateValidationHelperMapsNamedAndFallbackValidationMembers()
    {
        var page = CreateContext().Page;

        InvokePrivateGenericVoid(page, "ValidateInputModel", typeof(MixedMemberInvalidInput), new MixedMemberInvalidInput(), "MixedModel");
        InvokePrivateGenericVoid(page, "ValidateInputModel", typeof(NullMemberInvalidInput), new NullMemberInvalidInput(), "NullMemberModel");

        Assert.True(page.ModelState.ContainsKey("MixedModel.Key"));
        Assert.True(page.ModelState.ContainsKey("MixedModel"));
        Assert.True(page.ModelState.ContainsKey("NullMemberModel"));
        Assert.True(page.ModelState.ContainsKey("NullMemberModel.Key"));
    }

    [Fact]
    public void PrivateTriggerValidationAndPayloadHelpersCoverRemainingBranches()
    {
        var page = CreateContext().Page;
        page.TriggerInput = new VersionDetailsModel.UpsertTriggerInput
        {
            TriggerType = TriggerType.Event.ToString(),
            EventTopic = " ",
            HasEventValidation = true,
            EventValidationDsl = " ",
            HasCompensation = true,
            CompensationMessagingTopic = " ",
            EventSchemaRegistryProviderId = "not-a-ulid"
        };

        InvokePrivate(page, "ValidateTriggerInput");

        var payload = JsonSerializer.SerializeToDocument(InvokePrivateStatic<object>(
            "BuildTriggerEditPayload",
            new TriggerBindingModel
            {
                Id = "trigger-human-compensation",
                Key = null!,
                Description = null!,
                TriggerType = TriggerType.Event,
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = null!,
                    SchemaBinding = new SchemaBinding
                    {
                        ElementType = ElementType.Orchestration,
                        ContractId = Id.New(),
                        ContractKey = null!,
                        RegistryProviderId = default
                    }
                },
                CompensationDefinition = new CompensationDefinition
                {
                    CompensationTaskKind = TaskKind.HumanApproval,
                    Configuration = new HumanApprovalTaskConfiguration(),
                    ExecutionCondition = new ExecutionCondition
                    {
                        Engine = EngineType.DSL,
                        Configuration = null!
                    },
                    Transformation = new TransformationDefinition
                    {
                        Engine = EngineType.DSL,
                        Configuration = null!
                    }
                }
            }));

        Assert.True(page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventTopic)));
        Assert.True(page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventValidationDsl)));
        Assert.True(page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.CompensationMessagingTopic)));
        Assert.True(page.ModelState.ContainsKey(nameof(VersionDetailsModel.UpsertTriggerInput.EventSchemaRegistryProviderId)));
        Assert.Equal(string.Empty, payload.RootElement.GetProperty("Key").GetString());
        Assert.Equal(string.Empty, payload.RootElement.GetProperty("EventTopic").GetString());
        Assert.Equal(string.Empty, payload.RootElement.GetProperty("CompensationMessagingTopic").GetString());
    }

    [Fact]
    public void BuildTriggerEditPayloadIncludesFullCompensationPoliciesAndSchemaBindings()
    {
        var eventRegistryProviderId = new Id(Ulid.Parse("01JMJGBJ0R7WFN9QBG3CCBEVM1"));
        var compensationRegistryProviderId = new Id(Ulid.Parse("01JMJGBJ0R7WFN9QBG3CCBEVM2"));
        var trigger = new TriggerBindingModel
        {
            Id = "trigger-full",
            Key = "sales.sale.created",
            Description = "Sale trigger",
            TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.sales.sale.created",
                Version = new SemanticVersion(2, 1, 0),
                HasSchemaValidation = true,
                HasValidation = true,
                Validation = new ValidationDefinition
                {
                    Engine = EngineType.DSL,
                    ErrorCode = "SaleInvalid",
                    Configuration = new DslValidationConfiguration { Dsl = "$payload.saleId != null" }
                },
                SchemaBinding = new SchemaBinding
                {
                    ElementType = ElementType.Orchestration,
                    ContractId = Id.New(),
                    ContractKey = "events.sales.sale.created",
                    ContractVersion = new SemanticVersion(2, 1, 0),
                    RegistryProviderId = eventRegistryProviderId,
                    StrictMode = true
                }
            },
            CompensationDefinition = new CompensationDefinition
            {
                CompensationTaskKind = TaskKind.Messaging,
                DispatchType = TaskDispatchType.FireAndForget,
                OnErrorPolicy = OnErrorPolicy.Continue,
                HasExecutionCondition = true,
                ExecutionCondition = new ExecutionCondition
                {
                    Engine = EngineType.DSL,
                    Configuration = new DslConditionConfiguration { Expression = new Expression("payload.canUndo") }
                },
                HasTransformation = true,
                Transformation = new TransformationDefinition
                {
                    Engine = EngineType.DSL,
                    Configuration = new DslTransformationConfiguration { Dsl = "map compensation" }
                },
                Configuration = new MessagingTaskConfiguration
                {
                    Topic = "commands.sales.cancel",
                    RoutingScope = "sales-compensation",
                    Version = new SemanticVersion(3, 2, 1),
                    HasSchemaValidation = true,
                    SchemaBinding = new SchemaBinding
                    {
                        ElementType = ElementType.Orchestration,
                        ContractId = Id.New(),
                        ContractKey = "commands.sales.cancel",
                        ContractVersion = new SemanticVersion(3, 2, 1),
                        RegistryProviderId = compensationRegistryProviderId,
                        StrictMode = true
                    }
                },
                RetryPolicy = new RetryPolicy
                {
                    StrategyType = RetryStrategyType.Fixed,
                    MaxRetries = 4,
                    RetryableErrorCodes = ["TEMP", "LOCKED"],
                    StopOnNonRetryableError = true,
                    Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(7) }
                },
                TimeoutPolicy = new TimeoutPolicy
                {
                    Timeout = Duration.FromSeconds(45),
                    TimeoutBehavior = TimeoutBehavior.Reconcile,
                    TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
                    {
                        OrchestrationAction = OrchestrationActionOnTimeout.Block,
                        RetryPolicy = new RetryPolicy
                        {
                            StrategyType = RetryStrategyType.Fixed,
                            MaxRetries = 2,
                            RetryableErrorCodes = ["TIMEOUT"],
                            StopOnNonRetryableError = true,
                            Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(9) }
                        }
                    }
                }
            }
        };

        using var payload = JsonSerializer.SerializeToDocument(InvokePrivateStatic<object>(
            "BuildTriggerEditPayload",
            trigger));
        var root = payload.RootElement;

        Assert.Equal("sales.sale.created", root.GetProperty("Key").GetString());
        Assert.Equal("events.sales.sale.created", root.GetProperty("EventTopic").GetString());
        Assert.Equal("2.1.0", root.GetProperty("EventVersion").GetString());
        Assert.True(root.GetProperty("HasEventSchemaValidation").GetBoolean());
        Assert.Equal(eventRegistryProviderId.ToString(), root.GetProperty("EventSchemaRegistryProviderId").GetString());
        Assert.True(root.GetProperty("EventSchemaStrictMode").GetBoolean());
        Assert.True(root.GetProperty("HasEventValidation").GetBoolean());
        Assert.Equal("$payload.saleId != null", root.GetProperty("EventValidationDsl").GetString());
        Assert.True(root.GetProperty("HasCompensation").GetBoolean());
        Assert.Equal("commands.sales.cancel", root.GetProperty("CompensationMessagingTopic").GetString());
        Assert.Equal("sales-compensation", root.GetProperty("CompensationMessagingRoutingScope").GetString());
        Assert.Equal("3.2.1", root.GetProperty("CompensationMessagingVersion").GetString());
        Assert.True(root.GetProperty("HasCompensationSchemaValidation").GetBoolean());
        Assert.Equal(compensationRegistryProviderId.ToString(), root.GetProperty("CompensationSchemaRegistryProviderId").GetString());
        Assert.True(root.GetProperty("CompensationSchemaStrictMode").GetBoolean());
        Assert.True(root.GetProperty("HasCompensationExecutionCondition").GetBoolean());
        Assert.Equal("payload.canUndo", root.GetProperty("CompensationConditionDslExpression").GetString());
        Assert.True(root.GetProperty("HasCompensationTransformation").GetBoolean());
        Assert.Equal("map compensation", root.GetProperty("CompensationTransformationDsl").GetString());
        Assert.True(root.GetProperty("HasCompensationRetryPolicy").GetBoolean());
        Assert.Equal(4, root.GetProperty("CompensationRetryMaxRetries").GetInt32());
        Assert.Equal("TEMP,LOCKED", root.GetProperty("CompensationRetryableErrorCodes").GetString());
        Assert.True(root.GetProperty("HasCompensationTimeoutPolicy").GetBoolean());
        Assert.Equal(45d, root.GetProperty("CompensationTimeoutSeconds").GetDouble());
        Assert.Equal("Reconcile", root.GetProperty("CompensationTimeoutBehavior").GetString());
        Assert.Equal("Block", root.GetProperty("CompensationTimeoutAction").GetString());
        Assert.Equal(2, root.GetProperty("CompensationTimeoutReconcileRetries").GetInt32());
        Assert.Equal("TIMEOUT", root.GetProperty("CompensationTimeoutReconcileRetryableErrorCodes").GetString());
    }

    [Fact]
    public void PrivatePolicyValidationAndBuildersCoverRetryAndTimeoutBranches()
    {
        var page = CreateContext().Page;

        InvokePrivate(
            page,
            "ValidateRetryPolicy",
            "RetryCount",
            -1,
            "RetryDelay",
            -1d,
            "RetryCodes",
            "");
        InvokePrivate(
            page,
            "ValidateRetryPolicy",
            "RetryCountWithMissingCodes",
            2,
            "RetryDelayValid",
            1d,
            "MissingRetryCodes",
            "");
        InvokePrivate(
            page,
            "ValidateTimeoutPolicy",
            "TimeoutSeconds",
            0d,
            TimeoutBehavior.Reconcile.ToString(),
            "WaitSeconds",
            0d,
            "ReconcileRetries",
            -1,
            "ReconcileDelay",
            -1d,
            "ReconcileCodes",
            "");
        InvokePrivate(
            page,
            "ValidateTimeoutPolicy",
            "TimeoutSecondsValid",
            5d,
            TimeoutBehavior.Reconcile.ToString(),
            "WaitSecondsValid",
            1d,
            "ReconcileRetriesMissingCodes",
            2,
            "ReconcileDelayValid",
            1d,
            "MissingReconcileCodes",
            "");

        var waitTimeout = InvokePrivateStatic<TimeoutPolicy>(
            "BuildTimeoutPolicy",
            0d,
            TimeoutBehavior.Wait.ToString(),
            "",
            0d,
            OrchestrationActionOnTimeout.Continue.ToString(),
            RetryStrategyType.Exponential.ToString(),
            -1,
            -5d,
            "",
            true);
        var reconcileTimeout = InvokePrivateStatic<TimeoutPolicy>(
            "BuildTimeoutPolicy",
            6d,
            TimeoutBehavior.Reconcile.ToString(),
            "",
            1d,
            OrchestrationActionOnTimeout.Block.ToString(),
            RetryStrategyType.Exponential.ToString(),
            3,
            4d,
            "TEMP,LOCKED",
            true);
        var failTimeout = InvokePrivateStatic<TimeoutPolicy>(
            "BuildTimeoutPolicy",
            0d,
            "Unknown",
            " ",
            1d,
            "Unknown",
            RetryStrategyType.Fixed.ToString(),
            1,
            1d,
            "TEMP",
            false);

        Assert.True(page.ModelState.ContainsKey("RetryCount"));
        Assert.True(page.ModelState.ContainsKey("RetryDelay"));
        Assert.True(page.ModelState.ContainsKey("MissingRetryCodes"));
        Assert.True(page.ModelState.ContainsKey("TimeoutSeconds"));
        Assert.True(page.ModelState.ContainsKey("WaitSeconds"));
        Assert.True(page.ModelState.ContainsKey("ReconcileRetries"));
        Assert.True(page.ModelState.ContainsKey("ReconcileDelay"));
        Assert.True(page.ModelState.ContainsKey("MissingReconcileCodes"));
        Assert.Equal(TimeoutBehavior.Wait, waitTimeout.TimeoutBehavior);
        Assert.Equal(1d, waitTimeout.Timeout.Value.TotalSeconds);
        Assert.Equal(OrchestrationActionOnTimeout.Continue, ((WaitTimeoutBehaviorPolicy)waitTimeout.TimeoutBehaviorPolicy).OrchestrationAction);
        Assert.Equal(1d, ((WaitTimeoutBehaviorPolicy)waitTimeout.TimeoutBehaviorPolicy).WaitingTime.Value.TotalSeconds);
        Assert.Equal(TimeoutBehavior.Reconcile, reconcileTimeout.TimeoutBehavior);
        var reconcile = Assert.IsType<ReconcileTimeoutBehaviorPolicy>(reconcileTimeout.TimeoutBehaviorPolicy);
        Assert.Equal(OrchestrationActionOnTimeout.Block, reconcile.OrchestrationAction);
        Assert.Equal(RetryStrategyType.Fixed, reconcile.RetryPolicy!.StrategyType);
        Assert.Equal(3, reconcile.RetryPolicy.MaxRetries);
        Assert.Equal(["TEMP", "LOCKED"], reconcile.RetryPolicy.RetryableErrorCodes);
        Assert.True(reconcile.RetryPolicy.StopOnNonRetryableError);
        Assert.Equal(TimeoutBehavior.Fail, failTimeout.TimeoutBehavior);
        Assert.Equal("TIMEOUT", ((FailTimeoutBehaviorPolicy)failTimeout.TimeoutBehaviorPolicy).ErrorCode);
    }

    [Fact]
    public void TriggerCompensationKeepsStoredMappingsWhenTheyAreDisabled()
    {
        var existingCondition = new ExecutionCondition
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression("$trigger.CanUndo") }
        };
        var existingTransformation = new TransformationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration { Dsl = "target { Id: $trigger.Id }" }
        };
        var existing = new CompensationDefinition
        {
            ExecutionCondition = existingCondition,
            Transformation = existingTransformation
        };
        var input = new VersionDetailsModel.UpsertTriggerInput
        {
            HasCompensation = true,
            CompensationMessagingTopic = "commands.undo",
            CompensationMessagingVersion = "1.0.0",
            HasCompensationExecutionCondition = false,
            HasCompensationTransformation = false
        };

        var compensation = InvokePrivateStatic<CompensationDefinition?>(
            "BuildTriggerCompensationDefinition",
            input,
            "orchestration-1",
            "knowl",
            existing);

        Assert.NotNull(compensation);
        Assert.Same(existingCondition, compensation.ExecutionCondition);
        Assert.Same(existingTransformation, compensation.Transformation);
    }

    [Fact]
    public void TimeoutPolicyUsesTheProvidedFailErrorCodeWhenPresent()
    {
        var timeout = InvokePrivateStatic<TimeoutPolicy>(
            "BuildTimeoutPolicy",
            5d,
            "unsupported",
            "CUSTOM_TIMEOUT",
            1d,
            OrchestrationActionOnTimeout.Block.ToString(),
            RetryStrategyType.Fixed.ToString(),
            0,
            0d,
            string.Empty,
            false);

        Assert.Equal("CUSTOM_TIMEOUT", ((FailTimeoutBehaviorPolicy)timeout.TimeoutBehaviorPolicy).ErrorCode);
    }

    [Fact]
    public void PrivateTimeoutResolversCoverPolicyFallbackBranches()
    {
        var waitPolicy = new TimeoutPolicy
        {
            TimeoutBehavior = TimeoutBehavior.Wait,
            TimeoutBehaviorPolicy = new WaitTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Continue,
                WaitingTime = Duration.FromSeconds(22)
            }
        };
        var failPolicy = new TimeoutPolicy
        {
            TimeoutBehavior = TimeoutBehavior.Fail,
            TimeoutBehaviorPolicy = new FailTimeoutBehaviorPolicy
            {
                ErrorCode = "PaymentTimeout"
            }
        };
        var reconcileWithoutRetry = new TimeoutPolicy
        {
            TimeoutBehavior = TimeoutBehavior.Reconcile,
            TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Continue,
                RetryPolicy = null
            }
        };
        var reconcileWithNonFixedRetry = new TimeoutPolicy
        {
            TimeoutBehavior = TimeoutBehavior.Reconcile,
            TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Block,
                RetryPolicy = new RetryPolicy
                {
                    StrategyType = RetryStrategyType.Exponential,
                    MaxRetries = 0,
                    RetryableErrorCodes = [],
                    Strategy = null!,
                    StopOnNonRetryableError = false
                }
            }
        };

        Assert.Equal(
            OrchestrationActionOnTimeout.Continue.ToString(),
            InvokePrivateStatic<string>("ResolveTimeoutAction", waitPolicy));
        Assert.Equal(
            OrchestrationActionOnTimeout.Continue.ToString(),
            InvokePrivateStatic<string>("ResolveTimeoutAction", reconcileWithoutRetry));
        Assert.Equal(
            OrchestrationActionOnTimeout.Block.ToString(),
            InvokePrivateStatic<string>("ResolveTimeoutAction", (object?)null));
        Assert.Equal("PaymentTimeout", InvokePrivateStatic<string>("ResolveTimeoutFailErrorCode", failPolicy));
        Assert.Equal("TIMEOUT", InvokePrivateStatic<string>("ResolveTimeoutFailErrorCode", (object?)null));
        Assert.Equal(22d, InvokePrivateStatic<double>("ResolveTimeoutWaitSeconds", waitPolicy));
        Assert.Equal(15d, InvokePrivateStatic<double>("ResolveTimeoutWaitSeconds", (object?)null));
        Assert.Equal(
            RetryStrategyType.Fixed.ToString(),
            InvokePrivateStatic<string>("ResolveTimeoutReconcileRetryStrategyType", reconcileWithoutRetry));
        Assert.Equal(
            RetryStrategyType.Exponential.ToString(),
            InvokePrivateStatic<string>("ResolveTimeoutReconcileRetryStrategyType", reconcileWithNonFixedRetry));
        Assert.Equal(0, InvokePrivateStatic<int>("ResolveTimeoutReconcileRetries", reconcileWithoutRetry));
        Assert.Equal(3, InvokePrivateStatic<int>("ResolveTimeoutReconcileRetries", (object?)null));
        Assert.Equal(5d, InvokePrivateStatic<double>("ResolveTimeoutReconcileDelaySeconds", reconcileWithoutRetry));
        Assert.Equal(5d, InvokePrivateStatic<double>("ResolveTimeoutReconcileDelaySeconds", reconcileWithNonFixedRetry));
        Assert.Equal(string.Empty, InvokePrivateStatic<string>("ResolveTimeoutReconcileRetryableErrorCodes", reconcileWithoutRetry));
        Assert.False(InvokePrivateStatic<bool>("ResolveTimeoutReconcileStopOnNonRetryableError", reconcileWithoutRetry));
    }

    [Fact]
    public void ExplicitCompensationConfigurationBuildersCoverAllSupportedVariants()
    {
        var messagingMissing = new VersionDetailsModel.SaveCompensationTaskRequest { Topic = " " };
        var httpMissingAddress = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            HttpBaseUrlVariableRef = " ",
            HttpRelativePath = " "
        };
        var httpMissingStatuses = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            HttpBaseUrlVariableRef = "services",
            HttpRelativePath = "/undo",
            HttpExpectedStatusCodes = "x"
        };
        Assert.Equal("Capture the messaging destination.", InvokePrivateStatic<string>(
            "ValidateCompensationTaskConfiguration", messagingMissing, TaskKind.Messaging));
        Assert.Equal("Capture the HTTP base URL variable and relative path.", InvokePrivateStatic<string>(
            "ValidateCompensationTaskConfiguration", httpMissingAddress, TaskKind.Http));
        Assert.Equal("Capture at least one valid HTTP status code.", InvokePrivateStatic<string>(
            "ValidateCompensationTaskConfiguration", httpMissingStatuses, TaskKind.Http));
        Assert.Equal("Capture a valid plugin id.", InvokePrivateStatic<string>(
            "ValidateCompensationTaskConfiguration",
            new VersionDetailsModel.SaveCompensationTaskRequest { PluginId = "invalid" },
            TaskKind.Plugin));

        var httpRequest = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            HttpBaseUrlVariableRef = " services ",
            HttpRelativePath = " /undo ",
            HttpMethod = " ",
            HttpExpectedStatusCodes = "204"
        };
        var builtHttp = Assert.IsType<HttpTaskConfiguration>(InvokePrivateStatic<ITaskConfiguration>(
            "BuildExplicitCompensationTaskConfiguration", httpRequest, TaskKind.Http, Id.New(), "knowl"));
        Assert.Equal("POST", builtHttp.Method);
        Assert.Null(builtHttp.SchemaBinding);

        var pluginId = Id.New();
        var builtPlugin = Assert.IsType<PluginTaskConfiguration>(InvokePrivateStatic<ITaskConfiguration>(
            "BuildExplicitCompensationTaskConfiguration",
            new VersionDetailsModel.SaveCompensationTaskRequest { PluginId = pluginId.ToString() },
            TaskKind.Plugin,
            Id.New(),
            "knowl"));
        Assert.Equal(pluginId, builtPlugin.PluginId);
        Assert.IsType<HumanApprovalTaskConfiguration>(InvokePrivateStatic<ITaskConfiguration>(
            "BuildExplicitCompensationTaskConfiguration",
            new VersionDetailsModel.SaveCompensationTaskRequest(),
            TaskKind.HumanApproval,
            Id.New(),
            "knowl"));

        var messagingRequest = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            Topic = " commands.undo ",
            RoutingScope = " compensation-commands ",
            MessagingVersion = "invalid",
            HasRequestValidation = false,
            HasResponseValidation = false
        };
        var builtMessaging = Assert.IsType<MessagingTaskConfiguration>(InvokePrivateStatic<ITaskConfiguration>(
            "BuildExplicitCompensationTaskConfiguration", messagingRequest, TaskKind.Messaging, Id.New(), "knowl"));
        Assert.Equal(new SemanticVersion(1, 0, 0), builtMessaging.Version);
        Assert.Equal("compensation-commands", builtMessaging.RoutingScope);
        Assert.Null(builtMessaging.SchemaBinding);
        Assert.Null(builtMessaging.RequestValidation);
        Assert.Null(builtMessaging.ResponseValidation);

        var binding = InvokePrivateStatic<SchemaBinding>(
            "CreateTaskSchemaBinding",
            Id.New(),
            null!,
            " ",
            string.Empty,
            false,
            false,
            "knowl",
            SchemaContractKind.Command);
        Assert.Empty(binding.ContractKey);
        Assert.Equal(new SemanticVersion(1, 0, 0), binding.ContractVersion);
        Assert.NotEqual(default, binding.RegistryProviderId);

        Assert.Empty(InvokePrivateStatic<List<int>>("ParseIntList", " ", Array.Empty<int>()));

        var fullyConfiguredMessaging = new VersionDetailsModel.SaveCompensationTaskRequest
        {
            Topic = "commands.undo.full",
            MessagingVersion = "2.0.0",
            HasMessagingSchemaValidation = true,
            MessagingSchemaContractKey = "commands.undo.full",
            MessagingSchemaContractVersion = "2.0.0",
            MessagingSchemaRegistryProviderId = Id.New().ToString(),
            HasRequestValidation = true,
            RequestValidationDsl = "require payload.id",
            RequestValidationErrorCode = "INVALID_REQUEST",
            HasResponseValidation = true,
            ResponseValidationDsl = "require payload.accepted",
            ResponseValidationErrorCode = "INVALID_RESPONSE"
        };
        var configuredMessaging = Assert.IsType<MessagingTaskConfiguration>(InvokePrivateStatic<ITaskConfiguration>(
            "BuildExplicitCompensationTaskConfiguration",
            fullyConfiguredMessaging,
            TaskKind.Messaging,
            Id.New(),
            "knowl"));
        Assert.NotNull(configuredMessaging.SchemaBinding);
        Assert.NotNull(configuredMessaging.RequestValidation);
        Assert.NotNull(configuredMessaging.ResponseValidation);

        var httpSchema = new SchemaBinding
        {
            ElementType = ElementType.Task,
            ContractId = Id.New(),
            ContractKey = "commands.http",
            ContractVersion = new SemanticVersion(1, 0, 0),
            IsValidationEnabled = true
        };
        var configuredHttp = new HttpTaskConfiguration
        {
            BaseUrlVariableRef = "services.http",
            RelativePath = "/commands",
            Method = "POST",
            HasSchemaValidation = true,
            SchemaBinding = httpSchema
        };
        InvokePrivateStaticVoid(
            "RemoveValidationGate",
            configuredHttp,
            new VersionDetailsModel.DeleteGateRequest { GateType = "schema-validation" });
        Assert.False(configuredHttp.HasSchemaValidation);
        Assert.False(httpSchema.IsValidationEnabled);

        var plan = CreateCompensationPlan();
        CreateCompensationStage(plan, "compensate-payment", 0);
        Assert.Equal("compensate-payment-2", InvokePrivateStatic<string>(
            "UniqueCompensationStageKey", plan, "compensate-payment"));
        var owner = CreateCompensationStage(plan, "rollback", 1);
        CreateCompensationTask(owner, "compensate-capture");
        var anchored = InvokePrivateStatic<CompensationTaskDefinition>(
            "CreateAnchoredCompensationTask", owner, "capture", "Capture", null);
        Assert.Equal("compensate-capture-2", anchored.Key);
    }

    [Fact]
    public void UnifiedDesignerRequestContractsExposeEveryEditableField()
    {
        var reorder = new VersionDetailsModel.ReorderCompensationStagesRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            StageIds = ["stage"],
            Items =
            [
                new VersionDetailsModel.ReorderCompensationStageItem
                {
                    StageId = "stage",
                    InsertBeforeForwardStageId = "forward-stage"
                }
            ]
        };
        var move = new VersionDetailsModel.MoveCompensationTaskRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            TaskId = "task",
            TargetStageId = "stage",
            TargetTaskId = "before-task",
            ParallelGroupId = "group",
            Before = true
        };
        var stage = new VersionDetailsModel.SaveCompensationStageRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            StageId = "stage",
            Key = "undo",
            Name = "Undo",
            Description = "Undo work",
            IsEnabled = false,
            HasExecutionCondition = true,
            ConditionExpression = "payload.canUndo"
        };
        var group = new VersionDetailsModel.SaveCompensationParallelGroupRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            StageId = "stage",
            Name = "parallel",
            MaxParallelAgents = 3
        };
        var branch = new VersionDetailsModel.SaveCompensationBranchRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            StageId = "stage",
            BranchId = "branch",
            Source = "Task:task",
            TargetStageId = "target",
            ConditionExpression = "payload.route"
        };
        var delete = new VersionDetailsModel.DeleteCompensationElementRequest
        {
            OrchestrationId = "orch",
            VersionId = "version",
            ElementType = "task",
            ElementId = "task"
        };
        var taskOrder = new VersionDetailsModel.ReorderCompensationTasksRequest
        {
            Groups =
            [
                new VersionDetailsModel.ReorderCompensationGroupItem
                {
                    GroupId = "group",
                    InsertBeforeForwardTaskId = "forward-task"
                }
            ]
        };

        Assert.Equal("orch", reorder.OrchestrationId);
        Assert.Equal("version", reorder.VersionId);
        Assert.Equal("stage", Assert.Single(reorder.StageIds));
        Assert.Equal(("stage", "forward-stage"),
            (Assert.Single(reorder.Items).StageId, Assert.Single(reorder.Items).InsertBeforeForwardStageId));
        Assert.Equal(("group", "forward-task"),
            (Assert.Single(taskOrder.Groups).GroupId, Assert.Single(taskOrder.Groups).InsertBeforeForwardTaskId));
        Assert.Equal(("orch", "version", "task", "stage", "before-task", "group", true),
            (move.OrchestrationId, move.VersionId, move.TaskId, move.TargetStageId, move.TargetTaskId, move.ParallelGroupId, move.Before));
        Assert.Equal(("orch", "version", "stage", "undo", "Undo", "Undo work", false, true, "payload.canUndo"),
            (stage.OrchestrationId, stage.VersionId, stage.StageId, stage.Key, stage.Name, stage.Description,
                stage.IsEnabled, stage.HasExecutionCondition, stage.ConditionExpression));
        Assert.Equal(("orch", "version", "stage", "parallel", 3),
            (group.OrchestrationId, group.VersionId, group.StageId, group.Name, group.MaxParallelAgents));
        Assert.Equal(("orch", "version", "stage", "branch", "Task:task", "target", "payload.route"),
            (branch.OrchestrationId, branch.VersionId, branch.StageId, branch.BranchId, branch.Source,
                branch.TargetStageId, branch.ConditionExpression));
        Assert.Equal(("orch", "version", "task", "task"),
            (delete.OrchestrationId, delete.VersionId, delete.ElementType, delete.ElementId));
    }

    [Fact]
    public async Task UnifiedForwardEditorPersistsStagesRoutesAndTriggers()
    {
        var context = CreateContext();
        context.BranchRuleService.GetAll(Arg.Any<GetBranchRuleDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<BranchRuleDefinitionModel>>(
            [
                new BranchRuleDefinitionModel
                {
                    Id = "route-1",
                    FromType = ElementType.Stage,
                    FromId = "stage-0",
                    NavigateToType = ElementType.Stage,
                    NavigateToId = "stage-1",
                    Condition = CreateCondition("payload.priority == 'high'")
                }
            ]));

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageAsync(new VersionDetailsModel.SaveStageRequest
        {
            VersionId = "version-1",
            Key = "payment",
            Name = "Payment",
            Description = "Capture payment",
            IsEnabled = false,
            HasExecutionCondition = true,
            ConditionExpression = "payload.total > 0"
        }));
        await context.StageService.Received(1).Create(
            Arg.Is<CreateStageDefinitionCommand>(command =>
                command.Key == "payment" && command.ExecutionCondition != null),
            Arg.Any<CancellationToken>());
        await context.StageService.Received(1).Disable(
            Arg.Is<DisableStageDefinitionCommand>(command => command.Id == "stage-new"),
            Arg.Any<CancellationToken>());

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageAsync(new VersionDetailsModel.SaveStageRequest
        {
            VersionId = "version-1",
            StageId = "stage-0",
            Key = "stage.0",
            Name = "Updated stage",
            IsEnabled = true
        }));
        await context.StageService.Received().Update(
            Arg.Is<UpdateStageDefinitionCommand>(command => command.Id == "stage-0" && command.Name == "Updated stage"),
            Arg.Any<CancellationToken>());

        var routes = SerializeJsonResult(await context.Page.OnGetStageRoutesAsync("stage-0", "version-1"));
        Assert.Single(routes.RootElement.GetProperty("routes").EnumerateArray());
        Assert.NotEmpty(routes.RootElement.GetProperty("sourceOptions").EnumerateArray());
        Assert.Single(routes.RootElement.GetProperty("targetOptions").EnumerateArray());

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageRouteAsync(new VersionDetailsModel.SaveStageRouteRequest
        {
            Source = "Stage:stage-0",
            TargetStageId = "stage-1",
            ConditionExpression = "payload.route"
        }));
        await context.BranchRuleService.Received(1).Create(
            Arg.Is<CreateBranchRuleDefinitionCommand>(command =>
                command.FromType == ElementType.Stage && command.NavigateToId == "stage-1"),
            Arg.Any<CancellationToken>());

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveStageRouteAsync(new VersionDetailsModel.SaveStageRouteRequest
        {
            RouteId = "route-1",
            Source = "Task:task-stage-0-0",
            TargetStageId = "stage-1",
            ConditionExpression = "payload.retry"
        }));
        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteStageRouteAsync(
            new VersionDetailsModel.DeleteStageRouteRequest { RouteId = "route-1" }));

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveTriggerAsync(
            "orch-1",
            "version-1",
            new VersionDetailsModel.UpsertTriggerInput
            {
                Key = "sales.created",
                TriggerType = TriggerType.Event.ToString(),
                EventTopic = "events.sales.created",
                EventVersion = "1.0.0",
                IsEnabled = false,
                HasEventValidation = true,
                EventValidationDsl = "payload.id != null"
            }));
        await context.TriggerService.Received(1).Create(
            Arg.Is<CreateTriggerBindingCommand>(command => !command.IsEnabled && command.Key == "sales.created"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GateDeletionUsesNarrowForwardMutationsWithoutRemovingSiblingGates()
    {
        var context = CreateContext();
        context.TaskService.SetExecutionCondition(
                Arg.Any<SetTaskExecutionConditionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        context.TaskService.SetTransformation(
                Arg.Any<SetTaskTransformationCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest()));
        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "condition",
            OwnerId = "stage-stage-0"
        }));
        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "condition",
            OwnerId = "task-task-1"
        }));
        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "condition",
            OwnerId = "parallel-group-group-1"
        }));
        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "transformation",
            OwnerId = "task-task-1"
        }));

        await context.StageService.Received(1).SetExecutionCondition(
            Arg.Is<SetStageExecutionConditionCommand>(command => command.Id == "stage-0" && command.ExecutionCondition == null),
            Arg.Any<CancellationToken>());
        await context.TaskService.Received(1).SetExecutionCondition(
            Arg.Is<SetTaskExecutionConditionCommand>(command => command.Id == "task-1" && command.ExecutionCondition == null),
            Arg.Any<CancellationToken>());
        await context.ParallelGroupService.Received(1).SetExecutionCondition(
            Arg.Is<SetParallelGroupExecutionConditionCommand>(command => command.Id == "group-1" && command.ExecutionCondition == null),
            Arg.Any<CancellationToken>());
        await context.TaskService.Received(1).SetTransformation(
            Arg.Is<SetTaskTransformationCommand>(command => command.Id == "task-1" && command.Transformation == null),
            Arg.Any<CancellationToken>());

        var messaging = new MessagingTaskConfiguration
        {
            Topic = "commands.orders.validate",
            Version = new SemanticVersion(1, 0, 0),
            HasRequestValidation = true,
            RequestValidation = new ValidationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslValidationConfiguration { Dsl = "payload.id != null" }
            },
            HasResponseValidation = true,
            ResponseValidation = new ValidationDefinition
            {
                Engine = EngineType.DSL,
                Configuration = new DslValidationConfiguration { Dsl = "response.accepted" }
            },
            HasSchemaValidation = true,
            SchemaBinding = new SchemaBinding
            {
                ElementType = ElementType.Task,
                ContractId = Id.New(),
                ContractKey = "commands.orders.validate",
                ContractVersion = new SemanticVersion(1, 0, 0),
                IsValidationEnabled = true
            }
        };
        var task = new TaskDefinitionModel
        {
            Id = "task-1",
            Key = "validate-order",
            Name = "Validate order",
            Kind = TaskKind.Messaging,
            Configuration = messaging
        };
        context.TaskService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(task));
        context.TaskService.Update(Arg.Any<UpdateTaskDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "request-validation",
            OwnerId = "task-task-1",
            Phase = "Request"
        }));
        Assert.False(messaging.HasRequestValidation);
        Assert.Null(messaging.RequestValidation);
        Assert.True(messaging.HasResponseValidation);
        Assert.True(messaging.HasSchemaValidation);

        Assert.IsType<JsonResult>(await context.Page.OnPostDeleteGateAsync(new VersionDetailsModel.DeleteGateRequest
        {
            GateType = "schema-validation",
            OwnerId = "task-task-1"
        }));
        Assert.False(messaging.HasSchemaValidation);
        Assert.False(messaging.SchemaBinding.IsValidationEnabled);
        Assert.True(messaging.HasResponseValidation);
    }

    [Fact]
    public async Task GateDeletionUpdatesTriggerAndCompensationStateInPlace()
    {
        var triggerContext = CreateContext();
        var trigger = CreateTrigger();
        triggerContext.TriggerService.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(trigger));

        Assert.IsType<JsonResult>(await triggerContext.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                GateType = "validation",
                GateId = "validation-trigger-1",
                OwnerId = "trigger-trigger-1"
            }));
        var eventChannel = Assert.IsType<EventTriggerChannel>(trigger.TriggerChannel);
        Assert.False(eventChannel.HasValidation);
        Assert.Null(eventChannel.Validation);
        Assert.True(eventChannel.HasSchemaValidation);

        Assert.IsType<JsonResult>(await triggerContext.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                GateType = "schema-validation",
                GateId = "schema-trigger-1",
                OwnerId = "trigger-trigger-1"
            }));
        Assert.False(eventChannel.HasSchemaValidation);
        Assert.False(eventChannel.SchemaBinding.IsValidationEnabled);

        var plan = CreateCompensationPlan();
        var stage = CreateCompensationStage(plan, "rollback", 0);
        stage.HasExecutionCondition = true;
        stage.ExecutionCondition = CreateCondition("payload.shouldUndo");
        var task = CreateCompensationTask(stage, "undo-payment");
        var group = new CompensationParallelGroupDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stage.Id,
            Name = "undo-group",
            HasExecutionCondition = true,
            ExecutionCondition = CreateCondition("payload.undoGroup")
        };
        stage.ParallelGroups.Add(group);
        task.HasExecutionCondition = true;
        task.ExecutionCondition = CreateCondition("payload.paymentId != null");
        task.HasTransformation = true;
        task.Transformation = new TransformationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration { Dsl = "map undo payment" }
        };
        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        messaging.HasSchemaValidation = true;
        messaging.SchemaBinding = new SchemaBinding
        {
            ElementType = ElementType.Task,
            ContractId = Id.New(),
            ContractKey = "commands.rollback",
            ContractVersion = new SemanticVersion(1, 0, 0),
            IsValidationEnabled = true
        };
        messaging.HasRequestValidation = true;
        messaging.RequestValidation = new ValidationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslValidationConfiguration { Dsl = "require request.id" }
        };
        messaging.HasResponseValidation = true;
        messaging.ResponseValidation = new ValidationDefinition
        {
            Engine = EngineType.DSL,
            Configuration = new DslValidationConfiguration { Dsl = "require response.accepted" }
        };
        var compensation = CreateCompensationContext(plan);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "condition",
                OwnerId = $"stage-{stage.Id}"
            }));
        Assert.False(stage.HasExecutionCondition);
        Assert.Null(stage.ExecutionCondition);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "condition",
                OwnerId = $"task-{task.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(task.HasExecutionCondition);
        Assert.Null(task.ExecutionCondition);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "condition",
                OwnerId = $"parallel-group-{group.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(group.HasExecutionCondition);
        Assert.Null(group.ExecutionCondition);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "transformation",
                OwnerId = $"task-{task.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(task.HasTransformation);
        Assert.Null(task.Transformation);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "request-validation",
                Phase = "Request",
                OwnerId = $"task-{task.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(messaging.HasRequestValidation);
        Assert.Null(messaging.RequestValidation);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "response-validation",
                Phase = "Response",
                OwnerId = $"task-{task.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(messaging.HasResponseValidation);
        Assert.Null(messaging.ResponseValidation);

        Assert.IsType<JsonResult>(await compensation.Page.OnPostDeleteGateAsync(
            new VersionDetailsModel.DeleteGateRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                View = "compensation",
                GateType = "schema-validation",
                OwnerId = $"task-{task.Id}",
                StageId = stage.Id.ToString()
            }));
        Assert.False(messaging.HasSchemaValidation);
        Assert.False(messaging.SchemaBinding.IsValidationEnabled);
        await compensation.CompensationPlanRepository.Received(7).Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnifiedCompensationEditorRestrictsTasksToMessagingAndPersistsProgressivePolicies()
    {
        var plan = CreateCompensationPlan();
        var stage = CreateCompensationStage(plan, "rollback", 0);
        var context = CreateCompensationContext(plan);

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostSaveCompensationTaskAsync(
            new VersionDetailsModel.SaveCompensationTaskRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Key = "undo.http",
                Name = "Undo HTTP",
                TaskKind = TaskKind.Http.ToString()
            }));

        var create = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationTaskAsync(
            new VersionDetailsModel.SaveCompensationTaskRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Key = "undo.payment",
                Name = "Undo payment",
                TaskKind = TaskKind.Messaging.ToString(),
                DispatchType = TaskDispatchType.FireAndWaitCallback.ToString(),
                Topic = "payments.refund",
                RoutingScope = " payment-commands ",
                MessagingVersion = "2.0.0",
                HasExecutionCondition = true,
                ConditionExpression = "payload.paymentId != null",
                HasTransformation = true,
                TransformationDsl = "map cancellation",
                HasRetryPolicy = true,
                RetryMaxRetries = 2,
                RetryDelaySeconds = 1,
                RetryableErrorCodes = "TEMP",
                HasTimeoutPolicy = true,
                TimeoutSeconds = 20,
                TimeoutBehavior = TimeoutBehavior.Wait.ToString(),
                TimeoutWaitSeconds = 5,
                TimeoutAction = OrchestrationActionOnTimeout.Continue.ToString()
            }));
        var task = Assert.Single(stage.TaskDefinitions);
        Assert.Equal(TaskKind.Messaging, task.Kind);
        Assert.Equal(TaskDispatchType.FireAndWaitCallback, task.DispatchType);
        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.Equal("payments.refund", messaging.Topic);
        Assert.Equal("payment-commands", messaging.RoutingScope);
        Assert.Equal(new SemanticVersion(2, 0, 0), messaging.Version);
        Assert.NotNull(task.Transformation);
        Assert.NotNull(task.RetryPolicy);
        Assert.IsType<WaitTimeoutBehaviorPolicy>(task.TimeoutPolicy.TimeoutBehaviorPolicy);

        var payload = SerializeJsonResult(await context.Page.OnGetCompensationElementAsync(
            "orch-1",
            plan.OrchestrationVersionId.ToString(),
            "task",
            task.Id.ToString(),
            stage.Id.ToString()));
        Assert.Equal("Messaging", payload.RootElement.GetProperty("taskKind").GetString());
        Assert.Equal("payments.refund", payload.RootElement.GetProperty("topic").GetString());
        Assert.Equal("payment-commands", payload.RootElement.GetProperty("routingScope").GetString());
        Assert.Equal(task.Id.ToString(), SerializeJsonResult(create).RootElement.GetProperty("id").GetString());
        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostSaveCompensationTaskAsync(
            new VersionDetailsModel.SaveCompensationTaskRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Key = "invalid.plugin",
                TaskKind = TaskKind.Plugin.ToString(),
                PluginId = "not-an-id"
            }));
    }

    [Fact]
    public async Task CompensationDesignerCreatesAndUpdatesStagesGroupsAndTasks()
    {
        var plan = CreateCompensationPlan();
        var context = CreateCompensationContext(plan);

        var createStageResult = await context.Page.OnPostCreateCompensationStageAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), " rollback-payment ", " Rollback payment ", " Undo payment ");

        var stage = Assert.Single(plan.StageDefinitions);
        AssertCompensationRedirect(createStageResult);
        Assert.Equal("rollback-payment", stage.Key);
        Assert.Equal("Rollback payment", stage.Name);
        Assert.Equal("Undo payment", stage.Description);
        Assert.True(stage.IsEnabled);
        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostCreateCompensationStageAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), "ROLLBACK-PAYMENT", "Duplicate", ""));

        AssertCompensationRedirect(await context.Page.OnPostCreateCompensationParallelGroupAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), stage.Id.ToString(), " Financial rollback ", 2));
        var group = Assert.Single(stage.ParallelGroups);
        Assert.Equal("Financial rollback", group.Name);
        Assert.Equal(2, group.MaxParallelAgents);
        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostCreateCompensationParallelGroupAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), stage.Id.ToString(), "Invalid", 0));

        AssertCompensationRedirect(await context.Page.OnPostCreateCompensationTaskAsync(
            "orch-1",
            plan.OrchestrationVersionId.ToString(),
            stage.Id.ToString(),
            " refund-payment ",
            " Refund payment ",
            " payments.refund ",
            "2.1.0",
            TaskExecutionMode.Parallel.ToString(),
            group.Id.ToString(),
            OnErrorPolicy.Continue.ToString(),
            true,
            true,
            "payload.paymentId != null"));

        var task = Assert.Single(stage.TaskDefinitions);
        var configuration = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.Equal("refund-payment", task.Key);
        Assert.Equal("payments.refund", configuration.Topic);
        Assert.Equal("2.1.0", configuration.Version.ToString());
        Assert.Equal(TaskExecutionMode.Parallel, task.ExecutionMode);
        Assert.Equal(group.Id, task.ParallelGroupId);
        Assert.Equal(OnErrorPolicy.Continue, task.OnErrorPolicy);
        Assert.True(task.HasExecutionCondition);

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostUpdateCompensationTaskAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), task.Id.ToString(), task.Key, task.Name,
            "payments.refund", "2.1.0", 0, TaskExecutionMode.Parallel.ToString(), Id.New().ToString(),
            OnErrorPolicy.Stop.ToString(), true, false, ""));

        AssertCompensationRedirect(await context.Page.OnPostUpdateCompensationTaskAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), task.Id.ToString(), "refund-card", "Refund card",
            "payments.card.refund", "invalid-version", 4, TaskExecutionMode.Sequential.ToString(), string.Empty,
            OnErrorPolicy.Stop.ToString(), false, false, ""));
        configuration = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.Equal("refund-card", task.Key);
        Assert.Equal("payments.card.refund", configuration.Topic);
        Assert.Equal("1.0.0", configuration.Version.ToString());
        Assert.Equal(TaskExecutionMode.Sequential, task.ExecutionMode);
        Assert.Null(task.ParallelGroupId);
        Assert.False(task.IsEnabled);
        Assert.False(task.HasExecutionCondition);

        AssertCompensationRedirect(await context.Page.OnPostUpdateCompensationStageAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), stage.Id.ToString(), "rollback-card", "Rollback card",
            "Updated", 7, false, true, "payload.canRollback"));
        Assert.Equal(0, stage.Order);
        Assert.False(stage.IsEnabled);
        Assert.True(stage.HasExecutionCondition);
        Assert.NotNull(stage.ExecutionCondition);

        await context.CompensationPlanRepository.Received(5)
            .Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationBackboneActivatesStagesTasksAndTriggersOnlyOnExplicitAction()
    {
        var plan = CreateCompensationPlan();
        var context = CreateCompensationContext(plan);
        var forwardStageId = Id.New();
        var forwardTaskId = Id.New();
        var forwardTriggerId = Id.New();
        var forwardStage = new StageDefinitionModel
        {
            Id = forwardStageId.ToString(),
            OrchestrationVersionId = plan.OrchestrationVersionId.ToString(),
            Key = "payment",
            Name = "Payment",
            Order = 0,
            IsEnabled = true
        };
        var forwardTask = new TaskDefinitionModel
        {
            Id = forwardTaskId.ToString(),
            StageDefinitionId = forwardStage.Id,
            Key = "capture",
            Name = "Capture payment",
            Order = 0,
            IsEnabled = true
        };
        var forwardTrigger = new TriggerBindingModel
        {
            Id = forwardTriggerId.ToString(),
            OrchestrationVersionId = plan.OrchestrationVersionId.ToString(),
            Key = "sale-created",
            IsEnabled = true
        };
        context.StageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>([forwardStage]));
        context.TaskService.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TaskDefinitionModel>>([forwardTask]));
        context.TriggerService.GetById(
                Arg.Is<GetTriggerBindingByIdQuery>(query => query.Id == forwardTrigger.Id),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(forwardTrigger));

        var stageResult = Assert.IsType<JsonResult>(await context.Page.OnPostActivateCompensationAnchorAsync(
            new VersionDetailsModel.ActivateCompensationAnchorRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                ForwardNodeId = $"stage-{forwardStage.Id}"
            }));
        Assert.Contains("stage-", System.Text.Json.JsonSerializer.Serialize(stageResult.Value), StringComparison.Ordinal);
        var mappedStage = Assert.Single(plan.StageDefinitions);
        Assert.Equal(forwardStageId, mappedStage.ForwardStageId);
        Assert.Empty(mappedStage.TaskDefinitions);

        Assert.IsType<JsonResult>(await context.Page.OnPostActivateCompensationAnchorAsync(
            new VersionDetailsModel.ActivateCompensationAnchorRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                ForwardNodeId = $"task-{forwardTask.Id}"
            }));
        var compensationTask = Assert.Single(mappedStage.TaskDefinitions);
        Assert.Equal("Compensate Capture payment", compensationTask.Name);
        Assert.Equal("compensations.capture", Assert.IsType<MessagingTaskConfiguration>(compensationTask.Configuration).Topic);
        Assert.Contains(plan.Relations, relation =>
            relation.ForwardElementType == ForwardElementType.Task && relation.ForwardElementId == forwardTaskId &&
            relation.CompensationTaskId == compensationTask.Id);

        Assert.IsType<JsonResult>(await context.Page.OnPostActivateCompensationAnchorAsync(
            new VersionDetailsModel.ActivateCompensationAnchorRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                ForwardNodeId = $"trigger-{forwardTrigger.Id}"
            }));
        var triggerStage = Assert.Single(plan.StageDefinitions.Where(stage => !stage.ForwardStageId.HasValue));
        var triggerTask = Assert.Single(triggerStage.TaskDefinitions);
        Assert.Contains(plan.Relations, relation =>
            relation.ForwardElementType == ForwardElementType.Trigger && relation.ForwardElementId == forwardTriggerId &&
            relation.CompensationTaskId == triggerTask.Id);

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostActivateCompensationAnchorAsync(
            new VersionDetailsModel.ActivateCompensationAnchorRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                ForwardNodeId = "condition-unsupported"
            }));
        await context.CompensationPlanRepository.Received(3)
            .Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationReorderRejectsForwardLinkedTasksOutsideInverseOrderWithoutMutatingThePlan()
    {
        var plan = CreateCompensationPlan();
        var forwardStageId = Id.New();
        var firstForwardTaskId = Id.New();
        var secondForwardTaskId = Id.New();
        var stage = CreateCompensationStage(plan, "rollback", 0);
        stage.ForwardStageId = forwardStageId;
        var compensateSecond = CreateCompensationTask(stage, "undo-second");
        var compensateFirst = CreateCompensationTask(stage, "undo-first");
        plan.Relations.AddRange(
        [
            new CompensationRelation
            {
                Id = Id.New(), CompensationPlanId = plan.Id,
                ForwardElementType = ForwardElementType.Task, ForwardElementId = secondForwardTaskId,
                CompensationTaskId = compensateSecond.Id
            },
            new CompensationRelation
            {
                Id = Id.New(), CompensationPlanId = plan.Id,
                ForwardElementType = ForwardElementType.Task, ForwardElementId = firstForwardTaskId,
                CompensationTaskId = compensateFirst.Id
            }
        ]);
        var context = CreateCompensationContext(plan);
        context.StageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>(
            [
                new StageDefinitionModel
                {
                    Id = forwardStageId.ToString(), OrchestrationVersionId = plan.OrchestrationVersionId.ToString(),
                    Key = "forward", Name = "Forward", Order = 0
                }
            ]));
        context.TaskService.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TaskDefinitionModel>>(
            [
                new TaskDefinitionModel
                {
                    Id = firstForwardTaskId.ToString(), StageDefinitionId = forwardStageId.ToString(),
                    Key = "first", Name = "First", Order = 0
                },
                new TaskDefinitionModel
                {
                    Id = secondForwardTaskId.ToString(), StageDefinitionId = forwardStageId.ToString(),
                    Key = "second", Name = "Second", Order = 1
                }
            ]));

        var result = await context.Page.OnPostReorderCompensationTasksAsync(
            new VersionDetailsModel.ReorderCompensationTasksRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Items =
                [
                    new VersionDetailsModel.ReorderCompensationTaskItem { TaskId = compensateFirst.Id.ToString() },
                    new VersionDetailsModel.ReorderCompensationTaskItem { TaskId = compensateSecond.Id.ToString() }
                ]
            });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal([compensateSecond.Id, compensateFirst.Id], stage.TaskDefinitions.Select(task => task.Id));
        await context.CompensationPlanRepository.DidNotReceive()
            .Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnifiedCompensationDesignerSavesGroupsAndReordersTasksAsOneBatch()
    {
        var plan = CreateCompensationPlan();
        var stage = CreateCompensationStage(plan, "rollback", 0);
        var first = CreateCompensationTask(stage, "first");
        var second = CreateCompensationTask(stage, "second");
        var context = CreateCompensationContext(plan);

        var createResult = Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationParallelGroupAsync(
            new VersionDetailsModel.SaveCompensationParallelGroupRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Name = "Rollback in parallel",
                JoinPolicy = "Unsupported",
                MaxParallelAgents = 2
            }));
        var group = Assert.Single(stage.ParallelGroups);
        Assert.Equal("Rollback in parallel", group.Name);
        Assert.Equal(ParallelJoinPolicy.WaitAll, group.JoinPolicy);
        Assert.Equal(2, group.MaxParallelAgents);
        Assert.Contains(group.Id.ToString(), System.Text.Json.JsonSerializer.Serialize(createResult.Value), StringComparison.Ordinal);

        Assert.IsType<JsonResult>(await context.Page.OnPostSaveCompensationParallelGroupAsync(
            new VersionDetailsModel.SaveCompensationParallelGroupRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                GroupId = group.Id.ToString(),
                Name = "Updated parallel rollback",
                JoinPolicy = ParallelJoinPolicy.WaitAll.ToString(),
                MaxParallelAgents = 3
            }));
        Assert.Equal("Updated parallel rollback", group.Name);
        Assert.Equal(ParallelJoinPolicy.WaitAll, group.JoinPolicy);
        Assert.Equal(3, group.MaxParallelAgents);

        Assert.IsType<JsonResult>(await context.Page.OnPostReorderCompensationTasksAsync(
            new VersionDetailsModel.ReorderCompensationTasksRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Items =
                [
                    new VersionDetailsModel.ReorderCompensationTaskItem
                    {
                        TaskId = second.Id.ToString(),
                        ParallelGroupId = group.Id.ToString()
                    },
                    new VersionDetailsModel.ReorderCompensationTaskItem
                    {
                        TaskId = first.Id.ToString(),
                        ParallelGroupId = group.Id.ToString()
                    }
                ]
            }));
        Assert.Equal([second.Id, first.Id], stage.TaskDefinitions.Select(task => task.Id));
        Assert.All(stage.TaskDefinitions, task =>
        {
            Assert.Equal(group.Id, task.ParallelGroupId);
            Assert.Equal(TaskExecutionMode.Parallel, task.ExecutionMode);
        });

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostReorderCompensationTasksAsync(
            new VersionDetailsModel.ReorderCompensationTasksRequest
            {
                OrchestrationId = "orch-1",
                VersionId = plan.OrchestrationVersionId.ToString(),
                StageId = stage.Id.ToString(),
                Items = [new VersionDetailsModel.ReorderCompensationTaskItem { TaskId = first.Id.ToString() }]
            }));
        await context.CompensationPlanRepository.Received(3)
            .Upsert(plan, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CompensationDesignerMaintainsBranchesRelationsAndCleanupInvariants()
    {
        var plan = CreateCompensationPlan();
        var firstStage = CreateCompensationStage(plan, "rollback-payment", 0);
        var secondStage = CreateCompensationStage(plan, "release-inventory", 1);
        var group = new CompensationParallelGroupDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = firstStage.Id,
            Name = "Rollback work",
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = 3
        };
        firstStage.ParallelGroups.Add(group);
        var task = CreateCompensationTask(firstStage, "refund-payment", group.Id);
        var context = CreateCompensationContext(plan);

        Assert.IsType<BadRequestObjectResult>(await context.Page.OnPostCreateCompensationBranchAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), secondStage.Id.ToString(), ElementType.Stage.ToString(),
            secondStage.Id.ToString(), firstStage.Id.ToString(), "true"));

        AssertCompensationRedirect(await context.Page.OnPostCreateCompensationBranchAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), firstStage.Id.ToString(), ElementType.Task.ToString(),
            task.Id.ToString(), secondStage.Id.ToString(), "payload.releaseInventory"));
        var branch = Assert.Single(firstStage.BranchRules);
        Assert.Equal(ElementType.Task, branch.FromType);
        Assert.Equal(secondStage.Id, branch.NavigateToId);

        var forwardTaskId = Id.New();
        var forwardTriggerId = Id.New();
        AssertCompensationRedirect(await context.Page.OnPostAddCompensationRelationAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), task.Id.ToString(), ForwardElementType.Task.ToString(),
            forwardTaskId.ToString(), CompensationActivationPolicy.AnyCompleted.ToString()));
        AssertCompensationRedirect(await context.Page.OnPostAddCompensationRelationAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), task.Id.ToString(), ForwardElementType.Trigger.ToString(),
            forwardTriggerId.ToString(), CompensationActivationPolicy.AllCompleted.ToString()));
        Assert.Equal(2, plan.Relations.Count);
        Assert.All(plan.Relations, relation => Assert.Equal(CompensationActivationPolicy.AllCompleted, relation.ActivationPolicy));

        AssertCompensationRedirect(await context.Page.OnPostDeleteCompensationParallelGroupAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), group.Id.ToString()));
        Assert.Empty(firstStage.ParallelGroups);
        Assert.Null(task.ParallelGroupId);
        Assert.Equal(TaskExecutionMode.Sequential, task.ExecutionMode);

        AssertCompensationRedirect(await context.Page.OnPostDeleteCompensationBranchAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), branch.Id.ToString()));
        Assert.Empty(firstStage.BranchRules);
        Assert.IsType<NotFoundResult>(await context.Page.OnPostDeleteCompensationBranchAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), Id.New().ToString()));

        AssertCompensationRedirect(await context.Page.OnPostDeleteCompensationRelationAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), plan.Relations[0].Id.ToString()));
        Assert.Single(plan.Relations);

        AssertCompensationRedirect(await context.Page.OnPostDeleteCompensationTaskAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), task.Id.ToString()));
        Assert.Empty(firstStage.TaskDefinitions);
        Assert.Empty(plan.Relations);

        var secondTask = CreateCompensationTask(secondStage, "release-stock");
        plan.Relations.Add(new CompensationRelation
        {
            Id = Id.New(),
            CompensationPlanId = plan.Id,
            CompensationTaskId = secondTask.Id,
            ForwardElementType = ForwardElementType.Task,
            ForwardElementId = forwardTaskId
        });
        firstStage.BranchRules.Add(new CompensationBranchRuleDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = firstStage.Id,
            FromType = ElementType.Stage,
            FromId = firstStage.Id,
            Condition = CreateCondition("true"),
            NavigateToType = ElementType.Stage,
            NavigateToId = secondStage.Id
        });

        AssertCompensationRedirect(await context.Page.OnPostDeleteCompensationStageAsync(
            "orch-1", plan.OrchestrationVersionId.ToString(), secondStage.Id.ToString()));
        Assert.Single(plan.StageDefinitions);
        Assert.Empty(firstStage.BranchRules);
        Assert.Empty(plan.Relations);
        Assert.Equal(0, firstStage.Order);
    }

    [Fact]
    public async Task CompensationDesignerCreatesAndDeletesPlanOnlyForEditableVersion()
    {
        var missingPlanContext = CreateCompensationContext(null);
        var versionId = missingPlanContext.CompensationVersionId;

        AssertCompensationRedirect(await missingPlanContext.Page.OnPostCreateCompensationStageAsync(
            "orch-1", versionId, "rollback", "Rollback", ""));
        var createdPlan = missingPlanContext.CompensationPlanRepository.ReceivedCalls()
            .Select(call => call.GetArguments().FirstOrDefault())
            .OfType<CompensationPlanDefinition>()
            .Single();
        Assert.Equal(versionId, createdPlan.OrchestrationVersionId.ToString());
        Assert.Single(createdPlan.StageDefinitions);

        AssertCompensationRedirect(await missingPlanContext.Page.OnPostDeleteCompensationPlanAsync("orch-1", versionId));
        await missingPlanContext.CompensationPlanRepository.Received(1)
            .DeleteByVersionId(createdPlan.OrchestrationVersionId, Arg.Any<CancellationToken>());

        var deployedContext = CreateCompensationContext(CreateCompensationPlan(), OrchestrationVersionStatus.Deployed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => deployedContext.Page.OnPostCreateCompensationStageAsync(
            "orch-1", deployedContext.CompensationVersionId, "blocked", "Blocked", ""));

        var draftContext = CreateCompensationContext(CreateCompensationPlan());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => draftContext.Page.OnPostCreateCompensationStageAsync(
            "another-orchestration", draftContext.CompensationVersionId, "blocked", "Blocked", ""));

        var noRepositoryContext = CreateContext();
        var noRepositoryPage = new VersionDetailsModel(
            noRepositoryContext.OrchestrationService,
            noRepositoryContext.VersionService,
            noRepositoryContext.ReviewService,
            noRepositoryContext.StageService,
            noRepositoryContext.TaskService,
            noRepositoryContext.TriggerService,
            noRepositoryContext.SchemaContractCatalog,
            Options.Create(new OrchestratorDesignWebUIOptions()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => noRepositoryPage.OnPostCreateCompensationStageAsync(
            "orch-1", "version-1", "blocked", "Blocked", ""));
    }

    [Fact]
    public async Task CompensationDesignerDeletesDurableRootWhenLastStageIsRemoved()
    {
        var legacyPlan = CreateCompensationPlan();
        var legacyStage = CreateCompensationStage(legacyPlan, "rollback", 0);
        var legacyContext = CreateCompensationContext(legacyPlan);

        AssertCompensationRedirect(await legacyContext.Page.OnPostDeleteCompensationStageAsync(
            "orch-1",
            legacyPlan.OrchestrationVersionId.ToString(),
            legacyStage.Id.ToString()));

        await legacyContext.CompensationPlanRepository.Received(1)
            .DeleteByVersionId(legacyPlan.OrchestrationVersionId, Arg.Any<CancellationToken>());
        await legacyContext.CompensationPlanRepository.DidNotReceiveWithAnyArgs()
            .Upsert(default!, default);

        var unifiedPlan = CreateCompensationPlan();
        var unifiedStage = CreateCompensationStage(unifiedPlan, "rollback", 0);
        var unifiedContext = CreateCompensationContext(unifiedPlan);

        var result = await unifiedContext.Page.OnPostDeleteCompensationElementAsync(
            new VersionDetailsModel.DeleteCompensationElementRequest
            {
                OrchestrationId = "orch-1",
                VersionId = unifiedPlan.OrchestrationVersionId.ToString(),
                ElementType = "stage",
                ElementId = unifiedStage.Id.ToString()
            });

        Assert.IsType<JsonResult>(result);
        await unifiedContext.CompensationPlanRepository.Received(1)
            .DeleteByVersionId(unifiedPlan.OrchestrationVersionId, Arg.Any<CancellationToken>());
        await unifiedContext.CompensationPlanRepository.DidNotReceiveWithAnyArgs()
            .Upsert(default!, default);
    }

    private static TestContext CreateContext()
    {
        var orchestrationService = Substitute.For<IOrchestrationApplicationService>();
        var versionService = Substitute.For<IOrchestrationVersionApplicationService>();
        var reviewService = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        var stageService = Substitute.For<IStageApplicationService>();
        var taskService = Substitute.For<ITaskApplicationService>();
        var triggerService = Substitute.For<ITriggerBindingApplicationService>();
        var branchRuleService = Substitute.For<IBranchRuleApplicationService>();
        var parallelGroupService = Substitute.For<IParallelGroupApplicationService>();
        var schemaContractCatalog = Substitute.For<ISchemaContractCatalog>();
        var compensationPlanRepository = Substitute.For<ICompensationPlanRepository>();
        var stages = new[] { CreateStage("stage-1", 1), CreateStage("stage-0", 0) };
        var trigger = CreateTrigger();

        orchestrationService.GetById(Arg.Any<GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CreateOrchestration()));
        versionService.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(CreateVersion()));
        stageService.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<StageDefinitionModel>>(stages));
        stageService.GetById(Arg.Any<GetStageDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<GetStageDefinitionByIdQuery>();
                return Task.FromResult(stages.FirstOrDefault(x => x.Id == query.Id)!);
            });
        taskService.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<GetTaskDefinitionsQuery>();
                var count = query.StageDefinitionId == "stage-0" ? 2 : 1;
                return Task.FromResult<IEnumerable<TaskDefinitionModel>>(
                    Enumerable.Range(0, count).Select(i => new TaskDefinitionModel { Id = $"task-{query.StageDefinitionId}-{i}" }).ToArray());
            });
        triggerService.GetAll(Arg.Any<GetTriggerBindingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TriggerBindingModel>>([trigger]));
        triggerService.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(trigger));
        stageService.Create(Arg.Any<CreateStageDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("stage-new"));
        stageService.Update(Arg.Any<UpdateStageDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        stageService.Delete(Arg.Any<DeleteStageDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        stageService.Enable(Arg.Any<EnableStageDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        stageService.Disable(Arg.Any<DisableStageDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        stageService.SetExecutionCondition(Arg.Any<SetStageExecutionConditionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        triggerService.Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("trigger-new"));
        triggerService.Update(Arg.Any<UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        triggerService.Delete(Arg.Any<DeleteTriggerBindingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        triggerService.Enable(Arg.Any<EnableTriggerBindingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        triggerService.Disable(Arg.Any<DisableTriggerBindingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        branchRuleService.GetAll(Arg.Any<GetBranchRuleDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<BranchRuleDefinitionModel>>([]));
        branchRuleService.Create(Arg.Any<CreateBranchRuleDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("route-new"));
        branchRuleService.Update(Arg.Any<UpdateBranchRuleDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        branchRuleService.Delete(Arg.Any<DeleteBranchRuleDefinitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        parallelGroupService.SetExecutionCondition(
                Arg.Any<SetParallelGroupExecutionConditionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        schemaContractCatalog.SearchAsync(Arg.Any<SchemaContractCatalogSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<SchemaContractCatalogItem>>(
            [
                new SchemaContractCatalogItem
                {
                    ProviderKey = "knowl",
                    ContractId = "event-artifact",
                    ContractKey = "sales.sale.created",
                    ContractVersion = "1.0.0",
                    ContractKind = SchemaContractKind.Event,
                    ContentHash = "event-hash",
                    DisplayName = "sales.sale.created v1.0.0"
                }
            ]));

        versionService.SetInReview(Arg.Any<SetOrchestrationVersionInReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.ReturnToDraft(Arg.Any<ReturnOrchestrationVersionToDraftCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.ReopenReview(Arg.Any<ReopenOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.Approve(Arg.Any<ApproveOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.Deploy(Arg.Any<DeployOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.Deprecate(Arg.Any<DeprecateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.Archive(Arg.Any<ArchiveOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        versionService.Abandon(Arg.Any<AbandonOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        reviewService.Request(Arg.Any<RequestOrchestrationVersionReviewCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("review-1"));

        var page = new VersionDetailsModel(
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            schemaContractCatalog,
            Options.Create(new OrchestratorDesignWebUIOptions { DefaultSchemaRegistryProviderKey = "knowl" }),
            compensationPlanRepository,
            branchRuleService: branchRuleService,
            parallelGroupService: parallelGroupService);

        return new TestContext(
            page,
            orchestrationService,
            versionService,
            reviewService,
            stageService,
            taskService,
            triggerService,
            branchRuleService,
            parallelGroupService,
            schemaContractCatalog,
            compensationPlanRepository,
            string.Empty);
    }

    private static TestContext CreateCompensationContext(
        CompensationPlanDefinition plan,
        OrchestrationVersionStatus status = OrchestrationVersionStatus.Draft)
    {
        var context = CreateContext();
        var versionId = plan?.OrchestrationVersionId ?? Id.New();
        context.VersionService.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new OrchestrationVersionModel
            {
                Id = versionId.ToString(),
                OrchestrationDefinitionId = "orch-1",
                Version = "2.0.0",
                VersionLabel = "v2",
                Status = status
            }));
        context.CompensationPlanRepository
            .GetByVersionId(versionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(plan));
        context.CompensationPlanRepository
            .Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        context.CompensationPlanRepository
            .DeleteByVersionId(Arg.Any<Id>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        return context with { CompensationVersionId = versionId.ToString() };
    }

    private static CompensationPlanDefinition CreateCompensationPlan()
        => new()
        {
            Id = Id.New(),
            OrchestrationVersionId = Id.New()
        };

    private static CompensationStageDefinition CreateCompensationStage(
        CompensationPlanDefinition plan,
        string key,
        int order)
    {
        var stage = new CompensationStageDefinition
        {
            Id = Id.New(),
            CompensationPlanId = plan.Id,
            Key = key,
            Name = key,
            Order = order,
            IsEnabled = true
        };
        plan.StageDefinitions.Add(stage);
        return stage;
    }

    private static CompensationTaskDefinition CreateCompensationTask(
        CompensationStageDefinition stage,
        string key,
        Id? groupId = null)
    {
        var task = new CompensationTaskDefinition
        {
            Id = Id.New(),
            CompensationStageDefinitionId = stage.Id,
            Key = key,
            Name = key,
            Order = stage.TaskDefinitions.Count,
            Kind = TaskKind.Messaging,
            ExecutionMode = groupId.HasValue ? TaskExecutionMode.Parallel : TaskExecutionMode.Sequential,
            ParallelGroupId = groupId,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = $"commands.{key}",
                Version = new SemanticVersion(1, 0, 0)
            },
            DispatchType = TaskDispatchType.FireAndForget,
            IsEnabled = true
        };
        stage.TaskDefinitions.Add(task);
        return task;
    }

    private static ExecutionCondition CreateCondition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(expression) }
        };

    private static void AssertCompensationRedirect(IActionResult result)
    {
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/OrchestrationVersions/Details", redirect.PageName);
        Assert.Equal("compensation-designer", redirect.Fragment);
        Assert.Equal("compensation", redirect.RouteValues!["designView"]);
    }

    private static OrchestrationDefinitionModel CreateOrchestration()
        => new()
        {
            Id = "orch-1",
            Name = "Sale Created",
            Key = "sales.sale.created",
            DomainId = "sales",
            Description = "Happy path"
        };

    private static OrchestrationVersionModel CreateVersion()
        => new()
        {
            Id = "version-1",
            OrchestrationDefinitionId = "orch-1",
            Version = "1.0.0",
            VersionLabel = "v1",
            Status = OrchestrationVersionStatus.Draft
        };

    private static StageDefinitionModel CreateStage(string id, int order)
        => new()
        {
            Id = id,
            OrchestrationVersionId = "version-1",
            Key = $"stage.{order}",
            Name = $"Stage {order}",
            Description = $"Stage {order}",
            Order = order,
            HasExecutionCondition = true,
            ExecutionCondition = new ExecutionCondition
            {
                Engine = EngineType.DSL,
                Configuration = new DslConditionConfiguration { Expression = new Expression("$trigger.Valid") }
            }
        };

    private static TriggerBindingModel CreateTrigger()
        => new()
        {
            Id = "trigger-1",
            OrchestrationVersionId = "version-1",
            Key = "sales.sale.created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            Description = "Trigger",
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.sales.sale.created",
                Version = new SemanticVersion(1, 0, 0),
                HasValidation = true,
                Validation = new ValidationDefinition
                {
                    Engine = EngineType.DSL,
                    ErrorCode = "SaleInvalid",
                    Configuration = new DslValidationConfiguration { Dsl = "$payload.saleId != null" }
                },
                HasSchemaValidation = true,
                SchemaBinding = new SchemaBinding
                {
                    ElementType = ElementType.Orchestration,
                    ElementId = new Id(Ulid.Parse("01JMJGBJ0R7WFN9QBG3CCBEVM2")),
                    ContractId = new Id(Ulid.Parse("01JMJGBJ0R7WFN9QBG3CCBEVM3")),
                    RegistryProviderId = new Id(Ulid.Parse("01JMJGBJ0R7WFN9QBG3CCBEVM1")),
                    RegistryProviderKey = "knowl",
                    ContractKey = "sales.sale.created",
                    ContractVersion = new SemanticVersion(1, 0, 0),
                    StrictMode = true
                }
            }
        };

    private static bool IsExpectedTriggerCreateCommand(CreateTriggerBindingCommand command)
    {
        var channel = command.TriggerChannel as EventTriggerChannel;
        return command.Key == "sales.sale.created" &&
               channel is not null &&
               channel.Topic == "Events.Sales-Sale_Created" &&
               channel.Version.ToString() == "1.1.0" &&
               channel.SchemaBinding is not null &&
               channel.SchemaBinding.RegistryProviderKey == "knowl";
    }

    private static bool IsExpectedCompensatingTriggerCreateCommand(CreateTriggerBindingCommand command)
    {
        var compensation = command.CompensationDefinition;
        var configuration = compensation?.Configuration as MessagingTaskConfiguration;
        var condition = compensation?.ExecutionCondition?.Configuration as DslConditionConfiguration;
        var transformation = compensation?.Transformation?.Configuration as DslTransformationConfiguration;
        var retry = compensation?.RetryPolicy;
        var timeout = compensation?.TimeoutPolicy;
        var reconcile = timeout?.TimeoutBehaviorPolicy as ReconcileTimeoutBehaviorPolicy;

        return compensation is not null &&
               compensation.CompensationTaskKind == TaskKind.Messaging &&
               compensation.DispatchType == TaskDispatchType.FireAndForget &&
               compensation.OnErrorPolicy == OnErrorPolicy.Continue &&
               configuration is not null &&
               configuration.Topic == "commands.sales.cancel" &&
               configuration.Version.ToString() == "1.0.0" &&
               configuration.HasSchemaValidation &&
               configuration.SchemaBinding is not null &&
               configuration.SchemaBinding.ContractKey == "commands.sales.cancel" &&
               configuration.SchemaBinding.ContractVersion.ToString() == "1.0.0" &&
               configuration.SchemaBinding.ContractKind == SchemaContractKind.Command &&
               configuration.SchemaBinding.StrictMode &&
               compensation.HasExecutionCondition &&
               condition is not null &&
               condition.Expression.ToString() == "true" &&
               compensation.HasTransformation &&
               transformation is not null &&
               transformation.Dsl == string.Empty &&
               retry is not null &&
               retry.MaxRetries == 2 &&
               retry.RetryableErrorCodes.SequenceEqual(["TEMP", "LOCKED"]) &&
               retry.StopOnNonRetryableError &&
               (retry.Strategy as FixedRetryStrategy)?.Delay.Value.TotalSeconds == 4 &&
               timeout is not null &&
               timeout.Timeout.Value.TotalSeconds == 45 &&
               timeout.TimeoutBehavior == TimeoutBehavior.Reconcile &&
               reconcile is not null &&
               reconcile.RetryPolicy is not null &&
               reconcile.RetryPolicy.MaxRetries == 3 &&
               reconcile.RetryPolicy.RetryableErrorCodes.SequenceEqual(["TIMEOUT"]) &&
               reconcile.RetryPolicy.StopOnNonRetryableError &&
               (reconcile.RetryPolicy.Strategy as FixedRetryStrategy)?.Delay.Value.TotalSeconds == 8;
    }

    private static bool IsExpectedPreservedCompensationUpdate(UpdateTriggerBindingCommand command)
    {
        var compensation = command.CompensationDefinition;
        var condition = compensation?.ExecutionCondition?.Configuration as DslConditionConfiguration;
        var transformation = compensation?.Transformation?.Configuration as DslTransformationConfiguration;

        return compensation is not null &&
               compensation.HasExecutionCondition &&
               condition?.Expression.ToString() == "payload.canUndo" &&
               compensation.HasTransformation &&
               transformation?.Dsl == "map existing compensation" &&
               compensation.OnErrorPolicy == OnErrorPolicy.Continue &&
               compensation.RetryPolicy is not null &&
               compensation.RetryPolicy.MaxRetries == 1;
    }

    private static Task InvokePrivateTaskAsync(VersionDetailsModel model, string methodName, params object?[] args)
    {
        var method = typeof(VersionDetailsModel).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task)method.Invoke(model, args)!;
    }

    private static void InvokePrivateGenericVoid(VersionDetailsModel model, string methodName, Type genericType, params object?[] args)
    {
        var method = typeof(VersionDetailsModel)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(genericType);
        method.Invoke(model, args);
    }

    private static void InvokePrivate(VersionDetailsModel model, string methodName, params object?[] args)
    {
        var method = typeof(VersionDetailsModel).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(model, args);
    }

    private static T InvokePrivateStatic<T>(string methodName, params object?[] args)
    {
        var method = typeof(VersionDetailsModel)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == methodName && x.GetParameters().Length == args.Length);
        return (T)method.Invoke(null, args)!;
    }

    private static void InvokePrivateStaticVoid(string methodName, params object?[] args)
    {
        var method = typeof(VersionDetailsModel)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(x => x.Name == methodName && x.GetParameters().Length == args.Length);
        method.Invoke(null, args);
    }

    private sealed record TestContext(
        VersionDetailsModel Page,
        IOrchestrationApplicationService OrchestrationService,
        IOrchestrationVersionApplicationService VersionService,
        IOrchestrationVersionReviewApplicationService ReviewService,
        IStageApplicationService StageService,
        ITaskApplicationService TaskService,
        ITriggerBindingApplicationService TriggerService,
        IBranchRuleApplicationService BranchRuleService,
        IParallelGroupApplicationService ParallelGroupService,
        ISchemaContractCatalog SchemaContractCatalog,
        ICompensationPlanRepository CompensationPlanRepository,
        string CompensationVersionId);

    private sealed class ModelLevelInvalidInput : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            yield return new ValidationResult("Model-level validation failed.");
        }
    }

    private sealed class MixedMemberInvalidInput : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            yield return new ValidationResult("Named validation failed.", ["", "Key"]);
            yield return new ValidationResult(null, []);
        }
    }

    private sealed class NullMemberInvalidInput : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            yield return new ValidationResult("Null member validation failed.", null);
            yield return new ValidationResult(null, ["Key"]);
        }
    }

    private static JsonDocument SerializeJsonResult(IActionResult result)
    {
        var json = Assert.IsType<JsonResult>(result);
        return System.Text.Json.JsonSerializer.SerializeToDocument(json.Value);
    }
    private sealed class NonDslConditionConfiguration : IConditionConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class NonDslTransformationConfiguration : ITransformationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class NonDslValidationConfiguration : IValidationConfiguration
    {
        public EngineType Engine => EngineType.DSL;
    }

    private sealed class UnsupportedTaskConfiguration : ITaskConfiguration
    {
        public TaskKind Kind => TaskKind.Plugin;
    }

    private sealed class CustomTimeoutBehaviorPolicy : ITimeoutBehaviorPolicy
    {
        public TimeoutBehavior Behavior => TimeoutBehavior.Fail;
    }
}
