using System.Net;
using System.Text.RegularExpressions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks the real library form, shell and model binding through an isolated HTTP test server.</summary>
public sealed class DomainValidationRenderingTests
{
    private const string Route = "/admin/design/domains";

    /// <summary>A duplicate create or edit renders its field error and submitted values, then permits a corrected retry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicatePostPreservesRenderedFormAndAllowsCorrectedRetry(bool editing)
    {
        var repository = Substitute.For<IDomainRepository>();
        var existing = new Domain { Id = Id.New(), Key = "Hydra", DisplayName = "Existing" };
        repository.GetByKey("Hydra", Arg.Any<CancellationToken>()).Returns(existing);
        var id = editing ? Id.New().ToString() : string.Empty;
        if (editing)
            repository.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>())
                .Returns(new Domain { Id = new Id(Ulid.Parse(id)), Key = "Original", DisplayName = "Original" });
        var service = CreateService(repository);
        await using var app = await StartAsync(service);
        using var client = app.GetTestClient();
        var token = await GetTokenAsync(client);

        using var response = await PostAsync(client, token, id, "Hydra");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(WebUtility.HtmlDecode(html).Contains("Domain key 'Hydra' already exists.", StringComparison.Ordinal), "Duplicate field error must be rendered.");
        Assert.True(html.Contains("data-valmsg-for=\"Input.Key\"", StringComparison.Ordinal), "The error must target the key field.");
        Assert.True(html.Contains("id=\"domainModal\"", StringComparison.Ordinal), "The complete domain modal must remain in the response.");
        Assert.True(html.Contains("modalElement.open?.();", StringComparison.Ordinal), "The invalid response must emit modal recovery.");
        Assert.False(html.Contains("window.OrchestratorMessages?.showValidation({", StringComparison.Ordinal), "Inline errors must not queue a second modal.");
        Assert.Equal("Hydra", InputValue(html, "domainKeyInput"));
        Assert.Equal(id, InputValue(html, "domainIdInput"));
        Assert.Equal("Retain & name", InputValue(html, "domainDisplayNameInput"));
        Assert.True(WebUtility.HtmlDecode(html).Contains("Retain this description", StringComparison.Ordinal), "The submitted description must remain rendered.");
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);

        using var corrected = await PostAsync(client, AntiforgeryToken(html), id, "NewDomain");
        Assert.Equal(HttpStatusCode.Redirect, corrected.StatusCode);
        await repository.Received(1).Upsert(Arg.Is<Domain>(domain => domain.Key == "NewDomain"), Arg.Any<CancellationToken>());
    }

    /// <summary>Server format validation renders the same form without invoking the application write operation.</summary>
    [Fact]
    public async Task InvalidKeyFormatReturnsRenderedFieldErrorWithoutCallingService()
    {
        var service = Substitute.For<IDomainApplicationService>();
        await using var app = await StartAsync(service);
        using var client = app.GetTestClient();
        var token = await GetTokenAsync(client);

        using var response = await PostAsync(client, token, string.Empty, "invalid key");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal("invalid key", InputValue(html, "domainKeyInput"));
        Assert.True(html.Contains("Use letters or numbers separated by dot or dash, starting with a letter.", StringComparison.Ordinal), "The format error must remain in the form.");
        Assert.True(html.Contains("modalElement.open?.();", StringComparison.Ordinal), "The invalid format response must emit modal recovery.");
        Assert.False(html.Contains("window.OrchestratorMessages?.showValidation({", StringComparison.Ordinal), "Inline errors must not queue a second modal.");
        await service.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    /// <summary>Expected failures without a matching input span remain visible in the modal summary.</summary>
    [Fact]
    public async Task UnmappedFieldFailureRemainsVisibleInFormSummary()
    {
        var service = Substitute.For<IDomainApplicationService>();
        service.Upsert(Arg.Any<UpsertDomainCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new FluentValidation.ValidationException([
                new FluentValidation.Results.ValidationFailure("UnmappedField", "Additional field validation failed.")
            ])));
        await using var app = await StartAsync(service);
        using var client = app.GetTestClient();
        var token = await GetTokenAsync(client);

        using var response = await PostAsync(client, token, string.Empty, "ValidKey");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(html.Contains("Additional field validation failed.", StringComparison.Ordinal), "The summary must retain unmapped field errors.");
        Assert.False(html.Contains("window.OrchestratorMessages?.showValidation({", StringComparison.Ordinal), "The summary replaces the duplicate notice.");
    }

    private static IDomainApplicationService CreateService(IDomainRepository repository)
    {
        var handler = new UpsertDomainCommandHandler(repository);
        var service = Substitute.For<IDomainApplicationService>();
        service.Upsert(Arg.Any<UpsertDomainCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => handler.Handle(call.Arg<UpsertDomainCommand>(), call.Arg<CancellationToken>()));
        return service;
    }

    private static async Task<WebApplication> StartAsync(IDomainApplicationService service)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddSingleton(service);
        builder.Services.AddOrchestratorControlPlaneWebUI();
        var app = builder.Build();
        app.UseAntiforgery();
        app.MapRazorPages();
        await app.StartAsync();
        return app;
    }

    private static async Task<string> GetTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Synthetic antiforgery material stays inside this test process and is never written to evidence.
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies.Select(cookie => cookie.Split(';')[0])));
        return AntiforgeryToken(await response.Content.ReadAsStringAsync());
    }

    private static string AntiforgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "The real form must emit an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static string InputValue(string html, string id)
    {
        var input = Regex.Match(html, "<input[^>]*id=\"" + Regex.Escape(id) + "\"[^>]*>").Value;
        var value = Regex.Match(input, "value=\"([^\"]*)\"");
        Assert.True(value.Success, "The submitted input must remain rendered: " + id);
        return WebUtility.HtmlDecode(value.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string token, string id, string key)
        => client.PostAsync(Route + "?handler=Upsert", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Input.DomainId"] = id,
            ["Input.Key"] = key,
            ["Input.DisplayName"] = "Retain & name",
            ["Input.Description"] = "Retain this description"
        }));
}
