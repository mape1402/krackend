using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Krackend.Sagas.Orchestrations.Runtime.KnOwl;

/// <summary>Optional runtime feedback integration for hosts using the KnOwl map.</summary>
public static class KnOwlRuntimeLineageExtensions
{
    /// <summary>Registers a reader using the host's runtime repositories and configured KnOwl client.</summary>
    public static IServiceCollection AddKrackendKnOwlRuntimeLineage(this IServiceCollection services)
        => services.AddScoped<KnOwlRuntimeLineageFeedback>();

    /// <summary>Maps a read-only report under the host's runtime read authorization policy.</summary>
    public static IEndpointConventionBuilder MapKrackendKnOwlRuntimeLineage(this IEndpointRouteBuilder endpoints, string readPolicy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(readPolicy);
        return endpoints.MapGet("/api/v1/runtime/instances/{instanceId}/backend-map", async (string instanceId,
            string parentOwnerTeam, string childOwnerTeam, KnOwlRuntimeLineageFeedback feedback, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await feedback.CompareChildAsync(new Id(Ulid.Parse(instanceId)), parentOwnerTeam, childOwnerTeam, cancellationToken)); }
            catch (ArgumentException) { return Results.BadRequest(); }
            catch (FormatException) { return Results.BadRequest(); }
            catch (InvalidOperationException) { return Results.Conflict(); }
            catch (HttpRequestException) { return Results.StatusCode(502); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Results.StatusCode(504); }
        }).RequireAuthorization(readPolicy);
    }
}
