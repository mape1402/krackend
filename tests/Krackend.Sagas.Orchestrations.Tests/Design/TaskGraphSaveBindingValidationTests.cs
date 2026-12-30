using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using NSubstitute;
using Page = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationStages.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Executes the actual task form/AJAX boundary without a database or live provider.</summary>
public sealed class TaskGraphSaveBindingValidationTests
{
    /// <summary>Raw reference errors return structured failures before lookup or persistence.</summary>
    [Theory]
    [InlineData(false, "MessagingTopic", "Orders\nCreated", "BindingControlCharacter")]
    [InlineData(true, "MessagingTopic", "Orders\nCreated", "BindingControlCharacter")]
    [InlineData(false, "MessagingTopic", " ", "BindingRequired")]
    [InlineData(true, "MessagingTopic", " ", "BindingRequired")]
    [InlineData(false, "MessagingSchemaContractKey", "Orders\tCreated", "BindingControlCharacter")]
    [InlineData(true, "MessagingSchemaContractKey", "Orders\tCreated", "BindingControlCharacter")]
    [InlineData(false, "CompensationMessagingTopic", "Undo\rOrder", "BindingControlCharacter")]
    [InlineData(true, "CompensationMessagingTopic", "Undo\rOrder", "BindingControlCharacter")]
    [InlineData(false, "CompensationMessagingTopic", " ", "BindingRequired")]
    [InlineData(true, "CompensationMessagingTopic", " ", "BindingRequired")]
    [InlineData(false, "CompensationMessagingSchemaContractKey", "Undo\0Order", "BindingControlCharacter")]
    [InlineData(true, "CompensationMessagingSchemaContractKey", "Undo\0Order", "BindingControlCharacter")]
    public async Task RawInvalidBindingsAreNotReportedAsSuccessfulHtml(bool update, string field, string invalid, string code)
    {
        var (page, service) = Fixture(update);
        page.NewTask.HasCompensation = field.StartsWith("Compensation", StringComparison.Ordinal);
        typeof(Page.CreateTaskInput).GetProperty(field)!.SetValue(page.NewTask, invalid);
        var original = JsonSerializer.Serialize(page.NewTask);

        var result = Assert.IsType<BadRequestObjectResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
        var payload = JsonSerializer.SerializeToElement(result.Value);
        Assert.Contains(payload.GetProperty("fieldErrors").EnumerateArray(), item =>
            item.GetProperty("FieldPath").GetString() == "NewTask." + field && item.GetProperty("Code").GetString() == code);
        Assert.Empty(service.ReceivedCalls());
        Assert.Equal(original, JsonSerializer.Serialize(page.NewTask));
    }

    /// <summary>Framework ModelState failures must not return an HTML success to AJAX callers.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task GeneralModelErrorsReturnFieldDiagnostics(bool update)
    {
        var (page, service) = Fixture(update);
        page.ModelState.AddModelError("NewTask.Name", "Capture the task name.");
        page.ModelState.AddModelError("NewTask", "Review the submitted task.");
        var result = Assert.IsType<BadRequestObjectResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
        var payload = JsonSerializer.SerializeToElement(result.Value);
        Assert.Contains(payload.GetProperty("fieldErrors").EnumerateArray(), item => item.GetProperty("FieldPath").GetString() == "NewTask.Name");
        Assert.Contains(payload.GetProperty("fieldErrors").EnumerateArray(), item => item.GetProperty("FieldPath").GetString() == "NewTask");
        Assert.Empty(service.ReceivedCalls());
    }

