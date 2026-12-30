using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NSubstitute;
using Page = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Executes the actual direct graph-save page handlers without external providers or storage.</summary>
public sealed class CompensationGraphSaveBindingValidationTests
{
    /// <summary>Rejects malformed raw input before trimming, mutating the graph or calling its repository.</summary>
    [Theory]
    [InlineData(false, "Topic", "Orders\nUndo", "BindingControlCharacter")]
    [InlineData(true, "Topic", "Orders\nUndo", "BindingControlCharacter")]
    [InlineData(false, "Topic", "\tOrders", "BindingControlCharacter")]
    [InlineData(true, "Topic", "Orders\r", "BindingControlCharacter")]
    [InlineData(false, "Topic", "", "BindingRequired")]
    [InlineData(true, "Topic", " ", "BindingRequired")]
    [InlineData(false, "MessagingSchemaContractKey", "Orders\nUndo", "BindingControlCharacter")]
    [InlineData(true, "MessagingSchemaContractKey", "\tOrders", "BindingControlCharacter")]
    [InlineData(false, "MessagingSchemaContractKey", "", "BindingRequired")]
    [InlineData(true, "MessagingSchemaContractKey", " ", "BindingRequired")]
    public async Task JsonSaveRejectsRawInvalidBindingsWithoutMutation(bool update, string field, string invalid, string code)
    {
        var (page, repository, plan, request) = Fixture(update);
        if (field == "Topic") request.Topic = invalid;
        else { request.HasMessagingSchemaValidation = true; request.MessagingSchemaContractKey = invalid; }
        var original = JsonSerializer.Serialize(plan);

        var response = Assert.IsType<BadRequestObjectResult>(await page.OnPostSaveCompensationTaskAsync(request));

        var payload = JsonSerializer.SerializeToElement(response.Value);
        Assert.Contains(payload.GetProperty("fieldErrors").EnumerateArray(), item =>
            item.GetProperty("FieldPath").GetString() == field && item.GetProperty("Code").GetString() == code);
        Assert.Equal(original, JsonSerializer.Serialize(plan));
        Assert.DoesNotContain(repository.ReceivedCalls(), call => call.GetMethodInfo().Name == "Upsert");
        if (!string.IsNullOrWhiteSpace(invalid)) Assert.DoesNotContain(invalid, payload.GetRawText());
    }

    /// <summary>Legacy form routes cannot bypass the same destination guard.</summary>
    [Theory]
    [InlineData(false, "Orders\nUndo")]
    [InlineData(true, "Orders\nUndo")]
    [InlineData(false, "\tOrders")]
    [InlineData(true, "Orders\r")]
    public async Task LegacyFormRoutesRejectRawControlCharacters(bool update, string topic)
    {
        var (page, repository, plan, request) = Fixture(update);
        var original = JsonSerializer.Serialize(plan);
        var response = update
            ? await page.OnPostUpdateCompensationTaskAsync(request.OrchestrationId, request.VersionId, request.TaskId,
                request.Key, request.Name, topic, "1.0.0", 0, "Sequential", "", "Stop", true, false, "")
            : await page.OnPostCreateCompensationTaskAsync(request.OrchestrationId, request.VersionId, request.StageId,
                request.Key, request.Name, topic, "1.0.0", "Sequential", "", "Stop", true, false, "");
        var bad = Assert.IsType<BadRequestObjectResult>(response);
        Assert.Contains("BindingControlCharacter", JsonSerializer.Serialize(bad.Value));
        Assert.Equal(original, JsonSerializer.Serialize(plan));
        Assert.DoesNotContain(repository.ReceivedCalls(), call => call.GetMethodInfo().Name == "Upsert");
    }

