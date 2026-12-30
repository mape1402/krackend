namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using NSubstitute;

public sealed class OrchestrationCallReviewTests
{
    private sealed class Policy(bool allowed) : IOrchestrationCallPolicy
    {
        public Task<bool> CanReferenceAsync(string requester, Id caller, Id child, Id version, CancellationToken cancellationToken)
            => Task.FromResult(allowed && requester == "designer");
    }

    [Fact]
    public void CommandRetryKeepsItsKeyAcrossSerialization()
    {
        var parent = Id.New();
        var call = new OrchestrationCallArtifact(Id.New(), Id.New(), Id.New(), new SemanticVersion(1, 0, 0), "pin", Id.New());
        var restored = System.Text.Json.JsonSerializer.Deserialize<OrchestrationCallArtifact>(
            System.Text.Json.JsonSerializer.Serialize(call))!;
        Assert.True(restored.WaitForCompletion);
        Assert.True(restored.AllowCrossNode);
        Assert.Equal(call.StartKey(parent), restored.StartKey(parent));
        Assert.NotEqual(call.StartKey(parent), restored.StartKey(Id.New()));
        Assert.NotEqual(call.StartKey(parent), (restored with { Task = Id.New() }).StartKey(parent));
    }

    [Theory]
    [InlineData("valid", 5, "")]
    [InlineData("depth", 6, "Call depth")]
    [InlineData("cycle", 2, "Call cycle")]
    [InlineData("self", 1, "Call cycle")]
    [InlineData("denied", 1, "Unauthorized child")]
    [InlineData("caller", 1, "denies caller")]
    [InlineData("stale", 1, "Pinned child")]
    [InlineData("event", 1, "command entry")]
    [InlineData("schema", 1, "contract mismatch")]
    [InlineData("detached", 1, "compensation policy")]
    [InlineData("detached-valid", 1, "")]
    public async Task ReviewChecksEveryAuthorizedEdgeBeforeWriting(string fault, int depth, string message)
    {
        var version = new SemanticVersion(1, 0, 0);
        var schema = new SchemaBinding
        {
            Id = Id.New(), ElementType = ElementType.Orchestration, ContractId = Id.New(), ContractKey = "order",
            ContractVersion = version, RegistryProviderId = Id.New(), RegistryProviderKey = "registry",
            Snapshot = new SchemaContractSnapshot { SchemaFormat = "JsonSchema", SchemaJson = """{"type":"object"}""", ContentHash = "v1" }
        };
        var binding = new SchemaBindingArtifact(schema.Id, schema.ElementType, schema.ElementId, schema.ContractId,
            schema.ContractKey, version, schema.RegistryProviderId, true)
        {
            RegistryProviderKey = schema.RegistryProviderKey,
            Snapshot = new SchemaContractSnapshotArtifact
            {
                ContractId = schema.ContractId.ToString(), ContractKey = schema.ContractKey, ContractVersion = version.ToString(),
                RegistryProviderId = schema.RegistryProviderId.ToString(), RegistryProviderKey = schema.RegistryProviderKey,
                SchemaFormat = "JsonSchema", SchemaJson = """{"type":"object"}""", ContentHash = "v1"
            }
        };
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var snapshots = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        var chain = Enumerable.Range(0, depth + 1).Select(i => new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = version, Checksum = new Checksum("pin"),
            CreatedBy = "designer", Status = i == 0 ? OrchestrationVersionStatus.Draft : OrchestrationVersionStatus.Deployed
        }).ToArray();
        var entries = chain.Select(_ => Id.New()).ToArray();
        for (var i = 0; i < chain.Length; i++)
        {
            var current = chain[i];
            var task = new TaskDefinition
            {
                Id = Id.New(), Key = "send", Name = "Send", IsEnabled = true, Kind = TaskKind.Messaging,
                Configuration = new MessagingTaskConfiguration
                {
                    Topic = "command", Version = version, RequestSchemaBinding = schema, ResponseSchemaBinding = schema
                },
                DispatchType = fault.StartsWith("detached", StringComparison.Ordinal) ? TaskDispatchType.FireAndForget : TaskDispatchType.FireAndWaitCallback
            };
            var stage = new StageDefinition { Id = Id.New(), Key = "stage", Name = "Stage", TaskDefinitions = [task] };
            current.StageDefinitions = [stage];
            var result = fault == "schema" && i == depth
                ? binding with { Snapshot = binding.Snapshot with { ContentHash = "wrong" } } : binding;
            var entry = new CallableEntryArtifact(entries[i], stage.Id, binding, result,
                [i == 0 || fault == "caller" ? Id.New() : chain[i - 1].OrchestrationDefinitionId]);
            var graph = new TriggerPathGraphArtifact([stage.Id, task.Id], [new(stage.Id, task.Id)], [])
            {
                CallableEntries = fault == "event" && i == depth ? [] : [entry],
                Terminals = [new(task.Id, TriggerPathTerminalOutcome.Success)]
            };
            if (i < depth)
            {
                var child = chain[i + 1];
                var call = new OrchestrationCallArtifact(task.Id,
                    i == depth - 1 && fault is "cycle" or "self" ? chain[0].OrchestrationDefinitionId : child.OrchestrationDefinitionId,
                    child.Id, version, fault == "stale" ? "stale" : "pin", entries[i + 1], WaitForCompletion: !fault.StartsWith("detached", StringComparison.Ordinal),
                    DetachedPolicy: fault == "detached-valid" ? DetachedChildPolicy.Cascade : null);
                graph = graph with { Calls = [call] };
            }
            current.TriggerPathGraph = graph;
            versions.GetById(current.Id, default).Returns(current);
            snapshots.Build(current, default).Returns(current);
        }
        if (fault == "valid")
        {
            var definition = new OrchestrationDefinition
            {
                Id = chain[0].OrchestrationDefinitionId, Key = "parent", Name = "Parent", Domain = "orders", CreatedBy = "designer"
            };
            var json = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, chain[0]);
            var artifact = System.Text.Json.JsonSerializer.Deserialize<OrchestrationArtifact>(json)!;
            Assert.Empty(artifact.TriggerBindings);
            Assert.Equal(entries[0], Assert.Single(artifact.TriggerEventPlans).Trigger);
            Assert.Equal(entries[1], Assert.Single(artifact.TriggerPathGraph.Calls).Entry);
            Assert.Contains(artifact.RequiredCapabilities, TriggerGraphRequirements.Matches);
        }
        var reviews = Substitute.For<IOrchestrationVersionReviewRepository>();
        reviews.GetPendingForVersion(chain[0].Id, default).Returns((OrchestrationVersionReview)null!);
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(args => args.Arg<Func<CancellationToken, Task>>()(args.Arg<CancellationToken>()));
        var handler = new RequestOrchestrationVersionReviewCommandHandler(versions, reviews,
            new OrchestrationVersionTransitionPolicy(), snapshots, Substitute.For<IOrchestrationArtifactDslValidationService>(),
            unit, new Policy(fault != "denied"));
        var error = await Record.ExceptionAsync(() => handler.Handle(new RequestOrchestrationVersionReviewCommand(
            chain[0].Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "designer"), default));
        if (fault is "valid" or "detached-valid")
        {
            Assert.Null(error);
            Assert.Equal(OrchestrationVersionStatus.PendingDeployment, chain[0].Status);
            await reviews.Received(1).Create(Arg.Any<OrchestrationVersionReview>(), default);
            return;
        }
        Assert.NotNull(error);
        Assert.Contains(message, error.Message);
        Assert.Empty(unit.ReceivedCalls());
        if (fault == "denied") await versions.DidNotReceive().GetById(chain[1].Id, default);
    }
}
