using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

/// <summary>Checks owner-team decisions independently of the selected authorization provider.</summary>
public sealed class KrackendOrchestrationOwnershipServiceTests
{
    [Fact]
    public async Task OwnerNeedsBothActionGrantAndTeamMembership()
    {
        var orchestrationId = Id.New();
        var teamId = Id.New();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(orchestrationId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationDefinition { Id = orchestrationId, Key = "orders", Name = "Orders",
                CreatedBy = "creator", OwnerTeamId = teamId });
        var members = Substitute.For<ITeamMemberRepository>();
        members.Exists(teamId, "owner", Arg.Any<CancellationToken>()).Returns(true);
        var service = CreateService(definitions, members);

        Assert.True(await service.CanAsync(Principal("owner", "krackend.view", "krackend.edit"), "edit", orchestrationId.ToString()));
        Assert.False(await service.CanAsync(Principal("owner", "krackend.view"), "edit", orchestrationId.ToString()));
        Assert.False(await service.CanAsync(Principal("nonowner", "krackend.view", "krackend.edit"), "view", orchestrationId.ToString()));
        Assert.True(await service.CanAsync(Principal("support", "krackend.edit", KrackendPermissionCatalog.OwnershipBypassKey),
            "edit", orchestrationId.ToString()));
    }

    [Fact]
    public async Task VisibleTeamsExcludeNonmembersAndFailClosedForMissingIdentity()
    {
        var teamId = Id.New();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var members = Substitute.For<ITeamMemberRepository>();
        members.GetTeamIdsByExternalUserId("owner", Arg.Any<CancellationToken>()).Returns([teamId]);
        var service = CreateService(definitions, members);

        Assert.Equal([teamId], await service.VisibleOwnerTeamsAsync(Principal("owner", "krackend.view")));
        Assert.Empty(await service.VisibleOwnerTeamsAsync(Principal("owner", "krackend.edit")));
        Assert.Empty(await service.VisibleOwnerTeamsAsync(new ClaimsPrincipal()));
        Assert.Null(await service.VisibleOwnerTeamsAsync(Principal("support", "krackend.view",
            KrackendPermissionCatalog.OwnershipBypassKey)));
        await members.Received(1).GetTeamIdsByExternalUserId("owner", Arg.Any<CancellationToken>());
    }

    private static KrackendOrchestrationOwnershipService CreateService(
        IOrchestrationDefinitionRepository definitions, ITeamMemberRepository members)
        => new(new KrackendAuthorizationService(new ClaimGrantAdapter()),
            new ClaimsKrackendSubjectIdentityResolver(), members, definitions);

    private static ClaimsPrincipal Principal(string subject, params string[] permissions)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, subject),
            .. permissions.Select(permission => new Claim("permission", permission))], "test"));

    private sealed class ClaimGrantAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }
}
