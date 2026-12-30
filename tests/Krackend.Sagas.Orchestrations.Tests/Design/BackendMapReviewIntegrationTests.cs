namespace Krackend.Sagas.Orchestrations.Tests.Design;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using DesignSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;

public sealed class BackendMapReviewIntegrationTests
{
    [Theory]
    [InlineData("valid", "")]
    [InlineData("missing", "ownership has changed")]
    [InlineData("ownership", "ownership has changed")]
    [InlineData("ambiguous", "exactly one map provider")]
    [InlineData("version", "does not match the node contract")]
    [InlineData("role", "incorrect command role")]
    [InlineData("contract", "Child command contract mismatch")]
    [InlineData("unlinked-child", "Child command inventory mismatch")]
    public async Task ReviewFreezesLinkedParentAndChildOnlyAfterInventoryAndContractValidation(string fault, string message)
    {
        var version = new SemanticVersion(1, 0, 0);
        var providerId = Id.New();
        var contractId = Id.New();
        var inventory = new BackendMapEntry(new(Guid.NewGuid(), "reserve", "1.0.0", "inventory"),
            new(Guid.NewGuid(), "sales", "1.0.0", "domain"), null);
        var link = new BackendMapBinding("command", inventory);
        SchemaBinding Binding(SchemaContractKind role) => new()
        {
            Id = Id.New(), ElementType = ElementType.Orchestration, ContractId = contractId,
            ContractKey = "reserve", ContractVersion = version, ContractKind = role,
            RegistryProviderId = providerId, RegistryProviderKey = "knowl", BackendMap = link,
            Snapshot = new DesignSnapshot
            {
                ContractId = contractId.ToString(), ContractKey = "reserve", ContractVersion = "1.0.0", ContractKind = role,
                RegistryProviderId = providerId.ToString(), RegistryProviderKey = "knowl",
                ContentHash = "payload", SchemaFormat = "JsonSchema", SchemaJson = """{"type":"object"}"""
            }
        };
        var request = Binding(SchemaContractKind.CommandRequest);
        var result = Binding(SchemaContractKind.CommandResponse);
        var requestArtifact = OrchestrationArtifactPayloadFactory.MapSchemaBinding(request, true);
        var resultArtifact = OrchestrationArtifactPayloadFactory.MapSchemaBinding(result, true);
        var parent = new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = version, Checksum = new Checksum("parent-pin"),
            CreatedBy = "designer", Status = OrchestrationVersionStatus.Draft
        };
        var child = new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = version, Checksum = new Checksum("child-pin"),
            CreatedBy = "designer", Status = OrchestrationVersionStatus.Deployed
        };
        var task = new TaskDefinition
        {
            Id = Id.New(), Key = "call", Name = "Call", IsEnabled = true, Kind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "reserve", Version = version, RequestSchemaBinding = request, ResponseSchemaBinding = result
            }
        };
        var parentStage = new StageDefinition { Id = Id.New(), Key = "parent", Name = "Parent", TaskDefinitions = [task] };
        var childStage = new StageDefinition { Id = Id.New(), Key = "child", Name = "Child" };
        var childEntry = new CallableEntryArtifact(Id.New(), childStage.Id, requestArtifact, resultArtifact,
            [parent.OrchestrationDefinitionId]);
        childEntry = fault switch
        {
            "role" => childEntry with { Request = requestArtifact with { ContractKind = SchemaContractKind.CommandResponse } },
            "contract" => childEntry with { Result = resultArtifact with { Snapshot = resultArtifact.Snapshot with { ContentHash = "other" } } },
            "unlinked-child" => childEntry with { Result = resultArtifact with { BackendMap = null } },
            _ => childEntry
        };
        child.TriggerPathGraph = new([childStage.Id], [], [])
        {
            CallableEntries = [childEntry], Terminals = [new(childStage.Id, TriggerPathTerminalOutcome.Success)]
        };
        parent.TriggerPathGraph = new([parentStage.Id, task.Id], [new(parentStage.Id, task.Id)], [])
        {
            CallableEntries = [new(Id.New(), parentStage.Id, requestArtifact, resultArtifact, [Id.New()])],
            Calls = [new(task.Id, child.OrchestrationDefinitionId, child.Id, version, "child-pin", childEntry.Id)],
            Terminals = [new(task.Id, TriggerPathTerminalOutcome.Success)]
        };
        if (fault == "version") request.ContractVersion = new SemanticVersion(2, 0, 0);

        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("command", "reserve", "1.0.0", "inventory", Arg.Any<CancellationToken>())
            .Returns(fault switch
            {
                "missing" => null,
                "ownership" => inventory with { Context = inventory.Context with { Id = Guid.NewGuid() } },
                _ => inventory
            });
        var schemaResolver = new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>(),
            fault == "ambiguous" ? [lookup, lookup] : [lookup]);
        var stages = Substitute.For<IStageRepository>();
        stages.GetAll(parent.Id, Arg.Any<CancellationToken>()).Returns([parentStage]);
        stages.GetAll(child.Id, Arg.Any<CancellationToken>()).Returns([childStage]);
        var tasks = Substitute.For<ITaskRepository>();
        tasks.GetAll(parentStage.Id, Arg.Any<CancellationToken>()).Returns([task]);
        var snapshots = new OrchestrationVersionArtifactSnapshotBuilder(Substitute.For<ITriggerBindingRepository>(),
            Substitute.For<IVariableDefinitionRepository>(), stages, tasks, Substitute.For<IParallelGroupRepository>(),
            Substitute.For<IBranchRuleRepository>(), schemaResolver);
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(parent.Id, Arg.Any<CancellationToken>()).Returns(parent);
        versions.GetById(child.Id, Arg.Any<CancellationToken>()).Returns(child);
        var reviews = Substitute.For<IOrchestrationVersionReviewRepository>();
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(args => args.Arg<Func<CancellationToken, Task>>()(args.Arg<CancellationToken>()));
        var policy = Substitute.For<IOrchestrationCallPolicy>();
        policy.MaximumDepth.Returns(5);
        policy.CanReferenceAsync("designer", parent.OrchestrationDefinitionId, child.OrchestrationDefinitionId, child.Id,
            Arg.Any<CancellationToken>()).Returns(true);
        var services = new ServiceCollection();
        services.AddKrackendOrchestrationsRuntimeButterMorph();
        services.AddScoped<OrchestrationArtifactDslValidationService>();
        using var container = services.BuildServiceProvider();
        using var scope = container.CreateScope();
        var handler = new RequestOrchestrationVersionReviewCommandHandler(versions, reviews, new OrchestrationVersionTransitionPolicy(),
            snapshots, scope.ServiceProvider.GetRequiredService<OrchestrationArtifactDslValidationService>(), unit, policy);
        var error = await Record.ExceptionAsync(() => handler.Handle(new(parent.Id.ToString(),
            OrchestrationVersionReviewOperation.Deploy, "designer"), default));
        if (fault != "valid")
        {
            Assert.NotNull(error);
            Assert.Contains(message, error.Message, StringComparison.Ordinal);
            Assert.Equal(OrchestrationVersionStatus.Draft, parent.Status);
            await unit.DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!, default);
            await reviews.DidNotReceiveWithAnyArgs().Create(default!, default);
            return;
        }
        Assert.Null(error);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, parent.Status);
        await reviews.Received(1).Create(Arg.Is<OrchestrationVersionReview>(review => review.OrchestrationVersionId == parent.Id), default);
        var definition = new OrchestrationDefinition { Id = parent.OrchestrationDefinitionId, Key = "parent", Name = "Parent", Domain = "sales", CreatedBy = "designer" };
        var artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, parent))!;
        Assert.Equal(link, Assert.Single(artifact.TriggerPathGraph.CallableEntries).Request.BackendMap);
        var taskArtifact = Assert.Single(Assert.Single(artifact.StageDefinitions).TaskDefinitions);
        Assert.Equal(link, Assert.IsType<MessagingTaskConfigurationArtifact>(taskArtifact.Configuration).RequestSchemaBinding.BackendMap);
        await lookup.Received().FindAsync("command", "reserve", "1.0.0", "inventory", Arg.Any<CancellationToken>());
    }
}
