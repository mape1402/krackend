using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Api;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

/// <summary>Checks ownership at the authenticated HTTP boundary of a nested design resource.</summary>
public sealed class ControlPlaneNestedOwnershipTests
{
    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task TransferRouteRequiresCurrentOwnerAndUsesAuthenticatedActor(bool isOwner, HttpStatusCode expected)
    {
        var orchestrationId = Id.New();
        var currentTeam = Id.New();
        var nextTeam = Id.New();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(orchestrationId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationDefinition { Id = orchestrationId, Key = "orders", Name = "Orders",
                CreatedBy = "creator", OwnerTeamId = currentTeam });
        var members = Substitute.For<ITeamMemberRepository>();
        members.Exists(currentTeam, "subject", Arg.Any<CancellationToken>()).Returns(isOwner);
        var service = Substitute.For<IOrchestrationApplicationService>();
        service.TransferOwnership(Arg.Any<TransferOrchestrationOwnershipCommand>(), Arg.Any<CancellationToken>())
            .Returns(true);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "subject"), new Claim("permission", "krackend.edit")], "test")));
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, PrincipalHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddKrackendAuthorization();
        builder.Services.AddSingleton<IKrackendAuthorizationAdapter, ClaimGrantAdapter>();
        builder.Services.AddSingleton(definitions);
        builder.Services.AddSingleton(members);
        builder.Services.AddSingleton(service);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapKrackendOrchestrationsControlPlaneApi();
        await app.StartAsync();

        using var content = new StringContent(JsonSerializer.Serialize(new
        {
            ownerTeamId = nextTeam.ToString(), actor = "forged"
        }), Encoding.UTF8, "application/json");
        using var response = await app.GetTestClient().PostAsync(
            $"/api/v1/control-plane/design/orchestrations/{orchestrationId}/owner-team", content);

        Assert.Equal(expected, response.StatusCode);
        if (isOwner)
            await service.Received(1).TransferOwnership(
                Arg.Is<TransferOrchestrationOwnershipCommand>(command => command.Id == orchestrationId.ToString() &&
                    command.OwnerTeamId == nextTeam.ToString() && command.Actor == "subject"), Arg.Any<CancellationToken>());
        else
            await service.DidNotReceive().TransferOwnership(
                Arg.Any<TransferOrchestrationOwnershipCommand>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task VersionDetailRequiresOwnerTeamMembership(bool isOwner, HttpStatusCode expected)
    {
        var orchestrationId = Id.New();
        var versionId = Id.New();
        var ownerTeamId = Id.New();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(versionId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationVersion { Id = versionId, OrchestrationDefinitionId = orchestrationId,
                Checksum = new Checksum("checksum"), CreatedBy = "creator" });
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(orchestrationId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationDefinition { Id = orchestrationId, Key = "orders", Name = "Orders",
                CreatedBy = "creator", OwnerTeamId = ownerTeamId });
        var members = Substitute.For<ITeamMemberRepository>();
        members.Exists(ownerTeamId, "subject", Arg.Any<CancellationToken>()).Returns(isOwner);
        var service = Substitute.For<IOrchestrationVersionApplicationService>();
        service.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(new OrchestrationVersionModel { Id = versionId.ToString() });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "subject"), new Claim("permission", "krackend.view")], "test")));
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, PrincipalHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddKrackendAuthorization();
        builder.Services.AddSingleton<IKrackendAuthorizationAdapter, ClaimGrantAdapter>();
        builder.Services.AddSingleton(versions);
        builder.Services.AddSingleton(definitions);
        builder.Services.AddSingleton(members);
        builder.Services.AddSingleton(service);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapKrackendOrchestrationsControlPlaneApi();
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync($"/api/v1/control-plane/design/versions/{versionId}");
        Assert.Equal(expected, response.StatusCode);
        if (isOwner)
            await service.Received(1).GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>());
        else
            await service.DidNotReceive().GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>());
    }

    private sealed class ClaimGrantAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }

    private sealed class PrincipalHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder, ClaimsPrincipal principal)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
