namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using System.Text.Json;

public sealed class ArtifactRoadmapSetBuilderTests
{
    [Fact]
    public void BuildCreatesIndependentForwardAndCompensationViewsWithBidirectionalRelationMetadata()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var forwardTask = MessagingTask("reserve", "Reserve inventory");
        var compensationTask = new CompensationTaskArtifact(
            Id.New(), "release", "Release inventory", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.inventory.release"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var plan = new CompensationPlanArtifact(
            Id.New(),
            [new CompensationStageArtifact(
                Id.New(), "release-stage", "Release", 0, true, null!, [compensationTask], [], [])],
            [
                new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Trigger, trigger.Id, compensationTask.Id),
                new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id,
                    CompensationActivationPolicy.AllCompleted)
            ]);
        var artifact = Artifact(trigger, forwardTask) with { CompensationPlan = plan };

        var result = new ArtifactRoadmapSetBuilder().Build(artifact);

        Assert.Equal(1, result.Forward.TriggerCount);
        Assert.Equal(1, result.Forward.TaskCount);
        Assert.Equal(0, result.Compensation.TriggerCount);
        Assert.Equal(1, result.Compensation.StageCount);
        Assert.Equal(1, result.Compensation.TaskCount);
        Assert.Equal(2, result.Relations.Count);
        var compensationNode = result.Compensation.Document.Nodes.Single(node => node.Id == $"task-{compensationTask.Id}");
        Assert.Contains("events.orders.created", compensationNode.Data["Related forward elements"]);
        Assert.Contains("Reserve inventory", compensationNode.Data["Related forward elements"]);
        var forwardNode = result.Forward.Document.Nodes.Single(node => node.Id == $"task-{forwardTask.Id}");
        Assert.Equal("Release inventory", forwardNode.Data["Related compensation"]);
    }

    [Fact]
    public void BuildKeepsAnEmptyCompensationViewInsideTheSameRoadmapSet()
    {
        var result = new ArtifactRoadmapSetBuilder().Build(Artifact(
            new TriggerBindingArtifact(
                Id.New(), TriggerType.Event,
                new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
                true, "order-created", null!),
            MessagingTask("reserve", "Reserve inventory")));

        Assert.Empty(result.Compensation.Document.Nodes);
        Assert.Empty(result.Relations);
        Assert.Contains("no explicit compensation plan", result.Compensation.Document.Summary, StringComparison.OrdinalIgnoreCase);

        var componentResult = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Roadmap = result.Forward,
                CompensationRoadmap = result.Compensation,
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(componentResult.ViewData!.Model);
        Assert.NotNull(model.CompensationView);
        Assert.Empty(model.CompensationView.Nodes);
    }

    [Fact]
    public void BuildRejectsMissingPayloadAndDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder(null!));
        Assert.Throws<InvalidOperationException>(() => new ArtifactRoadmapSetBuilder().Build("  "));
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder().Build((OrchestrationArtifact)null!));
        Assert.Throws<ArgumentNullException>(() => new ArtifactRoadmapSetBuilder().Build(
            null!, null, "1.0.0", "Orders"));
        Assert.Throws<InvalidOperationException>(() => new ArtifactRoadmapSetBuilder().Build("null"));
    }

    [Fact]
    public void BuildSupportsSerializedArtifactsAndSafeCompensationMetadataFallbacks()
    {
        var artifact = Artifact(
            new TriggerBindingArtifact(
                Id.New(), TriggerType.Event,
                new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
                true, "order-created", null!),
            MessagingTask("reserve", "Reserve inventory"));
        var json = JsonSerializer.Serialize(artifact, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var builder = new ArtifactRoadmapSetBuilder();

        Assert.Equal(1, builder.Build(json).Forward.TaskCount);

        var forward = builder.Build(artifact).Forward;
        var emptyPlan = new CompensationPlanArtifact(Id.New(), [], []);
        Assert.Equal(string.Empty,
            builder.Build(forward, null, null!, "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, null!, " ").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "x.0.0", "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "1.x.0", "Orders").Compensation.Document.Version);
        Assert.Equal(new SemanticVersion(0, 0, 0).ToString(),
            builder.Build(forward, emptyPlan, "1.0.x", "Orders").Compensation.Document.Version);
    }

    [Fact]
    public void ViewComponentLoadsBothRoadmapsAndRelationsWithoutChangingPageContext()
    {
        var trigger = new TriggerBindingArtifact(
            Id.New(), TriggerType.Event,
            new EventTriggerChannelArtifact(null!, "events.orders.created", new SemanticVersion(1, 0, 0)),
            true, "order-created", null!);
        var forwardTask = MessagingTask("reserve", "Reserve inventory");
        var compensationTask = new CompensationTaskArtifact(
            Id.New(), "release", "Release inventory", 0, string.Empty,
            TaskKind.Messaging, TaskExecutionMode.Sequential, null, null!, null!,
            Messaging("commands.inventory.release"), null!, null!, OnErrorPolicy.Stop,
            TaskDispatchType.FireAndForget, true);
        var artifact = Artifact(trigger, forwardTask) with
        {
            CompensationPlan = new CompensationPlanArtifact(
                Id.New(),
                [new CompensationStageArtifact(
                    Id.New(), "release-stage", "Release", 0, true, null!, [compensationTask], [], [])],
                [new CompensationRelationArtifact(
                    Id.New(), ForwardElementType.Task, forwardTask.Id, compensationTask.Id)])
        };
        var roadmaps = new ArtifactRoadmapSetBuilder().Build(artifact);

        var result = Assert.IsType<ViewViewComponentResult>(new OrchestrationRoadmapViewComponent().Invoke(
            new OrchestrationRoadmapOptions
            {
                Id = "artifact-roadmap",
                Heading = "Forward roadmap",
                Description = "Forward path",
                DiagramTitle = "Forward",
                DiagramSummary = "Forward summary",
                AriaLabel = "Forward roadmap",
                CssClass = "fill",
                InitialZoom = .9m,
                ShowLegend = false,
                Size = OrchestrationRoadmapSize.Fill,
                Roadmap = roadmaps.Forward,
                CompensationRoadmap = roadmaps.Compensation,
                Relations = roadmaps.Relations,
            }));
        var model = Assert.IsType<OrchestrationRoadmapViewModel>(result.ViewData!.Model);

        Assert.Equal("artifact-roadmap", model.Options.Id);
        Assert.NotNull(model.CompensationView);
        Assert.Equal("artifact-roadmap-compensation", model.CompensationView.Options.Id);
        Assert.Equal("Compensation roadmap", model.CompensationView.Options.Heading);
        Assert.Equal("fill", model.CompensationView.Options.CssClass);
        Assert.Equal(.9m, model.CompensationView.Options.InitialZoom);
        Assert.False(model.CompensationView.Options.ShowLegend);
        Assert.Equal(OrchestrationRoadmapSize.Fill, model.CompensationView.Options.Size);
        Assert.Same(roadmaps.Relations, model.CompensationView.Options.Relations);
        Assert.NotEmpty(model.CompensationView.Nodes);
    }

    private static OrchestrationArtifact Artifact(TriggerBindingArtifact trigger, TaskArtifact task)
        => new(
            Id.New(), Id.New(), "orders.flow", "Orders", "sales", new SemanticVersion(1, 0, 0),
            new Checksum("checksum"), [trigger], [],
            [new StageArtifact(Id.New(), "reserve", "Reserve", 0, true, null!, [task], [], [])]);

    private static TaskArtifact MessagingTask(string key, string name)
        => new(
            Id.New(), key, name, 0, string.Empty, TaskKind.Messaging,
            TaskExecutionMode.Sequential, null, null!, null!, Messaging("commands.inventory.reserve"),
            null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndWaitCallback, true);

    private static MessagingTaskConfigurationArtifact Messaging(string topic)
        => new(topic, new SemanticVersion(1, 0, 0), null!);
}
