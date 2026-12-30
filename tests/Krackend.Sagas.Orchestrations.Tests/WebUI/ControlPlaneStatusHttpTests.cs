using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using CPDesign = Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using CPSecurity = Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Exercises status audit identity and visible projections through compiled Razor and HTTP.</summary>
public sealed class ControlPlaneStatusHttpTests
{
    [Fact]
    public async Task AuthenticatedStatusPostWritesAnOperationEvent()
    {
        var store = Substitute.For<IOperationAuditStore>();
        await using var host = await BuildHost("deactivate", auditStore: store);

        using var response = await Post(host.App, "deactivate", "mixed");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var call = Assert.Single(store.ReceivedCalls().Where(x => x.GetMethodInfo().Name == nameof(IOperationAuditStore.AppendAsync)));
        var auditEvent = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("trusted-operator", auditEvent.Actor);
        Assert.Equal("definition", auditEvent.ResourceId);
        Assert.Equal("succeeded", auditEvent.Result);
        Assert.NotEqual(Guid.Empty, auditEvent.CorrelationId);
    }

    [Fact]
    public async Task UnavailableStatusPostRecordsFailure()
    {
        var store = Substitute.For<IOperationAuditStore>();
        await using var host = await BuildHost("deactivate", unsupported: true, auditStore: store);

        using var response = await Post(host.App, "deactivate", "mixed");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var call = Assert.Single(store.ReceivedCalls().Where(x => x.GetMethodInfo().Name == nameof(IOperationAuditStore.AppendAsync)));
        var auditEvent = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("failed", auditEvent.Result);
    }

    [Theory]
    [InlineData("teams", "Teams")]
    [InlineData("orchestrations", "Orchestrations")]
    [InlineData("domains", "Domains")]
    [InlineData("metadata", "Metadata")]
    public async Task CatalogPagesRenderOneVisiblePrimaryHeading(string catalog, string title)
    {
        await using var host = await BuildHost("team");
        using var client = host.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Identity", "mixed");
        using var response = await client.GetAsync($"/test/{catalog}");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1(?:\\s|>)"));
        Assert.Contains($"<header class=\"od-page-heading\"><h1>{title}</h1></header>", html);
    }

    [Fact]
    public async Task DynamicPageHeadingEncodesTheOrchestrationName()
    {
        await using var host = await BuildHost("deactivate", definitionName: "Title <unsafe>");
        using var client = host.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Identity", "mixed");
        using var response = await client.GetAsync("/test/definition?orchestrationId=definition");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var heading = System.Text.RegularExpressions.Regex.Match(html, "<h1>(.*?)</h1>").Groups[1].Value;
        Assert.Contains("Title &lt;unsafe&gt;", heading);
        Assert.DoesNotContain("<unsafe>", heading);
    }

    [Theory]
    [InlineData("team")]
    [InlineData("activate")]
    [InlineData("deactivate")]
    [InlineData("toggle-off")]
    [InlineData("toggle-on")]
    public async Task StatusPostsUseTheAuthenticatedIdentityWithValidAntiforgery(string operation)
    {
        await using var host = await BuildHost(operation);
        using var response = await Post(host.App, operation, "mixed");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("trusted-operator", Assert.Single(host.Writes()).GetType().GetProperty("Actor")!.GetValue(Assert.Single(host.Writes())));
    }

