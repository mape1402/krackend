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

/// <summary>Exercises the legacy form handler with actual PageModel validation and substituted services.</summary>
public sealed class LegacyTriggerBindingValidationTests
{
    /// <summary>Raw invalid references get field errors without lookup, mutation or persistence.</summary>
    [Theory]
    [InlineData(false, "EventTopic", "Orders\nCreated")]
    [InlineData(true, "EventTopic", "Orders\nCreated")]
    [InlineData(false, "EventTopic", " ")]
    [InlineData(true, "EventTopic", " ")]
    [InlineData(false, "EventSchemaContractKey", "Orders\tCreated")]
    [InlineData(true, "EventSchemaContractKey", "Orders\tCreated")]
    [InlineData(false, "CompensationMessagingTopic", "Undo\rOrder")]
    [InlineData(true, "CompensationMessagingTopic", "Undo\rOrder")]
    [InlineData(false, "CompensationMessagingTopic", " ")]
    [InlineData(true, "CompensationMessagingTopic", " ")]
    [InlineData(false, "CompensationSchemaContractKey", "Undo\0Order")]
    [InlineData(true, "CompensationSchemaContractKey", "Undo\0Order")]
    public async Task InvalidRawReferencesRemainOnPageWithFieldErrors(bool update, string field, string invalid)
    {
        var (page, service) = Fixture(update);
        page.TriggerInput.HasCompensation = field.StartsWith("Compensation", StringComparison.Ordinal);
        typeof(Page.UpsertTriggerInput).GetProperty(field)!.SetValue(page.TriggerInput, invalid);
        var original = JsonSerializer.Serialize(page.TriggerInput);

        Assert.IsType<PageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version"));
        Assert.True(page.ModelState.TryGetValue("TriggerInput." + field, out var state));
        Assert.NotEmpty(state!.Errors);
        Assert.Equal(original, JsonSerializer.Serialize(page.TriggerInput));
        Assert.Empty(service.ReceivedCalls());
        Assert.Equal("orchestration", page.OrchestrationId);
        Assert.Equal("version", page.VersionId);
    }

    /// <summary>Valid creates and edits keep existing HTML redirects, provider names and enabled semantics.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task ValidReferencesKeepLegacyRedirectAndServiceSemantics(bool update, bool withContract)
    {
        var (page, service) = Fixture(update);
        page.TriggerInput.EventTopic = "Orders-QA / Created_v1";
        page.TriggerInput.EventSchemaContractKey = withContract ? "Orders.Created_v1" : "";
        page.TriggerInput.IsEnabled = false;
        using var cancellation = new CancellationTokenSource();

        var redirect = Assert.IsType<RedirectToPageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version", cancellation.Token));
        Assert.Equal("/OrchestrationVersions/Details", redirect.PageName);
        Assert.True(page.ModelState.IsValid);
        var call = Assert.Single(service.ReceivedCalls(), x => x.GetMethodInfo().Name is "Create" or "Update");
        var channel = call.GetArguments()[0] switch
        {
            CreateTriggerBindingCommand create => create.TriggerChannel,
            UpdateTriggerBindingCommand edit => edit.TriggerChannel,
            _ => throw new InvalidOperationException("Unexpected operation.")
        };
        var messaging = Assert.IsType<EventTriggerChannel>(channel);
        Assert.Equal(page.TriggerInput.EventTopic, messaging.Topic);
        Assert.Equal(withContract ? page.TriggerInput.EventSchemaContractKey : null, messaging.SchemaBinding?.ContractKey);
        Assert.Equal(cancellation.Token, call.GetArguments()[1]);
        if (call.GetArguments()[0] is CreateTriggerBindingCommand createCommand) Assert.True(createCommand.IsEnabled);
        if (call.GetArguments()[0] is UpdateTriggerBindingCommand updateCommand) Assert.True(updateCommand.IsEnabled);
    }

