using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Verifies actual Razor requests authorize parallel and compensation resources by their real parents.</summary>
public sealed class DesignerResourceOwnershipHttpTests
{
    /// <summary>Foreign and missing groups have the same response before application services run.</summary>
    [Theory]
    [InlineData("ParallelGroupForEdit", false)]
    [InlineData("ParallelGroupForEdit", true)]
    [InlineData("UpdateParallelGroup", false)]
    [InlineData("UpdateParallelGroup", true)]
    [InlineData("DeleteParallelGroup", false)]
    [InlineData("DeleteParallelGroup", true)]
    public async Task ForeignOrMissingGroupIsRejectedBeforeHandler(string handler, bool missing)
    {
        await using var host = await CreateHostAsync();
        var id = missing ? Id.New() : host.Foreign.Group;
        using var response = await SendGroupAsync(host, handler, host.Owned, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Groups.ReceivedCalls());
    }

    /// <summary>Bypass grants do not turn a mismatched route parent into a valid group request.</summary>
    [Theory]
    [InlineData("ParallelGroupForEdit")]
    [InlineData("UpdateParallelGroup")]
    [InlineData("DeleteParallelGroup")]
    public async Task GroupMustMatchRouteParentsEvenWithBypass(string handler)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendGroupAsync(host, handler, host.Owned, host.Foreign.Group, bypass: true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Groups.ReceivedCalls());
    }

    /// <summary>Valid owner operations still reach the selected group handler.</summary>
    [Theory]
    [InlineData("ParallelGroupForEdit")]
    [InlineData("UpdateParallelGroup")]
    [InlineData("DeleteParallelGroup")]
    public async Task OwnerCanReadUpdateAndDeleteGroup(string handler)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendGroupAsync(host, handler, host.Owned, host.Owned.Group);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (handler == "UpdateParallelGroup")
            await host.Groups.Received(1).Update(Arg.Any<UpdateParallelGroupDefinitionCommand>(), Arg.Any<CancellationToken>());
        else if (handler == "DeleteParallelGroup")
            await host.Groups.Received(1).Delete(Arg.Any<DeleteParallelGroupDefinitionCommand>(), Arg.Any<CancellationToken>());
        else
            await host.Groups.Received(1).GetById(Arg.Any<GetParallelGroupDefinitionByIdQuery>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Membership in the same orchestration does not allow a group to use another stage's route.</summary>
    [Fact]
    public async Task GroupMustMatchStageWithinSameOwnedVersion()
    {
        await using var host = await CreateHostAsync();
        var otherStage = Id.New();
        host.Stages.GetById(otherStage, Arg.Any<CancellationToken>()).Returns(new StageDefinition
        {
            Id = otherStage, OrchestrationVersionId = host.Owned.Version, Key = "other", Name = "Other"
        });
        host.GroupRecords.GetById(host.Owned.Group, Arg.Any<CancellationToken>()).Returns(new ParallelGroupDefinition
        {
            Id = host.Owned.Group, StageDefinitionId = otherStage
        });
        using var response = await SendGroupAsync(host, "ParallelGroupForEdit", host.Owned, host.Owned.Group);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Groups.ReceivedCalls());
    }

    /// <summary>Explicit bypass retains access when the group and supplied parent chain agree.</summary>
    [Fact]
    public async Task BypassCanReadForeignGroupThroughItsActualParents()
    {
        await using var host = await CreateHostAsync();
        using var response = await SendGroupAsync(host, "ParallelGroupForEdit", host.Foreign,
            host.Foreign.Group, bypass: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await host.Groups.Received(1).GetById(Arg.Any<GetParallelGroupDefinitionByIdQuery>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Compensation JSON editors resolve the independent plan rather than forward repositories.</summary>
    [Theory]
    [InlineData("Stage")]
    [InlineData("Task")]
    [InlineData("ParallelGroup")]
    public async Task OwnerCanSaveExistingCompensationResource(string kind)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendAsync(host, HttpMethod.Post,
            VersionUrl(host.Owned, "SaveCompensation" + kind), CompensationPayload(host));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await host.Compensation.Received(1).Upsert(host.Plan, Arg.Any<CancellationToken>());
        await host.Stages.DidNotReceive().GetById(host.Plan.StageDefinitions[0].Id, Arg.Any<CancellationToken>());
    }

    /// <summary>Ordinary owner form updates and deletes preserve compensation-stage/task access.</summary>
    [Theory]
    [InlineData("UpdateCompensationStage")]
    [InlineData("DeleteCompensationStage")]
    [InlineData("UpdateCompensationTask")]
    [InlineData("DeleteCompensationTask")]
    public async Task OwnerCanUpdateAndDeleteCompensationThroughForms(string handler)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendAsync(host, HttpMethod.Post, VersionUrl(host.Owned, handler),
            CompensationPayload(host), form: true);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(host.Compensation.ReceivedCalls(), call => call.GetMethodInfo().Name is "Upsert" or "DeleteByVersionId");
    }

    /// <summary>Role grants alone never authorize another subject's compensation graph.</summary>
    [Theory]
    [InlineData("SaveCompensationStage", false)]
    [InlineData("SaveCompensationTask", false)]
    [InlineData("SaveCompensationParallelGroup", false)]
    [InlineData("DeleteCompensationStage", true)]
    [InlineData("DeleteCompensationTask", true)]
    public async Task NonownerCannotMutateCompensation(string handler, bool form)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendAsync(host, HttpMethod.Post, VersionUrl(host.Owned, handler),
            CompensationPayload(host), form, owner: false);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await host.Compensation.DidNotReceive().Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
        await host.Compensation.DidNotReceive().DeleteByVersionId(Arg.Any<Id>(), Arg.Any<CancellationToken>());
    }

    /// <summary>A forward stage with the same input namespace cannot replace compensation membership.</summary>
    [Fact]
    public async Task ForwardStageCannotStandInForMissingCompensationStage()
    {
        await using var host = await CreateHostAsync();
        var payload = CompensationPayload(host);
        payload["stageId"] = host.Owned.Stage.ToString();
        using var response = await SendAsync(host, HttpMethod.Post,
            VersionUrl(host.Owned, "SaveCompensationStage"), payload);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await host.Compensation.DidNotReceive().Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Conflicting route/body versions cannot select a different compensation plan.</summary>
    [Fact]
    public async Task CompensationVersionMustMatchRouteEvenWithBypass()
    {
        await using var host = await CreateHostAsync();
        var payload = CompensationPayload(host);
        payload["versionId"] = host.Foreign.Version.ToString();
        using var response = await SendAsync(host, HttpMethod.Post,
            VersionUrl(host.Owned, "SaveCompensationStage"), payload, bypass: true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await host.Compensation.DidNotReceive().Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
    }

    /// <summary>An existing compensation task must belong to the submitted compensation stage.</summary>
    [Fact]
    public async Task CompensationTaskMustMatchStageWithinOwnedPlan()
    {
        await using var host = await CreateHostAsync();
        var other = new CompensationStageDefinition
        {
            Id = Id.New(), CompensationPlanId = host.Plan.Id, Key = "other", Name = "Other"
        };
        host.Plan.StageDefinitions.Add(other);
        var payload = CompensationPayload(host);
        payload["stageId"] = other.Id.ToString();
        using var response = await SendAsync(host, HttpMethod.Post,
            VersionUrl(host.Owned, "SaveCompensationTask"), payload);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await host.Compensation.DidNotReceive().Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>());
    }

    private static async Task<HttpResponseMessage> SendGroupAsync(Host host, string handler,
        Graph parent, Id groupId, bool bypass = false)
    {
        var url = $"/admin/design/orchestrations/{parent.Orchestration}/versions/{parent.Version}/stages/{parent.Stage}?handler={handler}";
        if (handler == "ParallelGroupForEdit")
            return await SendAsync(host, HttpMethod.Get, url + "&groupId=" + groupId, bypass: bypass);
        return await SendAsync(host, HttpMethod.Post, url, new Dictionary<string, object>
        {
            ["stageId"] = parent.Stage.ToString(), ["groupId"] = groupId.ToString(), ["name"] = "Updated"
        }, bypass: bypass);
    }

    private static string VersionUrl(Graph parent, string handler)
        => $"/admin/design/orchestrations/{parent.Orchestration}/versions/{parent.Version}?handler={handler}";

    private static Dictionary<string, object> CompensationPayload(Host host)
        => new()
        {
            ["orchestrationId"] = host.Owned.Orchestration.ToString(), ["versionId"] = host.Owned.Version.ToString(),
            ["stageId"] = host.Plan.StageDefinitions[0].Id.ToString(),
            ["taskId"] = host.Plan.StageDefinitions[0].TaskDefinitions[0].Id.ToString(),
            ["groupId"] = host.Plan.StageDefinitions[0].ParallelGroups[0].Id.ToString(),
            ["key"] = "compensate", ["name"] = "Updated", ["topic"] = "compensation", ["messagingVersion"] = "1.0.0",
            ["isEnabled"] = true, ["hasExecutionCondition"] = false, ["order"] = 0
        };

    private static async Task<HttpResponseMessage> SendAsync(Host host, HttpMethod method, string url,
        Dictionary<string, object> payload = null, bool form = false, bool owner = true, bool bypass = false)
    {
        using var client = host.App.GetTestClient();
        using var request = new HttpRequestMessage(method, url);
        SetIdentity(request);
        if (payload is not null)
            request.Content = form
                ? new FormUrlEncodedContent(payload.ToDictionary(item => item.Key, item => item.Value?.ToString() ?? string.Empty))
                : JsonContent.Create(payload);
        if (method == HttpMethod.Post)
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/test/antiforgery");
            SetIdentity(tokenRequest);
            using var tokenResponse = await client.SendAsync(tokenRequest);
            tokenResponse.EnsureSuccessStatusCode();
            var tokens = await tokenResponse.Content.ReadFromJsonAsync<AntiforgeryTokens>();
            request.Headers.Add(tokens.HeaderName, tokens.RequestToken);
            request.Headers.Add("Cookie", string.Join("; ", tokenResponse.Headers.GetValues("Set-Cookie")
                .Select(cookie => cookie.Split(';')[0])));
        }
        return await client.SendAsync(request);

        void SetIdentity(HttpRequestMessage message)
        {
            message.Headers.Add("X-Test-Subject", owner ? "subject" : "outsider");
            if (bypass) message.Headers.Add("X-Test-Bypass", "true");
        }
    }

    private static async Task<Host> CreateHostAsync()
    {
        var owned = new Graph(Id.New(), Id.New(), Id.New(), Id.New(), Id.New());
        var foreign = new Graph(Id.New(), Id.New(), Id.New(), Id.New(), Id.New());
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var stages = Substitute.For<IStageRepository>();
        var groups = Substitute.For<IParallelGroupRepository>();
        var applicationGroups = Substitute.For<IParallelGroupApplicationService>();
        var applicationVersions = Substitute.For<IOrchestrationVersionApplicationService>();
        foreach (var graph in new[] { owned, foreign })
        {
            definitions.GetById(graph.Orchestration, Arg.Any<CancellationToken>()).Returns(new OrchestrationDefinition
            {
                Id = graph.Orchestration, OwnerTeamId = graph.OwnerTeam, Key = "orders", Name = "Orders", CreatedBy = "creator"
            });
            versions.GetById(graph.Version, Arg.Any<CancellationToken>()).Returns(new OrchestrationVersion
            {
                Id = graph.Version, OrchestrationDefinitionId = graph.Orchestration,
                Checksum = new Checksum("checksum"), CreatedBy = "creator"
            });
            stages.GetById(graph.Stage, Arg.Any<CancellationToken>()).Returns(new StageDefinition
            {
                Id = graph.Stage, OrchestrationVersionId = graph.Version, Key = "stage", Name = "Stage"
            });
            groups.GetById(graph.Group, Arg.Any<CancellationToken>()).Returns(new ParallelGroupDefinition
            {
                Id = graph.Group, StageDefinitionId = graph.Stage, Name = "Group"
            });
            applicationGroups.GetById(Arg.Is<GetParallelGroupDefinitionByIdQuery>(query => query.Id == graph.Group.ToString()),
                Arg.Any<CancellationToken>()).Returns(new ParallelGroupDefinitionModel
                {
                    Id = graph.Group.ToString(), StageDefinitionId = graph.Stage.ToString(), Name = "Group"
                });
            applicationVersions.GetById(Arg.Is<GetOrchestrationVersionByIdQuery>(query => query.Id == graph.Version.ToString()),
                Arg.Any<CancellationToken>()).Returns(new OrchestrationVersionModel
                {
                    Id = graph.Version.ToString(), OrchestrationDefinitionId = graph.Orchestration.ToString(),
                    Status = OrchestrationVersionStatus.Draft
                });
        }
        applicationGroups.Update(Arg.Any<UpdateParallelGroupDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        applicationGroups.Delete(Arg.Any<DeleteParallelGroupDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        applicationGroups.ClearReceivedCalls();
        var members = Substitute.For<ITeamMemberRepository>();
        members.Exists(owned.OwnerTeam, "subject", Arg.Any<CancellationToken>()).Returns(true);
        var plan = new CompensationPlanDefinition { Id = Id.New(), OrchestrationVersionId = owned.Version };
        var compensationStage = new CompensationStageDefinition
        {
            Id = Id.New(), CompensationPlanId = plan.Id, Key = "compensate", Name = "Compensate"
        };
        compensationStage.TaskDefinitions.Add(new CompensationTaskDefinition
        {
            Id = Id.New(), CompensationStageDefinitionId = compensationStage.Id, Key = "undo", Name = "Undo"
        });
        compensationStage.ParallelGroups.Add(new CompensationParallelGroupDefinition
        {
            Id = Id.New(), CompensationStageDefinitionId = compensationStage.Id, Name = "Undo group"
        });
        plan.StageDefinitions.Add(compensationStage);
        var compensation = Substitute.For<ICompensationPlanRepository>();
        compensation.GetByVersionId(owned.Version, Arg.Any<CancellationToken>()).Returns(plan);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddOrchestratorControlPlaneWebUI();
        builder.Services.AddKrackendAuthorization();
        builder.Services.AddSingleton<IKrackendAuthorizationAdapter, ClaimAdapter>();
        builder.Services.AddScoped<KrackendOrchestrationOwnershipService>();
        builder.Services.AddSingleton(definitions);
        builder.Services.AddSingleton(versions);
        builder.Services.AddSingleton(stages);
        builder.Services.AddSingleton(groups);
        builder.Services.AddSingleton(members);
        builder.Services.AddSingleton(compensation);
        builder.Services.AddSingleton(applicationGroups);
        builder.Services.AddSingleton(applicationVersions);
        builder.Services.AddSingleton(Substitute.For<IOrchestrationApplicationService>());
        builder.Services.AddSingleton(Substitute.For<IOrchestrationVersionReviewApplicationService>());
        builder.Services.AddSingleton(Substitute.For<IStageApplicationService>());
        builder.Services.AddSingleton(Substitute.For<ITaskApplicationService>());
        builder.Services.AddSingleton(Substitute.For<ITriggerBindingApplicationService>());
        builder.Services.AddSingleton(Substitute.For<IOrchestrationSchemaContextApplicationService>());
        builder.Services.AddSingleton(Substitute.For<ISchemaContractCatalog>());
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/test/antiforgery", (Microsoft.AspNetCore.Http.HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Microsoft.AspNetCore.Http.Results.Json(new { tokens.RequestToken, tokens.HeaderName });
        });
        app.MapRazorPages();
        await app.StartAsync();
        return new Host(app, owned, foreign, plan, applicationGroups, groups, stages, compensation);
    }

    private sealed record Graph(Id Orchestration, Id Version, Id Stage, Id Group, Id OwnerTeam);
    private sealed record Host(WebApplication App, Graph Owned, Graph Foreign, CompensationPlanDefinition Plan,
        IParallelGroupApplicationService Groups, IParallelGroupRepository GroupRecords,
        IStageRepository Stages, ICompensationPlanRepository Compensation) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }
    private sealed record AntiforgeryTokens(string RequestToken, string HeaderName);

    private sealed class ClaimAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(request.Principal.HasClaim("permission", request.Permission));
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Request.Headers["X-Test-Subject"].ToString()) };
            foreach (var action in new[] { "view", "edit", "retire" }) claims.Add(new Claim("permission", "krackend." + action));
            if (Request.Headers["X-Test-Bypass"] == "true") claims.Add(new Claim("permission", KrackendPermissionCatalog.OwnershipBypassKey));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
