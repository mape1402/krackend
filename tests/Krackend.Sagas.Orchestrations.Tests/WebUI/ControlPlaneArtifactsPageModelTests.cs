using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.WebUI.Roadmaps;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ArtifactsIndexModel = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution.Areas.OrchestratorDistribution.Pages.Artifacts.IndexModel;
using ArtifactsDetailsModel = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution.Areas.OrchestratorDistribution.Pages.Artifacts.DetailsModel;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class ControlPlaneArtifactsPageModelTests
{
    [Theory]
    [InlineData("{\"actor\":\"hydra-admin\"}", "hydra-admin")]
    [InlineData("{}", "Not recorded")]
    [InlineData("not-json", "Not recorded")]
    public async Task ArtifactDetailsDisplaysRecordedActorOrExplicitLegacyFallback(string metadata, string expected)
    {
        var fixture = new Fixture();
        var id = Ulid.NewUlid().ToString();
        fixture.Artifacts.GetById(id, Arg.Any<CancellationToken>()).Returns(new ArtifactModel
        {
            Id = id, OrchestrationDisplayName = "Sales", Payload = "{}", Metadata = metadata
        });
        var page = fixture.CreateDetailsPage();

        Assert.IsType<PageResult>(await page.OnGetAsync(id));

        Assert.Equal(expected, page.RecordedActor);
    }

    [Fact]
    public async Task ArtifactDetailJsonIncludesTheRecordedActor()
    {
        var fixture = new Fixture();
        var id = Ulid.NewUlid().ToString();
        fixture.Artifacts.GetById(id, Arg.Any<CancellationToken>()).Returns(new ArtifactModel
        {
            Id = id, Metadata = """{"actor":"hydra-admin"}"""
        });

        var result = Assert.IsType<JsonResult>(await fixture.CreatePage().OnGetDetailsAsync(id));

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.Equal("hydra-admin", json.RootElement.GetProperty("actor").GetString());
    }

    [Theory]
    [InlineData("orchestration-version.new", "New version", "success")]
    [InlineData("orchestration-version.deprecated", "Deprecated", "warning")]
    [InlineData("orchestration-version.archived", "Archived", "danger")]
    [InlineData("orchestration-version-snapshot", "Snapshot", "")]
    [InlineData("custom-artifact", "custom-artifact", "")]
    public void ArtifactTypePresentationUsesSharedZoorceLifecycleTones(
        string artifactType,
        string expectedLabel,
        string expectedTone)
    {
        var fixture = new Fixture();
        var presentation = fixture.CreatePage().GetArtifactTypePresentation(artifactType);

        Assert.Equal(expectedLabel, presentation.Label);
        Assert.Equal(expectedTone, presentation.Tone);
    }

    [Fact]
    public async Task OnGetDoesNotLoadTheEntireCatalog()
    {
        var fixture = new Fixture();
        var page = fixture.CreatePage();

        await page.OnGetAsync(CancellationToken.None);

        await fixture.Artifacts.DidNotReceiveWithAnyArgs().GetAll(default!, default);
    }

    [Fact]
    public async Task ListPassesFilteringAndPagingToTheStorageService()
    {
        var fixture = new Fixture();
        var page = fixture.CreatePage();
        page.OrchestrationId = "sales.sale.created";

        var result = await page.OnGetListAsync(2, 25, "sale", "created", true);

        Assert.IsType<JsonResult>(result);
        await fixture.Artifacts.Received(1).Search(Arg.Is<ApplicationPagedSettings>(x => x.PageNumber == 2 && x.PageSize == 25),
            "sales.sale.created", "sale", "created", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DetailsLoadsFullArtifactOnlyWhenRequested()
    {
        var fixture = new Fixture();
        var id = Ulid.NewUlid().ToString();
        fixture.Artifacts.GetById(id, Arg.Any<CancellationToken>()).Returns(new ArtifactModel
        {
            Id = id, OrchestrationDisplayName = "Sales", Payload = "{\"sample\":true}"
        });
        var page = fixture.CreatePage();

        var result = await page.OnGetDetailsAsync(id);

        Assert.IsType<JsonResult>(result);
        await fixture.Artifacts.Received(1).GetById(id, Arg.Any<CancellationToken>());
        Assert.IsType<BadRequestObjectResult>(await page.OnGetDetailsAsync("invalid"));
    }

    [Fact]
    public async Task DetailsPageBuildsTheSharedRoadmapFromTheImmutableArtifact()
    {
        var fixture = new Fixture();
        var id = Ulid.NewUlid().ToString();
        var version = new SemanticVersion(1, 0, 0);
        var definition = new OrchestrationArtifact(Id.New(), Id.New(), "sales.order", "Sales order", "sales", version,
            new Checksum("shared-roadmap"),
            [new TriggerBindingArtifact(Id.New(), TriggerType.Event, new EventTriggerChannelArtifact(null!, "orders.created", version), true, "Orders created")],
            [], []);
        fixture.Artifacts.GetById(id, Arg.Any<CancellationToken>()).Returns(fixture.CreateArtifact(id, JsonSerializer.Serialize(definition)));
        var page = fixture.CreateDetailsPage();

        var result = await page.OnGetAsync(id);

        Assert.IsType<PageResult>(result);
        Assert.NotNull(page.Roadmap);
        Assert.Equal(1, page.Roadmap.TriggerCount);
        Assert.Contains(Environment.NewLine, page.PrettyPayload);
    }

    [Fact]
    public async Task DetailsPageKeepsLifecycleArtifactsReadableWithoutPretendingTheyHaveARoadmap()
    {
        var fixture = new Fixture();
        var id = Ulid.NewUlid().ToString();
        fixture.Artifacts.GetById(id, Arg.Any<CancellationToken>()).Returns(fixture.CreateArtifact(id, "{\"operation\":\"Deprecated\"}"));
        var page = fixture.CreateDetailsPage();

        var result = await page.OnGetAsync(id);

        Assert.IsType<PageResult>(result);
        Assert.Null(page.Roadmap);
        Assert.NotEmpty(page.PreviewMessage);
        Assert.IsType<NotFoundResult>(await page.OnGetAsync("invalid"));
    }

    private static ApplicationPagedResult<T> Page<T>(params T[] rows)
        => new()
        {
            PageNumber = 1,
            PageSize = 100,
            TotalRows = rows.Length,
            TotalPages = 1,
            Rows = rows
        };

    private sealed class Fixture
    {
        private readonly IArtifactApplicationService _artifactService = Substitute.For<IArtifactApplicationService>();
        private readonly IOrchestrationNodePolicyApplicationService _policyService = Substitute.For<IOrchestrationNodePolicyApplicationService>();
        public IArtifactApplicationService Artifacts => _artifactService;

        public Fixture()
        {
            _policyService.GetOrchestrations(Arg.Any<CancellationToken>())
                .Returns([
                    new OrchestrationPolicyDefinitionModel
                    {
                        Id = "sales.sale.created",
                        Key = "sales.sale.created",
                        Name = "Sales Sale Created",
                        IsActive = true
                    }
                ]);
            _artifactService.GetAll(Arg.Any<ApplicationPagedSettings>(), Arg.Any<CancellationToken>())
                .Returns(Page(
                    Artifact("artifact-old", "sales.sale.created", DateTime.UtcNow.AddMinutes(-10)),
                    Artifact("artifact-other", "other.orchestration", DateTime.UtcNow),
                    Artifact("artifact-new", "sales.sale.created", DateTime.UtcNow.AddMinutes(10))));
            _artifactService.Search(Arg.Any<ApplicationPagedSettings>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(Page(Artifact("artifact-new", "sales.sale.created", DateTime.UtcNow)));
        }

        public ArtifactsIndexModel CreatePage()
            => new(_artifactService, _policyService);

        public ArtifactsDetailsModel CreateDetailsPage()
            => new(_artifactService, new ArtifactRoadmapBuilder());

        public ArtifactModel CreateArtifact(string id, string payload)
            => new()
            {
                Id = id,
                OrchestrationDefinitionId = "sales.order",
                OrchestrationVersionId = Ulid.NewUlid().ToString(),
                OrchestrationDisplayName = "Sales order",
                VersionLabel = "1.0.0",
                VersionNumber = "1.0.0",
                ArtifactType = "orchestration-version.new",
                SchemaVersion = "1.0",
                Payload = payload,
                Metadata = "{}",
                SourceEvent = "tests",
                SourceVersion = "1.0.0",
                Checksum = "checksum",
                CreatedAtUtc = DateTime.UtcNow
            };

        private static ArtifactModel Artifact(string id, string orchestrationDefinitionId, DateTime createdAtUtc)
            => new()
            {
                Id = id,
                OrchestrationDefinitionId = orchestrationDefinitionId,
                OrchestrationVersionId = $"{id}-version",
                OrchestrationDisplayName = orchestrationDefinitionId,
                VersionLabel = "1.0.0",
                VersionNumber = "1.0.0",
                ArtifactType = "orchestration-version-snapshot",
                SchemaVersion = "1.0",
                Payload = "{}",
                Metadata = "{}",
                SourceEvent = "tests",
                SourceVersion = "1.0.0",
                Checksum = $"checksum-{id}",
                CreatedAtUtc = createdAtUtc
            };
    }
}