    /// <summary>Disabled compensation fields remain inactive and optional empty schema keys stay optional.</summary>
    [Fact]
    public async Task InactiveCompensationReferencesRemainIgnored()
    {
        var (page, _) = Fixture(false);
        page.TriggerInput.CompensationMessagingTopic = "ignored\nvalue";
        page.TriggerInput.CompensationSchemaContractKey = "ignored\tcontract";
        Assert.IsType<RedirectToPageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version"));
    }

    /// <summary>A missing update target retains the legacy redirect and cannot turn into creation.</summary>
    [Fact]
    public async Task MissingUpdateRetainsRedirectWithoutPersistence()
    {
        var (page, service) = Fixture(true);
        service.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns((TriggerBindingModel)null!);
        Assert.IsType<RedirectToPageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version"));
        Assert.DoesNotContain(service.ReceivedCalls(), x => x.GetMethodInfo().Name is "Create" or "Update");
    }

    /// <summary>The existing identity grammar remains enforced.</summary>
    [Fact]
    public async Task InvalidIdentityStillReturnsPage()
    {
        var (page, service) = Fixture(false);
        page.TriggerInput.Key = "invalid key";
        Assert.IsType<PageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version"));
        Assert.False(page.ModelState.IsValid);
        Assert.Empty(service.ReceivedCalls());
    }

    /// <summary>Raw reference errors must not hide existing DSL/provider errors or change their field keys.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task CombinedRawDslAndProviderErrorsAreReturnedBeforeLookup(bool update, bool controlCharacters)
    {
        var (page, service) = Fixture(update);
        page.TriggerInput.EventTopic = controlCharacters ? "Orders\nCreated" : "";
        page.TriggerInput.HasCompensation = true;
        page.TriggerInput.CompensationMessagingTopic = controlCharacters ? "Undo\rOrder" : "";
        page.TriggerInput.HasEventValidation = true;
        page.TriggerInput.EventValidationDsl = "";
        page.TriggerInput.EventSchemaRegistryProviderId = "not-a-ulid";
        page.TriggerInput.CompensationSchemaRegistryProviderId = "also-not-a-ulid";
        var original = JsonSerializer.Serialize(page.TriggerInput);

        Assert.IsType<PageResult>(await page.OnPostUpsertTriggerAsync("orchestration", "version"));
        foreach (var field in new[] { "EventValidationDsl", "EventSchemaRegistryProviderId", "CompensationSchemaRegistryProviderId" })
        {
            Assert.True(page.ModelState.TryGetValue(field, out var state), "Missing existing field: " + field);
            Assert.NotEmpty(state!.Errors);
        }
        Assert.NotEmpty(page.ModelState["TriggerInput.EventTopic"]!.Errors);
        Assert.NotEmpty(page.ModelState["TriggerInput.CompensationMessagingTopic"]!.Errors);
        if (!controlCharacters)
        {
            Assert.NotEmpty(page.ModelState["EventTopic"]!.Errors);
            Assert.NotEmpty(page.ModelState["CompensationMessagingTopic"]!.Errors);
        }
        Assert.Equal(original, JsonSerializer.Serialize(page.TriggerInput));
        Assert.Empty(service.ReceivedCalls());
    }

    private (Page, ITriggerBindingApplicationService) Fixture(bool update)
    {
        var id = Id.New().ToString();
        var service = Substitute.For<ITriggerBindingApplicationService>();
        service.Create(Arg.Any<CreateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(id);
        service.GetById(Arg.Any<GetTriggerBindingByIdQuery>(), Arg.Any<CancellationToken>()).Returns(new TriggerBindingModel { Id = id, IsEnabled = true });
        var page = new Page(Substitute.For<IOrchestrationApplicationService>(), Substitute.For<IOrchestrationVersionApplicationService>(),
            Substitute.For<IOrchestrationVersionReviewApplicationService>(), Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(), service, Substitute.For<ISchemaContractCatalog>(), Options.Create(new OrchestratorDesignWebUIOptions()));
        page.PageContext = new PageContext { HttpContext = new DefaultHttpContext() };
        page.TriggerInput = new Page.UpsertTriggerInput { TriggerId = update ? id : "", Key = "Created", EventTopic = "Orders.Created", CompensationMessagingTopic = "Orders.Undo" };
        return (page, service);
    }
}
