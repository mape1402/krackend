using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Krackend.Sagas.Orchestrations.ControlPlane.Api;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using CPDesign = Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using CPSecurity = Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

/// <summary>Checks that audited PUT routes mutate and fingerprint the same authoritative resource.</summary>
public sealed class ControlPlaneRouteIdAuditTests
{
    [Fact]
    public async Task OwnershipTransferAuditsTheOrchestrationBeforeAndAfter()
    {
        const string orchestrationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        var store = Substitute.For<IOperationAuditStore>();
        var references = Substitute.For<IOperationAuditResourceReferenceProvider>();
        references.ReadAsync("orchestrations", orchestrationId, Arg.Any<CancellationToken>())
            .Returns(new OperationAuditResourceReference("sha256:before", null, null),
                new OperationAuditResourceReference("sha256:after", null, null));
        var definitions = Substitute.For<CPDesign.IOrchestrationApplicationService>();
        definitions.TransferOwnership(Arg.Any<CPDesign.TransferOrchestrationOwnershipCommand>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(references);
        builder.Services.AddSingleton(definitions);
        builder.Services.AddKrackendControlPlaneOwnership();
        var adapter = Substitute.For<IKrackendAuthorizationAdapter>();
        adapter.CanAsync(Arg.Any<KrackendAuthorizationRequest>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
        builder.Services.AddSingleton(adapter);
        builder.Services.AddSingleton(Substitute.For<IOrchestrationDefinitionRepository>());
        builder.Services.AddSingleton(Substitute.For<ITeamMemberRepository>());
        await using var app = builder.Build();
        app.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "operator")], "test"));
            await next();
        });
        app.MapKrackendOrchestrationsControlPlaneApi(options => options.RoutePrefix = "/api/control");
        await app.StartAsync();

        using var client = app.GetTestClient();
        using var response = await client.PostAsync($"/api/control/design/orchestrations/{orchestrationId}/owner-team",
            new StringContent(JsonSerializer.Serialize(new { ownerTeamId = "01ARZ3NDEKTSV4RRFFQ69G5FAV", actor = "forged" }),
                Encoding.UTF8, "application/json"));

        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        await definitions.Received(1).TransferOwnership(
            Arg.Is<CPDesign.TransferOrchestrationOwnershipCommand>(command =>
                command.Id == orchestrationId && command.Actor == "operator"), Arg.Any<CancellationToken>());
        var call = Assert.Single(store.ReceivedCalls().Where(item =>
            item.GetMethodInfo().Name == nameof(IOperationAuditStore.AppendAsync)));
        var audit = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("ownership", audit.Action);
        Assert.Equal("orchestrations", audit.ResourceType);
        Assert.Equal(orchestrationId, audit.ResourceId);
        Assert.Equal("sha256:before", audit.BeforeReference);
        Assert.Equal("sha256:after", audit.AfterReference);
    }

    [Theory]
    [InlineData("teams", "body")]
    [InlineData("teams", null)]
    [InlineData("metadata", "body")]
    [InlineData("metadata", null)]
    [InlineData("orchestrations", "body")]
    [InlineData("orchestrations", null)]
    [InlineData("versions", "body")]
    [InlineData("versions", null)]
    [InlineData("stages", "body")]
    [InlineData("stages", null)]
    [InlineData("triggers", "body")]
    [InlineData("triggers", null)]
    public async Task RouteIdControlsMutationAndAuditReferences(string resource, string bodyId)
    {
        var store = Substitute.For<IOperationAuditStore>();
        var references = Substitute.For<IOperationAuditResourceReferenceProvider>();
        references.ReadAsync(Arg.Any<string>(), "route", Arg.Any<CancellationToken>())
            .Returns(new OperationAuditResourceReference("sha256:before", null, null),
                new OperationAuditResourceReference("sha256:after", null, null));
        var teams = Substitute.For<CPSecurity.ITeamApplicationService>();
        var metadata = Substitute.For<CPDesign.IMetadataDescriptorApplicationService>();
        var definitions = Substitute.For<CPDesign.IOrchestrationApplicationService>();
        var versions = Substitute.For<CPDesign.IOrchestrationVersionApplicationService>();
        var stages = Substitute.For<CPDesign.IStageApplicationService>();
        var triggers = Substitute.For<CPDesign.ITriggerBindingApplicationService>();
        teams.Upsert(Arg.Any<CPSecurity.UpsertTeamCommand>(), Arg.Any<CancellationToken>()).Returns("route");
        metadata.Upsert(Arg.Any<CPDesign.UpsertMetadataDescriptorCommand>(), Arg.Any<CancellationToken>()).Returns("route");
        definitions.Update(Arg.Any<CPDesign.UpdateOrchestrationDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        versions.Update(Arg.Any<CPDesign.UpdateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        stages.Update(Arg.Any<CPDesign.UpdateStageDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        triggers.Update(Arg.Any<CPDesign.UpdateTriggerBindingCommand>(), Arg.Any<CancellationToken>()).Returns(true);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(references);
        builder.Services.AddSingleton(teams);
        builder.Services.AddSingleton(metadata);
        builder.Services.AddSingleton(definitions);
        builder.Services.AddSingleton(versions);
        builder.Services.AddSingleton(stages);
        builder.Services.AddSingleton(triggers);
        await using var app = builder.Build();
        app.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "operator")], "test"));
            await next();
        });
        app.MapKrackendOrchestrationsControlPlaneApi(options => options.RoutePrefix = "/api/control");
        await app.StartAsync();

        var body = resource switch
        {
            "teams" => new { teamId = bodyId, key = "team", displayName = "Team", description = "", actor = "forged" } as object,
            "metadata" => new { id = bodyId, key = "meta", sourceKey = "source", displayName = "Meta", description = "", schemaJson = "{}" },
            "orchestrations" => new { id = bodyId, name = "Orders", domainId = "domain", description = "", ownerTeamId = "owner", tags = Array.Empty<string>(), updatedBy = "forged" },
            "versions" => new { id = bodyId, versionLabel = "1.0.0", description = "", checksum = "checksum", notes = "", updatedBy = "forged" },
            "stages" => new { id = bodyId, key = "stage", name = "Stage", description = "", order = 1, executionCondition = (object)null },
            _ => new { id = bodyId, key = "trigger", triggerType = 0, triggerChannel = (object)null, isEnabled = false, description = "" }
        };
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/control/{(resource == "teams" ? "security" : "design")}/{resource}/route")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request);

        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        object service = resource switch
        {
            "teams" => teams, "metadata" => metadata, "orchestrations" => definitions,
            "versions" => versions, "stages" => stages, _ => triggers
        };
        var command = Assert.Single(service.ReceivedCalls()).GetArguments()[0]!;
        Assert.Equal("route", command.GetType().GetProperty(resource == "teams" ? "TeamId" : "Id")!.GetValue(command));
        var call = Assert.Single(store.ReceivedCalls().Where(item => item.GetMethodInfo().Name == nameof(IOperationAuditStore.AppendAsync)));
        var auditEvent = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("route", auditEvent.ResourceId);
        Assert.Equal("sha256:before", auditEvent.BeforeReference);
        Assert.Equal("sha256:after", auditEvent.AfterReference);
        await references.Received(2).ReadAsync(Arg.Any<string>(), "route", Arg.Any<CancellationToken>());
    }
}
