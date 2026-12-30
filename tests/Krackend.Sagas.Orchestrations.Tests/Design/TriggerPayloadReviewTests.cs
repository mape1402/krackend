namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using NSubstitute;
using Microsoft.Extensions.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;

public sealed class TriggerPayloadReviewTests
{
    [Theory]
    [InlineData("stale")]
    [InlineData("unsupported")]
    [InlineData("missing")]
    [InlineData("incompatible")]
    [InlineData("valid")]
    public async Task ReviewChecksBothTriggerContractsBeforeWritingADraft(string scenario)
    {
        var provider = Id.New();
        var contract = Id.New();
        var version = new SemanticVersion(1, 0, 0);
        TriggerBinding Trigger(string hash) => new()
        {
            Id = Id.New(), IsEnabled = true, TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "order", Version = version,
                SchemaBinding = new SchemaBinding
                {
                    Id = Id.New(), ElementType = ElementType.Orchestration, ContractId = contract,
                    ContractKey = "order", RegistryProviderKey = "registry", RegistryProviderId = provider,
                    ContractVersion = version, Snapshot = new SchemaContractSnapshot
                    {
                        ContentHash = hash, SchemaJson = scenario == "unsupported" ? """{"type":"object","oneOf":[]}""" : """{"type":"object"}""", SchemaFormat = "JsonSchema"
                    }
                }
            }
        };
        var first = Trigger("v1");
        var second = Trigger(scenario == "incompatible" ? "v2" : "v1");
        var left = new StageDefinition { Id = Id.New(), Key = "left", Name = "Left" };
        var right = new StageDefinition { Id = Id.New(), Key = "right", Name = "Right" };
        var end = new StageDefinition { Id = Id.New(), Key = "end", Name = "End" };
        var canonical = new SchemaBindingArtifact(Id.New(), ElementType.Stage, end.Id, contract, "order", version, provider, true)
        {
            RegistryProviderKey = "registry",
            Snapshot = new SchemaContractSnapshotArtifact
            {
                RegistryProviderId = provider.ToString(), RegistryProviderKey = "registry",
                ContractId = contract.ToString(), ContractKey = "order", ContentHash = "v1",
                ContractVersion = scenario == "stale" ? "2.0.0" : "1.0.0",
                SchemaJson = """{"type":"object"}""", SchemaFormat = "JsonSchema"
            }
        };
        var graph = new TriggerPathGraphArtifact([left.Id, right.Id, end.Id],
            [new(left.Id, end.Id), new(right.Id, end.Id)], [new(first.Id, left.Id), new(second.Id, right.Id)])
        {
            Terminals = [new(end.Id, TriggerPathTerminalOutcome.Success)],
            Joins = scenario == "missing" ? [] :
                [new(new(end.Id, TriggerEventPortKind.StageEntered), [left.Id, right.Id], TriggerJoinMode.Exclusive, canonical)]
        };
        var draft = new OrchestrationVersion
        {
            Id = Id.New(), Status = OrchestrationVersionStatus.Draft, Checksum = new Checksum("draft"), CreatedBy = "designer",
            StageDefinitions = [left, right, end], TriggerBindings = [first, second], TriggerPathGraph = graph
        };
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(draft.Id, default).Returns(draft);
        var reviews = Substitute.For<IOrchestrationVersionReviewRepository>();
        reviews.GetPendingForVersion(draft.Id, default).Returns((OrchestrationVersionReview)null!);
        var snapshots = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        snapshots.Build(draft, default).Returns(draft);
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(args => args.Arg<Func<CancellationToken, Task>>()(args.Arg<CancellationToken>()));
        var handler = new RequestOrchestrationVersionReviewCommandHandler(versions, reviews,
            new OrchestrationVersionTransitionPolicy(), snapshots, Substitute.For<IOrchestrationArtifactDslValidationService>(), unit);
        Task Request() => handler.Handle(new RequestOrchestrationVersionReviewCommand(draft.Id.ToString(),
            OrchestrationVersionReviewOperation.Deploy, "designer"), default);
        if (scenario == "valid")
        {
            await Request();
            Assert.Equal(OrchestrationVersionStatus.PendingDeployment, draft.Status);
            await reviews.Received(1).Create(Arg.Any<OrchestrationVersionReview>(), default);
            return;
        }
        else
        {
            var error = await Assert.ThrowsAsync<ArgumentException>(Request);
            Assert.Contains(scenario switch
            {
                "missing" => end.Id.ToString(), "stale" => "canonical", "unsupported" => first.Id.ToString(), _ => right.Id.ToString()
            }, error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(OrchestrationVersionStatus.Draft, draft.Status);
        await unit.DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!, default);
    }

    [Theory]
    [InlineData("mapping")]
    [InlineData("condition")]
    [InlineData("valid")]
    public void ReviewChecksGateMappingsAndSwitchConditionsWithButterMorph(string fault)
    {
        var services = new ServiceCollection();
        services.AddKrackendOrchestrationsRuntimeButterMorph();
        services.AddScoped<OrchestrationArtifactDslValidationService>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validation = scope.ServiceProvider.GetRequiredService<OrchestrationArtifactDslValidationService>();
        var gate = Id.New();
        var branch = Id.New();
        var target = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gate, Id.New(),
            "order", new SemanticVersion(1, 0, 0), Id.New(), true);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact
            { Dsl = fault == "mapping" ? "target {" : "target { Name: $input.Name }" }) { IsEnabled = true };
        var condition = new ExecutionConditionArtifact(EngineType.DSL,
            new DslConditionConfigurationArtifact(new Expression(fault == "condition" ? "(" : "true"))) { IsEnabled = true };
        var draft = new OrchestrationVersion
        {
            Id = Id.New(), CreatedBy = "designer", Checksum = new Checksum("draft"),
            TriggerPathGraph = new TriggerPathGraphArtifact([gate, branch, target],
                [new(gate, branch), new(branch, target)], []),
            NormalizationGates = [new(gate, "normalize", schema, [new("v1", schema, mapping)])],
            SwitchGates = [new(branch, "route", [new(Id.New(), "yes", condition, target, schema)])]
        };
        if (fault == "valid") validation.Validate(draft);
        else
        {
            var error = Assert.Throws<OrchestrationArtifactDslValidationException>(() => validation.Validate(draft));
            Assert.Equal(fault == "mapping" ? "gate:normalize:input:v1:mapping" : "switch:route:option:yes:condition", error.Path);
        }
    }
}
