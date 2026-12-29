using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Security.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Routing;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks that owner-team membership changes require an explicit administrative grant.</summary>
public sealed class SecurityMemberAuthorizationFilterTests
{
    [Theory]
    [InlineData("OnPostAddMemberAsync")]
    [InlineData("OnPostRemoveMemberAsync")]
    public async Task MembershipHandlerRejectsActorWithoutBypassGrant(string handlerName)
    {
        var adapter = Substitute.For<IKrackendAuthorizationAdapter>();
        adapter.CanAsync(Arg.Any<KrackendAuthorizationRequest>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(false));
        var filter = new SecurityMemberAuthorizationFilter(new KrackendAuthorizationService(adapter));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "contributor")], "host"))
        };
        var descriptor = new CompiledPageActionDescriptor();
        var pageContext = new PageContext(new ActionContext(http, new RouteData(), descriptor));
        var handlerMethod = new HandlerMethodDescriptor { Name = handlerName };
        var filters = new List<IFilterMetadata>();
        var context = new PageHandlerExecutingContext(pageContext, filters, handlerMethod,
            new Dictionary<string, object?>(), new PageModelStub());
        var executed = false;

        await filter.OnPageHandlerExecutionAsync(context, () =>
        {
            executed = true;
            return Task.FromResult(new PageHandlerExecutedContext(pageContext, filters, handlerMethod,
                context.HandlerInstance));
        });

        Assert.Equal(403, Assert.IsType<StatusCodeResult>(context.Result).StatusCode);
        Assert.False(executed);
        await adapter.Received(1).CanAsync(Arg.Is<KrackendAuthorizationRequest>(request =>
            request.Permission == KrackendPermissionCatalog.OwnershipBypassKey), Arg.Any<CancellationToken>());
    }

    private sealed class PageModelStub : PageModel { }
}