    /// <summary>Valid saves preserve provider-owned names and expose unresolved existence.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task ValidAjaxSaveReturnsIdentityAndUnverifiedWarnings(bool update, bool withContract)
    {
        var (page, service) = Fixture(update);
        page.NewTask.MessagingTopic = "Orders-QA / Created_v1";
        page.NewTask.HasMessagingSchemaValidation = withContract;
        page.NewTask.MessagingSchemaContractKey = withContract ? "Orders.Created_v1" : "";
        using var cancellation = new CancellationTokenSource();
        var result = Assert.IsType<JsonResult>(await page.OnPostCreateTaskAsync("orchestration", "version", cancellationToken: cancellation.Token));
        var payload = JsonSerializer.SerializeToElement(result.Value);
        var warnings = payload.GetProperty("warnings").EnumerateArray().ToArray();
        Assert.Equal(withContract ? 2 : 1, warnings.Length);
        Assert.All(warnings, item => Assert.Equal("BindingUnverified", item.GetProperty("Code").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("id").GetString()));
        if (update) Assert.Equal(page.NewTask.TaskId, payload.GetProperty("id").GetString());
        var call = Assert.Single(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
        var configuration = call.GetArguments()[0] switch
        {
            CreateTaskDefinitionCommand create => create.Configuration,
            UpdateTaskDefinitionCommand edit => edit.Configuration,
            _ => throw new InvalidOperationException("Unexpected service operation.")
        };
        var messaging = Assert.IsType<MessagingTaskConfiguration>(configuration);
        Assert.Equal(page.NewTask.MessagingTopic, messaging.Topic);
        Assert.Equal(withContract ? page.NewTask.MessagingSchemaContractKey : null, messaging.SchemaBinding?.ContractKey);
        Assert.Equal(cancellation.Token, call.GetArguments()[1]);
    }

    /// <summary>Missing update targets cannot redirect AJAX callers into a false success.</summary>
    [Fact]
    public async Task MissingAjaxUpdateRemainsExplicitlyNotFound()
    {
        var (page, service) = Fixture(true);
        service.GetById(Arg.Any<GetTaskDefinitionByIdQuery>(), Arg.Any<CancellationToken>()).Returns((TaskDefinitionModel)null!);
        Assert.IsType<NotFoundObjectResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
        Assert.DoesNotContain(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
    }

    /// <summary>The existing HTML missing-target redirect is retained.</summary>
    [Fact]
    public async Task MissingHtmlUpdateRetainsRedirect()
    {
        var (page, service) = Fixture(true, false);
        service.GetById(Arg.Any<GetTaskDefinitionByIdQuery>(), Arg.Any<CancellationToken>()).Returns((TaskDefinitionModel)null!);
        Assert.IsType<RedirectToPageResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
        Assert.DoesNotContain(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
    }

    /// <summary>Traditional valid form posts retain redirect semantics.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ValidHtmlSaveRetainsRedirect(bool update)
    {
        var (page, _) = Fixture(update, false);
        Assert.IsType<RedirectToPageResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
    }

    /// <summary>Traditional invalid form posts retain their page and ModelState.</summary>
    [Fact]
    public async Task InvalidHtmlSaveRetainsValidationPage()
    {
        var (page, service) = Fixture(false, false);
        page.NewTask.MessagingTopic = "";
        Assert.IsType<PageResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
        Assert.False(page.ModelState.IsValid);
        Assert.DoesNotContain(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
    }

    /// <summary>Inactive compensation fields do not become active reference validations.</summary>
    [Fact]
    public async Task InactiveCompensationRemainsIgnored()
    {
        var (page, _) = Fixture(false);
        page.NewTask.CompensationMessagingTopic = "ignored\nvalue";
        Assert.IsType<JsonResult>(await page.OnPostCreateTaskAsync("orchestration", "version"));
    }

    private (Page, ITaskApplicationService) Fixture(bool update, bool ajax = true)
    {
        var id = Id.New().ToString();
        var service = Substitute.For<ITaskApplicationService>();
        service.Create(Arg.Any<CreateTaskDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(id);
        service.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TaskDefinitionModel>());
        service.GetById(Arg.Any<GetTaskDefinitionByIdQuery>(), Arg.Any<CancellationToken>()).Returns(new TaskDefinitionModel
        { Id = id, Key = "Send", Name = "Send task", Kind = TaskKind.Messaging, IsEnabled = true, Configuration = new MessagingTaskConfiguration { Topic = "Original.Topic" } });
        var page = new Page(Substitute.For<IStageApplicationService>(), service, Substitute.For<IParallelGroupApplicationService>(),
            Substitute.For<IOrchestrationVersionApplicationService>(), Substitute.For<IOrchestrationSchemaContextApplicationService>(),
            Substitute.For<ISchemaContractCatalog>(), Options.Create(new OrchestratorDesignWebUIOptions()));
        page.PageContext = new PageContext { HttpContext = new DefaultHttpContext() };
        if (ajax) page.Request.Headers.Accept = "application/json";
        page.NewTask = new Page.CreateTaskInput { TaskId = update ? id : "", StageId = Id.New().ToString(), Key = "Send", Name = "Send task", MessagingTopic = "Orders.Created", CompensationMessagingTopic = "Orders.Undo" };
        return (page, service);
    }
}
