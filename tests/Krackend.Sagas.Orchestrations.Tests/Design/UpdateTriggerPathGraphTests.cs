namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using NSubstitute;

public sealed class UpdateTriggerPathGraphTests
{
    [Fact]
    public async Task GateEditingValidatesAndPreventsRemovingNodesUsedByTheGraph()
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var builder = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        var version = new OrchestrationVersion { Id = Id.New(), Status = OrchestrationVersionStatus.Draft, Checksum = new Checksum("draft"), CreatedBy = "test" };
        var gateId = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(), "input", new SemanticVersion(1, 0, 0), Id.New(), false);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        var gate = new NormalizationGateArtifact(gateId, "normalize", schema, [new NormalizationInputArtifact("v1", schema, mapping)]);
        var trigger = new TriggerBinding { Id = Id.New(), TriggerChannel = null!, IsEnabled = true };
        version.StageDefinitions = [];
        version.TriggerBindings = [trigger];
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder.BuildForGraphEditing(version, Arg.Any<CancellationToken>()).Returns(version);
        var handler = new UpdateOrchestrationVersionCommandHandler(repository, builder);
        var command = new UpdateOrchestrationVersionCommand(version.Id.ToString(), "", "", "draft", "", "test")
        {
            UpdateNormalizationGates = true, NormalizationGates = [gate], UpdateTriggerPathGraph = true,
            TriggerPathGraph = new TriggerPathGraphArtifact([gateId], [], [new(trigger.Id, gateId)])
        };

        Assert.True(await handler.Handle(command, CancellationToken.None));
        Assert.Single(version.NormalizationGates);
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(command with { UpdateTriggerPathGraph = false, NormalizationGates = [] }, CancellationToken.None));
        Assert.Single(version.NormalizationGates);
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(command with { NormalizationGates = [gate, gate] }, CancellationToken.None));
        version.Status = OrchestrationVersionStatus.Deployed;
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, CancellationToken.None));
        await repository.Received(1).Update(version, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GraphEditingLoadsIncompleteDraftWithoutDeployValidation()
    {
        var triggers = Substitute.For<ITriggerBindingRepository>();
        var stages = Substitute.For<IStageRepository>();
        var tasks = Substitute.For<ITaskRepository>();
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        var stage = new StageDefinition { Id = Id.New(), Key = "unfinished", Name = "Unfinished" };
        var trigger = new TriggerBinding { Id = Id.New(), TriggerChannel = null!, IsEnabled = true };
        var version = new OrchestrationVersion { Id = Id.New(), CreatedBy = "test", Checksum = new Checksum("draft") };
        triggers.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<TriggerBinding>>([trigger]));
        stages.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<StageDefinition>>([stage]));
        tasks.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<TaskDefinition>>([]));
        var builder = new OrchestrationVersionArtifactSnapshotBuilder(triggers,
            Substitute.For<IVariableDefinitionRepository>(), stages, tasks,
            Substitute.For<IParallelGroupRepository>(), Substitute.For<IBranchRuleRepository>(), resolver);

        var snapshot = await builder.BuildForGraphEditing(version);

        Assert.Single(snapshot.StageDefinitions);
        Assert.Empty(snapshot.StageDefinitions[0].TaskDefinitions);
        Assert.Single(snapshot.TriggerBindings);
        await resolver.DidNotReceive().ResolveAsync(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateValidatesSnapshotAndStoresGraphOnlyForDraft()
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var builder = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        var version = new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Status = OrchestrationVersionStatus.Draft,
            Checksum = new Checksum("draft"), CreatedBy = "test"
        };
        var stage = new StageDefinition { Id = Id.New(), Key = "start", Name = "Start" };
        var trigger = new TriggerBinding { Id = Id.New(), TriggerChannel = null!, IsEnabled = true };
        version.StageDefinitions = [stage];
        version.TriggerBindings = [trigger, new TriggerBinding { Id = Id.New(), TriggerChannel = null!, IsEnabled = true }];
        var gate = new NormalizationGateArtifact(Id.New(), "normalize", null!, []);
        version.NormalizationGates = [gate];
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder.BuildForGraphEditing(version, Arg.Any<CancellationToken>()).Returns(version);
        var handler = new UpdateOrchestrationVersionCommandHandler(repository, builder);
        var valid = new TriggerPathGraphArtifact([stage.Id, gate.Id], [new(stage.Id, gate.Id)], [new(trigger.Id, stage.Id)]);
        var command = new UpdateOrchestrationVersionCommand(version.Id.ToString(), "", "", "draft", "", "test")
        { UpdateTriggerPathGraph = true, TriggerPathGraph = valid };

        Assert.True(await handler.Handle(command, CancellationToken.None));
        Assert.Same(valid, version.TriggerPathGraph);
        Assert.Throws<ArgumentException>(() => valid.ValidateReferences([stage.Id, gate.Id],
            version.TriggerBindings.Select(binding => (binding.Id, binding.IsEnabled))));
        await repository.Received(1).Update(version, Arg.Any<CancellationToken>());

        var unknown = Id.New();
        var invalid = command with { TriggerPathGraph = new TriggerPathGraphArtifact([unknown], [], [new(trigger.Id, unknown)]) };
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(invalid, CancellationToken.None));
        Assert.Same(valid, version.TriggerPathGraph);
        version.Status = OrchestrationVersionStatus.Deployed;
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, CancellationToken.None));
        await repository.Received(1).Update(version, Arg.Any<CancellationToken>());
    }
}
