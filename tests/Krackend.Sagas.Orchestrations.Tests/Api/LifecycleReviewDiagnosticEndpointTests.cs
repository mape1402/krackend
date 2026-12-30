using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Api;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Api;

/// <summary>Real mapped endpoints over loopback Kestrel; substituted services and synthetic authorization only.</summary>
public sealed class LifecycleReviewDiagnosticEndpointTests
{
    [Theory]
    [InlineData(false, "warning")]
    [InlineData(true, "warning")]
    [InlineData(false, "covered")]
    [InlineData(true, "covered")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    [InlineData(false, "schema-unknown")]
    [InlineData(true, "schema-unknown")]
    [InlineData(false, "non-deploy")]
    [InlineData(true, "non-deploy")]
    public async Task Diagnostic_service_response_preserves_scalar_and_explicit_coverage(bool apply, string outcome)
    {
        var state = new Invocation();
        var service = DiagnosticService(state, outcome);
        await using var host = await Host.Start(service);
        using var response = await host.Post(apply, operation: outcome == "non-deploy" ? OrchestrationVersionReviewOperation.Deprecate : OrchestrationVersionReviewOperation.Deploy);
        Assert.Equal(apply ? HttpStatusCode.OK : HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (apply) Assert.True(body.GetProperty("succeeded").GetBoolean());
        else Assert.Equal("review-result", body.GetProperty("id").GetString());
        Assert.False(body.TryGetProperty("value", out _));
        Assert.Equal(outcome is "warning" or "covered" or "schema-unknown", body.GetProperty("snapshotPreparationPerformed").GetBoolean());
        Assert.Equal(outcome is "warning" or "covered", body.GetProperty("schemaLookupDiagnosticsAvailable").GetBoolean());
        Assert.Equal(outcome == "warning" ? 1 : 0, body.GetProperty("diagnostics").GetArrayLength());
        if (outcome == "warning")
        {
            var diagnostic = body.GetProperty("diagnostics")[0];
            Assert.Equal("Stages[stage-a].Tasks[task-a].ResponseSchema", diagnostic.GetProperty("fieldPath").GetString());
            Assert.Equal("BindingOptionalResponseMissing", diagnostic.GetProperty("code").GetString());
            Assert.Equal("Verify <schema> before activation.", diagnostic.GetProperty("message").GetString());
            Assert.Equal((int)BindingDiagnosticSeverity.Warning, diagnostic.GetProperty("severity").GetInt32());
        }
        AssertCommands(state, apply, outcome == "non-deploy" ? OrchestrationVersionReviewOperation.Deprecate : OrchestrationVersionReviewOperation.Deploy);
        Assert.Single(service.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Custom_scalar_service_is_used_once_with_explicit_unknown_notice(bool apply)
    {
        var state = new Invocation();
        var service = LegacyService(state);
        await using var host = await Host.Start(service);
        using var response = await host.Post(apply);
        Assert.Equal(apply ? HttpStatusCode.OK : HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (apply) Assert.False(body.GetProperty("succeeded").GetBoolean());
        else Assert.Equal("custom-review", body.GetProperty("id").GetString());
        Assert.False(body.GetProperty("snapshotPreparationPerformed").GetBoolean());
        Assert.False(body.GetProperty("schemaLookupDiagnosticsAvailable").GetBoolean());
        var diagnostic = Assert.Single(body.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal("ReviewDiagnosticsUnavailable", diagnostic.GetProperty("code").GetString());
        Assert.Equal((int)BindingDiagnosticSeverity.Warning, diagnostic.GetProperty("severity").GetInt32());
        AssertCommands(state, apply);
        Assert.Single(service.ReceivedCalls());
    }

    [Theory]
    [InlineData(false, "oid")]
    [InlineData(true, "oid")]
    [InlineData(false, "name-id")]
    [InlineData(true, "name-id")]
    [InlineData(false, "sub")]
    [InlineData(true, "sub")]
    [InlineData(false, "name")]
    [InlineData(true, "name")]
    [InlineData(false, "anonymous-supplied")]
    [InlineData(true, "anonymous-supplied")]
    [InlineData(false, "anonymous-default")]
    [InlineData(true, "anonymous-default")]
    public async Task Existing_actor_precedence_and_payload_are_preserved(bool apply, string actorMode)
    {
        var state = new Invocation();
        var service = LegacyService(state);
        await using var host = await Host.Start(service, authorization: false);
        using var response = await host.Post(apply, actorMode: actorMode);
        Assert.Equal(apply ? HttpStatusCode.OK : HttpStatusCode.Created, response.StatusCode);
        var expected = actorMode.StartsWith("anonymous")
            ? actorMode.EndsWith("default") ? "api" : "body-actor"
            : "principal-" + actorMode;
        AssertCommands(state, apply, actor: expected);
        Assert.Single(service.ReceivedCalls());
    }

    [Theory]
    [InlineData(false, "anonymous", 401)]
    [InlineData(true, "anonymous", 401)]
    [InlineData(false, "base-only", 403)]
    [InlineData(true, "base-only", 403)]
    [InlineData(false, "release-only", 403)]
    [InlineData(true, "write-only", 403)]
    [InlineData(false, "no-base", 403)]
    [InlineData(true, "no-base", 403)]
    public async Task Global_and_granular_policies_block_before_service_invocation(bool apply, string scope, int expected)
    {
        var service = LegacyService(new Invocation());
        await using var host = await Host.Start(service);
        using var response = await host.Post(apply, scope: scope);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Empty(service.ReceivedCalls());
    }

    [Theory]
    [InlineData(false, "diagnostic")]
    [InlineData(true, "diagnostic")]
    [InlineData(false, "legacy")]
    [InlineData(true, "legacy")]
    [InlineData(false, "cancelled")]
    [InlineData(true, "cancelled")]
    public async Task Failed_or_cancelled_service_does_not_emit_a_success_envelope(bool apply, string mode)
    {
        var state = new Invocation();
        IOrchestrationVersionReviewApplicationService service = mode == "legacy"
            ? LegacyService(state, fail: true) : DiagnosticService(state, mode);
        await using var host = await Host.Start(service);
        using var response = await host.Post(apply);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        Assert.Single(service.ReceivedCalls());
        AssertCommands(state, apply);
    }

    private static IOrchestrationVersionReviewDiagnosticApplicationService DiagnosticService(Invocation state, string outcome)
    {
        var service = Substitute.For<IOrchestrationVersionReviewDiagnosticApplicationService>();
        var diagnostics = outcome == "warning"
            ? new[] { new BindingReferenceDiagnostic("Stages[stage-a].Tasks[task-a].ResponseSchema", "BindingOptionalResponseMissing",
                "Verify <schema> before activation.", BindingDiagnosticSeverity.Warning) } : [];
        var covered = outcome is "warning" or "covered";
        var prepared = covered || outcome == "schema-unknown";
        service.RequestWithDiagnostics(default!, default).ReturnsForAnyArgs(call =>
        {
            state.Request = call.Arg<RequestOrchestrationVersionReviewCommand>();
            state.Token = call.Arg<CancellationToken>();
            return outcome is "diagnostic" or "cancelled"
                ? Failure<OrchestrationVersionReviewResult<string>>(outcome)
                : Task.FromResult(new OrchestrationVersionReviewResult<string>("review-result", diagnostics, prepared, covered));
        });
        service.ApplyWithDiagnostics(default!, default).ReturnsForAnyArgs(call =>
        {
            state.Apply = call.Arg<ApplyOrchestrationVersionReviewCommand>();
            state.Token = call.Arg<CancellationToken>();
            return outcome is "diagnostic" or "cancelled"
                ? Failure<OrchestrationVersionReviewResult<bool>>(outcome)
                : Task.FromResult(new OrchestrationVersionReviewResult<bool>(true, diagnostics, prepared, covered));
        });
        service.ClearReceivedCalls();
        return service;
    }

    private static IOrchestrationVersionReviewApplicationService LegacyService(Invocation state, bool fail = false)
    {
        var service = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        service.Request(default!, default).ReturnsForAnyArgs(call =>
        {
            state.Request = call.Arg<RequestOrchestrationVersionReviewCommand>();
            state.Token = call.Arg<CancellationToken>();
            return fail ? Failure<string>("legacy") : Task.FromResult("custom-review");
        });
        service.Apply(default!, default).ReturnsForAnyArgs(call =>
        {
            state.Apply = call.Arg<ApplyOrchestrationVersionReviewCommand>();
            state.Token = call.Arg<CancellationToken>();
            return fail ? Failure<bool>("legacy") : Task.FromResult(false);
        });
        service.ClearReceivedCalls();
        return service;
    }

    private static Task<T> Failure<T>(string mode) => mode == "cancelled"
        ? Task.FromCanceled<T>(new CancellationToken(true))
        : Task.FromException<T>(new InvalidOperationException("Fixture rejection."));

    private static void AssertCommands(Invocation state, bool apply,
        OrchestrationVersionReviewOperation operation = OrchestrationVersionReviewOperation.Deploy, string actor = "principal-oid")
    {
        Assert.True(state.Token.CanBeCanceled);
        if (apply)
        {
            Assert.Null(state.Request);
            Assert.Equal(new ApplyOrchestrationVersionReviewCommand("review-route", actor, "3.2.1", "label", "description", "notes"), state.Apply);
        }
        else
        {
            Assert.Null(state.Apply);
            Assert.Equal(new RequestOrchestrationVersionReviewCommand("version-route", operation, actor), state.Request);
        }
    }

    private sealed class Invocation
    {
        public RequestOrchestrationVersionReviewCommand? Request { get; set; }
        public ApplyOrchestrationVersionReviewCommand? Apply { get; set; }
        public CancellationToken Token { get; set; }
    }

    private sealed class Host(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        internal static async Task<Host> Start(IOrchestrationVersionReviewApplicationService service, bool authorization = true)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(service);
            builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("Fixture", _ => { });
            builder.Services.AddAuthorization(options =>
            {
                options.AddPolicy("base", policy => policy.RequireAuthenticatedUser().RequireClaim("base", "yes"));
                options.AddPolicy("write", policy => policy.RequireClaim("scope", "write"));
                options.AddPolicy("release", policy => policy.RequireClaim("scope", "release"));
            });
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapKrackendOrchestrationsControlPlaneApi(options =>
            {
                options.RoutePrefix = "/fixture/review-api";
                if (authorization)
                {
                    options.AuthorizationPolicy = "base";
                    options.Authorization.DesignWritePolicy = "write";
                    options.Authorization.ReleaseExecutePolicy = "release";
                }
            });
            try
            {
                await app.StartAsync();
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                return new Host(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) });
            }
            catch { await app.DisposeAsync(); throw; }
        }

        internal Task<HttpResponseMessage> Post(bool apply, string actorMode = "oid", string scope = "all",
            OrchestrationVersionReviewOperation operation = OrchestrationVersionReviewOperation.Deploy)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, apply
                ? "/fixture/review-api/design/reviews/review-route/apply"
                : "/fixture/review-api/design/versions/version-route/reviews");
            request.Headers.Add("X-Fixture-Actor", actorMode);
            request.Headers.Add("X-Fixture-Scope", scope);
            var actor = actorMode.EndsWith("default") ? " " : "body-actor";
            request.Content = apply ? JsonContent.Create(new { actor, version = "3.2.1", versionLabel = "label", description = "description", notes = "notes" })
                : JsonContent.Create(new { actor, operation });
            return client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            var port = client.BaseAddress!.Port;
            client.Dispose();
            try { await app.StopAsync(); }
            finally { await app.DisposeAsync(); }
            using var probe = new TcpClient();
            await Assert.ThrowsAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port));
        }
    }

    // Synthetic per-request claims exercise existing route policies, not the host's real identity provider.
    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var actor = Request.Headers["X-Fixture-Actor"].ToString();
            var scope = Request.Headers["X-Fixture-Scope"].ToString();
            if (actor.StartsWith("anonymous") || scope == "anonymous") return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim>();
            if (scope != "no-base") claims.Add(new("base", "yes"));
            if (scope is "all" or "write-only" or "no-base") claims.Add(new("scope", "write"));
            if (scope is "all" or "release-only" or "no-base") claims.Add(new("scope", "release"));
            if (actor == "oid") claims.Add(new("oid", "principal-oid"));
            if (actor is "oid" or "name-id") claims.Add(new(ClaimTypes.NameIdentifier, "principal-name-id"));
            if (actor is "oid" or "name-id" or "sub") claims.Add(new("sub", "principal-sub"));
            claims.Add(new(ClaimTypes.Name, "principal-name"));
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
