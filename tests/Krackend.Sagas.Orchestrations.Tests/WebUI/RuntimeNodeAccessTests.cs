using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Distribution;
using Krackend.Sagas.Orchestrations.Abstractions.Distribution.Security;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Api;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.WebUI;
using Krackend.Sagas.Orchestrations.WebUI.Shell;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NodePage = Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.DesignNodes.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Exercises separate Runtime connection and release permissions through real HTTP.</summary>
public sealed class RuntimeNodeAccessTests
{
    private const string Operator = "Global,Reader,Manager,Applier";
    private const string Administrator = "Global,Reader,Manager,Applier,ConnectionAdmin";

    [Fact]
    public async Task MissingAuthenticationSchemeReturnsForbiddenWithoutInvokingNodeServices()
    {
        await using var host = await BuildHostAsync(authenticationConfigured: false);
        using var response = await Send(host.App, "GET", "/test/nodes?handler=Nodes", Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Nodes.ReceivedCalls());
    }

    [Theory]
    [InlineData("GET", "/test/nodes")]
    [InlineData("GET", "/test/nodes?handler=Nodes")]
    [InlineData("GET", "/OrchestratorRuntime/DesignNodes?handler=Nodes")]
    [InlineData("POST", "/test/nodes?handler=Upsert")]
    [InlineData("POST", "/test/nodes?handler=SetStatus")]
    [InlineData("POST", "/test/nodes?handler=ValidateConnection")]
    [InlineData("POST", "/test/nodes?handler=WizardUpsert")]
    [InlineData("POST", "/test/nodes?handler=WizardPolicy")]
    [InlineData("POST", "/test/nodes?handler=WizardGenerateCredentials")]
    [InlineData("POST", "/test/nodes?handler=WizardImportCredentials")]
    [InlineData("POST", "/test/nodes?handler=WizardValidateConnection")]
    [InlineData("POST", "/test/nodes?handler=WizardSetStatus")]
    public async Task ReleaseOperatorCannotReadOrChangeConnectionAdministration(string method, string route)
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, method, route, Operator);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Nodes.ReceivedCalls());
        Assert.Empty(host.Connections.ReceivedCalls());
        Assert.Empty(host.Pull.ReceivedCalls());
    }

    [Theory]
    [InlineData("GET", "/api/runtime/design-nodes")]
    [InlineData("GET", "/api/runtime/design-nodes/node")]
    [InlineData("POST", "/api/runtime/design-nodes")]
    [InlineData("PUT", "/api/runtime/design-nodes/node")]
    [InlineData("POST", "/api/runtime/design-nodes/node/status")]
    [InlineData("POST", "/api/runtime/design-nodes/node/enabled")]
    [InlineData("POST", "/api/runtime/design-nodes/node/credentials/generate")]
    [InlineData("POST", "/api/runtime/design-nodes/credentials/import")]
    [InlineData("POST", "/api/runtime/design-nodes/node/validate")]
    public async Task ExistingReadAndManagePermissionsCannotBypassRestConnectionGate(string method, string route)
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, method, route, Operator);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Nodes.ReceivedCalls());
        Assert.Empty(host.Connections.ReceivedCalls());
    }

    [Theory]
    [InlineData("/test/nodes?handler=Nodes")]
    [InlineData("/api/runtime/design-nodes")]
    public async Task AuthorizedAdministratorCanReadNodeDetails(string route)
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, "GET", route, Administrator);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("internal-canary-endpoint", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/test/nodes?handler=Nodes")]
    [InlineData("/api/runtime/design-nodes")]
    public async Task EmptyConnectionPolicyDeniesEvenAnAdministrator(string route)
    {
        await using var host = await BuildHostAsync(connectionsConfigured: false);
        using var response = await Send(host.App, "GET", route, Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Nodes.ReceivedCalls());
    }

    [Theory]
    [InlineData("GET", "/test/releases?sourceKey=design")]
    [InlineData("GET", "/test/nodes?handler=PendingPage&sourceKey=design")]
    [InlineData("POST", "/test/nodes?handler=ApplyReleaseJson")]
    [InlineData("POST", "/test/nodes?handler=RetryAcknowledgement")]
    public async Task ReleaseOperatorRetainsOperationsWithoutConnectionAdministration(string method, string route)
    {
        await using var host = await BuildHostAsync(connectionsConfigured: false);
        using var response = await Send(host.App, method, route, Operator);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("internal-canary", await response.Content.ReadAsStringAsync());
        Assert.Empty(host.Nodes.ReceivedCalls());
        Assert.Empty(host.Connections.ReceivedCalls());
    }

    [Theory]
    [InlineData("CheckPending")]
    [InlineData("ApplyRelease")]
    public async Task LegacyOperationalPostsRedirectAwayFromTheAdministrationView(string handler)
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, "POST", $"/test/nodes?handler={handler}", Operator);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("sourceKey=design", response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("internal-canary", await response.Content.ReadAsStringAsync());
        Assert.Empty(host.Nodes.ReceivedCalls());
    }

    [Theory]
    [InlineData("GET", "/test/releases?sourceKey=design")]
    [InlineData("GET", "/test/nodes?handler=PendingPage&sourceKey=design")]
    [InlineData("POST", "/test/nodes?handler=ApplyReleaseJson")]
    [InlineData("POST", "/test/nodes?handler=RetryAcknowledgement")]
    public async Task ConnectionAdministratorCannotSubstituteForMissingOperatorPolicy(string method, string route)
    {
        await using var host = await BuildHostAsync(operationsConfigured: false);
        using var response = await Send(host.App, method, route, Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Pull.ReceivedCalls());
    }

    [Fact]
    public async Task SourceSuggestionsNeverSerializeConnectionConfiguration()
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, "GET", "/api/runtime/control-planes", Operator);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal-canary", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(3, json.RootElement[0].EnumerateObject().Count());
        Assert.Equal("design", json.RootElement[0].GetProperty("key").GetString());
    }

    [Theory]
    [InlineData("/test/nodes?handler=ApplyReleaseJson")]
    [InlineData("/api/runtime/control-planes/design/artifacts/target/apply")]
    public async Task AcknowledgementFailureRetainsAcceptedOutcomeWithoutLeakingDiagnostics(string route)
    {
        await using var host = await BuildHostAsync();
        var original = new RuntimeArtifactDeploymentResult
        {
            Accepted = true, Status = "Ready", RuntimeArtifactId = "artifact", Message = "internal-canary diagnostic"
        };
        host.Pull.ApplyAsync("design", "target", Arg.Any<CancellationToken>())
            .Returns<Task<RuntimeArtifactDeploymentResult>>(_ => throw new ArtifactPullAcknowledgementException(original,
                new HttpRequestException("internal-canary failure")));
        using var response = await Send(host.App, "POST", route, Operator);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal-canary", body);
        using var json = JsonDocument.Parse(body);
        Assert.True(json.RootElement.GetProperty("accepted").GetBoolean());
        Assert.True(json.RootElement.GetProperty("acknowledgementPending").GetBoolean());
        Assert.Equal("internal-canary diagnostic", original.Message);
        await host.Pull.Received(1).ApplyAsync("design", "target", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("GET", "/api/runtime/control-planes/design/artifacts/pending")]
    [InlineData("POST", "/api/runtime/control-planes/design/artifacts/target/apply")]
    public async Task OperationalRestExceptionsDoNotDiscloseInternalConnectionText(string method, string route)
    {
        await using var host = await BuildHostAsync();
        host.Pull.GetPendingAsync("design", Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyCollection<RuntimeArtifactDeliveryPackage>>>(_ => throw new HttpRequestException("internal-canary"));
        host.Pull.ApplyAsync("design", "target", Arg.Any<CancellationToken>())
            .Returns<Task<RuntimeArtifactDeploymentResult>>(_ => throw new HttpRequestException("internal-canary"));
        using var response = await Send(host.App, method, route, Operator);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("internal-canary", await response.Content.ReadAsStringAsync());
    }

    private static async Task<Host> BuildHostAsync(bool connectionsConfigured = true, bool operationsConfigured = true,
        bool authenticationConfigured = true)
    {
        var nodes = Substitute.For<IRuntimeDesignNodeRepository, IRuntimeDesignNodeUiCatalog>();
        var connections = Substitute.For<IRuntimeDesignNodeConnectionService>();
        var pull = Substitute.For<IControlPlaneArtifactPullService>();
        var node = new RuntimeDesignNode
        {
            Id = Id.New(), Key = "design", Name = "Design", EndpointBaseUri = "https://internal-canary-endpoint",
            InboundClientId = "internal-canary-client", ProtectedOutboundSecret = "internal-canary-protected",
            InboundCredentialStatus = ConnectionCredentialStatus.Active, OutboundCredentialStatus = ConnectionCredentialStatus.Active,
            Status = RuntimeDesignNodeStatus.Enabled, IsEnabled = true
        };
        nodes.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new[] { node });
        nodes.GetByIdAsync(node.Id, Arg.Any<CancellationToken>()).Returns(node);
        ((IRuntimeDesignNodeUiCatalog)nodes).GetPage(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new RuntimeDesignNodePage([node], 1, 1, 25));
        pull.GetPendingPageAsync("design", Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PendingArtifactPage { PageNumber = 1, TotalPages = 1, TotalRows = 0 });
        pull.GetPendingAsync("design", Arg.Any<CancellationToken>()).Returns(Array.Empty<RuntimeArtifactDeliveryPackage>());
        var outcome = new RuntimeArtifactDeploymentResult
        {
            Accepted = true, Status = "Ready", RuntimeArtifactId = "artifact", Message = "internal-canary diagnostic"
        };
        pull.ApplyAsync("design", "target", Arg.Any<CancellationToken>()).Returns(outcome);
        pull.RetryAcknowledgementAsync("design", "target", "artifact", Arg.Any<CancellationToken>()).Returns(outcome);
        pull.GetSources().Returns([new ControlPlaneDistributionSource
        {
            Key = "design", Name = "Design", EndpointBaseUri = "https://internal-canary-endpoint", ClientId = "internal-canary-client",
            ProtectedSecret = "internal-canary-protected", KeyId = "internal-canary-key", RequestedScopes = "internal-canary-scope"
        }]);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        if (authenticationConfigured)
            builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, RoleAuthenticationHandler>("test", _ => { });
        else builder.Services.AddAuthentication();
        builder.Services.AddAuthorization(authorization =>
        {
            authorization.AddPolicy("global", policy => policy.RequireAuthenticatedUser().RequireRole("Global"));
            authorization.AddPolicy("read", policy => policy.RequireRole("Reader"));
            authorization.AddPolicy("manage", policy => policy.RequireRole("Manager"));
            authorization.AddPolicy("apply", policy => policy.RequireRole("Applier"));
            authorization.AddPolicy("connections", policy => policy.RequireAuthenticatedUser().RequireRole("ConnectionAdmin"));
        });
        builder.Services.AddOrchestratorWebUIShell();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(NodePage).Assembly).AddRazorPagesOptions(options =>
        {
            options.Conventions.AddAreaPageRoute("OrchestratorRuntime", "/DesignNodes/Index", "test/nodes");
            options.Conventions.AddAreaPageRoute("OrchestratorRuntime", "/DesignNodes/PendingReleases", "test/releases");
        });
        builder.Services.Configure<OrchestratorRuntimeWebUIOptions>(options =>
        {
            options.ConnectionManagementPolicy = connectionsConfigured ? "connections" : "";
            options.ManagePolicy = operationsConfigured ? "manage" : "";
        });
        builder.Services.AddSingleton<IRuntimeDesignNodeRepository>(nodes);
        builder.Services.AddSingleton(connections);
        builder.Services.AddSingleton(pull);
        var app = builder.Build();
        app.UseRouting(); app.UseAuthentication(); app.UseAuthorization();
        app.MapGet("/test/antiforgery", (Microsoft.AspNetCore.Http.HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Microsoft.AspNetCore.Http.Results.Json(new { tokens.RequestToken, tokens.HeaderName });
        });
        app.MapRazorPages();
        app.MapKrackendOrchestrationsRuntimeApi(options =>
        {
            options.RoutePrefix = "/api/runtime"; options.AuthorizationPolicy = "global";
            options.Authorization.ReadPolicy = "read"; options.Authorization.ManagePolicy = "manage";
            options.Authorization.ArtifactApplyPolicy = "apply";
            options.Authorization.ConnectionManagementPolicy = connectionsConfigured ? "connections" : "";
        });
        await app.StartAsync();
        nodes.ClearReceivedCalls(); connections.ClearReceivedCalls(); pull.ClearReceivedCalls();
        return new Host(app, nodes, connections, pull);
    }

    private static async Task<HttpResponseMessage> Send(WebApplication app, string method, string route, string roles)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        request.Headers.Add("X-Test-Roles", roles);
        if (method == "POST" && route.StartsWith("/test/nodes", StringComparison.Ordinal))
        {
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            { ["sourceKey"] = "design", ["releaseTargetId"] = "target", ["runtimeArtifactId"] = "artifact" });
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/test/antiforgery");
            tokenRequest.Headers.Add("X-Test-Roles", roles);
            using var tokenResponse = await client.SendAsync(tokenRequest);
            tokenResponse.EnsureSuccessStatusCode();
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            request.Headers.Add(tokens.RootElement.GetProperty("headerName").GetString() ?? "RequestVerificationToken",
                tokens.RootElement.GetProperty("requestToken").GetString());
            request.Headers.Add("Cookie", string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0])));
        }
        else if (method is "POST" or "PUT") request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private sealed record Host(WebApplication App, IRuntimeDesignNodeRepository Nodes,
        IRuntimeDesignNodeConnectionService Connections, IControlPlaneArtifactPullService Pull) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class RoleAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(role => new Claim(ClaimTypes.Role, role)).Append(new Claim(ClaimTypes.NameIdentifier, "test-user"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
