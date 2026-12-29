using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Distribution;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.WebUI;
using Krackend.Sagas.Orchestrations.Runtime.WebUI.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks Runtime Razor action mapping and real route enforcement.</summary>
public sealed class RuntimeWebUIActionAuthorizationTests
{
    [Theory]
    [InlineData("GET", "/Artifacts/Index", "", "view")]
    [InlineData("POST", "/Artifacts/Index", "RequestStandup", "deploy")]
    [InlineData("POST", "/Artifacts/Lifecycle", "Apply", "disable")]
    [InlineData("POST", "/DesignNodes/Index", "WizardSetStatus", "disable")]
    [InlineData("POST", "/DesignNodes/Index", "ApplyRelease", "deploy")]
    [InlineData("POST", "/Instances/Detail", "Recover", "edit")]
    public void MapsPageActions(string method, string page, string handler, string expected)
    {
        var arguments = new Dictionary<string, object>();
        if (handler == "WizardSetStatus") arguments["status"] = RuntimeDesignNodeStatus.Suspend;
        Assert.Equal(expected, RuntimeWebUIActionAuthorizationFilter.ActionFor(page, method, handler, arguments));
    }

    [Fact]
    public async Task ViewOnlyOperatorCannotLoadWithoutViewPermissionOrSeeLifecycleActions()
    {
        var artifact = new RuntimeOrchestrationArtifact
        {
            Id = Id.New(), OrchestrationDefinitionKey = "orders", Version = new SemanticVersion(1, 0, 0),
            ArtifactType = "orchestration-version.snapshot", ArtifactChecksum = new Checksum("checksum"),
            ArtifactPayload = new JsonObject(), IngressGeneration = 7
        };
        var repository = Substitute.For<IRuntimeArtifactRepository>();
        repository.GetById(artifact.Id, Arg.Any<CancellationToken>()).Returns(artifact);
        var pull = Substitute.For<IControlPlaneArtifactPullService>();
        pull.GetSources().Returns([new ControlPlaneDistributionSource { Key = "source", Name = "Design", IsEnabled = true }]);
        pull.GetPendingPageAsync("source", Arg.Any<int>(), 25, Arg.Any<CancellationToken>()).Returns(new PendingArtifactPage
        {
            PageNumber = 1, TotalPages = 1, Items = [new PendingArtifactSummary
            {
                ReleaseTargetId = "target", OrchestrationDefinitionKey = "orders", Version = "1.0.0",
                ArtifactType = "orchestration-version.deprecated", ReleaseStrategy = "Direct"
            }]
        });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(repository);
        builder.Services.AddSingleton(pull);
        builder.Services.AddSingleton(new RuntimeArtifactApplicationContext());
        builder.Services.AddSingleton<IKrackendAuthorizationAdapter, ClaimPermissionAdapter>();
        builder.Services.AddScoped<KrackendAuthorizationService>();
        builder.Services.AddAuthorization(options => options.AddPolicy("runtime.manage", policy => policy.RequireAuthenticatedUser()));
        builder.Services.AddOrchestratorRuntimeWebUI(options => options.ManagePolicy = "runtime.manage");
        await using var app = builder.Build();
        app.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "operator"), new Claim("permission", http.Request.Headers["Test-Permission"].ToString())], "test"));
            await next();
        });
        app.MapRazorPages();
        await app.StartAsync();

        using var client = app.GetTestClient();
        var url = $"/runtime/artifacts/{artifact.Id}/lifecycle?sourceKey=source";
        using var denied = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await repository.DidNotReceive().GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>());

        client.DefaultRequestHeaders.Add("Test-Permission", "krackend.view");
        using var allowed = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var html = await allowed.Content.ReadAsStringAsync();
        Assert.DoesNotContain("asp-page-handler=\"Apply\"", html);
        Assert.DoesNotContain("I confirm this change", html);
        Assert.Contains("Manage orders", html);
    }

    private sealed class ClaimPermissionAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }
}
