using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.ControlPlane.Api;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Verifies node-administration disclosure and mutation gates through real HTTP authorization.</summary>
public sealed class ControlPlaneNodeAccessTests
{
    private const string Administrator = "Global,Reader,ReleaseExecutor,ConnectionAdmin";
    private const string OrdinaryOperator = "Global,Reader,ReleaseExecutor";

    [Theory]
    [InlineData("/admin/distribution/runtime-nodes")]
    [InlineData("/admin/distribution/runtime-nodes?handler=List")]
    [InlineData("/admin/distribution/runtime-nodes?handler=EnvironmentOptions")]
    [InlineData("/OrchestratorDistribution/RuntimeNodes?handler=List")]
    public async Task OrdinaryReaderCannotReadTheManagementPageOrAnyJsonAlias(string route)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "GET", route, OrdinaryOperator);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("internal-canary", await response.Content.ReadAsStringAsync());
        AssertNoServicesCalled(host);
    }

    [Theory]
    [InlineData("Upsert")]
    [InlineData("SetStatus")]
    [InlineData("Delete")]
    [InlineData("GenerateCredentials")]
    [InlineData("ImportCredentials")]
    [InlineData("ValidateConnection")]
    [InlineData("WizardUpsert")]
    [InlineData("WizardImportCredentials")]
    [InlineData("WizardGenerateCredentials")]
    [InlineData("WizardValidateConnection")]
    [InlineData("WizardSetStatus")]
    public async Task OrdinaryOperatorCannotInvokeAnyManagementWriter(string handler)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "POST", $"/admin/distribution/runtime-nodes?handler={handler}",
            OrdinaryOperator, new FormUrlEncodedContent(new Dictionary<string, string> { ["runtimeNodeId"] = "node" }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertNoServicesCalled(host);
    }

    [Theory]
    [InlineData("GET", "/api/control/distribution/runtime-nodes?pageNumber=1&pageSize=25")]
    [InlineData("POST", "/api/control/distribution/runtime-nodes")]
    [InlineData("PUT", "/api/control/distribution/runtime-nodes/node")]
    [InlineData("POST", "/api/control/distribution/runtime-nodes/node/status")]
    [InlineData("DELETE", "/api/control/distribution/runtime-nodes/node")]
    [InlineData("POST", "/api/control/distribution/runtime-nodes/node/credentials/generate")]
    [InlineData("POST", "/api/control/distribution/runtime-nodes/credentials/import")]
    [InlineData("POST", "/api/control/distribution/runtime-nodes/node/validate")]
    public async Task BroadReadAndReleasePermissionsCannotBypassRestConnectionPolicy(string method, string route)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, method, route, OrdinaryOperator,
            method is "POST" or "PUT" ? new StringContent("{}", Encoding.UTF8, "application/json") : null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertNoServicesCalled(host);
    }

    [Theory]
    [InlineData("/admin/distribution/runtime-nodes?handler=List")]
    [InlineData("/api/control/distribution/runtime-nodes?pageNumber=1&pageSize=25")]
    public async Task ConfiguredAdministratorCanReadInternalDetails(string route)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "GET", route, Administrator);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("internal-canary-endpoint", body);
        Assert.Contains("internal-canary-client", body);
    }

    [Theory]
    [InlineData("/admin/distribution/runtime-nodes?handler=List")]
    [InlineData("/api/control/distribution/runtime-nodes?pageNumber=1&pageSize=25")]
    public async Task EmptyPolicyDeniesEvenAnAdministrator(string route)
    {
        await using var host = await BuildHostAsync(configured: false);

        using var response = await Send(host.App, "GET", route, Administrator);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertNoServicesCalled(host);
    }

    [Theory]
    [InlineData("Global,ConnectionAdmin", "GET", "/api/control/distribution/runtime-nodes?pageNumber=1&pageSize=25")]
    [InlineData("Global,Reader,ConnectionAdmin", "POST", "/api/control/distribution/runtime-nodes/node/credentials/generate")]
    [InlineData("Reader,ReleaseExecutor,ConnectionAdmin", "GET", "/api/control/distribution/runtime-nodes?pageNumber=1&pageSize=25")]
    public async Task ConnectionPermissionDoesNotReplaceExistingApiPermissions(string roles, string method, string route)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, method, route, roles,
            method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertNoServicesCalled(host);
    }

    [Fact]
    public async Task AuthorizedWizardCanGenerateCredentialsAfterThePageGate()
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "POST", "/admin/distribution/runtime-nodes?handler=WizardGenerateCredentials",
            Administrator, new FormUrlEncodedContent(new Dictionary<string, string> { ["runtimeNodeId"] = "node" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("internal-canary-package", await response.Content.ReadAsStringAsync());
        await host.Connections.Received(1).GenerateCredentialPackage("node", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AuthorizedRestCallerCanGenerateCredentialsWithAllRequiredPermissions()
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "POST", "/api/control/distribution/runtime-nodes/node/credentials/generate",
            Administrator, new StringContent("{\"issuerBaseUrl\":\"https://design.example\"}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("internal-canary-package", await response.Content.ReadAsStringAsync());
        await host.Connections.Received(1).GenerateCredentialPackage("node", "https://design.example", Arg.Any<CancellationToken>());
    }

    private static async Task<Host> BuildHostAsync(bool configured = true)
    {
        var nodes = Substitute.For<IRuntimeNodeApplicationService>();
        var connections = Substitute.For<IRuntimeNodeConnectionApplicationService>();
        var environments = Substitute.For<IDistributionEnvironmentApplicationService>();
        var node = new RuntimeNodeModel
        {
            Id = "node", Name = "Local Runtime", Code = "local", EnvironmentId = "dev", EnvironmentName = "Dev",
            DistributionMode = "HybridSync", Status = "Enabled", EndpointBaseUri = "https://internal-canary-endpoint",
            EndpointApiPath = "/private", InboundClientId = "internal-canary-client", OutboundClientId = "internal-canary-outbound",
            InboundCredentialStatus = "Active", OutboundCredentialStatus = "Active"
        };
        var page = new ApplicationPagedResult<RuntimeNodeModel>
        {
            PageNumber = 1, PageSize = 25, TotalPages = 1, TotalRows = 1, Rows = [node]
        };
        nodes.GetAll(Arg.Any<ApplicationPagedSettings>(), Arg.Any<CancellationToken>()).Returns(page);
        nodes.Search(Arg.Any<ApplicationPagedSettings>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(page);
        nodes.GetById("node", Arg.Any<CancellationToken>()).Returns(node);
        connections.GenerateCredentialPackage("node", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new RuntimeNodeCredentialPackageModel { Json = "internal-canary-package", Base64 = "internal-canary-base64" });

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, RoleAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization(authorization =>
        {
            authorization.AddPolicy("global", policy => policy.RequireAuthenticatedUser().RequireRole("Global"));
            authorization.AddPolicy("read", policy => policy.RequireRole("Reader"));
            authorization.AddPolicy("release", policy => policy.RequireRole("ReleaseExecutor"));
            authorization.AddPolicy("connections", policy => policy.RequireAuthenticatedUser().RequireRole("ConnectionAdmin"));
        });
        builder.Services.AddOrchestratorControlPlaneWebUI(options => options.ConnectionManagementPolicy = configured ? "connections" : "");
        builder.Services.AddSingleton(nodes);
        builder.Services.AddSingleton(connections);
        builder.Services.AddSingleton(environments);
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        // Test-only token issuer exercises the unchanged production antiforgery pipeline.
        app.MapGet("/test/antiforgery", (Microsoft.AspNetCore.Http.HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Microsoft.AspNetCore.Http.Results.Json(new { tokens.RequestToken, tokens.HeaderName });
        });
        app.MapRazorPages();
        app.MapKrackendOrchestrationsControlPlaneApi(options =>
        {
            options.RoutePrefix = "/api/control";
            options.AuthorizationPolicy = "global";
            options.Authorization.ReadPolicy = "read";
            options.Authorization.ReleaseExecutePolicy = "release";
            options.Authorization.ConnectionManagementPolicy = configured ? "connections" : "";
        });
        await app.StartAsync();
        nodes.ClearReceivedCalls();
        connections.ClearReceivedCalls();
        environments.ClearReceivedCalls();
        return new Host(app, nodes, connections, environments);
    }

    private static async Task<HttpResponseMessage> Send(WebApplication app, string method, string route, string roles, HttpContent? content = null)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), route) { Content = content };
        request.Headers.Add("X-Test-Roles", roles);
        if (method == "POST" && route.StartsWith("/admin/", StringComparison.Ordinal))
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/test/antiforgery");
            tokenRequest.Headers.Add("X-Test-Roles", roles);
            using var tokenResponse = await client.SendAsync(tokenRequest);
            tokenResponse.EnsureSuccessStatusCode();
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            request.Headers.Add(tokens.RootElement.GetProperty("headerName").GetString() ?? "RequestVerificationToken",
                tokens.RootElement.GetProperty("requestToken").GetString());
            request.Headers.Add("Cookie", string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie")
                .Select(cookie => cookie.Split(';')[0])));
        }
        return await client.SendAsync(request);
    }

    private static void AssertNoServicesCalled(Host host)
    {
        Assert.Empty(host.Nodes.ReceivedCalls());
        Assert.Empty(host.Connections.ReceivedCalls());
        Assert.Empty(host.Environments.ReceivedCalls());
    }

    private sealed record Host(WebApplication App, IRuntimeNodeApplicationService Nodes,
        IRuntimeNodeConnectionApplicationService Connections, IDistributionEnvironmentApplicationService Environments) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class RoleAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var roles = Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
            var claims = roles.Select(role => new Claim(ClaimTypes.Role, role)).Append(new Claim(ClaimTypes.NameIdentifier, "test-user"));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
