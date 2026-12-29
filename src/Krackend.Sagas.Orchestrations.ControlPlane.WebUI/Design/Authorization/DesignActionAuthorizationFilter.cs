using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;

/// <summary>Enforces action permissions before a design editor page handler reads or mutates data.</summary>
public sealed class DesignActionAuthorizationFilter : IAsyncPageFilter
{
    private readonly KrackendAuthorizationService _authorization;
    private readonly KrackendPermissionCatalog _permissions = new();

    /// <summary>Initializes the filter with the host-selected authorization service.</summary>
    public DesignActionAuthorizationFilter(KrackendAuthorizationService authorization = null)
        => _authorization = authorization;

    /// <summary>Leaves handler selection unchanged.</summary>
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    /// <summary>Rejects unauthorized handlers with a generic response before their work starts.</summary>
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (_authorization is null)
        {
            await next();
            return;
        }

        var pagePath = (context.ActionDescriptor as PageActionDescriptor)?.ViewEnginePath;
        var permission = ActionFor(context.HttpContext.Request.Method, context.HandlerMethod?.Name,
            context.HandlerArguments, pagePath);
        var request = new KrackendAuthorizationRequest(context.HttpContext.User, _permissions.ForAction(permission));
        if (!await _authorization.CanAsync(request, context.HttpContext.RequestAborted))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        await next();
    }

    /// <summary>Maps editor handlers to the declared action catalog.</summary>
    public static string ActionFor(string method, string handler, IDictionary<string, object> arguments, string pagePath = null)
    {
        if (pagePath?.EndsWith("/Orchestrations/Create", StringComparison.OrdinalIgnoreCase) == true)
            return "create";
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return "view";
        handler ??= string.Empty;
        if (handler is "TransitionVersion" or "VersionAction")
        {
            var transition = arguments.TryGetValue("action", out var value) ? value?.ToString() : null;
            return transition switch
            {
                "RequestDeployment" or "RequestDeprecation" or "RequestArchive" => "review",
                "OpenReview" => "view",
                "Abandon" => "retire",
                _ => "edit"
            };
        }
        if (handler.Contains("Approve", StringComparison.OrdinalIgnoreCase)) return "approve";
        if (handler.Contains("Reject", StringComparison.OrdinalIgnoreCase)) return "reject";
        if (handler.Contains("Apply", StringComparison.OrdinalIgnoreCase) ||
            handler.Contains("Deploy", StringComparison.OrdinalIgnoreCase)) return "deploy";
        if (handler.Contains("Release", StringComparison.OrdinalIgnoreCase)) return "release";
        if (handler.Contains("Push", StringComparison.OrdinalIgnoreCase)) return "push";
        if (handler.Contains("Review", StringComparison.OrdinalIgnoreCase)) return "review";
        if (handler.Contains("Export", StringComparison.OrdinalIgnoreCase)) return "view";
        if (handler.Contains("Delete", StringComparison.OrdinalIgnoreCase) ||
            handler.Contains("Abandon", StringComparison.OrdinalIgnoreCase) ||
            handler.Contains("Abort", StringComparison.OrdinalIgnoreCase)) return "retire";
        if (handler.Contains("Disable", StringComparison.OrdinalIgnoreCase) ||
            handler.Contains("Deactivate", StringComparison.OrdinalIgnoreCase)) return "disable";
        if (handler.Contains("Enable", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var argument in arguments.Values)
            {
                var enabled = argument?.GetType().GetProperty("IsEnabled")?.GetValue(argument);
                if (enabled is false) return "disable";
            }
            return "edit";
        }
        if (handler == "CreateTask" && arguments.TryGetValue("taskId", out var taskId) &&
            !string.IsNullOrWhiteSpace(taskId?.ToString())) return "edit";
        if (handler.StartsWith("Create", StringComparison.OrdinalIgnoreCase) ||
            handler.StartsWith("Import", StringComparison.OrdinalIgnoreCase) ||
            handler.StartsWith("Paste", StringComparison.OrdinalIgnoreCase) ||
            handler.StartsWith("Add", StringComparison.OrdinalIgnoreCase)) return "create";
        return "edit";
    }
}
