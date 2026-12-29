using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

/// <summary>Checks that explicit ownership transfers update only the target definition and attributed owner team.</summary>
public sealed class OrchestrationOwnershipTransferHandlerTests
{
    [Fact]
    public async Task TransferChangesOwnerToActiveTeamAndRecordsActor()
    {
        var id = Id.New();
        var oldTeam = Id.New();
        var newTeam = Id.New();
        var definition = new OrchestrationDefinition { Id = id, Key = "orders", Name = "Orders",
            CreatedBy = "creator", OwnerTeamId = oldTeam };
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(id, Arg.Any<CancellationToken>()).Returns(definition);
        var teams = Substitute.For<ITeamRepository>();
        teams.GetById(newTeam, Arg.Any<CancellationToken>())
            .Returns(new Team { Id = newTeam, Key = "operations", DisplayName = "Operations", IsActive = true });

        var result = await new TransferOrchestrationOwnershipCommandHandler(definitions, teams)
            .Handle(new TransferOrchestrationOwnershipCommand(id.ToString(), newTeam.ToString(), "operator"), default);

        Assert.True(result);
        Assert.Equal(newTeam, definition.OwnerTeamId);
        Assert.Equal("Operations", definition.OwnerTeamDisplayName);
        Assert.Equal("operator", definition.UpdatedBy);
        await definitions.Received(1).Update(definition, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DisabledDestinationDoesNotChangeOwner()
    {
        var id = Id.New();
        var oldTeam = Id.New();
        var newTeam = Id.New();
        var definition = new OrchestrationDefinition { Id = id, Key = "orders", Name = "Orders",
            CreatedBy = "creator", OwnerTeamId = oldTeam };
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(id, Arg.Any<CancellationToken>()).Returns(definition);
        var teams = Substitute.For<ITeamRepository>();
        teams.GetById(newTeam, Arg.Any<CancellationToken>())
            .Returns(new Team { Id = newTeam, Key = "operations", DisplayName = "Operations", IsActive = false });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new TransferOrchestrationOwnershipCommandHandler(definitions, teams)
                .Handle(new TransferOrchestrationOwnershipCommand(id.ToString(), newTeam.ToString(), "operator"), default));

        Assert.Equal(oldTeam, definition.OwnerTeamId);
        await definitions.DidNotReceive().Update(Arg.Any<OrchestrationDefinition>(), Arg.Any<CancellationToken>());
    }
}
