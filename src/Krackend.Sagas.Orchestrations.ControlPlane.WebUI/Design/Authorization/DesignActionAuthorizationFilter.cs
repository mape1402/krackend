using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;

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

        var registrations = context.HttpContext.RequestServices.GetService<IServiceProviderIsService>();
        var requiresOwnership = new[] { "/Orchestrations/", "/OrchestrationVersions/", "/OrchestrationStages/", "/Reviews/" }
            .Any(segment => pagePath?.Contains(segment, StringComparison.OrdinalIgnoreCase) == true);
        if (requiresOwnership && (registrations?.IsService(typeof(KrackendOrchestrationOwnershipService)) != true ||
            !registrations.IsService(typeof(ITeamMemberRepository)) ||
            !registrations.IsService(typeof(IOrchestrationDefinitionRepository))))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status503ServiceUnavailable);
            return;
        }

        if (pagePath?.EndsWith("/OrchestrationVersions/Details", StringComparison.OrdinalIgnoreCase) == true ||
            pagePath?.EndsWith("/OrchestrationStages/Details", StringComparison.OrdinalIgnoreCase) == true ||
            pagePath?.EndsWith("/Reviews/Details", StringComparison.OrdinalIgnoreCase) == true)
        {
            var http = context.HttpContext;
            var registered = http.RequestServices.GetService<IServiceProviderIsService>();
            if (registered?.IsService(typeof(ITeamMemberRepository)) == true &&
                registered.IsService(typeof(IOrchestrationDefinitionRepository)))
            {
                var ownership = http.RequestServices.GetRequiredService<KrackendOrchestrationOwnershipService>();
                foreach (var (resource, id) in await ResourceIdsAsync(context))
                {
                    string orchestrationId;
                    try { orchestrationId = await ResolveOrchestrationIdAsync(http, resource, id); }
                    catch (KeyNotFoundException) { orchestrationId = null; }
                    if (orchestrationId is null || !await ownership.OwnsAsync(http.User, orchestrationId, http.RequestAborted))
                    {
                        context.Result = new NotFoundResult();
                        return;
                    }
                }
            }
        }

        await next();
    }

    private static async Task<IReadOnlyCollection<(string Resource, string Id)>> ResourceIdsAsync(PageHandlerExecutingContext context)
    {
        string[] keys = ["orchestrationId", "versionId", "reviewId", "stageId", "triggerId", "taskId"];
        var ids = new HashSet<(string Resource, string Id)>();
        var http = context.HttpContext;
        var form = http.Request.HasFormContentType ? await http.Request.ReadFormAsync(http.RequestAborted) : null;
        foreach (var key in keys)
        {
            Add(http.Request.Query[key].ToString());
            Add(form?[key].ToString());
            if (context.HandlerArguments.TryGetValue(key, out var argument)) Add(argument?.ToString());
            foreach (var value in context.HandlerArguments.Values)
            {
                var property = value?.GetType().GetProperty(key,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.IgnoreCase);
                if (property?.PropertyType == typeof(string)) Add(property.GetValue(value) as string);
            }
            void Add(string id)
            {
                if (!string.IsNullOrWhiteSpace(id)) ids.Add((key, id));
            }
        }
        return ids;
    }

    private static async Task<string> ResolveOrchestrationIdAsync(HttpContext http, string resource, string value)
    {
        if (!Ulid.TryParse(value, out var parsed)) return null;
        var id = new Id(parsed);
        var services = http.RequestServices;
        var token = http.RequestAborted;
        if (resource == "orchestrationId") return value;
        if (resource == "versionId") return await ResolveVersionAsync(http, id);
        if (resource == "reviewId")
        {
            var reviews = services.GetService<IOrchestrationVersionReviewRepository>();
            return reviews is null ? null : await ResolveVersionAsync(http, (await reviews.GetById(id, token)).OrchestrationVersionId);
        }
        if (resource == "triggerId")
        {
            var triggers = services.GetService<ITriggerBindingRepository>();
            return triggers is null ? null : await ResolveVersionAsync(http, (await triggers.GetById(id, token)).OrchestrationVersionId);
        }
        var stages = services.GetService<IStageRepository>();
        if (resource == "stageId")
            return stages is null ? null : await ResolveVersionAsync(http, (await stages.GetById(id, token)).OrchestrationVersionId);
        if (resource == "taskId")
        {
            var tasks = services.GetService<ITaskRepository>();
            return tasks is null || stages is null ? null : await ResolveVersionAsync(http,
                (await stages.GetById((await tasks.GetById(id, token)).StageDefinitionId, token)).OrchestrationVersionId);
        }
        return null;
    }

    private static async Task<string> ResolveVersionAsync(HttpContext http, Id versionId)
    {
        var versions = http.RequestServices.GetService<IOrchestrationVersionRepository>();
        return versions is null ? null : (await versions.GetById(versionId, http.RequestAborted)).OrchestrationDefinitionId.ToString();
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
