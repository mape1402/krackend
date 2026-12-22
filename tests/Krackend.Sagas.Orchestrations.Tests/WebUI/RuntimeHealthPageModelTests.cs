using Krackend.Sagas.Orchestrations.Runtime.Health;
using Krackend.Sagas.Orchestrations.Runtime.Replication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Runtime.WebUI;
using NSubstitute;
using RuntimeHealthIndexModel = Krackend.Sagas.Orchestrations.Runtime.WebUI.Areas.OrchestratorRuntime.Pages.Health.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

public sealed class RuntimeHealthPageModelTests
{
    [Fact]
    public async Task SnapshotHandlerReturnsTheAlreadyCollectedSnapshot()
    {
        var snapshot = new RuntimeHealthSnapshot(
            DateTime.UtcNow,
            RuntimeHealthStatus.Healthy,
            null,
            [],
            []);
        var health = Substitute.For<IRuntimeHealthSnapshotProvider>();
        health.Current.Returns(snapshot);

        var history = Substitute.For<IRuntimeHealthHistoryStore>();
        var result = Assert.IsType<JsonResult>(await CreatePage(
            health,
            history,
            TimeProvider.System).OnGetSnapshotAsync());

        Assert.Same(snapshot, result.Value);
        _ = health.Received(1).Current;
    }

    [Fact]
    public async Task SnapshotHandlerAggregatesFreshResourcesAcrossReplicas()
    {
        var now = DateTime.UtcNow;
        var localResources = new RuntimeHealthComponentSnapshot(
            "resources:process", "Process resources", "Resources", RuntimeHealthStatus.Healthy,
            RuntimeHealthCriticality.Optional, Metrics: new RuntimeHealthMetric[]
            {
                new("process.cpu", "CPU", 20),
                new("process.working-set", "Working set", 100),
                new("process.private-memory", "Private memory", 120),
                new("gc.heap", "Heap", 50),
                new("gc.total-available-memory", "Ceiling", 500),
                new("threadpool.available-workers", "Available workers", 8),
                new("threadpool.maximum-workers", "Maximum workers", 10),
                new("threadpool.available-io", "Available I/O", 9),
                new("threadpool.maximum-io", "Maximum I/O", 10),
                new("threadpool.pending", "Pending", 1)
            });
        var snapshot = new RuntimeHealthSnapshot(now, RuntimeHealthStatus.Healthy, null, [localResources], []);
        var health = Substitute.For<IRuntimeHealthSnapshotProvider>();
        health.Current.Returns(snapshot);
        var history = Substitute.For<IRuntimeHealthHistoryStore>();
        var resources = Substitute.For<IRuntimeReplicaResourceStore>();
        resources.ReadLatestAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns([
            new RuntimeReplicaResourceSample("replica-a", new RuntimeHealthResourceSample(
                now, 10, 80, 90, 40, 400, 7, 10, 8, 10, 0)),
            new RuntimeReplicaResourceSample("replica-b", new RuntimeHealthResourceSample(
                now, 20, 100, 120, 50, 500, 8, 10, 9, 10, 1))
        ]);
        var identity = Substitute.For<IRuntimeReplicaIdentity>();
        identity.ReplicaId.Returns("replica-a");
        var diagnostics = Substitute.For<IRuntimeReplicaDiagnostics>();
        diagnostics.Current.Returns(new RuntimeReplicaProviderSnapshot(
            "Test", true, true, RuntimeReplicaProviderCapabilities.Membership, "replica-a", null, now,
            [
                new RuntimeReplicaMemberSnapshot("replica-a", "replica-a", "boot-a", RuntimeReplicaMemberStatus.Alive, now, now),
                new RuntimeReplicaMemberSnapshot("replica-b", "replica-b", "boot-b", RuntimeReplicaMemberStatus.Alive, now, now)
            ]));

        var page = CreatePage(
            health, history, TimeProvider.System, replicaResources: resources, replicaIdentity: identity,
            replicaDiagnostics: diagnostics);
        var result = Assert.IsType<JsonResult>(await page.OnGetSnapshotAsync());
        var aggregated = Assert.IsType<RuntimeHealthSnapshot>(result.Value);
        var component = Assert.Single(aggregated.Components, item => item.Key == "resources:process");

        Assert.Equal(2, component.Values.Single(item => item.Key == "resources.replica-count").Value);
        Assert.Equal(40, component.Values.Single(item => item.Key == "process.cpu").Value);
        Assert.Equal(200, component.Values.Single(item => item.Key == "process.cpu-capacity").Value);
        Assert.Equal(200, component.Values.Single(item => item.Key == "process.working-set").Value);
    }

