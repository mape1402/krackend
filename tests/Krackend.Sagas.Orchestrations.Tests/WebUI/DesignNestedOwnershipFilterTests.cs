using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks that designer handlers reject nonowners before reading nested resources.</summary>
public sealed class DesignNestedOwnershipFilterTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public async Task VersionDetailChecksQueryAndBodyIds(bool isOwner, bool bodyId, bool expectedNext)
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
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "subject"),
            new Claim("permission", bodyId ? "krackend.edit" : "krackend.view")], "test"));
        var authorization = new KrackendAuthorizationService(new ClaimGrantAdapter());
        var ownership = new KrackendOrchestrationOwnershipService(authorization,
            new ClaimsKrackendSubjectIdentityResolver(), members, definitions);
        var registrations = new ServiceCollection();
        registrations.AddSingleton(members);
        registrations.AddSingleton(definitions);
        registrations.AddSingleton(versions);
        registrations.AddSingleton(ownership);
        await using var provider = registrations.BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = provider, User = principal };
        http.Request.Method = bodyId ? "POST" : "GET";
        if (!bodyId) http.Request.QueryString = new QueryString($"?versionId={versionId}");
        var pageContext = new PageContext(new ActionContext(http, new RouteData(),
            new CompiledPageActionDescriptor { ViewEnginePath = "/OrchestrationVersions/Details" }));
        var filters = new List<IFilterMetadata>();
        var arguments = bodyId
            ? new Dictionary<string, object> { ["request"] = new { VersionId = versionId.ToString() } }
            : new Dictionary<string, object>();
        var context = new PageHandlerExecutingContext(pageContext, filters, null, arguments, new object());
        var nextCalled = false;
        await new DesignActionAuthorizationFilter(authorization).OnPageHandlerExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(new PageHandlerExecutedContext(pageContext, filters, null, new object()));
        });

        Assert.Equal(expectedNext, nextCalled);
        if (!expectedNext) Assert.IsType<NotFoundResult>(context.Result);
    }

    private sealed class ClaimGrantAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }
}
