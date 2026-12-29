using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Microsoft.Extensions.Logging;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Gossip;
using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Runtime.Diagnostics;
using Krackend.Sagas.Orchestrations.Runtime.Health;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.Runtime.Api;

/// <summary>
/// Maps optional REST API endpoints for runtime diagnostics and operations.
/// </summary>
public static class EndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the Runtime REST API using the default route prefix.
    /// </summary>
    public static IEndpointRouteBuilder MapKrackendOrchestrationsRuntimeApi(this IEndpointRouteBuilder endpoints)
        => MapKrackendOrchestrationsRuntimeApi(endpoints, null);

    /// <summary>
    /// Maps the Runtime REST API.
    /// </summary>
    public static IEndpointRouteBuilder MapKrackendOrchestrationsRuntimeApi(
        this IEndpointRouteBuilder endpoints,
        Action<RuntimeRestApiOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var options = new RuntimeRestApiOptions();
        configure?.Invoke(options);

        var group = endpoints
            .MapGroup(NormalizePrefix(options.RoutePrefix))
            .WithTags("Krackend Runtime API");

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()
            ?.IsService(typeof(KrackendAuthorizationService)) == true)
        {
            var authorizationFilter = new RuntimeActionAuthorizationFilter();
            group.AddEndpointFilter(authorizationFilter.InvokeAsync);
        }

        if (!string.IsNullOrWhiteSpace(options.AuthorizationPolicy))
        {
            group.RequireAuthorization(options.AuthorizationPolicy);
        }

        group.MapGet("/health", ([FromServices] IRuntimeHealthSnapshotProvider health) =>
            HealthResult(health.Current));
        group.MapGet("/health/ready", ([FromServices] IRuntimeHealthSnapshotProvider health) =>
            HealthResult(health.Current));
        group.MapGet("/health/live", () => Results.Ok(new { status = "Alive" }));
        var healthDetails = group.MapGet("/health/details", ([FromServices] IRuntimeHealthSnapshotProvider health) =>
            Results.Ok(health.Current));
        if (string.IsNullOrWhiteSpace(options.Authorization.DiagnosticsReadPolicy))
            healthDetails.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireAssertion(_ => false));
        else
            healthDetails.RequireAuthorization(options.Authorization.DiagnosticsReadPolicy)
                .RequireAuthorization(policy => policy.RequireAuthenticatedUser());
        MapDiagnostics(group, options);
        MapArtifacts(group, options);
        MapIngresses(group, options);
        MapDesignNodes(group, options);
        MapManualPull(group, options);
        MapLinkedCommands(group, options);

        return endpoints;
    }

    /// <summary>Reason supplied for an authenticated operator override.</summary>
    public sealed record ChildCompensationRequest(string Reason);

    private static void MapLinkedCommands(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var force = group.MapPost("/instances/{instanceId}/force-child-compensation", async (string instanceId,
            [FromBody] ChildCompensationRequest request, System.Security.Claims.ClaimsPrincipal user,
            [FromServices] Krackend.Sagas.Orchestrations.Runtime.Operations.IChildCompensationOperations operations,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseId(instanceId, out var id)) return Results.BadRequest(new { error = "Invalid child instance." }) as IResult;
            var actor = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? user.Identity?.Name;
            try
            {
                return await operations.ForceAsync(id, actor, request.Reason, cancellationToken)
                    ? Results.Accepted() : Results.Conflict();
            }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = "The child compensation request is invalid." });
            }
        });
        if (string.IsNullOrWhiteSpace(options.Authorization.ForceChildCompensationPolicy))
            force.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireAssertion(_ => false));
        else
            force.RequireAuthorization(options.Authorization.ForceChildCompensationPolicy)
                .RequireAuthorization(policy => policy.RequireAuthenticatedUser());
        var endpoint = group.MapPost("/linked-commands", async ([FromBody] RemoteCommand command,
            [FromServices] ILinkedOrchestrationReceiver receiver, [FromServices] ILogger<ILinkedOrchestrationReceiver> logger, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await receiver.ReceiveAsync(command, cancellationToken)) as IResult; }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (Krackend.Sagas.Orchestrations.Runtime.Operations.RuntimeAdmissionRejectedException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or System.Text.Json.JsonException)
            {
                return Results.BadRequest(new { error = "Invalid linked command." });
            }
            catch (InvalidOperationException error)
            {
                logger.LogWarning(error, "Rejected a linked runtime command that is no longer actionable.");
                return Results.BadRequest(new { error = "Linked command is no longer actionable." });
            }
        });
        if (string.IsNullOrWhiteSpace(options.Authorization.LinkedCallsPolicy))
            endpoint.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireAssertion(_ => false));
        else
            endpoint.RequireAuthorization(options.Authorization.LinkedCallsPolicy)
                .RequireAuthorization(policy => policy.RequireAuthenticatedUser());
    }

    private static IResult HealthResult(RuntimeHealthSnapshot snapshot)
    {
        var available = snapshot.Status is not RuntimeHealthStatus.Unhealthy and not RuntimeHealthStatus.Closed;
        return Results.Json(new RuntimeHealthSummary(snapshot.ObservedOnUtc, snapshot.Status), statusCode: available
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable);
    }

    private static void MapDiagnostics(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var instancesGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.InstancesReadPolicy);

        instancesGroup.MapGet("/instances/snapshot", async (
            [FromServices] IRuntimeDiagnosticsReader diagnostics,
            CancellationToken cancellationToken)
            => Results.Ok(await diagnostics.GetSnapshot(cancellationToken)));

        instancesGroup.MapGet("/instances/summary", async (
            [FromServices] IRuntimeDiagnosticsReader diagnostics,
            CancellationToken cancellationToken)
            => Results.Ok(await diagnostics.GetSummary(cancellationToken)));

        instancesGroup.MapGet("/instances/{instanceId}", async (
            string instanceId,
            [FromServices] IRuntimeDiagnosticsReader diagnostics,
            CancellationToken cancellationToken)
            => string.IsNullOrWhiteSpace(instanceId)
                ? ApiEndpointResults.BadRequest("Instance id is required.")
                : Results.Ok(await diagnostics.GetDetail(instanceId, cancellationToken)));

        var manageGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ManagePolicy);

        manageGroup.MapPost("/instances/{instanceId}/replay", async (
            string instanceId,
            [FromBody] RuntimeInstanceRecoveryRequest request,
            [FromServices] IOrchestrationRecoveryService recovery,
            CancellationToken cancellationToken)
            =>
            {
                var result = await recovery.ReplayAsync(instanceId, request?.Payload, cancellationToken);
                return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
            });

        manageGroup.MapPost("/instances/{instanceId}/tasks/{taskExecutionId}/replay", async (
            string instanceId,
            string taskExecutionId,
            [FromBody] RuntimeInstanceRecoveryRequest request,
            [FromServices] IOrchestrationRecoveryService recovery,
            CancellationToken cancellationToken)
            =>
            {
                var result = await recovery.ReplayTaskAsync(
                    instanceId,
                    taskExecutionId,
                    request?.Payload,
                    request?.Reason,
                    cancellationToken);
                return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
            });

        manageGroup.MapPost("/instances/{instanceId}/tasks/{taskExecutionId}/dispatches/{dispatchId}/replay", async (
            string instanceId,
            string taskExecutionId,
            string dispatchId,
            [FromBody] RuntimeInstanceRecoveryRequest request,
            [FromServices] IOrchestrationRecoveryService recovery,
            CancellationToken cancellationToken)
            =>
            {
                var result = await recovery.ReplayDispatchAsync(
                    instanceId,
                    taskExecutionId,
                    dispatchId,
                    request?.Reason,
                    cancellationToken);
                return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
            });

        manageGroup.MapPost("/instances/{instanceId}/abort", async (
            string instanceId,
            [FromBody] RuntimeInstanceRecoveryRequest request,
            [FromServices] IOrchestrationRecoveryService recovery,
            CancellationToken cancellationToken)
            =>
            {
                var result = await recovery.AbortAsync(instanceId, request?.Reason, cancellationToken);
                return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
            });
    }

    private static void MapArtifacts(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var readGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ReadPolicy);
        var applyGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ArtifactApplyPolicy);

        readGroup.MapGet("/artifacts", async (
            string search,
            [FromServices] IRuntimeArtifactRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                var artifacts = await repository.GetAll(cancellationToken);
                var rows = artifacts
                    .Where(x => MatchesArtifact(x, search))
                    .OrderByDescending(x => x.DeployedOnUtc)
                    .Select(RuntimeApiModelMapper.ToApiModel)
                    .ToArray();

                return Results.Ok(rows);
            });

        readGroup.MapGet("/artifacts/{artifactId}", async (
            string artifactId,
            [FromServices] IRuntimeArtifactRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(artifactId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Artifact id is invalid.");
                }

                return Results.Ok(await repository.GetById(id, cancellationToken));
            });

        readGroup.MapGet("/artifacts/history", async (
            [FromServices] IRuntimeArtifactDeploymentHistoryRepository repository,
            CancellationToken cancellationToken)
            => Results.Ok(await repository.GetAll(cancellationToken)));

        applyGroup.MapPost("/artifacts/{artifactId}/standup", async (
            string artifactId,
            [FromServices] IRuntimeArtifactRepository repository,
            [FromServices] IRuntimeArtifactReadyNotifier notifier,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(artifactId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Artifact id is invalid.");
                }

                var artifact = await repository.GetById(id, cancellationToken);
                if (artifact.Status != RuntimeOrchestrationArtifactStatus.Ready || !artifact.IsActive)
                {
                    return ApiEndpointResults.BadRequest("Only active ready artifacts can request ingress standup.");
                }

                await notifier.NotifyReadyAsync(RuntimeArtifactReadyGossipMessage.FromArtifact(artifact), cancellationToken);
                return Results.Accepted(value: new
                {
                    artifactId,
                    artifact.OrchestrationDefinitionKey,
                    version = artifact.Version.ToString(),
                    artifact.IngressGeneration
                });
            });
    }

    private static void MapIngresses(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var readGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ReadPolicy);

        readGroup.MapGet("/ingresses", async (
            string artifactId,
            int? skip,
            int? take,
            [FromServices] IRuntimeIngressConfigurationRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                IReadOnlyCollection<RuntimeIngressConfiguration> configurations;
                if (!string.IsNullOrWhiteSpace(artifactId))
                {
                    if (!TryParseId(artifactId, out var id))
                    {
                        return ApiEndpointResults.BadRequest("Artifact id is invalid.");
                    }

                    configurations = await repository.GetActiveByArtifactIdAsync(id, cancellationToken);
                }
                else
                {
                    configurations = await repository.ReadActiveAsync(
                        Math.Max(0, skip ?? 0),
                        NormalizePageSize(options, take ?? 0),
                        cancellationToken);
                }

                return Results.Ok(configurations.Select(RuntimeApiModelMapper.ToApiModel).ToArray());
            });
    }

    private static void MapDesignNodes(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var readGroup = RequireConnectionPolicy(RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ReadPolicy),
            options.Authorization.ConnectionManagementPolicy);
        var manageGroup = RequireConnectionPolicy(RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ManagePolicy),
            options.Authorization.ConnectionManagementPolicy);

        readGroup.MapGet("/design-nodes", async (
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            => Results.Ok((await repository.GetAllAsync(cancellationToken))
                .Select(RuntimeApiModelMapper.ToApiModel)
                .ToArray()));

        readGroup.MapGet("/design-nodes/{designNodeId}", async (
            string designNodeId,
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(designNodeId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Design node id is invalid.");
                }

                return Results.Ok(RuntimeApiModelMapper.ToApiModel(await repository.GetByIdAsync(id, cancellationToken)));
            });

        manageGroup.MapPost("/design-nodes", async (
            UpsertRuntimeDesignNodeRequest request,
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                var node = ToDesignNode(request);
                await repository.UpsertAsync(node, cancellationToken);
                return Results.Created(string.Empty, new { id = node.Id.ToString() });
            });

        manageGroup.MapPut("/design-nodes/{designNodeId}", async (
            string designNodeId,
            UpsertRuntimeDesignNodeRequest request,
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(designNodeId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Design node id is invalid.");
                }

                var node = ToDesignNode(request with { DesignNodeId = designNodeId });
                node.Id = id;
                await repository.UpsertAsync(node, cancellationToken);
                return Results.Ok(new { id = node.Id.ToString() });
            });

        manageGroup.MapPost("/design-nodes/{designNodeId}/status", async (
            string designNodeId,
            RuntimeDesignNodeStatusRequest request,
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(designNodeId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Design node id is invalid.");
                }

                await repository.SetStatusAsync(id, request.Status, cancellationToken);
                return Results.NoContent();
            });

        manageGroup.MapPost("/design-nodes/{designNodeId}/enabled", async (
            string designNodeId,
            RuntimeDesignNodeEnabledRequest request,
            [FromServices] IRuntimeDesignNodeRepository repository,
            CancellationToken cancellationToken)
            =>
            {
                if (!TryParseId(designNodeId, out var id))
                {
                    return ApiEndpointResults.BadRequest("Design node id is invalid.");
                }

                await repository.SetEnabledAsync(id, request.IsEnabled, cancellationToken);
                return Results.NoContent();
            });

        manageGroup.MapPost("/design-nodes/{designNodeId}/credentials/generate", async (
            string designNodeId,
            CredentialIssuerRequest request,
            [FromServices] IRuntimeDesignNodeConnectionService service,
            CancellationToken cancellationToken)
            => Results.Ok(await service.GenerateCredentialPackageAsync(designNodeId, request.IssuerBaseUrl, cancellationToken)));

        manageGroup.MapPost("/design-nodes/credentials/import", async (
            ImportRuntimeDesignNodeCredentialPackageInput input,
            [FromServices] IRuntimeDesignNodeConnectionService service,
            CancellationToken cancellationToken)
            =>
            {
                await service.ImportCredentialPackageAsync(input, cancellationToken);
                return Results.NoContent();
            });

        manageGroup.MapPost("/design-nodes/{designNodeId}/validate", async (
            string designNodeId,
            [FromServices] IRuntimeDesignNodeConnectionService service,
            CancellationToken cancellationToken)
            => Results.Ok(await service.ValidateConnectionAsync(designNodeId, cancellationToken)));
    }

    private static void MapManualPull(RouteGroupBuilder group, RuntimeRestApiOptions options)
    {
        var readGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ReadPolicy);
        var applyGroup = RequirePolicy(group.MapGroup(string.Empty), options.Authorization.ArtifactApplyPolicy);

        readGroup.MapGet("/control-planes", ([FromServices] IControlPlaneArtifactPullService service)
            => Results.Ok(service.GetSources().Select(source => new { source.Key, source.Name, source.IsEnabled }).ToArray()));

        readGroup.MapGet("/control-planes/{sourceKey}/artifacts/pending", async (
            string sourceKey,
            [FromServices] IControlPlaneArtifactPullService service,
            CancellationToken cancellationToken)
            =>
            {
                try { return Results.Ok(await service.GetPendingAsync(sourceKey, cancellationToken)); }
                catch (Exception exception) when (exception is not OperationCanceledException)
                { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
            });

        applyGroup.MapPost("/control-planes/{sourceKey}/artifacts/{releaseTargetId}/apply", async (
            string sourceKey,
            string releaseTargetId,
            [FromServices] IControlPlaneArtifactPullService service,
            CancellationToken cancellationToken)
            =>
            {
                try { return Results.Ok((await service.ApplyAsync(sourceKey, releaseTargetId, cancellationToken)).ToPublicResult()); }
                catch (ArtifactPullAcknowledgementException exception)
                {
                    var result = exception.Deployment.ToPublicResult(acknowledgementPending: true);
                    return Results.Ok(new { result.Accepted, result.Status, result.Message, result.RuntimeArtifactId, acknowledgementPending = true });
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
            });
    }

    private static RuntimeDesignNode ToDesignNode(UpsertRuntimeDesignNodeRequest request)
    {
        TryParseId(request.DesignNodeId, out var id);

        var now = DateTime.UtcNow;
        return new RuntimeDesignNode
        {
            Id = id == default ? Id.New() : id,
            Key = request.Key?.Trim() ?? string.Empty,
            Name = request.Name?.Trim() ?? string.Empty,
            EndpointBaseUri = request.EndpointBaseUri?.Trim().TrimEnd('/') ?? string.Empty,
            RemoteRuntimeNodeId = request.RemoteRuntimeNodeId?.Trim() ?? string.Empty,
            DistributionMode = request.DistributionMode,
            AccessTokenTtlSeconds = request.AccessTokenTtlSeconds <= 0 ? 86_400 : request.AccessTokenTtlSeconds,
            TokenRefreshSkewSeconds = request.TokenRefreshSkewSeconds <= 0 ? 300 : request.TokenRefreshSkewSeconds,
            TokenValidationCacheTtlSeconds = request.TokenValidationCacheTtlSeconds <= 0 ? 300 : request.TokenValidationCacheTtlSeconds,
            Description = request.Description?.Trim() ?? string.Empty,
            CreatedOnUtc = now,
            UpdatedOnUtc = now
        };
    }

    private static bool MatchesArtifact(RuntimeOrchestrationArtifact artifact, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        return Contains(artifact.Id.ToString(), search) ||
            Contains(artifact.OrchestrationDefinitionKey, search) ||
            Contains(artifact.Version.ToString(), search) ||
            Contains(artifact.ArtifactChecksum.Value, search);
    }

    private static RouteGroupBuilder RequireConnectionPolicy(RouteGroupBuilder group, string policy)
    {
        if (string.IsNullOrWhiteSpace(policy))
            return group.RequireAuthorization(builder => builder.RequireAuthenticatedUser().RequireAssertion(_ => false));
        return group.RequireAuthorization(policy).RequireAuthorization(builder => builder.RequireAuthenticatedUser());
    }

    private static bool Contains(string value, string search)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool TryParseId(string value, out Id id)
    {
        if (Ulid.TryParse(value, out var ulid))
        {
            id = new Id(ulid);
            return true;
        }

        id = default;
        return false;
    }

    private static int NormalizePageSize(RuntimeRestApiOptions options, int take)
    {
        var requested = take <= 0 ? options.DefaultPageSize : take;
        return Math.Clamp(requested, 1, options.MaxPageSize);
    }

    private static RouteGroupBuilder RequirePolicy(RouteGroupBuilder group, string policy)
    {
        if (!string.IsNullOrWhiteSpace(policy))
        {
            group.RequireAuthorization(policy);
        }

        return group;
    }

    private static string NormalizePrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return "/api/v1/runtime";
        }

        return "/" + prefix.Trim('/');
    }
}


