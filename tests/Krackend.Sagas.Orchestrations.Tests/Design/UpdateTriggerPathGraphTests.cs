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
        version.TriggerBindings = [trigger];
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder.Build(version, Arg.Any<CancellationToken>()).Returns(version);
        var handler = new UpdateOrchestrationVersionCommandHandler(repository, builder);
        var valid = new TriggerPathGraphArtifact([stage.Id], [], [new(trigger.Id, stage.Id)]);
        var command = new UpdateOrchestrationVersionCommand(version.Id.ToString(), "", "", "draft", "", "test")
        { UpdateTriggerPathGraph = true, TriggerPathGraph = valid };

        Assert.True(await handler.Handle(command, CancellationToken.None));
        Assert.Same(valid, version.TriggerPathGraph);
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
