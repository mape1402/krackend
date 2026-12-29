using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Api.Authorization;

/// <summary>Enforces declared action permissions before Control Plane endpoint services run.</summary>
public sealed class ControlPlaneActionAuthorizationFilter
{
    private readonly KrackendPermissionCatalog _catalog = new();

    /// <summary>Checks the action using the host-selected authorization adapter.</summary>
    public async ValueTask<object> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value ?? "";
        if (route.EndsWith("/health", StringComparison.OrdinalIgnoreCase))
            return await next(context);

        var action = Action(route, http.Request.Method, context.Arguments);
        var memberChange = route.Contains("/security/teams/", StringComparison.OrdinalIgnoreCase) &&
            route.Contains("/members", StringComparison.OrdinalIgnoreCase) &&
            !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method);
        var permission = memberChange ? KrackendPermissionCatalog.OwnershipBypassKey : _catalog.ForAction(action);
        var request = new KrackendAuthorizationRequest(http.User, permission);
        var service = http.RequestServices.GetRequiredService<KrackendAuthorizationService>();
        return await service.CanAsync(request, http.RequestAborted)
            ? await next(context)
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static string Action(string route, string method, IList<object> arguments)
    {
        var path = route.TrimEnd('/');
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return "view";
        if (path.EndsWith("/owner-team", StringComparison.OrdinalIgnoreCase)) return "edit";
        if (path.EndsWith("/approve", StringComparison.OrdinalIgnoreCase)) return "approve";
        if (path.EndsWith("/reject", StringComparison.OrdinalIgnoreCase)) return "reject";
        if (path.EndsWith("/reviews", StringComparison.OrdinalIgnoreCase)) return "review";
        if (path.EndsWith("/apply", StringComparison.OrdinalIgnoreCase)) return "deploy";
        if (path.EndsWith("/releases", StringComparison.OrdinalIgnoreCase)) return "release";
        if (path.EndsWith("/push", StringComparison.OrdinalIgnoreCase)) return "push";
        if (path.EndsWith("/status", StringComparison.OrdinalIgnoreCase))
        {
            var active = arguments.Select(argument => argument?.GetType().GetProperty("IsActive")?.GetValue(argument))
                .OfType<bool>().Select(value => (bool?)value).FirstOrDefault();
            var status = arguments.Select(argument => argument?.GetType().GetProperty("Status")?.GetValue(argument)?.ToString())
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            return active == false || status is "Suspend" or "Disabled" ? "disable" : "edit";
        }
        if (path.EndsWith("/disable", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/deactivate", StringComparison.OrdinalIgnoreCase)) return "disable";
        if (path.EndsWith("/activate", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/enable", StringComparison.OrdinalIgnoreCase)) return "edit";
        if (path.EndsWith("/abort", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/abandon", StringComparison.OrdinalIgnoreCase)) return "retire";
        return method switch
        {
            "POST" => "create",
            "PUT" or "PATCH" => "edit",
            "DELETE" => "retire",
            _ => "edit"
        };
    }
}
