using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Krackend.Sagas.Orchestrations.WebUI.Shell.Grids;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OrchestrationPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.DetailsModel;
using VersionPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions.DetailsModel;
using ReviewPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Reviews.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Real page handlers and Razor/TempData redirects with substituted services and an isolated shell.</summary>
public sealed class LifecycleReviewDiagnosticPageTests
{
    private const string Field = "Stages[stage-a].Tasks[task-a].ResponseSchema";
    private const string Message = "Verify <img id='diagnostic-injection' src=x> before activation.";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Denied_actions_preserve_existing_notice_and_never_execute_review_service(bool apply)
    {
        using var fixture = new Fixture(true);
        var authorization = new KrackendAuthorizationService();
        var context = new PageContext { HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "denied-actor")], "fixture"))
        } };
        IActionResult result;
        string? notice;
        if (apply)
        {
            var page = fixture.ReviewPage(false, authorization);
            page.PageContext = context;
            result = await page.OnPostApplyAsync("review-route");
            notice = page.ReviewDiagnostics;
        }
        else
        {
            var page = fixture.OrchestrationPage(authorization);
            page.PageContext = context;
            result = await page.OnPostVersionActionAsync("orch-route", fixture.Version.Id, "RequestDeployment");
            notice = page.ReviewDiagnostics;
        }
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(result).StatusCode);
        Assert.Equal("stale", notice);
        Assert.Equal(0, fixture.OperationCalls);
        Assert.Null(fixture.RequestCommand);
        Assert.Null(fixture.ApplyCommand);
    }

    [Theory]
    [InlineData(false, false, 0)] [InlineData(true, false, 0)]
    [InlineData(false, true, 0)] [InlineData(true, true, 0)]
    [InlineData(false, false, 1)] [InlineData(true, false, 1)]
    [InlineData(false, true, 1)] [InlineData(true, true, 1)]
    [InlineData(false, false, 2)] [InlineData(true, false, 2)]
    [InlineData(false, true, 2)] [InlineData(true, true, 2)]
    public async Task Both_request_entries_preserve_operation_actor_redirect_and_single_service_call(bool version, bool capable, int operation)
    {
        using var fixture = new Fixture(capable);
        var result = await fixture.Request(version, operation);
        AssertRedirect(result, false);
        Assert.Equal(new RequestOrchestrationVersionReviewCommand("version-route", (OrchestrationVersionReviewOperation)operation, "web-ui"), fixture.RequestCommand);
        var notice = ReviewOperationNotice.Decode(fixture.LastNotice, "review-route");
        Assert.NotNull(notice);
        Assert.False(notice.Applied);
        Assert.Equal(capable ? "BindingOptionalResponseMissing" : "ReviewDiagnosticsUnavailable", Assert.Single(notice.Diagnostics).Code);
        Assert.Equal(capable, notice.SnapshotPreparationPerformed);
        Assert.Equal(1, fixture.OperationCalls);
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(true, false, false)]
    [InlineData(false, true, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(true, false, true)]
    [InlineData(false, true, true)] [InlineData(true, true, true)]
    public async Task Apply_preserves_both_redirects_metadata_and_custom_false_results(bool capable, bool catalog, bool value)
    {
        using var fixture = new Fixture(capable) { ApplyValue = value };
        var page = fixture.ReviewPage(catalog);
        AssertRedirect(await page.OnPostApplyAsync("review-route"), catalog);
        Assert.Equal(new ApplyOrchestrationVersionReviewCommand("review-route", "web-ui", "1.2.3", "label", "description", "notes"), fixture.ApplyCommand);
        var notice = ReviewOperationNotice.Decode(page.ReviewDiagnostics, "review-route", catalog);
        Assert.NotNull(notice);
        Assert.True(notice.Applied);
        Assert.Equal(catalog, notice.ToCatalog);
        Assert.Equal(1, fixture.OperationCalls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Ownership_failure_precedes_request_and_clears_stale_notice(bool version)
    {
        using var fixture = new Fixture(true);
        fixture.Version.OrchestrationDefinitionId = "another-orchestration";
        Assert.IsType<PageResult>(await fixture.Request(version));
        Assert.Equal(0, fixture.OperationCalls);
        Assert.Null(fixture.LastNotice);
    }

    [Theory]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, false)]
    [InlineData(0, true)] [InlineData(1, true)] [InlineData(2, true)]
    public async Task Failed_or_cancelled_diagnostic_calls_never_retry_scalar_or_create_notice(int entry, bool cancelled)
    {
        using var fixture = new Fixture(true) { Failure = cancelled ? "cancel" : "fail" };
        if (entry == 2)
        {
            var page = fixture.ReviewPage(false);
            Assert.IsType<PageResult>(await page.OnPostApplyAsync("review-route"));
            Assert.Null(page.ReviewDiagnostics);
        }
        else
        {
            Assert.IsType<PageResult>(await fixture.Request(entry == 1));
            Assert.Null(fixture.LastNotice);
        }
        Assert.Equal(1, fixture.OperationCalls);
    }

    [Theory]
    [InlineData("")] [InlineData("invalid")]
    public async Task Apply_form_validation_still_blocks_before_service(string value)
    {
        using var fixture = new Fixture(true);
        var page = fixture.ReviewPage(false); page.ApplyInput.Version = value;
        Assert.IsType<PageResult>(await page.OnPostApplyAsync("review-route"));
        Assert.Equal(0, fixture.OperationCalls);
        Assert.Null(page.ReviewDiagnostics);
    }

    [Fact]
    public void Notice_is_bounded_without_changing_stable_field_paths_or_claiming_unknown_is_verified()
    {
        var paths = Enumerable.Range(0, 50).Select(index => new BindingReferenceDiagnostic(Field + index,
            "Code", new string('\u754c', 500), BindingDiagnosticSeverity.Warning)).ToArray();
        var encoded = ReviewOperationNotice.Encode("review-route", new OrchestrationVersionReviewResult<bool>(true, paths, true, false), true);
        Assert.InRange(encoded.Length, 1, 1800);
        var notice = ReviewOperationNotice.Decode(encoded, "review-route");
        Assert.NotNull(notice); Assert.True(notice.Truncated); Assert.False(notice.SchemaLookupDiagnosticsAvailable);
        Assert.All(notice.Diagnostics, value => Assert.Contains(value.FieldPath, paths.Select(path => path.FieldPath)));
        Assert.Null(ReviewOperationNotice.Decode(encoded, "another-review"));
        Assert.Null(ReviewOperationNotice.Decode(encoded, catalog: true));
    }

    [Theory]
    [InlineData("{")] [InlineData("null")] [InlineData("{}")] [InlineData("{\"Diagnostics\":null}")]
    public void Malformed_notice_returns_explicit_unknown_without_throwing(string value)
    {
        var notice = ReviewOperationNotice.Decode(value, "review-route");
        Assert.NotNull(notice); Assert.False(notice.ContextKnown);
        Assert.False(notice.SnapshotPreparationPerformed); Assert.False(notice.SchemaLookupDiagnosticsAvailable);
        Assert.Equal("ReviewDiagnosticsUnavailable", Assert.Single(notice.Diagnostics).Code);
    }

    [Theory]
    [InlineData(true, true, true, false)] [InlineData(false, false, false, false)]
    [InlineData(false, false, true, true)] [InlineData(true, false, true, true)]
    public void Empty_notices_distinguish_non_deployment_or_covered_from_unknown_deployment(bool prepared, bool schema, bool deployment, bool expected)
    {
        var encoded = ReviewOperationNotice.Encode("review-route", new OrchestrationVersionReviewResult<bool>(true, [], prepared, schema), deployment);
        Assert.Equal(expected, encoded is not null);
        if (expected) Assert.NotNull(ReviewOperationNotice.Decode(encoded, "review-route"));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task Real_request_redirects_use_protected_tempdata_literal_razor_and_antiforgery(bool version, bool capable)
    {
        using var fixture = new Fixture(capable);
        await using var host = await Host.Start(fixture);
        using var invalid = await host.PostRequest(version, csrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode); Assert.Equal(0, fixture.OperationCalls);
        using var response = await host.PostRequest(version);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(response.Headers.Location!.ToString().Contains("reviewId=review-route", StringComparison.Ordinal), "The review identifier must survive the redirect.");
        await AssertRendered(host, response.Headers.Location!, capable);
        Assert.Equal(1, fixture.OperationCalls);
        using var reload = await host.Client.GetAsync(response.Headers.Location);
        var html = await reload.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, reload.StatusCode);
        Assert.False(html.Contains("data-review-diagnostics", StringComparison.Ordinal), "Operation notices are consumed once.");
        Assert.False(html.Contains("Preflight passed", StringComparison.Ordinal), "A review status must not claim reference verification.");
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task Real_apply_redirects_show_fresh_notice_on_details_or_catalog(bool catalog, bool capable)
    {
        using var fixture = new Fixture(capable);
        await using var host = await Host.Start(fixture);
        using var response = await host.PostApply(catalog);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await AssertRendered(host, response.Headers.Location!, capable);
        Assert.Equal(1, fixture.OperationCalls);
    }

    [Fact]
    public async Task Real_request_then_apply_replaces_consumed_notice_with_current_operation_diagnostics()
    {
        using var fixture = new Fixture(true);
        await using var host = await Host.Start(fixture);
        using var requested = await host.PostRequest(true);
        Assert.Equal(HttpStatusCode.Redirect, requested.StatusCode);
        await AssertRendered(host, requested.Headers.Location!, true);
        fixture.DiagnosticMessage = "Fresh Apply warning from current preparation.";
        using var applied = await host.PostApply(false);
        Assert.Equal(HttpStatusCode.Redirect, applied.StatusCode);
        using var page = await host.Client.GetAsync(applied.Headers.Location);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(html.Contains(fixture.DiagnosticMessage, StringComparison.Ordinal), "Apply must show its current diagnostics.");
        Assert.False(html.Contains(HtmlEncoder.Default.Encode(Message), StringComparison.Ordinal), "Request diagnostics must not be replayed as current Apply diagnostics.");
        Assert.Equal(2, fixture.OperationCalls);
    }

    [Fact]
    public async Task Real_oversized_diagnostic_notice_remains_bounded_and_reports_omitted_details()
    {
        using var fixture = new Fixture(true) { DiagnosticMessage = new string('\u754c', 5000) };
        await using var host = await Host.Start(fixture);
        using var response = await host.PostRequest(false);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies), "The operation notice must use TempData.");
        Assert.InRange(cookies!.Sum(value => value.Length), 1, 6000);
        using var page = await host.Client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.True(html.Contains("Additional warning details were omitted.", StringComparison.Ordinal), "Truncation must be visible rather than imply complete coverage.");
        Assert.Equal(1, fixture.OperationCalls);
    }

    private static async Task AssertRendered(Host host, Uri target, bool capable)
    {
        using var response = await host.Client.GetAsync(target);
        Assert.True(response.StatusCode == HttpStatusCode.OK, host.ServerError ?? "The redirect target must render successfully.");
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(html.Contains("data-review-diagnostics", StringComparison.Ordinal), "The redirect target must show the operation notice.");
        Assert.False(html.Contains("Preflight passed", StringComparison.Ordinal), "The page must not display unconditional preflight success.");
        if (capable)
        {
            Assert.True(html.Contains(Field, StringComparison.Ordinal), "Field paths must remain literal and stable.");
            Assert.True(html.Contains(HtmlEncoder.Default.Encode(Message), StringComparison.Ordinal), "Razor must encode diagnostic text.");
            Assert.False(html.Contains("<img id='diagnostic-injection'", StringComparison.Ordinal), "Diagnostic text must not become markup.");
        }
        else Assert.True(html.Contains("ReviewDiagnosticsUnavailable", StringComparison.Ordinal), "Legacy services need explicit unknown coverage.");
    }

    private static void AssertRedirect(IActionResult result, bool catalog)
    {
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(catalog ? "/Reviews/Index" : "/Reviews/Details", redirect.PageName);
        Assert.Equal("OrchestratorDesign", redirect.RouteValues!["area"]);
        if (!catalog)
        {
            Assert.Equal("review-route", redirect.RouteValues["reviewId"]);
            Assert.Equal("/source?x=1", redirect.RouteValues["returnUrl"]);
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly IOrchestrationVersionReviewApplicationService Service;
        internal readonly IOrchestrationVersionApplicationService Versions = Substitute.For<IOrchestrationVersionApplicationService>();
        internal readonly IOrchestrationApplicationService Orchestrations = Substitute.For<IOrchestrationApplicationService>();
        internal readonly OrchestrationVersionModel Version = new() { Id = "version-route", OrchestrationDefinitionId = "orch-route", Status = OrchestrationVersionStatus.Draft };
        internal int OperationCalls;
        internal string? Failure;
        internal bool ApplyValue = true;
        internal string DiagnosticMessage = Message;
        internal string? LastNotice;
        internal string? ServerError;
        internal RequestOrchestrationVersionReviewCommand? RequestCommand;
        internal ApplyOrchestrationVersionReviewCommand? ApplyCommand;
        private readonly ServiceProvider _provider;
        internal Fixture(bool capable)
        {
            Service = capable ? Substitute.For<IOrchestrationVersionReviewDiagnosticApplicationService>() : Substitute.For<IOrchestrationVersionReviewApplicationService>();
            Versions.GetById(default!, default).ReturnsForAnyArgs(Version);
            Orchestrations.GetById(default!, default).ReturnsForAnyArgs(new OrchestrationDefinitionModel { Id = "orch-route", Name = "Orders", Key = "orders" });
            Service.GetById(default!, default).ReturnsForAnyArgs(new OrchestrationVersionReviewModel { Id = "review-route", OrchestrationVersionId = Version.Id,
                Operation = OrchestrationVersionReviewOperation.Deploy, ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved,
                ApplicationStatus = OrchestrationVersionReviewApplicationStatus.Pending, RequestedBy = "fixture" });
            Service.Request(default!, default).ReturnsForAnyArgs(call => { RequestCommand = call.Arg<RequestOrchestrationVersionReviewCommand>(); return Complete("review-route"); });
            Service.Apply(default!, default).ReturnsForAnyArgs(call => { ApplyCommand = call.Arg<ApplyOrchestrationVersionReviewCommand>(); return Complete(ApplyValue); });
            if (Service is IOrchestrationVersionReviewDiagnosticApplicationService diagnostics)
            {
                diagnostics.RequestWithDiagnostics(default!, default).ReturnsForAnyArgs(call => { RequestCommand = call.Arg<RequestOrchestrationVersionReviewCommand>(); return Complete(Outcome("review-route")); });
                diagnostics.ApplyWithDiagnostics(default!, default).ReturnsForAnyArgs(call => { ApplyCommand = call.Arg<ApplyOrchestrationVersionReviewCommand>(); return Complete(Outcome(ApplyValue)); });
            }
            var services = new ServiceCollection(); Register(services); _provider = services.BuildServiceProvider();
        }
        private Task<T> Complete<T>(T value)
        {
            OperationCalls++;
            return Failure == "cancel" ? Task.FromCanceled<T>(new CancellationToken(true)) : Failure == "fail"
                ? Task.FromException<T>(new InvalidOperationException("Fixture rejection.")) : Task.FromResult(value);
        }
        private OrchestrationVersionReviewResult<T> Outcome<T>(T value)
            => new(value, [new(Field, "BindingOptionalResponseMissing", DiagnosticMessage, BindingDiagnosticSeverity.Warning)], true, true);
        internal void Register(IServiceCollection services)
        {
            services.AddOptions(); services.Configure<OrchestratorDesignWebUIOptions>(_ => { });
            services.AddScoped<DesignActionAuthorizationFilter>();
            services.AddSingleton(Service); services.AddSingleton(Versions); services.AddSingleton(Orchestrations);
            services.AddSingleton(Substitute.For<IStageApplicationService>());
            services.AddSingleton(Substitute.For<ITaskApplicationService>());
            services.AddSingleton(Substitute.For<ITriggerBindingApplicationService>());
            services.AddSingleton(Substitute.For<IOrchestrationVersionPackageService>());
            services.AddSingleton(Substitute.For<ISchemaContractCatalog>());
            services.AddSingleton(new ReviewRoadmapBuilder());
        }
        internal async Task<IActionResult> Request(bool version, int operation = 0)
        {
            var action = operation switch { 0 => "RequestDeployment", 1 => "RequestDeprecation", _ => "RequestArchive" };
            if (version)
            {
                var page = ActivatorUtilities.CreateInstance<VersionPage>(_provider); page.ReturnUrl = "/source?x=1"; page.ReviewDiagnostics = "stale";
                var result = await page.OnPostTransitionVersionAsync("orch-route", Version.Id, action); LastNotice = page.ReviewDiagnostics; return result;
            }
            else
            {
                var page = ActivatorUtilities.CreateInstance<OrchestrationPage>(_provider); page.ReturnUrl = "/source?x=1"; page.ReviewDiagnostics = "stale";
                var result = await page.OnPostVersionActionAsync("orch-route", Version.Id, action); LastNotice = page.ReviewDiagnostics; return result;
            }
        }
        internal OrchestrationPage OrchestrationPage(KrackendAuthorizationService authorization)
        {
            var page = ActivatorUtilities.CreateInstance<OrchestrationPage>(_provider, authorization);
            page.ReviewDiagnostics = "stale";
            return page;
        }
        internal ReviewPage ReviewPage(bool catalog, KrackendAuthorizationService? authorization = null)
        {
            var page = authorization is null ? ActivatorUtilities.CreateInstance<ReviewPage>(_provider)
                : ActivatorUtilities.CreateInstance<ReviewPage>(_provider, authorization);
            page.ReviewId = "review-route";
            page.ReturnUrl = "/source?x=1"; page.ReturnToCatalog = catalog; page.ReviewDiagnostics = "stale";
            page.ApplyInput = new() { Version = "1.2.3", VersionLabel = "label", Description = "description", Notes = "notes" };
            return page;
        }
        public void Dispose() => _provider.Dispose();
    }

    private sealed class Host(WebApplication app, HttpClient client, Fixture fixture) : IAsyncDisposable
    {
        internal HttpClient Client => client;
        internal string? ServerError => fixture.ServerError;
        internal static async Task<Host> Start(Fixture fixture)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider(); fixture.Register(builder.Services);
            builder.Services.AddRazorPages().AddApplicationPart(typeof(OrchestratorDesignWebUIOptions).Assembly)
                .AddApplicationPart(typeof(OrchestrationRoadmapViewComponent).Assembly).AddApplicationPart(typeof(KrackendAgGridViewComponent).Assembly)
                .AddApplicationPart(typeof(Zoorce.Web.UI.Foundation.Components.ZoorceDialogOptions).Assembly);
            var factory = builder.Services.Single(value => value.ServiceType == typeof(IRazorPageFactoryProvider));
            builder.Services.Remove(factory);
            builder.Services.Add(new ServiceDescriptor(typeof(IRazorPageFactoryProvider), provider => new FixturePageFactory(
                (IRazorPageFactoryProvider)(factory.ImplementationInstance ?? factory.ImplementationFactory?.Invoke(provider) ??
                    ActivatorUtilities.CreateInstance(provider, factory.ImplementationType!))), factory.Lifetime));
            var app = builder.Build();
            app.Use(async (context, next) =>
            {
                try { await next(); }
                catch (Exception error)
                {
                    // Error diagnostics only; never retain request bodies, HTML, cookies or token values.
                    fixture.ServerError = error.GetType().Name + ": " + error.Message;
                    throw;
                }
            });
            app.MapRazorPages();
            app.MapGet("/fixture/csrf", (Microsoft.AspNetCore.Http.HttpContext context, IAntiforgery csrf)
                => Results.Json(new { token = csrf.GetAndStoreTokens(context).RequestToken }));
            try
            {
                await app.StartAsync(); var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                return new Host(app, new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) }, fixture);
            }
            catch { await app.DisposeAsync(); throw; }
        }
        private async Task<HttpResponseMessage> Post(string path, Dictionary<string, string> values, bool csrf)
        {
            if (csrf)
            {
                var response = await client.GetFromJsonAsync<JsonElement>("/fixture/csrf");
                values["__RequestVerificationToken"] = response.GetProperty("token").GetString()!;
            }
            return await client.PostAsync(path, new FormUrlEncodedContent(values));
        }
        internal Task<HttpResponseMessage> PostRequest(bool version, bool csrf = true) => Post(version
            ? "/OrchestratorDesign/OrchestrationVersions/Details?handler=TransitionVersion"
            : "/OrchestratorDesign/Orchestrations/Details?handler=VersionAction", new()
            { ["orchestrationId"] = "orch-route", ["versionId"] = "version-route", ["action"] = "RequestDeployment", ["ReturnUrl"] = "/source?x=1" }, csrf);
        internal Task<HttpResponseMessage> PostApply(bool catalog) => Post("/OrchestratorDesign/Reviews/Details?handler=Apply", new()
            { ["reviewId"] = "review-route", ["ApplyInput.Version"] = "1.2.3", ["ReturnToCatalog"] = catalog.ToString(), ["ReturnUrl"] = "/source?x=1" }, true);
        public async ValueTask DisposeAsync()
        {
            var port = client.BaseAddress!.Port; client.Dispose();
            try { await app.StopAsync(); } finally { await app.DisposeAsync(); }
            using var socket = new TcpClient(); await Assert.ThrowsAsync<SocketException>(() => socket.ConnectAsync(IPAddress.Loopback, port));
        }
    }

    // Only the outer layout is substituted; actual page handlers, partials, CSRF, cookies and TempData filters execute.
    private sealed class FixturePageFactory(IRazorPageFactoryProvider inner) : IRazorPageFactoryProvider
    {
        public RazorPageFactoryResult CreateFactory(string relativePath)
        {
            var result = inner.CreateFactory(relativePath);
            return result.Success && relativePath.EndsWith("/_OrchestratorZoorceLayout.cshtml", StringComparison.Ordinal)
                ? new RazorPageFactoryResult(result.ViewDescriptor, () => new FixtureLayout()) : result;
        }
    }
    private sealed class FixtureLayout : RazorPage<dynamic>
    {
        public override Task ExecuteAsync()
        {
            WriteLiteral("<!doctype html><html><head><meta charset='utf-8'></head><body>"); Write(RenderBody()); WriteLiteral("</body></html>");
            if (IsSectionDefined("Styles")) IgnoreSection("Styles");
            if (IsSectionDefined("Scripts")) IgnoreSection("Scripts");
            return Task.CompletedTask;
        }
    }
}
