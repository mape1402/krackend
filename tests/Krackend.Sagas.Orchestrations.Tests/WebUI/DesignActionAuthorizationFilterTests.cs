using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class DesignActionAuthorizationFilterTests
{
    [Theory]
    [InlineData("GET", "RoadmapElement", "view")]
    [InlineData("POST", "CreateParallelGroup", "create")]
    [InlineData("POST", "DeleteTask", "retire")]
    [InlineData("POST", "SaveStage", "edit")]
    [InlineData("POST", "ExportVersion", "view")]
    public void MapsEditorHandlersToDeclaredActions(string method, string handler, string expected)
        => Assert.Equal(expected, DesignActionAuthorizationFilter.ActionFor(method, handler,
            new Dictionary<string, object>()));

    [Theory]
    [InlineData("RequestDeployment", "review")]
    [InlineData("OpenReview", "view")]
    [InlineData("Abandon", "retire")]
    public void MapsVersionTransitionsWithoutGrantingEditPermission(string transition, string expected)
        => Assert.Equal(expected, DesignActionAuthorizationFilter.ActionFor("POST", "TransitionVersion",
            new Dictionary<string, object> { ["action"] = transition }));

    [Fact]
    public void DisablingRequiresDisablePermission()
        => Assert.Equal("disable", DesignActionAuthorizationFilter.ActionFor("POST", "SetTaskEnabled",
            new Dictionary<string, object> { ["request"] = new { IsEnabled = false } }));

    [Fact]
    public void EditingAnExistingTaskRequiresEditPermission()
        => Assert.Equal("edit", DesignActionAuthorizationFilter.ActionFor("POST", "CreateTask",
            new Dictionary<string, object> { ["taskId"] = "task-1" }));

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public void OrchestrationCreatePageRequiresCreatePermission(string method)
        => Assert.Equal("create", DesignActionAuthorizationFilter.ActionFor(method, string.Empty,
            new Dictionary<string, object>(), "/Orchestrations/Create"));
}
