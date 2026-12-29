using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Security.Authorization;

/// <summary>Requires an explicit administrative grant before changing owner-team membership.</summary>
public sealed class SecurityMemberAuthorizationFilter : IAsyncPageFilter
{
    private readonly KrackendAuthorizationService _authorization;

    /// <summary>Initializes the filter with the host-selected authorization service.</summary>
    public SecurityMemberAuthorizationFilter(KrackendAuthorizationService authorization = null)
        => _authorization = authorization;

    /// <inheritdoc />
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    /// <summary>Rejects unauthorized member changes before the page handler executes.</summary>
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (_authorization is null || context.HandlerMethod?.Name is not
            ("OnPostAddMemberAsync" or "OnPostRemoveMemberAsync"))
        {
            await next();
            return;
        }

        var request = new KrackendAuthorizationRequest(context.HttpContext.User,
            KrackendPermissionCatalog.OwnershipBypassKey);
        if (!await _authorization.CanAsync(request, context.HttpContext.RequestAborted))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        await next();
    }
}
