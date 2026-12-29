using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks owner-team membership mutation through actual Razor handler selection.</summary>
public sealed class SecurityMemberRazorHttpTests
{
    [Theory]
    [InlineData("AddMember")]
    [InlineData("RemoveMember")]
    public async Task DirectMemberPostWithoutBypassReturnsForbiddenBeforeMutation(string handler)
    {
        await using var host = await CreateHost();
        using var client = host.App.GetTestClient();
        using var response = await PostMemberAsync(client, handler, false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await host.Teams.DidNotReceive().AddMember(Arg.Any<AddTeamMemberCommand>(), Arg.Any<CancellationToken>());
        await host.Teams.DidNotReceive().RemoveMember(Arg.Any<RemoveTeamMemberCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MemberPageHidesAddControlWithoutBypass()
    {
        await using var host = await CreateHost();
        using var client = host.App.GetTestClient();
        using var response = await client.GetAsync("/admin/security/teams");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("canManageMembers = false", html);
        Assert.DoesNotContain("handler=AddMember", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("AddMember")]
    [InlineData("RemoveMember")]
    public async Task BypassMemberPostMutatesAndRecordsAudit(string handler)
    {
        await using var host = await CreateHost();
        using var client = host.App.GetTestClient();
        using var response = await PostMemberAsync(client, handler, true);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        if (handler == "AddMember")
            await host.Teams.Received(1).AddMember(Arg.Any<AddTeamMemberCommand>(), Arg.Any<CancellationToken>());
        else
            await host.Teams.Received(1).RemoveMember(Arg.Any<RemoveTeamMemberCommand>(), Arg.Any<CancellationToken>());
        await host.Audit.Received().AppendAsync(Arg.Is<OperationAuditEvent>(entry =>
            entry.Actor == "subject" && entry.ResourceType == "members" && entry.Action == handler.ToLowerInvariant()),
            Arg.Any<CancellationToken>());
    }

    private static async Task<HttpResponseMessage> PostMemberAsync(HttpClient client, string handler, bool bypass)
    {
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/test/antiforgery");
        if (bypass) tokenRequest.Headers.Add("X-Test-Bypass", "true");
        using var tokenResponse = await client.SendAsync(tokenRequest);
        tokenResponse.EnsureSuccessStatusCode();
        var tokens = await tokenResponse.Content.ReadFromJsonAsync<AntiforgeryTokens>();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/admin/security/teams?handler={handler}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["MemberInput.TeamId"] = "team-1",
                ["MemberInput.ExternalUserId"] = "user-1",
                ["MemberInput.DisplayName"] = "User One",
                ["teamId"] = "team-1",
                ["externalUserId"] = "user-1"
            })
        };
        if (bypass) request.Headers.Add("X-Test-Bypass", "true");
        request.Headers.Add(tokens!.HeaderName, tokens.RequestToken);
        request.Headers.Add("Cookie", string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie")
            .Select(cookie => cookie.Split(';')[0])));
        return await client.SendAsync(request);
    }

    private static async Task<Host> CreateHost()
    {
        var teams = Substitute.For<ITeamApplicationService>();
        var audit = Substitute.For<IOperationAuditStore>();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddOrchestratorControlPlaneWebUI();
        builder.Services.AddKrackendAuthorization();
        builder.Services.AddSingleton<IKrackendAuthorizationAdapter, ClaimAdapter>();
        builder.Services.AddSingleton(teams);
        builder.Services.AddSingleton(audit);
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/test/antiforgery", (Microsoft.AspNetCore.Http.HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Microsoft.AspNetCore.Http.Results.Json(new { tokens.RequestToken, tokens.HeaderName });
        });
        app.MapRazorPages();
        await app.StartAsync();
        return new Host(app, teams, audit);
    }

    private sealed record Host(WebApplication App, ITeamApplicationService Teams,
        IOperationAuditStore Audit) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed record AntiforgeryTokens(string RequestToken, string HeaderName);

    private sealed class ClaimAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim> { new("oid", "subject") };
            if (Request.Headers["X-Test-Bypass"] == "true")
                claims.Add(new Claim("permission", KrackendPermissionCatalog.OwnershipBypassKey));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
