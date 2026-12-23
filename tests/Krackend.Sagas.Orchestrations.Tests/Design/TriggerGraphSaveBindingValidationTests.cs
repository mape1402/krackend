using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using NSubstitute;
using Page = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Exercises raw trigger bindings through the actual JSON PageModel save boundary.</summary>
public sealed class TriggerGraphSaveBindingValidationTests
{
    /// <summary>Invalid bindings return field diagnostics before service lookup or persistence.</summary>
    [Theory]
    [InlineData(false, "EventTopic", "Orders\nCreated", "BindingControlCharacter")]
    [InlineData(true, "EventTopic", "Orders\nCreated", "BindingControlCharacter")]
    [InlineData(false, "EventTopic", " ", "BindingRequired")]
    [InlineData(true, "EventTopic", " ", "BindingRequired")]
    [InlineData(false, "EventSchemaContractKey", "Orders\tCreated", "BindingControlCharacter")]
    [InlineData(true, "EventSchemaContractKey", "Orders\tCreated", "BindingControlCharacter")]
    [InlineData(false, "CompensationMessagingTopic", "Undo\rOrder", "BindingControlCharacter")]
    [InlineData(true, "CompensationMessagingTopic", "Undo\rOrder", "BindingControlCharacter")]
    [InlineData(false, "CompensationMessagingTopic", " ", "BindingRequired")]
    [InlineData(true, "CompensationMessagingTopic", " ", "BindingRequired")]
    [InlineData(false, "CompensationSchemaContractKey", "Undo\0Order", "BindingControlCharacter")]
    [InlineData(true, "CompensationSchemaContractKey", "Undo\0Order", "BindingControlCharacter")]
    public async Task RawInvalidBindingsFailBeforeServiceCalls(bool update, string field, string invalid, string code)
    {
        var (page, service, request) = Fixture(update);
        request.HasCompensation = field.StartsWith("Compensation", StringComparison.Ordinal);
        typeof(Page.UpsertTriggerInput).GetProperty(field)!.SetValue(request, invalid);
        var original = JsonSerializer.Serialize(request);

        var response = Assert.IsType<BadRequestObjectResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", request));
        var json = JsonSerializer.SerializeToElement(response.Value);

        Assert.Contains(json.GetProperty("fieldErrors").EnumerateArray(), item =>
            item.GetProperty("FieldPath").GetString() == field && item.GetProperty("Code").GetString() == code);
        Assert.Equal(original, JsonSerializer.Serialize(request));
        Assert.Empty(service.ReceivedCalls());
    }

    /// <summary>Provider-specific names survive save and unresolved existence remains explicitly warned.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task ValidSavePreservesNamesAndReturnsUnverifiedWarnings(bool update, bool withContract)
    {
        var (page, service, request) = Fixture(update);
        request.EventTopic = "Orders-QA / Created_v1";
        request.EventSchemaContractKey = withContract ? "Orders.Created_v1" : "";
        using var cancellation = new CancellationTokenSource();

        var response = Assert.IsType<JsonResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", request, cancellation.Token));
        var json = JsonSerializer.SerializeToElement(response.Value);
        var warnings = json.GetProperty("warnings").EnumerateArray().ToArray();
        Assert.Equal(withContract ? 2 : 1, warnings.Length);
        Assert.All(warnings, item => Assert.Equal("BindingUnverified", item.GetProperty("Code").GetString()));
        var call = Assert.Single(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
        var channel = call.GetArguments()[0] switch
        {
            CreateTriggerBindingCommand create => create.TriggerChannel,
            UpdateTriggerBindingCommand edit => edit.TriggerChannel,
            _ => throw new InvalidOperationException("Unexpected service operation.")
        };
        var messaging = Assert.IsType<EventTriggerChannel>(channel);
        Assert.Equal(request.EventTopic, messaging.Topic);
        Assert.Equal(withContract ? request.EventSchemaContractKey : null, messaging.SchemaBinding?.ContractKey);
        Assert.Equal(cancellation.Token, call.GetArguments()[1]);
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("id").GetString()));
        if (update) Assert.Equal(request.TriggerId, json.GetProperty("id").GetString());
    }

    /// <summary>Disabled compensation input does not become an active binding validation target.</summary>
    [Fact]
    public async Task InactiveCompensationDataRemainsIgnored()
    {
        var (page, _, request) = Fixture(false);
        request.CompensationMessagingTopic = "ignored\nvalue";
        Assert.IsType<JsonResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", request));
    }

    /// <summary>Null requests remain rejected before any service operation.</summary>
    [Fact]
    public async Task NullRequestRemainsRejected()
    {
        var (page, service, _) = Fixture(false);
        Assert.IsType<BadRequestResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", null));
        Assert.Empty(service.ReceivedCalls());
    }

    /// <summary>The existing trigger-key grammar still rejects invalid keys.</summary>
    [Fact]
    public async Task ExistingIdentityValidationIsPreserved()
    {
        var (page, service, request) = Fixture(false);
        request.Key = "invalid key";
        Assert.IsType<BadRequestObjectResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", request));
        Assert.Empty(service.ReceivedCalls());
    }

    /// <summary>Missing update targets cannot become silent creations.</summary>
    [Fact]
    public async Task MissingUpdateTargetRemainsNotFound()
    {
        var (page, service, request) = Fixture(true);
        service.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns((TriggerBindingModel)null!);
        Assert.IsType<NotFoundResult>(await page.OnPostSaveTriggerAsync("orchestration", "version", request));
        Assert.DoesNotContain(service.ReceivedCalls(), call => call.GetMethodInfo().Name is "Create" or "Update");
    }

    private (Page, ITriggerBindingApplicationService, Page.UpsertTriggerInput) Fixture(bool update)
    {
        var id = Id.New().ToString();
        var service = Substitute.For<ITriggerBindingApplicationService>();
        service.Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(id);
        service.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns(new TriggerBindingModel { Id = id });
        var page = new Page(Substitute.For<IOrchestrationApplicationService>(), Substitute.For<IOrchestrationVersionApplicationService>(),
            Substitute.For<IOrchestrationVersionReviewApplicationService>(), Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(), service, Substitute.For<ISchemaContractCatalog>(), Options.Create(new OrchestratorDesignWebUIOptions()));
        page.PageContext = new PageContext { HttpContext = new DefaultHttpContext() };
        return (page, service, new Page.UpsertTriggerInput { TriggerId = update ? id : "", Key = "Created", EventTopic = "Orders.Created", CompensationMessagingTopic = "Orders.Undo" });
    }
}
