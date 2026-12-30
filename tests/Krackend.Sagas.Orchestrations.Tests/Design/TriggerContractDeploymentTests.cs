namespace Krackend.Sagas.Orchestrations.Tests.Design;

using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

public sealed class TriggerContractDeploymentTests
{
    private static readonly SemanticVersion Version = new(1, 0, 0);
    private const string Number = """{"type":"number","minimum":3,"maximum":7}""";
    private const string Integer = """{"type":"integer","minimum":3,"maximum":7}""";

    [Theory]
    [InlineData(Number, "5", true)]
    [InlineData(Number, "5.0", true)]
    [InlineData(Number, "5.5", true)]
    [InlineData(Number, "5e0", true)]
    [InlineData(Number, "55e-1", true)]
    [InlineData(Number, "2.999999999999999999999999999999999", false)]
    [InlineData(Number, "7.000000000000000000000000000000001", false)]
    [InlineData(Number, "8e0", false)]
    [InlineData(Integer, "5.0", true)]
    [InlineData(Integer, "50e-1", true)]
    [InlineData(Integer, "5.5", false)]
    [InlineData("""{"type":"number","minimum":-7.5,"maximum":-3.25}""", "-5.0", true)]
    [InlineData("""{"type":"number","minimum":-7.5,"maximum":-3.25}""", "-3.249999999999999999999999999999", false)]
    [InlineData("""{"type":"integer","minimum":9007199254740993,"maximum":9007199254740993}""", "9007199254740993", true)]
    [InlineData("""{"type":"integer","minimum":9007199254740993,"maximum":9007199254740993}""", "9007199254740992", false)]
    [InlineData("""{"type":"number","minimum":3}""", "1e1000000", true)]
    [InlineData("""{"type":"number","maximum":7}""", "1e1000000", false)]
    [InlineData("""{"type":"integer"}""", "0.000e-999999999999999999999999", true)]
    [InlineData("""{"type":"object","properties":{"values":{"type":"array","items":{"type":"number","minimum":3,"maximum":7}}},"required":["values"]}""", """{"values":[5.5,5e0]}""", true)]
    [InlineData("""{"type":"object","properties":{"values":{"type":"array","items":{"type":"number","minimum":3,"maximum":7}}},"required":["values"]}""", """{"values":[5.5,2.5]}""", false)]
    public async Task AContractAcceptedByProductionReviewPreservesNumericSemanticsAtRuntime(string jsonSchema, string json, bool accepted)
    {
        var schema = Binding(jsonSchema);
        var stage = Stage("number");
        var trigger = new TriggerBinding
        {
            Id = Id.New(), Key = "numbers", IsEnabled = true, TriggerType = TriggerType.Event,
            TriggerChannel = new EventTriggerChannel { Topic = "numbers", Version = Version, SchemaBinding = schema }
        };
        var graph = new TriggerPathGraphArtifact([stage.Id], [], [new(trigger.Id, stage.Id)])
        { Terminals = [new(stage.Id, TriggerPathTerminalOutcome.Success)] };
        var draft = Draft(graph, [stage], [trigger]);
        await Review(draft);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, draft.Status);
        var migrated = new DefaultOrchestrationArtifactMigrator().Migrate(Project(draft));
        var frozen = migrated.TriggerBindings.Single().TriggerChannel.SchemaBinding;
        using var provider = new ServiceCollection().AddKrackendOrchestrationsRuntimeButterMorph().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IOrchestrationSchemaSnapshotValidator>();
        var payload = JsonNode.Parse(json)!;
        var original = payload.ToJsonString();
        foreach (var phase in new[] { "GateInput", "GateOutput" })
        {
            var result = await validator.ValidateAsync(frozen, payload, phase);
            Assert.True(result.Succeeded == accepted, $"{phase}: {result.ErrorCode}: {result.ErrorMessage}");
            Assert.Equal(original, payload.ToJsonString());
        }
    }

    [Theory]
    [InlineData("parallel", false, false)]
    [InlineData("independent-switch", false, false)]
    [InlineData("switch", true, false)]
    [InlineData("converged", true, false)]
    [InlineData("parallel", false, true)]
    [InlineData("independent-switch", false, true)]
    [InlineData("switch", true, true)]
    [InlineData("converged", true, true)]
    public async Task CallableResultsRejectSimultaneousLeavesAndPreserveExclusiveAlternatives(string mode, bool accepted, bool prepareDiagnostics)
    {
        var schema = Binding("""{"type":"object"}""");
        var frozen = OrchestrationArtifactPayloadFactory.MapSchemaBinding(schema, true);
        TaskDefinition Work(string key) => new()
        {
            Id = Id.New(), Key = key, Name = key, IsEnabled = true, Kind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            Configuration = new MessagingTaskConfiguration
            { Topic = key, Version = Version, RequestSchemaBinding = schema, ResponseSchemaBinding = schema }
        };
        var a = Work("a"); var b = Work("b"); var c = Work("c");
        var stage = Stage("work", mode == "independent-switch" ? [a, b, c] : [a, b]);
        var stages = new List<StageDefinition> { stage };
        var end = Stage("result");
        var gate = Id.New(); var entry = Id.New();
        var nodes = new List<Id> { stage.Id, a.Id, b.Id };
        var edges = new List<TriggerPathEdgeArtifact>();
        IReadOnlyList<SwitchGateArtifact> switches = [];
        if (mode is "switch" or "independent-switch")
        {
            // The switch runs after an empty entry scope. Each alternative opens
            // its own task scope; a containing stage cannot finish before its
            // children and simultaneously supply their prerequisite gate.
            stage.TaskDefinitions = [];
            var aScope = Stage("scope-a", a);
            var bScope = Stage("scope-b", b);
            var cScope = Stage("scope-c", c);
            stages.Add(aScope); stages.Add(bScope);
            nodes.Add(aScope.Id); nodes.Add(bScope.Id);
            nodes.Add(gate);
            edges.Add(new(stage.Id, gate));
            edges.Add(new(aScope.Id, a.Id)); edges.Add(new(bScope.Id, b.Id));
            var left = mode == "switch" ? aScope.Id : bScope.Id;
            var right = mode == "switch" ? bScope.Id : cScope.Id;
            if (mode == "independent-switch")
            {
                stages.Add(cScope); nodes.Add(cScope.Id); nodes.Add(c.Id);
                edges.Add(new(cScope.Id, c.Id)); edges.Add(new(stage.Id, aScope.Id));
            }
            edges.Add(new(gate, left)); edges.Add(new(gate, right));
            ExecutionConditionArtifact Condition(string expression) => new(EngineType.DSL,
                new DslConditionConfigurationArtifact(new Expression(expression))) { IsEnabled = true };
            switches = [new(gate, "choice", [new(Id.New(), "left", Condition("true"), left, frozen),
                new(Id.New(), "right", Condition("false"), right, frozen)])];
        }
        else { edges.Add(new(stage.Id, a.Id)); edges.Add(new(stage.Id, b.Id)); }
        var graph = new TriggerPathGraphArtifact(nodes, edges, [])
        {
            CallableEntries = [new(entry, stage.Id, frozen, frozen, [Id.New()])],
            Terminals = (mode == "independent-switch" ? new[] { a.Id, b.Id, c.Id } : new[] { a.Id, b.Id })
                .Select(id => new TriggerPathTerminalArtifact(id, TriggerPathTerminalOutcome.Success)).ToArray()
        };
        if (mode == "converged") graph = graph with
        {
            Nodes = [.. nodes, end.Id], Edges = [.. edges, new(a.Id, end.Id), new(b.Id, end.Id)],
            Terminals = [new(end.Id, TriggerPathTerminalOutcome.Success)],
            Joins = [new(new(end.Id, TriggerEventPortKind.StageEntered), [a.Id, b.Id], TriggerJoinMode.AllActive, frozen, a.Id)]
        };
        var draft = Draft(graph, mode == "converged" ? [.. stages, end] : stages.ToArray(), []);
        draft.SwitchGates = switches;
        var error = await Record.ExceptionAsync(() => Review(draft, prepareDiagnostics));
        if (accepted)
        {
            Assert.Null(error);
            Assert.Equal(OrchestrationVersionStatus.PendingDeployment, draft.Status);
            Assert.NotNull(new DefaultOrchestrationArtifactMigrator().Migrate(Project(draft)));
        }
        else
        {
            Assert.IsType<ArgumentException>(error);
            Assert.Contains("multiple successful terminals", error.Message);
            Assert.Equal(OrchestrationVersionStatus.Draft, draft.Status);
            var runtimeError = Assert.Throws<ArgumentException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(Project(draft)));
            Assert.Contains("multiple successful terminals", runtimeError.Message);
        }
    }

    private static SchemaBinding Binding(string json) => new()
    {
        Id = Id.New(), ElementType = ElementType.Orchestration, ContractId = Id.New(), ContractKey = "contract",
        ContractVersion = Version, RegistryProviderId = Id.New(), RegistryProviderKey = "registry",
        Snapshot = new SchemaContractSnapshot { SchemaFormat = "JsonSchema", SchemaJson = json, ContentHash = "frozen" }
    };

    private static StageDefinition Stage(string key, params TaskDefinition[] tasks) => new()
    { Id = Id.New(), Key = key, Name = key, IsEnabled = true, TaskDefinitions = tasks.ToList() };

    private static OrchestrationVersion Draft(TriggerPathGraphArtifact graph, StageDefinition[] stages, TriggerBinding[] triggers) => new()
    {
        Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = Version, Checksum = new Checksum("frozen"),
        Status = OrchestrationVersionStatus.Draft, CreatedBy = "designer", StageDefinitions = stages.ToList(), TriggerBindings = triggers.ToList(),
        TriggerPathGraph = graph
    };

    private static OrchestrationArtifact Project(OrchestrationVersion draft) => JsonSerializer.Deserialize<OrchestrationArtifact>(
        new OrchestrationArtifactPayloadFactory().CreatePayloadJson(new OrchestrationDefinition
        { Id = draft.OrchestrationDefinitionId, Key = "contract-test", Name = "Contract test", Domain = "test", CreatedBy = "designer" }, draft))!;

    private static async Task Review(OrchestrationVersion draft, bool prepareDiagnostics = false)
    {
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(draft.Id, default).Returns(draft);
        IOrchestrationVersionArtifactSnapshotBuilder snapshots = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        snapshots.Build(draft, default).Returns(draft);
        if (prepareDiagnostics)
        {
            // Exercise owned snapshot preparation and the diagnostic Request path
            // with the existing graph contracts; registry I/O stays substituted.
            var triggers = Substitute.For<ITriggerBindingRepository>();
            triggers.GetAll(draft.Id, default).Returns(draft.TriggerBindings);
            var stages = Substitute.For<IStageRepository>();
            stages.GetAll(draft.Id, default).Returns(draft.StageDefinitions);
            var tasks = Substitute.For<ITaskRepository>();
            foreach (var stage in draft.StageDefinitions)
                tasks.GetAll(stage.Id, default).Returns(stage.TaskDefinitions);
            var variables = Substitute.For<IVariableDefinitionRepository>();
            variables.GetAll(draft.Id, default).Returns(Array.Empty<VariableDefinition>());
            var groups = Substitute.For<IParallelGroupRepository>();
            groups.GetAll(Arg.Any<Id>(), default).Returns(Array.Empty<ParallelGroupDefinition>());
            var branches = Substitute.For<IBranchRuleRepository>();
            branches.GetAll(Arg.Any<Id>(), default).Returns(Array.Empty<BranchRuleDefinition>());
            snapshots = new OrchestrationVersionArtifactSnapshotBuilder(triggers, variables, stages,
                tasks, groups, branches, Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>());
        }
        var reviews = Substitute.For<IOrchestrationVersionReviewRepository>();
        reviews.GetPendingForVersion(draft.Id, default).Returns((OrchestrationVersionReview)null!);
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task>>()(call.Arg<CancellationToken>()));
        using var provider = new ServiceCollection().AddKrackendOrchestrationsRuntimeButterMorph()
            .AddScoped<OrchestrationArtifactDslValidationService>().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var handler = new RequestOrchestrationVersionReviewCommandHandler(versions, reviews,
            new OrchestrationVersionTransitionPolicy(), snapshots,
            scope.ServiceProvider.GetRequiredService<OrchestrationArtifactDslValidationService>(), unit);
        var command = new RequestOrchestrationVersionReviewCommand(draft.Id.ToString(),
            OrchestrationVersionReviewOperation.Deploy, "designer");
        if (prepareDiagnostics)
        {
            var outcome = await ((Pelican.Mediator.IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand,
                OrchestrationVersionReviewResult<string>>)handler).Handle(new(command), default);
            Assert.True(outcome.SnapshotPreparationPerformed);
        }
        else await handler.Handle(command, default);
    }
}