    /// <summary>Provider-specific names survive and the API explicitly reports unverified existence.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task ValidJsonSavePreservesNamesAndReturnsUnverifiedWarnings(bool update, bool withContract)
    {
        var (page, repository, plan, request) = Fixture(update);
        request.Topic = "Orders-QA / Undo_v1";
        request.HasMessagingSchemaValidation = withContract;
        request.MessagingSchemaContractKey = withContract ? "Orders.Undo_v1" : "";
        using var cancellation = new CancellationTokenSource();
        var response = Assert.IsType<JsonResult>(await page.OnPostSaveCompensationTaskAsync(request, cancellation.Token));
        var payload = JsonSerializer.SerializeToElement(response.Value);
        Assert.True(payload.GetProperty("success").GetBoolean());
        var warnings = payload.GetProperty("warnings").EnumerateArray().ToArray();
        Assert.Equal(withContract ? 2 : 1, warnings.Length);
        Assert.All(warnings, item => Assert.Equal("BindingUnverified", item.GetProperty("Code").GetString()));
        Assert.Contains(warnings, item => item.GetProperty("FieldPath").GetString() == "Topic");
        if (withContract) Assert.Contains(warnings, item => item.GetProperty("FieldPath").GetString() == "MessagingSchemaContractKey");
        var stored = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(plan.StageDefinitions[0].TaskDefinitions).Configuration);
        Assert.Equal(request.Topic, stored.Topic);
        Assert.Equal(withContract ? request.MessagingSchemaContractKey : null, stored.SchemaBinding?.ContractKey);
        Assert.Null(stored.SchemaBinding?.Snapshot);
        await repository.Received(1).Upsert(plan, cancellation.Token);
    }

    /// <summary>Preserves valid provider-specific names on both older form endpoints.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ValidLegacySaveRemainsCompatible(bool update)
    {
        var (page, repository, plan, request) = Fixture(update);
        const string topic = "Orders-QA / Undo_v1";
        var response = update
            ? await page.OnPostUpdateCompensationTaskAsync(request.OrchestrationId, request.VersionId, request.TaskId,
                request.Key, request.Name, topic, "1.0.0", 0, "Sequential", "", "Stop", true, false, "")
            : await page.OnPostCreateCompensationTaskAsync(request.OrchestrationId, request.VersionId, request.StageId,
                request.Key, request.Name, topic, "1.0.0", "Sequential", "", "Stop", true, false, "");
        Assert.IsType<RedirectToPageResult>(response);
        Assert.Equal(topic, Assert.IsType<MessagingTaskConfiguration>(Assert.Single(plan.StageDefinitions[0].TaskDefinitions).Configuration).Topic);
        await repository.Received(1).Upsert(plan, Arg.Any<CancellationToken>());
    }

    /// <summary>Retains the existing missing-request rejection without storage writes.</summary>
    [Fact]
    public async Task NullJsonRequestRemainsRejected()
    {
        var (page, repository, _, _) = Fixture(false);
        Assert.IsType<BadRequestObjectResult>(await page.OnPostSaveCompensationTaskAsync(null));
        Assert.DoesNotContain(repository.ReceivedCalls(), call => call.GetMethodInfo().Name == "Upsert");
    }

    private (Page, ICompensationPlanRepository, CompensationPlanDefinition, Page.SaveCompensationTaskRequest) Fixture(bool update)
    {
        var orchestrationId = Id.New().ToString(); var versionId = Id.New().ToString();
        var stage = new CompensationStageDefinition { Id = Id.New(), Key = "Undo", Name = "Undo" };
        var plan = new CompensationPlanDefinition { Id = Id.New(), OrchestrationVersionId = new Id(Ulid.Parse(versionId)), StageDefinitions = [stage] };
        var task = new CompensationTaskDefinition { Id = Id.New(), CompensationStageDefinitionId = stage.Id,
            Key = "Existing", Name = "Existing", Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "Original.Topic" } };
        if (update) stage.TaskDefinitions.Add(task);
        var versions = Substitute.For<IOrchestrationVersionApplicationService>();
        versions.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>()).Returns(new OrchestrationVersionModel
            { Id = versionId, OrchestrationDefinitionId = orchestrationId, Status = OrchestrationVersionStatus.Draft });
        var repository = Substitute.For<ICompensationPlanRepository>();
        repository.GetByVersionId(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(plan);
        var page = new Page(Substitute.For<IOrchestrationApplicationService>(), versions,
            Substitute.For<IOrchestrationVersionReviewApplicationService>(), Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(), Substitute.For<ITriggerBindingApplicationService>(),
            Substitute.For<ISchemaContractCatalog>(), Options.Create(new OrchestratorDesignWebUIOptions()), repository);
        return (page, repository, plan, new Page.SaveCompensationTaskRequest { OrchestrationId = orchestrationId,
            VersionId = versionId, StageId = stage.Id.ToString(), TaskId = update ? task.Id.ToString() : "",
            Key = "UndoTask", Name = "Undo task", Topic = "Orders.Undo", IsEnabled = true });
    }
}
