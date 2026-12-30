namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;

using System.Net.Http.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Coordination;
using Microsoft.Extensions.Options;

/// <summary>Selects a runtime node for a pinned child. The first choice is persisted with the parent dispatch.</summary>
public interface ILinkedOrchestrationRouteSelector
{
    /// <summary>Returns a configured node key. No address is accepted from business payloads.</summary>
    string SelectNode(OrchestrationCallArtifact call);
}

/// <summary>Receives authenticated runtime commands against the shared orchestration state store.</summary>
public interface ILinkedOrchestrationReceiver
{
    /// <summary>Validates current ownership before executing on the addressed node.</summary>
    Task<ChildOperationReceipt> ReceiveAsync(RemoteCommand command, CancellationToken cancellationToken = default);
}

internal sealed class RoutedLinkedOrchestrationEndpoint(LocalLinkedOrchestrationEndpoint local,
    IHttpClientFactory clients, IOrchestrationInstanceCoordinator coordinator, IOptions<LinkedOrchestrationOptions> options)
    : ILinkedOrchestrationEndpoint
{
    public async Task<ChildOperationReceipt> ExecuteAsync(LinkedOrchestrationCommand settings, RemoteCommand command,
        CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        if (string.IsNullOrEmpty(settings.TargetNode) || settings.TargetNode == configuration.NodeKey)
            return await local.ExecuteAsync(settings, command, cancellationToken);
        if (!settings.Call.AllowCrossNode || !configuration.Nodes.TryGetValue(settings.TargetNode, out var address) ||
            !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new RemoteCommandConfigurationException("The child node is restricted or has no configured command endpoint.");
        if (coordinator is IOrchestrationPostLeaseWork work && work.IsWithinMutation(settings.ParentInstance))
        {
            if (settings.Compensate)
                return new(settings.StartKey, false, false);
            await work.ExecuteIsolatedAfterLeaseReleaseAsync(settings.ParentInstance,
                async (_, token) => { await SendAsync(uri, command, token); }, cancellationToken);
            return new(settings.StartKey, false, false);
        }
        return await SendAsync(uri, command, cancellationToken);
    }

    private async Task<ChildOperationReceipt> SendAsync(Uri uri, RemoteCommand command, CancellationToken cancellationToken)
    {
        using var response = await clients.CreateClient(LinkedOrchestrationOptions.ClientName)
            .PostAsJsonAsync(uri, command, cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new RemoteCommandConfigurationException("The child runtime denied this command.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ChildOperationReceipt>(cancellationToken)
            ?? throw new InvalidOperationException("The child runtime returned no receipt.");
    }
}
