using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Api.Authorization;

/// <summary>Hides nested design resources when their parent orchestration is not owned by the caller.</summary>
public sealed class ControlPlaneResourceOwnershipFilter
{
    /// <summary>Checks each resource identifier on a design route before the endpoint runs.</summary>
    public async ValueTask<object> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.Request.Path.Value?.Contains("/design/", StringComparison.OrdinalIgnoreCase) != true)
            return await next(context);
        string[] resourceKeys = ["orchestrationId", "versionId", "reviewId", "stageId", "triggerId", "taskId"];
        if (!http.Request.Path.Value.Contains("/design/orchestrations", StringComparison.OrdinalIgnoreCase) &&
            !resourceKeys.Any(http.Request.RouteValues.ContainsKey))
            return await next(context);
        var registered = http.RequestServices.GetService<IServiceProviderIsService>();
        if (registered?.IsService(typeof(ITeamMemberRepository)) != true ||
            !registered.IsService(typeof(IOrchestrationDefinitionRepository)))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        var ownership = http.RequestServices.GetService<KrackendOrchestrationOwnershipService>();
        if (ownership is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        foreach (var resource in resourceKeys)
        {
            if (!http.Request.RouteValues.TryGetValue(resource, out var value)) continue;
            string orchestrationId;
            try { orchestrationId = await ResolveOrchestrationIdAsync(http, resource, value?.ToString()); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            if (orchestrationId is null || !await ownership.OwnsAsync(http.User, orchestrationId, http.RequestAborted))
                return Results.NotFound();
        }

        return await next(context);
    }

    private static async Task<string> ResolveOrchestrationIdAsync(HttpContext http, string resource, string value)
    {
        if (!Ulid.TryParse(value, out var parsed)) return null;
        var id = new Id(parsed);
        var services = http.RequestServices;
        var token = http.RequestAborted;
        return resource switch
        {
            "orchestrationId" => value,
            "versionId" => (await services.GetRequiredService<IOrchestrationVersionRepository>()
                .GetById(id, token)).OrchestrationDefinitionId.ToString(),
            "reviewId" => await ResolveVersionAsync(http, (await services
                .GetRequiredService<IOrchestrationVersionReviewRepository>().GetById(id, token)).OrchestrationVersionId),
            "stageId" => await ResolveVersionAsync(http, (await services
                .GetRequiredService<IStageRepository>().GetById(id, token)).OrchestrationVersionId),
            "triggerId" => await ResolveVersionAsync(http, (await services
                .GetRequiredService<ITriggerBindingRepository>().GetById(id, token)).OrchestrationVersionId),
            "taskId" => await ResolveVersionAsync(http, (await services
                .GetRequiredService<IStageRepository>().GetById((await services.GetRequiredService<ITaskRepository>()
                    .GetById(id, token)).StageDefinitionId, token)).OrchestrationVersionId),
            _ => null
        };
    }

    private static async Task<string> ResolveVersionAsync(HttpContext http, Id versionId)
        => (await http.RequestServices.GetRequiredService<IOrchestrationVersionRepository>()
            .GetById(versionId, http.RequestAborted)).OrchestrationDefinitionId.ToString();
}
