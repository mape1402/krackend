using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Runtime.Api;

/// <summary>Enforces host-selected Krackend action permissions before Runtime endpoint services run.</summary>
public sealed class RuntimeActionAuthorizationFilter
{
    private readonly KrackendPermissionCatalog _permissions = new();

    /// <summary>Checks the endpoint action and returns a generic denial without resource details.</summary>
    public async ValueTask<object> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value ?? "";
        if (route.EndsWith("/health", StringComparison.OrdinalIgnoreCase) ||
            route.EndsWith("/health/ready", StringComparison.OrdinalIgnoreCase) ||
            route.EndsWith("/health/live", StringComparison.OrdinalIgnoreCase))
            return await next(context);

        var action = ActionFor(route, http.Request.Method, context.Arguments);
        var service = http.RequestServices.GetRequiredService<KrackendAuthorizationService>();
        var request = new KrackendAuthorizationRequest(http.User, _permissions.ForAction(action));
        return await service.CanAsync(request, http.RequestAborted)
            ? await next(context)
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>Maps Runtime REST operations to the shared action catalog.</summary>
    public static string ActionFor(string route, string method, IList<object> arguments)
    {
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return "view";
        var path = route.TrimEnd('/');
        if (path.EndsWith("/abort", StringComparison.OrdinalIgnoreCase)) return "retire";
        if (path.EndsWith("/standup", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/apply", StringComparison.OrdinalIgnoreCase)) return "deploy";
        if (path.EndsWith("/validate", StringComparison.OrdinalIgnoreCase)) return "view";
        if (path.EndsWith("/status", StringComparison.OrdinalIgnoreCase))
            return arguments.OfType<RuntimeDesignNodeStatusRequest>()
                .Any(request => request.Status == RuntimeDesignNodeStatus.Suspend) ? "disable" : "edit";
        if (path.EndsWith("/enabled", StringComparison.OrdinalIgnoreCase))
            return arguments.OfType<RuntimeDesignNodeEnabledRequest>()
                .Any(request => !request.IsEnabled) ? "disable" : "edit";
        if (path.EndsWith("/replay", StringComparison.OrdinalIgnoreCase)) return "edit";
        if (HttpMethods.IsPost(method) && path.EndsWith("/design-nodes", StringComparison.OrdinalIgnoreCase))
            return "create";
        return "edit";
    }
}
