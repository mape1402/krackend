using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.Extensions.DependencyInjection;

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
                new()
                {
                    Id = "task-1", Key = "validate", Name = "Validate", Order = 1, IsEnabled = true,
                    Kind = TaskKind.Messaging, DispatchType = TaskDispatchType.FireAndWaitCallback,
                    OnErrorPolicy = OnErrorPolicy.StopAndCompensate,
                    Configuration = new MessagingTaskConfiguration
                    {
                        Topic = "commands.orders.validate",
                        Version = new SemanticVersion(2, 1, 0)
                    },
                    RetryPolicy = new RetryPolicy
                    {
                        MaxRetries = 3,
                        StrategyType = RetryStrategyType.Fixed,
                        Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(2) },
                        RetryableErrorCodes = ["TEMPORARY"]
                    },
                    TimeoutPolicy = new TimeoutPolicy
                    {
                        Timeout = Duration.FromSeconds(15),
                        TimeoutBehavior = TimeoutBehavior.Reconcile
                    },
                    CompensationDefinition = new CompensationDefinition
                    {
                        CompensationTaskKind = TaskKind.Messaging
                    }
                },
                new() { Id = "task-2", Key = "reserve", Name = "Reserve", Order = 2, IsEnabled = true, Kind = TaskKind.Messaging, ParallelGroupId = "group-1" },
                new() { Id = "task-3", Key = "charge", Name = "Charge", Order = 3, IsEnabled = false, Kind = TaskKind.Messaging, ParallelGroupId = "group-1" }
            ],
            ["stage-2"] = []
        };
        var triggers = new[]
        {
            new TriggerBindingModel
            {
                Id = "trigger-1", Key = "orders.created", TriggerType = TriggerType.Event, IsEnabled = true,
                TriggerChannel = new EventTriggerChannel
                {
                    Topic = "events.orders.created",
                    Version = new SemanticVersion(1, 4, 0),
                    HasSchemaValidation = true
                }
            },
            new TriggerBindingModel { Id = "trigger-2", Key = "manual", TriggerType = TriggerType.Event, IsEnabled = false }
        };

        var roadmap = new ReviewRoadmapBuilder().Build("1.4.0", "Orders", triggers, stages, tasks);
        Assert.Equal(2, roadmap.TriggerCount);
        Assert.Equal(2, roadmap.StageCount);
        Assert.Equal(3, roadmap.TaskCount);
        Assert.Equal(1, roadmap.ParallelGroupCount);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "stage-stage-2" && !node.IsEnabled && node.Data["Enabled"] == "No");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "task-task-3" && !node.IsEnabled && node.Data["Enabled"] == "No");
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "parallel-split-group-1" && node.Kind == OrchestrationRoadmapNodeKind.ParallelSplit);
        Assert.Contains(roadmap.Document.Nodes, node => node.Id == "parallel-join-group-1" && node.Kind == OrchestrationRoadmapNodeKind.ParallelJoin);
        Assert.All(roadmap.Document.Nodes.Where(node => node.Kind is OrchestrationRoadmapNodeKind.Task or OrchestrationRoadmapNodeKind.ParallelSplit or OrchestrationRoadmapNodeKind.ParallelJoin),
            node => Assert.StartsWith("stage-", node.ParentNodeId, StringComparison.Ordinal));
        Assert.Contains(roadmap.Document.Edges, edge => edge.FromNodeId == "task-task-1" && edge.ToNodeId == "parallel-split-group-1");
        var triggerNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == "trigger-trigger-1");
        Assert.Equal("events.orders.created", triggerNode.Data["Origin"]);
        Assert.Equal("1.4.0", triggerNode.Data["Event version"]);
        Assert.Equal("Yes", triggerNode.Data["Schema validation"]);
        var taskNode = Assert.Single(roadmap.Document.Nodes, node => node.Id == "task-task-1");
        Assert.Equal("commands.orders.validate", taskNode.Data["Destination"]);
        Assert.False(taskNode.Data.ContainsKey("Origin"));
        Assert.Equal("3", taskNode.Data["Retries"]);
        Assert.Equal("00:00:02", taskNode.Data["Retry delay"]);
        Assert.Equal("00:00:15", taskNode.Data["Timeout"]);
        Assert.Equal("Reconcile", taskNode.Data["Timeout behavior"]);
        Assert.Equal("StopAndCompensate", taskNode.Data["On error"]);
        Assert.Equal("Messaging", taskNode.Data["Compensation"]);

        var componentResult = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(
            new OrchestrationRoadmapViewComponent().Invoke(new OrchestrationRoadmapOptions
            {
                Id = "review-roadmap",
                Roadmap = roadmap
            }));
        var view = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.Equal(2, view.Groups.Count);
        Assert.Equal(["Stage 1", "Stage 2"], view.Groups.Select(group => group.Label));
        Assert.True(view.Groups[1].Y > view.Groups[0].Y + view.Groups[0].Height);
        Assert.All(view.Edges, edge => Assert.Contains(" C ", edge.Path, StringComparison.Ordinal));
        Assert.All(view.Edges, edge => Assert.EndsWith(" Z", edge.ArrowPath, StringComparison.Ordinal));
        var reserveNode = Assert.Single(view.Nodes, node => node.Node.Id == "task-task-2");
        var chargeNode = Assert.Single(view.Nodes, node => node.Node.Id == "task-task-3");
        Assert.Equal(reserveNode.X, chargeNode.X);
        Assert.NotEqual(reserveNode.Y, chargeNode.Y);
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
