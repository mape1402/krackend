using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Microsoft.Extensions.DependencyInjection;
using Zoorce.Web.UI.Diagrams;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class ControlPlaneReviewRoadmapBuilderTests
{
    [Fact]
    public void DesignWebUiRegistersTheReviewRoadmapBuilder()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOrchestratorDesignWebUI();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<ReviewRoadmapBuilder>());
    }

    [Fact]
    public void BuildShowsTriggersStagesSequentialAndParallelTasksWithoutMutationCapabilities()
    {
        var stages = new[]
        {
            new StageDefinitionModel { Id = "stage-1", Key = "prepare", Name = "Prepare", Order = 1, IsEnabled = true },
            new StageDefinitionModel { Id = "stage-2", Key = "finish", Name = "Finish", Order = 2, IsEnabled = false }
        };
        var tasks = new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>(StringComparer.Ordinal)
        {
            ["stage-1"] =
            [
                new() { Id = "task-1", Key = "validate", Name = "Validate", Order = 1, IsEnabled = true, Kind = TaskKind.Plugin },
                new() { Id = "task-2", Key = "reserve", Name = "Reserve", Order = 2, IsEnabled = true, Kind = TaskKind.Messaging, ParallelGroupId = "group-1" },
                new() { Id = "task-3", Key = "charge", Name = "Charge", Order = 3, IsEnabled = false, Kind = TaskKind.Messaging, ParallelGroupId = "group-1" }
            ],
            ["stage-2"] = []
        };
        var triggers = new[]
        {
            new TriggerBindingModel { Id = "trigger-1", Key = "orders.created", TriggerType = TriggerType.Event, IsEnabled = true },
            new TriggerBindingModel { Id = "trigger-2", Key = "manual", TriggerType = TriggerType.Event, IsEnabled = false }
        };

        var roadmap = new ReviewRoadmapBuilder().Build("1.4.0", "Orders", triggers, stages, tasks);
        var normalized = new ZoorceDiagramOptions
        {
            Id = "review-test",
            Profile = ZoorceDiagramProfile.Flowchart,
            Mode = ZoorceDiagramMode.Viewer,
            Layout = ZoorceDiagramLayout.Manual,
            Document = roadmap.Document
        }.Normalize();

        Assert.Equal(2, roadmap.TriggerCount);
        Assert.Equal(2, roadmap.StageCount);
        Assert.Equal(3, roadmap.TaskCount);
        Assert.Equal(1, roadmap.ParallelGroupCount);
        Assert.Contains(normalized.Document.NodeList, node => node.Id == "stage-stage-2" && node.Data!["Enabled"] == "No");
        Assert.Contains(normalized.Document.NodeList, node => node.Id == "task-task-3" && node.Data!["Enabled"] == "No");
        Assert.Contains(normalized.Document.NodeList, node => node.Id == "parallel-split-group-1");
        Assert.Contains(normalized.Document.NodeList, node => node.Id == "parallel-join-group-1");
        Assert.Contains(normalized.Document.EdgeList, edge => edge.FromNodeId == "task-task-1" && edge.ToNodeId == "parallel-split-group-1");
    }

    [Fact]
    public void BuildRejectsRoadmapsThatExceedTheViewerLimit()
    {
        var triggers = Enumerable.Range(1, 1001)
            .Select(index => new TriggerBindingModel { Id = index.ToString(), Key = $"trigger-{index}", IsEnabled = true })
            .ToArray();

        var exception = Assert.Throws<InvalidOperationException>(() => new ReviewRoadmapBuilder().Build(
            string.Empty, string.Empty, triggers, [], new Dictionary<string, IReadOnlyCollection<TaskDefinitionModel>>()));

        Assert.Contains("1001 roadmap nodes", exception.Message, StringComparison.Ordinal);
    }
}