    [Theory]
    [InlineData("team")]
    [InlineData("activate")]
    [InlineData("deactivate")]
    [InlineData("toggle-off")]
    public async Task InvalidAuthenticatedActorIsForbiddenBeforeAnyStatusWrite(string operation)
    {
        await using var host = await BuildHost(operation);
        using var response = await Post(host.App, operation, "invalid");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Writes());
    }

    [Theory]
    [InlineData("team")]
    [InlineData("activate")]
    [InlineData("deactivate")]
    [InlineData("toggle-off")]
    public async Task UnsupportedAuditedProviderReturnsSafeUnavailable(string operation)
    {
        await using var host = await BuildHost(operation, unsupported: true);
        using var response = await Post(host.App, operation, "mixed");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("private-provider", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("team")]
    [InlineData("activate")]
    public async Task HostAuthenticationIsStillRequired(string operation)
    {
        await using var host = await BuildHost(operation);
        using var response = await Post(host.App, operation, "anonymous");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(host.Writes());
    }

    [Fact]
    public async Task StatusPostWithoutAntiforgeryCannotWrite()
    {
        await using var host = await BuildHost("team");
        using var response = await Post(host.App, "team", "mixed", token: false);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Writes());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DefinitionDetailsActuallyRenderStatusAuditOrExplicitUnknown(bool recorded)
    {
        await using var host = await BuildHost("deactivate", recorded: recorded);
        using var client = host.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Identity", "mixed");
        using var response = await client.GetAsync("/test/definition?orchestrationId=definition");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Definition status audit", html);
        Assert.Contains("Status changed by", html);
        Assert.Contains(recorded ? "actor-canary&lt;unsafe&gt;" : "Not recorded", html);
        if (recorded) Assert.Contains("2026-12-22 11:00:00Z", html);
        Assert.DoesNotContain("actor-canary<unsafe>", html);
    }

    [Theory]
    [InlineData("teams", true)]
    [InlineData("teams", false)]
    [InlineData("orchestrations", true)]
    [InlineData("orchestrations", false)]
    public async Task CatalogJsonProjectsRecordedStatusOrExplicitUnknown(string catalog, bool recorded)
    {
        await using var host = await BuildHost("team", recorded: recorded);
        using var client = host.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Identity", "mixed");
        using var response = await client.GetAsync($"/test/{catalog}?handler=List");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(recorded ? "actor-canary<unsafe>" : "Not recorded", item.GetProperty("statusChangedBy").GetString());
        Assert.Equal(recorded ? "2026-12-22 11:00:00Z" : "Not recorded", item.GetProperty("statusChangedOnUtc").GetString());
    }

    [Theory]
    [InlineData("domain-save", "Domain saved")]
    [InlineData("domain-state", "Domain updated")]
    [InlineData("team-save", "Team saved")]
    [InlineData("team", "Team updated")]
    [InlineData("member-add", "Team membership saved")]
    [InlineData("member-remove", "Team membership saved")]
    [InlineData("definition-create", "Orchestration saved")]
    [InlineData("definition-update", "Orchestration saved")]
    [InlineData("definition-create-page", "Orchestration saved")]
    [InlineData("activate", "Orchestration updated")]
    [InlineData("deactivate", "Orchestration updated")]
    [InlineData("toggle-off", "Orchestration updated")]
    [InlineData("toggle-on", "Orchestration updated")]
    [InlineData("metadata-delete", "Metadata removed")]
    public async Task SuccessfulCrudRedirectCarriesFeedbackThatCanBeConsumedOnlyOnce(string operation, string title)
    {
        await using var host = await BuildHost(operation);
        using var client = host.App.GetTestClient();
        var cookies = new Dictionary<string, string>();
        using var response = await PostCrud(client, operation, cookies);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        MergeCookies(client, cookies, response);
        using var first = await client.GetAsync("/test/feedback");
        using var feedback = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(title, feedback.RootElement.GetProperty("title").GetString());
        Assert.Equal("success", feedback.RootElement.GetProperty("type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(feedback.RootElement.GetProperty("body").GetString()));
        MergeCookies(client, cookies, first);
        using var second = await client.GetAsync("/test/feedback");
        using var consumed = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, consumed.RootElement.GetProperty("title").ValueKind);
    }

    [Theory]
    [InlineData("domain-save")]
    [InlineData("domain-state")]
    [InlineData("team-save")]
    [InlineData("team")]
    [InlineData("member-add")]
    [InlineData("member-remove")]
    [InlineData("definition-create")]
    [InlineData("definition-update")]
    [InlineData("metadata-delete")]
    public async Task UnconfirmedServiceOutcomeCannotProduceASuccessNotification(string operation)
    {
        await using var host = await BuildHost(operation, succeeded: false);
        using var client = host.App.GetTestClient();
        var cookies = new Dictionary<string, string>();
        if (operation is "domain-save" or "team-save")
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => PostCrud(client, operation, cookies));
        }
        else
        {
            using var response = await PostCrud(client, operation, cookies);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            MergeCookies(client, cookies, response);
        }
        using var first = await client.GetAsync("/test/feedback");
        using var feedback = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, feedback.RootElement.GetProperty("title").ValueKind);
    }

    [Theory]
    [InlineData("domain-save")]
    [InlineData("team-save")]
    [InlineData("definition-create")]
    public async Task InvalidCrudFormCannotMutateOrReportSuccess(string operation)
    {
        await using var host = await BuildHost(operation);
        using var client = host.App.GetTestClient();
        var cookies = new Dictionary<string, string>();
        using var response = await PostCrud(client, operation, cookies, invalid: true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(host.Writes());
        MergeCookies(client, cookies, response);
        using var feedbackResponse = await client.GetAsync("/test/feedback");
        using var feedback = JsonDocument.Parse(await feedbackResponse.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, feedback.RootElement.GetProperty("title").ValueKind);
    }

    [Fact]
    public async Task SharedCompiledRazorLayoutRendersAndConsumesTheSuccessAfterRedirect()
    {
        await using var host = await BuildHost("team-save");
        using var client = host.App.GetTestClient();
        var cookies = new Dictionary<string, string>();
        using var response = await PostCrud(client, "team-save", cookies);
        MergeCookies(client, cookies, response);
        using var rendered = await client.GetAsync("/test/teams");
        var html = await rendered.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
        Assert.Contains("Team saved", html);
        Assert.Contains("OrchestratorMessages?.notify", html);
        MergeCookies(client, cookies, rendered);
        using var refresh = await client.GetAsync("/test/teams");
        Assert.DoesNotContain("Team saved", await refresh.Content.ReadAsStringAsync());
    }

    private static async Task<Host> BuildHost(string operation, bool unsupported = false, bool recorded = true, bool succeeded = true, string definitionName = "Definition", IOperationAuditStore auditStore = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, IdentityHandler>("test", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("writers", policy => policy.RequireAuthenticatedUser().RequireRole("Writer")));
        builder.Services.AddOrchestratorControlPlaneWebUI();
        if (auditStore is not null) builder.Services.AddSingleton(auditStore);
        builder.Services.Configure<RazorPagesOptions>(options =>
        {
            options.Conventions.AddAreaPageRoute("OrchestratorSecurity", "/Teams/Index", "test/teams");
            options.Conventions.AddAreaPageRoute("OrchestratorDesign", "/Orchestrations/Index", "test/orchestrations");
            options.Conventions.AddAreaPageRoute("OrchestratorDesign", "/Orchestrations/Details", "test/definition");
            options.Conventions.AddAreaPageRoute("OrchestratorDesign", "/Domains/Index", "test/domains");
            options.Conventions.AddAreaPageRoute("OrchestratorDesign", "/Metadata/Index", "test/metadata");
            options.Conventions.AddAreaPageRoute("OrchestratorDesign", "/Orchestrations/Create", "test/create-definition");
        });
        var teams = Substitute.For<CPSecurity.ITeamApplicationService>();
        var definitions = Substitute.For<CPDesign.IOrchestrationApplicationService>();
        var domains = Substitute.For<CPDesign.IDomainApplicationService>();
        var metadata = Substitute.For<CPDesign.IMetadataDescriptorApplicationService>();
        var actor = recorded ? "actor-canary<unsafe>" : "";
        DateTime? time = recorded ? new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc) : null;
        var definition = new CPDesign.OrchestrationDefinitionModel
        { Id = "definition", Name = definitionName, Key = "definition", IsActive = operation != "toggle-on", StatusChangedBy = actor, StatusChangedOnUtc = time };
        definitions.GetById(Arg.Any<CPDesign.GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>()).Returns(definition);
        definitions.GetAll(Arg.Any<CPDesign.GetOrchestrationDefinitionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(new CPDesign.ApplicationPagedResult<CPDesign.OrchestrationDefinitionModel>(1, 1, 1, 25, [definition]));
        teams.GetAll(Arg.Any<CPSecurity.GetTeamsQuery>(), Arg.Any<CancellationToken>()).Returns(
            new CPSecurity.ApplicationPagedResult<CPSecurity.TeamModel>(1, 1, 1, 25,
                [new CPSecurity.TeamModel { Id = "team", Key = "team", DisplayName = "Team", IsActive = true, StatusChangedBy = actor, StatusChangedOnUtc = time }]));
        teams.SearchMembers(Arg.Any<CPSecurity.SearchTeamMembersQuery>(), Arg.Any<CancellationToken>())
            .Returns(new CPSecurity.ApplicationPagedResult<CPSecurity.TeamMemberModel>(1, 1, 0, 25, []));
        teams.SetIsActive(Arg.Any<CPSecurity.SetTeamIsActiveCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        definitions.Activate(Arg.Any<CPDesign.ActivateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        definitions.Deactivate(Arg.Any<CPDesign.DeactivateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        teams.Upsert(Arg.Any<CPSecurity.UpsertTeamCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded ? "team" : "");
        teams.AddMember(Arg.Any<CPSecurity.AddTeamMemberCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        teams.RemoveMember(Arg.Any<CPSecurity.RemoveTeamMemberCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        domains.Upsert(Arg.Any<CPDesign.UpsertDomainCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded ? "domain" : "");
        domains.SetIsActive(Arg.Any<CPDesign.SetDomainIsActiveCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        metadata.Delete(Arg.Any<CPDesign.DeleteMetadataDescriptorCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        definitions.Create(Arg.Any<CPDesign.CreateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded ? "definition" : "");
        definitions.Update(Arg.Any<CPDesign.UpdateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        if (unsupported)
        {
            teams.SetIsActive(Arg.Any<CPSecurity.SetTeamIsActiveCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<bool>(new NotSupportedException("private-provider")));
            definitions.Activate(Arg.Any<CPDesign.ActivateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<bool>(new NotSupportedException("private-provider")));
            definitions.Deactivate(Arg.Any<CPDesign.DeactivateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<bool>(new NotSupportedException("private-provider")));
        }
        builder.Services.AddSingleton(teams);
        builder.Services.AddSingleton(definitions);
        builder.Services.AddSingleton(domains);
        builder.Services.AddSingleton(metadata);
        builder.Services.AddSingleton(Substitute.For<CPDesign.IOrchestrationVersionApplicationService>());
        builder.Services.AddSingleton(Substitute.For<CPDesign.IOrchestrationVersionReviewApplicationService>());
        builder.Services.AddSingleton(Substitute.For<CPDesign.IOrchestrationVersionPackageService>());
        builder.Services.AddSingleton(Substitute.For<CPDesign.IStageApplicationService>());
        builder.Services.AddSingleton(Substitute.For<CPDesign.ITaskApplicationService>());
        builder.Services.AddSingleton(Substitute.For<CPDesign.ITriggerBindingApplicationService>());
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/test/token", (Microsoft.AspNetCore.Http.HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Microsoft.AspNetCore.Http.Results.Json(new { tokens.HeaderName, tokens.RequestToken });
        });
        app.MapRazorPages().RequireAuthorization("writers");
        app.MapGet("/test/feedback", (Microsoft.AspNetCore.Http.HttpContext context, ITempDataDictionaryFactory factory) =>
        {
            var data = factory.GetTempData(context);
            var result = new { title = data["OrchestratorMessage.Title"], body = data["OrchestratorMessage.Body"], type = data["OrchestratorMessage.Type"] };
            data.Save();
            return Microsoft.AspNetCore.Http.Results.Json(result);
        }).RequireAuthorization("writers");
        await app.StartAsync();
        teams.ClearReceivedCalls();
        definitions.ClearReceivedCalls();
        domains.ClearReceivedCalls();
        metadata.ClearReceivedCalls();
        return new(app, teams, definitions, domains, metadata);
    }

    private static async Task<HttpResponseMessage> Post(WebApplication app, string operation, string identity, bool token = true)
    {
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Identity", identity);
        var route = operation switch
        {
            "team" => "/test/teams?handler=SetIsActive",
            "activate" => "/test/orchestrations?handler=SetActive",
            "deactivate" => "/test/orchestrations?handler=SetInactive",
            _ => "/test/definition?handler=ToggleActive"
        };
        var form = new Dictionary<string, string> { ["teamId"] = "team", ["orchestrationId"] = "definition", ["isActive"] = "false", ["actor"] = "forged" };
        if (token)
        {
            using var response = await client.GetAsync("/test/token");
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Add(json.RootElement.GetProperty("headerName").GetString()!, json.RootElement.GetProperty("requestToken").GetString());
            client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0])));
        }
        return await client.PostAsync(route, new FormUrlEncodedContent(form));
    }

    private static async Task<HttpResponseMessage> PostCrud(HttpClient client, string operation, Dictionary<string, string> cookies, bool invalid = false)
    {
        client.DefaultRequestHeaders.Add("X-Identity", "mixed");
        using var tokenResponse = await client.GetAsync("/test/token");
        MergeCookies(client, cookies, tokenResponse);
        using var token = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Add(token.RootElement.GetProperty("headerName").GetString()!, token.RootElement.GetProperty("requestToken").GetString());
        var form = new Dictionary<string, string>
        {
            ["Input.Key"] = invalid ? "" : "sales", ["Input.DisplayName"] = "Sales", ["Input.Name"] = "Sales",
            ["Input.DomainId"] = "domain", ["Input.DomainText"] = "Domain", ["Input.OwnerTeamId"] = "team", ["Input.OwnerTeamText"] = "Team",
            ["MemberInput.TeamId"] = "team", ["MemberInput.ExternalUserId"] = "external-user", ["MemberInput.DisplayName"] = "External",
            ["NewOrchestration.Key"] = invalid ? "" : "sales", ["NewOrchestration.Name"] = "Sales",
            ["NewOrchestration.DomainId"] = "domain", ["NewOrchestration.DomainText"] = "Domain",
            ["NewOrchestration.OwnerTeamId"] = "team", ["NewOrchestration.OwnerTeamText"] = "Team",
            ["teamId"] = "team", ["domainId"] = "domain", ["externalUserId"] = "external-user",
            ["orchestrationId"] = "definition", ["isActive"] = "false", ["metadataDescriptorId"] = "metadata"
        };
        if (operation == "definition-update") form["NewOrchestration.OrchestrationId"] = Ulid.NewUlid().ToString();
        var route = operation switch
        {
            "domain-save" => "/test/domains?handler=Upsert", "domain-state" => "/test/domains?handler=SetIsActive",
            "team-save" => "/test/teams?handler=Upsert", "team" => "/test/teams?handler=SetIsActive",
            "member-add" => "/test/teams?handler=AddMember", "member-remove" => "/test/teams?handler=RemoveMember",
            "definition-create" or "definition-update" => "/test/orchestrations?handler=Upsert",
            "definition-create-page" => "/test/create-definition",
            "activate" => "/test/orchestrations?handler=SetActive", "deactivate" => "/test/orchestrations?handler=SetInactive",
            "metadata-delete" => "/test/metadata?handler=Delete", _ => "/test/definition?handler=ToggleActive"
        };
        return await client.PostAsync(route, new FormUrlEncodedContent(form));
    }

    private static void MergeCookies(HttpClient client, Dictionary<string, string> cookies, HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var value in values)
            {
                var pair = value.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0) cookies.Remove(pair[0]);
                else cookies[pair[0]] = pair[1];
            }
        client.DefaultRequestHeaders.Remove("Cookie");
        if (cookies.Count > 0) client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies.Select(pair => pair.Key + "=" + pair.Value)));
    }

    private sealed record Host(WebApplication App, CPSecurity.ITeamApplicationService Teams, CPDesign.IOrchestrationApplicationService Definitions,
        CPDesign.IDomainApplicationService Domains, CPDesign.IMetadataDescriptorApplicationService Metadata) : IAsyncDisposable
    {
        public object[] Writes() => Teams.ReceivedCalls().Concat(Definitions.ReceivedCalls()).Concat(Domains.ReceivedCalls()).Concat(Metadata.ReceivedCalls())
            .Where(call => call.GetMethodInfo().Name is "Activate" or "Deactivate" or "SetIsActive" or "Upsert" or "Create" or "Update" or "AddMember" or "RemoveMember" or "Delete")
            .Select(call => call.GetArguments()[0]!).ToArray();
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class IdentityHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var mode = Request.Headers["X-Identity"].ToString();
            if (mode == "anonymous") return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "trusted-operator"), new(ClaimTypes.Role, "Writer") };
            if (mode == "invalid") claims.Add(new Claim("oid", " "));
            var principal = new ClaimsPrincipal([new ClaimsIdentity([new Claim("oid", "untrusted-identity")]), new ClaimsIdentity(claims, Scheme.Name)]);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
