using System.Security.Claims;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Auditing;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Application;

/// <summary>Verifies direct command audit attribution and HTTP deduplication.</summary>
public sealed class OperationAuditPipelineBehaviorTests
{
    [Fact]
    public async Task DiagnosticRequestAuditsTheOriginalActorAndCreatedReview()
    {
        var store = Substitute.For<IOperationAuditStore>();
        var behavior = new OperationAuditPipelineBehavior<RequestOrchestrationVersionReviewWithDiagnosticsCommand,
            OrchestrationVersionReviewResult<string>>(store);
        var command = new RequestOrchestrationVersionReviewWithDiagnosticsCommand(new("version-1",
            Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.OrchestrationVersionReviewOperation.Deploy, "operator-42"));
        var response = new OrchestrationVersionReviewResult<string>("created-review", [], true, true);

        Assert.Same(response, await behavior.Handle(command, _ => Task.FromResult(response), default));

        var item = Assert.IsType<OperationAuditEvent>(Assert.Single(store.ReceivedCalls()).GetArguments()[0]);
        Assert.Equal("operator-42", item.Actor);
        Assert.Equal("submit", item.Action);
        Assert.Equal("RequestOrchestrationVersionReview", item.ResourceType);
        Assert.Equal("created-review", item.ResourceId);
        Assert.Equal("succeeded", item.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiagnosticApplyRetainsTrustedActorAndActualOutcome(bool succeeded)
    {
        var store = Substitute.For<IOperationAuditStore>();
        var http = new DefaultHttpContext
        { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "trusted-operator")], "host")) };
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(http);
        var behavior = new OperationAuditPipelineBehavior<ApplyOrchestrationVersionReviewWithDiagnosticsCommand,
            OrchestrationVersionReviewResult<bool>>(store, accessor);
        var command = new ApplyOrchestrationVersionReviewWithDiagnosticsCommand(new("review-1", "forged", "1.0.0", "", "", ""));
        var response = new OrchestrationVersionReviewResult<bool>(succeeded, [], true, true);

        Assert.Same(response, await behavior.Handle(command, _ => Task.FromResult(response), default));

        var item = Assert.IsType<OperationAuditEvent>(Assert.Single(store.ReceivedCalls()).GetArguments()[0]);
        Assert.Equal("trusted-operator", item.Actor);
        Assert.Equal("apply", item.Action);
        Assert.Equal("review-1", item.ResourceId);
        Assert.Equal(succeeded ? "succeeded" : "failed", item.Result);
    }

    [Fact]
    public async Task DirectReviewCommandRecordsItsExplicitActor()
    {
        var store = Substitute.For<IOperationAuditStore>();
        var behavior = new OperationAuditPipelineBehavior<ApproveOrchestrationVersionReviewCommand, bool>(store);

        var result = await behavior.Handle(new ApproveOrchestrationVersionReviewCommand("review-1", "operator-42"),
            _ => Task.FromResult(true), CancellationToken.None);

        Assert.True(result);
        var call = Assert.Single(store.ReceivedCalls());
        var auditEvent = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("operator-42", auditEvent.Actor);
        Assert.Equal("approve", auditEvent.Action);
        Assert.Equal("review-1", auditEvent.ResourceId);
        Assert.Equal("succeeded", auditEvent.Result);
    }

    [Fact]
    public async Task HttpPrincipalOverridesSubmittedActorWhenNoBoundaryFilterRuns()
    {
        var store = Substitute.For<IOperationAuditStore>();
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "trusted-operator")], "host"))
        };
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(http);
        var behavior = new OperationAuditPipelineBehavior<ApproveOrchestrationVersionReviewCommand, bool>(store, accessor);

        await behavior.Handle(new ApproveOrchestrationVersionReviewCommand("review-1", "forged"),
            _ => Task.FromResult(false), CancellationToken.None);

        var call = Assert.Single(store.ReceivedCalls());
        var auditEvent = Assert.IsType<OperationAuditEvent>(call.GetArguments()[0]);
        Assert.Equal("trusted-operator", auditEvent.Actor);
        Assert.Equal("failed", auditEvent.Result);
    }

    [Fact]
    public async Task HttpBoundaryPreventsDuplicateOperationEvents()
    {
        var store = Substitute.For<IOperationAuditStore>();
        var http = new DefaultHttpContext();
        http.Items["Krackend.ControlPlane.OperationAuditBoundary"] = true;
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(http);
        var behavior = new OperationAuditPipelineBehavior<ApproveOrchestrationVersionReviewCommand, bool>(store, accessor);

        var result = await behavior.Handle(new ApproveOrchestrationVersionReviewCommand("review-1", "operator-42"),
            _ => Task.FromResult(true), CancellationToken.None);

        Assert.True(result);
        Assert.Empty(store.ReceivedCalls());
    }

    [Fact]
    public async Task UnattributedDirectCommandIsRejectedBeforeMutation()
    {
        var store = Substitute.For<IOperationAuditStore>();
        var behavior = new OperationAuditPipelineBehavior<ApproveOrchestrationVersionReviewCommand, bool>(store);
        var invoked = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() => behavior.Handle(
            new ApproveOrchestrationVersionReviewCommand("review-1", "web-ui"),
            _ => { invoked = true; return Task.FromResult(true); }, CancellationToken.None));

        Assert.False(invoked);
        Assert.Empty(store.ReceivedCalls());
    }
}
