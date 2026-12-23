using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Actual draft cloning with owned default preparation and explicit legacy compatibility.</summary>
public sealed class CreateVersionPreparationIsolationTests
{
    [Fact]
    public async Task CloneDoesNotHydrateOrResolveTheRepositorySourceInPlace()
    {
        var fixture = new Fixture();
        var rootStages = fixture.Source.StageDefinitions;
        var rootTriggers = fixture.Source.TriggerBindings;
        var id = await fixture.Create();
        Assert.Same(rootStages, fixture.Source.StageDefinitions);
        Assert.Same(rootTriggers, fixture.Source.TriggerBindings);
        Assert.Null(fixture.Configuration.RequestSchemaBinding.Snapshot);
        var target = Assert.Single(fixture.CreatedTasks);
        var configuration = Assert.IsType<MessagingTaskConfiguration>(target.Configuration);
        Assert.NotSame(fixture.Configuration, configuration);
        Assert.Equal("clone-provider-snapshot", configuration.RequestSchemaBinding.Snapshot!.ContentHash);
        Assert.NotEqual(fixture.Task.Id, target.Id);
        Assert.Equal(id, fixture.CreatedVersion!.Id.ToString());
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.CreatedVersion.Status);
        Assert.Null(fixture.CreatedVersion.Version);
        Assert.Equal(1, fixture.ProviderCalls);
    }

    [Fact]
    public async Task CloneTargetMutationDoesNotChangeRepositoryConfiguration()
    {
        var fixture = new Fixture();
        await fixture.Create();
        var target = Assert.IsType<MessagingTaskConfiguration>(Assert.Single(fixture.CreatedTasks).Configuration);
        target.Topic = "Orders.CloneOnly";
        target.RequestSchemaBinding.ContractKey = "Clone.Only";
        Assert.Equal("Orders.Command", fixture.Configuration.Topic);
        Assert.Equal("Orders.Request", fixture.Configuration.RequestSchemaBinding.ContractKey);
        Assert.Null(fixture.Configuration.RequestSchemaBinding.Snapshot);
    }

    [Fact]
    public async Task ClonePartialResolutionFailureDoesNotLeakEarlierSnapshotToRepository()
    {
        var fixture = new Fixture(secondTask: true);
        fixture.FailSecondResolution = true;
        var rootStages = fixture.Source.StageDefinitions;
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Create());
        Assert.Equal(2, fixture.ProviderCalls);
        Assert.Null(fixture.Configuration.RequestSchemaBinding.Snapshot);
        Assert.Same(rootStages, fixture.Source.StageDefinitions);
        Assert.Empty(fixture.CreatedTasks);
        // The unit-of-work callback is substituted. This is not a database rollback assertion.
        Assert.NotNull(fixture.CreatedVersion);
    }

    [Theory]
    [InlineData("success")] [InlineData("failure")] [InlineData("cancelled")]
    public async Task CapableBuilderIsPreparedOnceAndNeverRetriedThroughBuild(string outcome)
    {
        var fixture = new Fixture();
        var builder = Substitute.For<IOrchestrationVersionArtifactPreparationBuilder>();
        builder.Prepare(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call => outcome switch
        {
            "failure" => Task.FromException<OrchestrationVersionArtifactPreparation>(new InvalidOperationException("Fixture preparation failure.")),
            "cancelled" => Task.FromCanceled<OrchestrationVersionArtifactPreparation>(new CancellationToken(true)),
            _ => Task.FromResult(new OrchestrationVersionArtifactPreparation(fixture.Graph(), [], true))
        });
        if (outcome == "success") Assert.False(string.IsNullOrWhiteSpace(await fixture.Create(builder)));
        else if (outcome == "failure") await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Create(builder));
        else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Create(builder));
        await builder.Received(1).Prepare(fixture.Source, Arg.Any<CancellationToken>());
        await builder.DidNotReceiveWithAnyArgs().Build(default!, default);
    }

    [Fact]
    public async Task LegacyCustomBuilderKeepsItsSingleBuildAndOriginalMutationContract()
    {
        var fixture = new Fixture();
        var builder = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        builder.Build(fixture.Source, Arg.Any<CancellationToken>()).Returns(fixture.Graph());
        await fixture.Create(builder);
        await builder.Received(1).Build(fixture.Source, Arg.Any<CancellationToken>());
        // A legacy builder is not relabeled as owned preparation; its existing aliases are preserved.
        Assert.Same(fixture.Configuration, Assert.Single(fixture.CreatedTasks).Configuration);
        Assert.Equal(0, fixture.ProviderCalls);
    }

    [Fact]
    public async Task FirstDraftWithoutPreviousVersionDoesNotInvokeAnyBuilder()
    {
        var fixture = new Fixture();
        fixture.Versions.GetLatestByOrchestrationDefinitionId(Arg.Any<Id>(), Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns((OrchestrationVersion)null!);
        var builder = Substitute.For<IOrchestrationVersionArtifactPreparationBuilder>();
        Assert.False(string.IsNullOrWhiteSpace(await fixture.Create(builder)));
        await builder.DidNotReceiveWithAnyArgs().Prepare(default!, default);
        await builder.DidNotReceiveWithAnyArgs().Build(default!, default);
        Assert.Empty(fixture.CreatedTasks);
        Assert.Equal(OrchestrationVersionStatus.Draft, fixture.CreatedVersion!.Status);
    }

    private sealed class Fixture
    {
        internal readonly IOrchestrationVersionRepository Versions = Substitute.For<IOrchestrationVersionRepository>();
        private readonly IStageRepository _stages = Substitute.For<IStageRepository>();
        private readonly ITaskRepository _tasks = Substitute.For<ITaskRepository>();
        private readonly IParallelGroupRepository _groups = Substitute.For<IParallelGroupRepository>();
        private readonly IBranchRuleRepository _branches = Substitute.For<IBranchRuleRepository>();
        private readonly ITriggerBindingRepository _triggers = Substitute.For<ITriggerBindingRepository>();
        private readonly IVariableDefinitionRepository _variables = Substitute.For<IVariableDefinitionRepository>();
        private readonly IControlPlaneUnitOfWork _unit = Substitute.For<IControlPlaneUnitOfWork>();
        private readonly OrchestrationVersionArtifactSnapshotBuilder _builder;
        internal readonly OrchestrationVersion Source = new() { Id = Id.New(), OrchestrationDefinitionId = Id.New(),
            Version = new SemanticVersion(1, 2, 3), Checksum = new Checksum("source"), CreatedBy = "fixture", Status = OrchestrationVersionStatus.Deployed };
        internal readonly MessagingTaskConfiguration Configuration = new() { Topic = "Orders.Command", RequestSchemaBinding = Binding("Orders.Request") };
        internal readonly TaskDefinition Task;
        private readonly StageDefinition _stage;
        private readonly List<TaskDefinition> _sourceTasks;
        internal readonly List<TaskDefinition> CreatedTasks = [];
        internal OrchestrationVersion? CreatedVersion;
        internal int ProviderCalls;
        internal bool FailSecondResolution;
        internal Fixture(bool secondTask = false)
        {
            _stage = new() { Id = Id.New(), OrchestrationVersionId = Source.Id, Key = "Send", Name = "Send", IsEnabled = true };
            Task = new() { Id = Id.New(), StageDefinitionId = _stage.Id, Key = "First", Name = "First", Order = 1,
                IsEnabled = true, Kind = TaskKind.Messaging, Configuration = Configuration };
            _sourceTasks = [Task];
            if (secondTask) _sourceTasks.Add(new() { Id = Id.New(), StageDefinitionId = _stage.Id, Key = "Second", Name = "Second", Order = 2,
                IsEnabled = true, Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "Orders.Second", RequestSchemaBinding = Binding("Orders.Second") } });
            Versions.GetLatestByOrchestrationDefinitionId(Source.OrchestrationDefinitionId, Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Source);
            Versions.Create(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call => { CreatedVersion = call.Arg<OrchestrationVersion>(); return System.Threading.Tasks.Task.CompletedTask; });
            _unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>()).Returns(async call =>
                await call.Arg<Func<CancellationToken, Task>>()(call.Arg<CancellationToken>()));
            _tasks.Create(Arg.Any<TaskDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { CreatedTasks.Add(call.Arg<TaskDefinition>()); return System.Threading.Tasks.Task.CompletedTask; });
            _stages.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns([_stage]);
            _tasks.GetAll(_stage.Id, Arg.Any<CancellationToken>()).Returns(_sourceTasks);
            _groups.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ParallelGroupDefinition>());
            _branches.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<BranchRuleDefinition>());
            _variables.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns(Array.Empty<VariableDefinition>());
            _triggers.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns([new TriggerBinding { Id = Id.New(), OrchestrationVersionId = Source.Id,
                Key = "Start", IsEnabled = true, TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "Orders.Created" } }]);
            var catalog = Substitute.For<ISchemaContractResolverCatalog>(); var provider = Substitute.For<ISchemaContractResolver>();
            catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
            provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                ProviderCalls++; var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
                return FailSecondResolution && reference.ContractKey == "Orders.Second"
                    ? SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Invalid, "Fixture rejection.")
                    : SchemaContractResolutionResult.Resolved(new Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
                    { Reference = reference, ContentHash = "clone-provider-snapshot", SchemaFormat = "json-schema", SchemaJson = "{\"type\":\"object\"}" });
            });
            _builder = new(_triggers, _variables, _stages, _tasks, _groups, _branches, new OrchestrationSchemaBindingSnapshotResolver(catalog));
        }
        internal Task<string> Create(IOrchestrationVersionArtifactSnapshotBuilder? builder = null)
            => new CreateOrchestrationVersionCommandHandler(Versions, _stages, _tasks, _groups, _branches, _triggers, _variables, builder ?? _builder, _unit)
                .Handle(new(Source.OrchestrationDefinitionId.ToString(), "", OrchestrationVersionStatus.Draft, "", "", "", "", "fixture"), CancellationToken.None);
        internal OrchestrationVersion Graph()
        {
            Source.StageDefinitions = [_stage]; _stage.TaskDefinitions = _sourceTasks;
            Source.TriggerBindings = [new() { Key = "Start", IsEnabled = true, TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "Orders.Created" } }];
            return Source;
        }
        private static SchemaBinding Binding(string key) => new() { ElementType = ElementType.Task, ContractId = Id.New(), ContractKey = key,
            ContractVersion = new SemanticVersion(1, 0, 0), ContractKind = SchemaContractKind.CommandRequest, RegistryProviderKey = "fixture" };
    }
}
