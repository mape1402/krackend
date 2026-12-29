using Krackend.Sagas.Orchestrations.Runtime.Api;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

public sealed class RuntimeActionAuthorizationFilterTests
{
    [Theory]
    [InlineData("GET", "/runtime/instances/snapshot", "view")]
    [InlineData("POST", "/runtime/instances/{instanceId}/replay", "edit")]
    [InlineData("POST", "/runtime/instances/{instanceId}/abort", "retire")]
    [InlineData("POST", "/runtime/artifacts/{artifactId}/standup", "deploy")]
    [InlineData("POST", "/runtime/control-planes/{sourceKey}/artifacts/{releaseTargetId}/apply", "deploy")]
    [InlineData("POST", "/runtime/design-nodes", "create")]
    [InlineData("PUT", "/runtime/design-nodes/{designNodeId}", "edit")]
    public void MapsRuntimeEndpointActions(string method, string route, string expected)
        => Assert.Equal(expected, RuntimeActionAuthorizationFilter.ActionFor(route, method, []));

    [Fact]
    public void SuspendingOrDisablingANodeRequiresDisablePermission()
    {
        Assert.Equal("disable", RuntimeActionAuthorizationFilter.ActionFor(
            "/runtime/design-nodes/{designNodeId}/status", "POST",
            [new RuntimeDesignNodeStatusRequest(RuntimeDesignNodeStatus.Suspend)]));
        Assert.Equal("disable", RuntimeActionAuthorizationFilter.ActionFor(
            "/runtime/design-nodes/{designNodeId}/enabled", "POST",
            [new RuntimeDesignNodeEnabledRequest(false)]));
    }
}