    [Fact]
    public async Task HistoryHandlerSupportsThirtyDayCompactedRange()
    {
        var now = DateTime.UtcNow;
        var snapshot = new RuntimeHealthSnapshot(now, RuntimeHealthStatus.Healthy, null, [], []);
        var health = Substitute.For<IRuntimeHealthSnapshotProvider>();
        health.Current.Returns(snapshot);
        var history = Substitute.For<IRuntimeHealthHistoryStore>();
        history.ReadAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns([new RuntimeHealthHistoryPoint(
                new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc),
                RuntimeHealthStatus.Healthy,
                [],
                4,
                3,
                2,
                1,
                1,
                1,
                0)]);

        var page = CreatePage(health, history, TimeProvider.System);
        var result = Assert.IsType<JsonResult>(await page.OnGetHistoryAsync(720));
        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);

        Assert.Contains("\"hours\":720", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"bucketMinutes\":360", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"taskRetries\":1", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IncidentHandlerUsesServerPaginationAndReturnsCaptureDiagnostics()
    {
        var now = DateTime.UtcNow;
        var health = Substitute.For<IRuntimeHealthSnapshotProvider>();
        var history = Substitute.For<IRuntimeHealthHistoryStore>();
        var incidents = Substitute.For<IRuntimeLogIncidentStore>();
        var diagnostics = Substitute.For<IRuntimeLogIncidentDiagnostics>();
        incidents.ReadAsync(
                Arg.Any<DateTime>(),
                Arg.Any<DateTime>(),
                2,
                25,
                RuntimeLogIncidentSeverity.Error,
                "dispatch",
                Arg.Any<CancellationToken>())
            .Returns(new RuntimeLogIncidentPage(
                [new RuntimeLogIncident(
                    "ABC", RuntimeLogIncidentSeverity.Error, "Tests.Dispatch", 7, "DispatchFailed",
                    "Dispatch failed", "Dispatch failed for task 42", "System.InvalidOperationException",
                    "replica-1", now.AddMinutes(-2), now, 12)],
                2, 25, 26, 3, 12, 1));
        diagnostics.BufferedCount.Returns(2);
        diagnostics.DroppedCount.Returns(4);

        var page = CreatePage(
            health,
            history,
            TimeProvider.System,
            incidents,
            diagnostics);
        var result = Assert.IsType<JsonResult>(await page.OnGetIncidentsAsync(
            24, 2, 25, "Error", "dispatch"));
        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);

        Assert.Contains("\"totalItems\":26", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"errorOccurrences\":12", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"dropped\":4", json, StringComparison.OrdinalIgnoreCase);
        await incidents.Received(1).ReadAsync(
            Arg.Any<DateTime>(),
            Arg.Any<DateTime>(),
            2,
            25,
            RuntimeLogIncidentSeverity.Error,
            "dispatch",
            Arg.Any<CancellationToken>());
    }

    private static RuntimeHealthIndexModel CreatePage(
        IRuntimeHealthSnapshotProvider health, IRuntimeHealthHistoryStore history, TimeProvider clock,
        IRuntimeLogIncidentStore? logIncidents = null, IRuntimeLogIncidentDiagnostics? logDiagnostics = null,
        IRuntimeReplicaResourceStore? replicaResources = null, IRuntimeReplicaIdentity? replicaIdentity = null,
        IRuntimeReplicaDiagnostics? replicaDiagnostics = null)
    {
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), "diagnostics")
            .Returns(AuthorizationResult.Success());
        return new RuntimeHealthIndexModel(health, history, clock, logIncidents, logDiagnostics,
            replicaResources, replicaIdentity, replicaDiagnostics, authorization,
            Options.Create(new OrchestratorRuntimeWebUIOptions { DiagnosticsPolicy = "diagnostics" }))
        {
            PageContext = new PageContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "host")) }
            }
        };
    }
}
