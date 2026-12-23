using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Runtime.Api;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.WebUI;
using Krackend.Sagas.Orchestrations.WebUI.Shell;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using HealthPage = Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Health.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Exercises health disclosure boundaries through real HTTP, Razor and authorization middleware.</summary>
public sealed class RuntimeHealthAccessTests
{
    [Theory]
    [InlineData(RuntimeHealthStatus.Healthy, 200)]
    [InlineData(RuntimeHealthStatus.Degraded, 200)]
    [InlineData(RuntimeHealthStatus.Starting, 200)]
    [InlineData(RuntimeHealthStatus.Unknown, 200)]
    [InlineData(RuntimeHealthStatus.Recovering, 200)]
    [InlineData(RuntimeHealthStatus.Unhealthy, 503)]
    [InlineData(RuntimeHealthStatus.Closed, 503)]
    public async Task ProbesKeepAvailabilitySemanticsWithoutDiagnosticFields(RuntimeHealthStatus status, int expected)
    {
        await using var host = await BuildHostAsync(status: status);
        foreach (var route in new[] { "/api/runtime/health", "/api/runtime/health/ready" })
        {
            using var response = await host.App.GetTestClient().GetAsync(route);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(expected, (int)response.StatusCode);
            Assert.DoesNotContain("internal-canary", body);
            using var json = JsonDocument.Parse(body);
            Assert.Equal(status.ToString(), json.RootElement.GetProperty("status").GetString());
            Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        }
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("Operator", 403)]
    [InlineData("DiagnosticsReader", 200)]
    public async Task RestDetailsRequireTheConfiguredRole(string? role, int expected)
    {
        await using var host = await BuildHostAsync();
        using var response = await Send(host.App, "/api/runtime/health/details", role);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal(expected == 200, body.Contains("internal-canary", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingRestPolicyDeniesEvenADiagnosticsReader()
    {
        await using var host = await BuildHostAsync(configuredPolicy: false);

        using var response = await Send(host.App, "/api/runtime/health/details", "DiagnosticsReader");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Snapshot")]
    [InlineData("History")]
    [InlineData("Incidents")]
    public async Task OrdinaryOperatorCannotBypassThePageThroughJsonHandlers(string handler)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, $"/test/health?handler={handler}", "Operator");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("internal-canary", await response.Content.ReadAsStringAsync());
        Assert.Empty(host.History.ReceivedCalls());
        Assert.Empty(host.Incidents.ReceivedCalls());
        Assert.Empty(host.Health.ReceivedCalls());
    }

    [Theory]
    [InlineData("Snapshot")]
    [InlineData("History")]
    [InlineData("Incidents")]
    public async Task DiagnosticsReaderCanUseThePageJsonHandlers(string handler)
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, $"/test/health?handler={handler}", "DiagnosticsReader");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (handler == "Snapshot") Assert.Contains("internal-canary", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Snapshot")]
    [InlineData("History")]
    [InlineData("Incidents")]
    public async Task MissingUiPolicyDeniesAllDetailedHandlers(string handler)
    {
        await using var host = await BuildHostAsync(configuredPolicy: false);

        using var response = await Send(host.App, $"/test/health?handler={handler}", "DiagnosticsReader");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Health.ReceivedCalls());
        Assert.Empty(host.History.ReceivedCalls());
        Assert.Empty(host.Incidents.ReceivedCalls());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Operator")]
    public async Task RestrictedRazorPageShowsAvailabilityWithoutStartingDiagnosticPolling(string? role)
    {
        await using var host = await BuildHostAsync(status: RuntimeHealthStatus.Degraded);

        using var response = await Send(host.App, "/test/health", role);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Degraded", html);
        Assert.Contains("Additional diagnostics require permission", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1(?:\\s|>)"));
        Assert.DoesNotContain("class=\"od-page-heading\"", html);
        Assert.DoesNotContain("data-runtime-health", html);
        Assert.DoesNotContain("internal-canary", html);
        Assert.Empty(host.History.ReceivedCalls());
        Assert.Empty(host.Incidents.ReceivedCalls());
    }

    [Fact]
    public async Task AuthorizedRazorPageInitializesTheDetailedDashboard()
    {
        await using var host = await BuildHostAsync();

        using var response = await Send(host.App, "/test/health", "DiagnosticsReader");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("data-runtime-health", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1(?:\\s|>)"));
        Assert.Contains("<header class=\"od-page-heading\"><h1>Runtime health</h1></header>", html);
    }

    private static async Task<Host> BuildHostAsync(bool configuredPolicy = true, RuntimeHealthStatus status = RuntimeHealthStatus.Healthy)
    {
        var now = DateTime.UtcNow;
        var health = Substitute.For<IRuntimeHealthSnapshotProvider>();
        health.Current.Returns(new RuntimeHealthSnapshot(now, status, "internal-canary reason",
            [new RuntimeHealthComponentSnapshot("internal-canary", "internal-canary", "internal-canary", status,
                RuntimeHealthCriticality.Optional, "internal-canary summary")],
            [new RuntimeHealthIncidentSnapshot("internal-canary", status, "internal-canary incident", now)]));
        var history = Substitute.For<IRuntimeHealthHistoryStore>();
        history.ReadAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RuntimeHealthHistoryPoint>());
        var incidents = Substitute.For<IRuntimeLogIncidentStore>();
        incidents.ReadAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<RuntimeLogIncidentSeverity?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RuntimeLogIncidentPage([], 1, 25, 0, 0, 0, 0));

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization(authorization => authorization.AddPolicy("diagnostics",
            policy => policy.RequireAuthenticatedUser().RequireRole("DiagnosticsReader")));
        builder.Services.AddOrchestratorWebUIShell();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(HealthPage).Assembly)
            .AddRazorPagesOptions(options => options.Conventions.AddAreaPageRoute("OrchestratorRuntime", "/Health/Index", "test/health"));
        builder.Services.Configure<OrchestratorRuntimeWebUIOptions>(options => options.DiagnosticsPolicy = configuredPolicy ? "diagnostics" : "");
        builder.Services.AddSingleton(health);
        builder.Services.AddSingleton(history);
        builder.Services.AddSingleton(incidents);
        builder.Services.AddSingleton(TimeProvider.System);
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapRazorPages();
        app.MapKrackendOrchestrationsRuntimeApi(options =>
        {
            options.RoutePrefix = "/api/runtime";
            options.Authorization.DiagnosticsReadPolicy = configuredPolicy ? "diagnostics" : "";
        });
        await app.StartAsync();
        health.ClearReceivedCalls();
        history.ClearReceivedCalls();
        incidents.ClearReceivedCalls();
        return new Host(app, health, history, incidents);
    }

    private static async Task<HttpResponseMessage> Send(WebApplication app, string route, string? role)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        if (role is not null) request.Headers.Add("X-Test-Role", role);
        return await app.GetTestClient().SendAsync(request);
    }

    private sealed record Host(WebApplication App, IRuntimeHealthSnapshotProvider Health,
        IRuntimeHealthHistoryStore History, IRuntimeLogIncidentStore Incidents) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class HeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (string.IsNullOrEmpty(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "test-user"), new Claim(ClaimTypes.Role, role)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
