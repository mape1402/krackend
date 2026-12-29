using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Krackend.Sagas.Orchestrations.Runtime.WebUI.Authorization;

/// <summary>Checks Runtime WebUI action permissions before page handlers access runtime services.</summary>
public sealed class RuntimeWebUIActionAuthorizationFilter : IAsyncPageFilter
{
    private readonly KrackendAuthorizationService _authorization;
    private readonly KrackendPermissionCatalog _permissions = new();

    /// <summary>Uses the host-selected action authorization service when configured.</summary>
    public RuntimeWebUIActionAuthorizationFilter(KrackendAuthorizationService authorization = null)
        => _authorization = authorization;

    /// <summary>Leaves page handler selection unchanged.</summary>
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    /// <summary>Rejects denied actions without invoking the page handler.</summary>
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (_authorization is null)
        {
            await next();
            return;
        }

        var page = (context.ActionDescriptor as PageActionDescriptor)?.ViewEnginePath ?? string.Empty;
        if (page.Equals("/Health/Index", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var action = ActionFor(page, context.HttpContext.Request.Method, context.HandlerMethod?.Name, context.HandlerArguments);
        if (context.HandlerMethod?.Name is "Upsert" or "WizardUpsert" &&
            context.HandlerInstance is Areas.OrchestratorRuntime.Pages.DesignNodes.IndexModel node)
            action = string.IsNullOrWhiteSpace(node.Input.DesignNodeId) ? "create" : "edit";
        if (!await _authorization.CanAsync(
                new KrackendAuthorizationRequest(context.HttpContext.User, _permissions.ForAction(action)),
                context.HttpContext.RequestAborted))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        await next();
    }

    /// <summary>Maps Runtime page handlers to the shared action catalog.</summary>
    public static string ActionFor(string page, string method, string handler, IDictionary<string, object> arguments)
    {
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return "view";
        handler ??= string.Empty;
        if (handler is "RequestStandup" or "Rollback" or "ApplyRelease" or "ApplyReleaseJson") return "deploy";
        if (handler is "Apply" or "Confirm" && page.EndsWith("/Artifacts/Lifecycle", StringComparison.OrdinalIgnoreCase))
            return "disable";
        if (handler == "SetStatus" || handler == "WizardSetStatus")
            return arguments.TryGetValue("status", out var status) && status is RuntimeDesignNodeStatus.Suspend
                ? "disable" : "edit";
        if (handler is "Upsert" or "WizardUpsert") return "create";
        if (handler is "CheckPending" or "RetryAcknowledgement") return "release";
        if (handler.Contains("Credential", StringComparison.OrdinalIgnoreCase)) return "edit";
        return "edit";
    }
}
