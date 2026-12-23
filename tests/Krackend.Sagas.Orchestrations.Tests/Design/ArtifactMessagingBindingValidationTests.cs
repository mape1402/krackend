using FluentValidation;
using Krackend.Sagas.Orchestrations.Contracts.Events;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Exercises persisted bindings through the real artifact snapshot boundary.</summary>
public sealed class ArtifactMessagingBindingValidationTests
{
    /// <summary>Rejects legacy malformed topics before schema resolution or artifact creation.</summary>
    [Theory]
    [InlineData(0, "", "BindingRequired")]
    [InlineData(1, "", "BindingRequired")]
    [InlineData(2, "", "BindingRequired")]
    [InlineData(3, "", "BindingRequired")]
    [InlineData(4, "", "BindingRequired")]
    [InlineData(0, "Orders\nCreated", "BindingControlCharacter")]
    [InlineData(1, "Orders\tCreated", "BindingControlCharacter")]
    [InlineData(2, "Orders\0Undo", "BindingControlCharacter")]
    [InlineData(3, "Orders\rUndo", "BindingControlCharacter")]
    [InlineData(4, "Orders\u007fUndo", "BindingControlCharacter")]
    public async Task MalformedPersistedTopicsCannotProduceAnArtifact(int location, string topic, string code)
    {
        var version = VersionWithBinding(location, topic);
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        var builder = Builder(version, resolver);

        var error = await Assert.ThrowsAsync<ValidationException>(() => builder.Build(version));

        Assert.Contains(error.Errors, failure => failure.PropertyName == PathFor(location) && failure.ErrorCode == code);
        Assert.Contains(PathFor(location), error.Message);
        Assert.Empty(resolver.ReceivedCalls());
        Assert.Equal(OrchestrationVersionStatus.Draft, version.Status);
    }

    /// <summary>Reports every malformed enabled binding rather than stopping at the first field.</summary>
    [Fact]
    public async Task MultipleInvalidStoredFieldsReturnActionableDiagnostics()
    {
        var version = VersionWithBinding(0, "Orders\nCreated");
        version.StageDefinitions[0].TaskDefinitions[0].Configuration = Messaging("");
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();

        var error = await Assert.ThrowsAsync<ValidationException>(() => Builder(version, resolver).Build(version));

        Assert.Equal(2, error.Errors.Count());
        Assert.Contains(error.Errors, failure => failure.PropertyName == PathFor(0) && failure.ErrorCode == "BindingControlCharacter");
        Assert.Contains(error.Errors, failure => failure.PropertyName == PathFor(1) && failure.ErrorCode == "BindingRequired");
        Assert.Empty(resolver.ReceivedCalls());
    }

    /// <summary>Does not activate validation for elements that are disabled along with their parent.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task DisabledBindingsDoNotBlockValidEnabledWork(int location)
    {
        var version = VersionWithBinding(location, "Orders\nCreated");
        if (location is 0 or 3)
        {
            version.TriggerBindings[0].IsEnabled = false;
            version.TriggerBindings.Add(Trigger("Orders.Created"));
        }
        else if (location == 4)
        {
            version.CompensationPlan.StageDefinitions[0].IsEnabled = false;
        }
        else
        {
            version.StageDefinitions[0].IsEnabled = false;
            version.StageDefinitions.Add(new StageDefinition { Key = "Other", Name = "Other", TaskDefinitions = [CreateTask("Orders.Created")] });
        }

        await AssertAccepted(version);
    }

    /// <summary>Ignores disabled tasks while retaining enabled siblings in the same stage.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DisabledTasksDoNotBlockEnabledSiblings(int location)
    {
        var version = VersionWithBinding(location, "Orders\nCreated");
        if (location == 4)
        {
            version.CompensationPlan.StageDefinitions[0].TaskDefinitions[0].IsEnabled = false;
        }
        else
        {
            version.StageDefinitions[0].TaskDefinitions[0].IsEnabled = false;
            version.StageDefinitions[0].TaskDefinitions.Add(CreateTask("Orders.Other"));
        }

        await AssertAccepted(version);
    }

    /// <summary>Retains broker-owned grammar and exact input bytes at the artifact boundary.</summary>
    [Theory]
    [InlineData("Orders-QA.Events_v1")]
    [InlineData("tenant/orders/created")]
    [InlineData("orders.*.#")]
    [InlineData("external destination")]
    public async Task ProviderSpecificTopicsAreNotRewritten(string topic)
    {
        for (var location = 0; location < 5; location++)
        {
            var version = VersionWithBinding(location, topic);
            await AssertAccepted(version);
            var actual = location switch
            {
                0 => ((EventTriggerChannel)version.TriggerBindings[0].TriggerChannel).Topic,
                1 => ((MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].Configuration).Topic,
                2 => ((MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration).Topic,
                3 => ((MessagingTaskConfiguration)version.TriggerBindings[0].CompensationDefinition.Configuration).Topic,
                _ => ((MessagingTaskConfiguration)version.CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration).Topic
            };
            Assert.Equal(topic, actual);
        }
    }

    /// <summary>Previously persisted null compensation tasks retain the existing empty-collection meaning.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task PersistedCompensationStageTaskCollectionRetainsNullAsEmpty(bool nullTasks, bool enabled)
    {
        var version = VersionWithBinding(0, "Orders.Created");
        var taskJson = nullTasks ? "null" : "[]";
        var enabledJson = enabled ? "true" : "false";
        var stage = System.Text.Json.JsonSerializer.Deserialize<CompensationStageDefinition>(
            "{\"Key\":\"Undo\",\"Name\":\"Undo\",\"IsEnabled\":" + enabledJson + ",\"TaskDefinitions\":" + taskJson + "}");
        Assert.NotNull(stage);
        Assert.Equal(enabled, stage.IsEnabled);
        version.CompensationPlan = new CompensationPlanDefinition { StageDefinitions = [stage] };

        await AssertAccepted(version);

        if (nullTasks) Assert.Null(stage.TaskDefinitions);
        else Assert.Empty(stage.TaskDefinitions);
    }

    /// <summary>Hydrated malformed bindings cannot publish or change deployment state.</summary>
    [Theory]
    [InlineData(0, "")] [InlineData(1, "")] [InlineData(2, "")] [InlineData(3, "")] [InlineData(4, "")]
    [InlineData(0, "Orders\nCreated")] [InlineData(1, "Orders\nCreated")]
    [InlineData(2, "Orders\nCreated")] [InlineData(3, "Orders\nCreated")] [InlineData(4, "Orders\nCreated")]
    public async Task DeploymentRejectsMalformedStoredBindingsBeforePublication(int location, string topic)
    {
        var version = VersionWithBinding(location, topic);
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var (handler, repository, publisher) = Deployment(version, catalog);

        var error = await Assert.ThrowsAsync<ValidationException>(() => handler.Handle(new(version.Id.ToString(), "tester"), default));

        Assert.Contains(error.Errors, item => item.PropertyName == PathFor(location));
        Assert.Empty(catalog.ReceivedCalls());
        await AssertDeploymentUnchanged(version, repository, publisher);
    }

    /// <summary>Provider failures cover all five stored binding topologies at the publication boundary.</summary>
    public static IEnumerable<object[]> DeploymentProviderCases()
    {
        for (var location = 0; location < 5; location++)
        for (var response = 0; response < 6; response++)
            yield return [location, response];
    }

    /// <summary>Confirmed rejection and required incomplete lookup results stop real deployment orchestration.</summary>
    [Theory]
    [MemberData(nameof(DeploymentProviderCases))]
    public async Task DeploymentRejectsProviderFailuresBeforePublication(int location, int response)
    {
        var version = VersionWithBinding(location, "Orders.Valid");
        SetDeploymentBinding(version, location, response >= 2);
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        SchemaContractResolutionResult result = response switch
        {
            0 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "Not found"),
            1 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Invalid, "Invalid"),
            2 => null!,
            3 => new(),
            4 => SchemaContractResolutionResult.Resolved(null!),
            _ => SchemaContractResolutionResult.Failed((SchemaContractResolutionStatus)999, "Unknown")
        };
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(result);
        var (handler, repository, publisher) = Deployment(version, catalog);

        if (response < 2)
        {
            var error = await Assert.ThrowsAsync<ValidationException>(() => handler.Handle(new(version.Id.ToString(), "tester"), default));
            Assert.Contains(error.Errors, item => item.PropertyName.EndsWith(".ContractKey", StringComparison.Ordinal) &&
                item.ErrorCode == (response == 0 ? "BindingNotFound" : "BindingInvalid"));
        }
        else
        {
            var error = await Assert.ThrowsAsync<SchemaRegistryException>(() => handler.Handle(new(version.Id.ToString(), "tester"), default));
            Assert.Contains(".ContractKey", error.Message);
            Assert.Contains("incomplete", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        await AssertDeploymentUnchanged(version, repository, publisher);
    }

    /// <summary>A valid resolved graph reaches the fake publisher with the actual serialized artifact and token.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task DeploymentOfResolvedBindingsRetainsArtifactAndToken(int location)
    {
        const string topic = "Orders-QA / Created_v1";
        var version = VersionWithBinding(location, topic);
        SetDeploymentBinding(version, location, true);
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            SchemaContractResolutionResult.Resolved(new Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
            { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "fixture-provider-snapshot", SchemaFormat = "json-schema", SchemaJson = "{\"type\":\"object\"}" }));
        var (handler, repository, publisher) = Deployment(version, catalog);
        using var cancellation = new CancellationTokenSource();

        Assert.True(await handler.Handle(new(version.Id.ToString(), "tester"), cancellation.Token));

        var call = Assert.Single(publisher.ReceivedCalls(), item => item.GetMethodInfo().Name == "PublishDeployment");
        var deployed = Assert.IsType<OrchestrationVersionDeployedEvent>(call.GetArguments()[0]);
        Assert.Contains(topic, deployed.ArtifactPayloadJson);
        Assert.Contains("fixture-provider-snapshot", deployed.ArtifactPayloadJson);
        Assert.Equal(cancellation.Token, call.GetArguments()[1]);
        Assert.Equal(OrchestrationVersionStatus.Deployed, version.Status);
        Assert.Equal("tester", version.UpdatedBy);
        await repository.Received(1).Update(version, cancellation.Token);
        await provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), cancellation.Token);
    }

    /// <summary>The real lifecycle policy rejects direct Draft deployment before any publication.</summary>
    [Fact]
    public async Task DeploymentRetainsLifecycleGate()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        var (handler, repository, publisher) = Deployment(version, Substitute.For<ISchemaContractResolverCatalog>());
        version.Status = OrchestrationVersionStatus.Draft;
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(new(version.Id.ToString(), "tester"), default));
        Assert.Empty(publisher.ReceivedCalls());
        await repository.DidNotReceiveWithAnyArgs().Update(default!, default);
        Assert.Equal(OrchestrationVersionStatus.Draft, version.Status);
    }

    private static async Task AssertDeploymentUnchanged(OrchestrationVersion version, IOrchestrationVersionRepository repository, IArtifactPublicationApplicationService publisher)
    {
        Assert.Empty(publisher.ReceivedCalls());
        await repository.DidNotReceiveWithAnyArgs().Update(default!, default);
        Assert.Equal(OrchestrationVersionStatus.PendingDeployment, version.Status);
        Assert.Equal("before", version.UpdatedBy);
        Assert.Null(version.UpdatedOnUtc);
    }

    private static (DeployOrchestrationVersionCommandHandler, IOrchestrationVersionRepository, IArtifactPublicationApplicationService) Deployment(OrchestrationVersion version, ISchemaContractResolverCatalog catalog)
    {
        version.Id = Id.New(); version.OrchestrationDefinitionId = Id.New();
        version.Version = new SemanticVersion(1, 0, 0);
        version.Status = OrchestrationVersionStatus.PendingDeployment;
        version.UpdatedBy = "before";
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(version.OrchestrationDefinitionId, Arg.Any<CancellationToken>()).Returns(new OrchestrationDefinition
        { Id = version.OrchestrationDefinitionId, Key = "Orders", Name = "Orders", CreatedBy = "test", Domain = "Orders" });
        var publisher = Substitute.For<IArtifactPublicationApplicationService>();
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);
        var handler = new DeployOrchestrationVersionCommandHandler(repository, definitions, new OrchestrationVersionTransitionPolicy(),
            Builder(version, resolver), new OrchestrationArtifactPayloadFactory(),
            new OrchestrationArtifactDslValidationService(Substitute.For<IDslParser>(), Substitute.For<ITransformationSemanticAnalyzer>()), publisher);
        return (handler, repository, publisher);
    }

    private static void SetDeploymentBinding(OrchestrationVersion version, int location, bool strict)
    {
        var binding = new SchemaBinding { ElementType = location == 0 ? ElementType.Orchestration : ElementType.Task, ContractId = Id.New(), ContractKey = "Orders.Contract", ContractVersion = new SemanticVersion(1, 0, 0), RegistryProviderKey = "knowl", StrictMode = strict };
        if (location == 0) ((EventTriggerChannel)version.TriggerBindings[0].TriggerChannel).SchemaBinding = binding;
        else
        {
            var messaging = location switch
            {
                1 => (MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].Configuration,
                2 => (MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration,
                3 => (MessagingTaskConfiguration)version.TriggerBindings[0].CompensationDefinition.Configuration,
                _ => (MessagingTaskConfiguration)version.CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration
            };
            messaging.RequestSchemaBinding = binding;
        }
    }

    private static async Task AssertAccepted(OrchestrationVersion version)
    {
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        resolver.ResolveAsync(version, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        Assert.Same(version, await Builder(version, resolver).Build(version));
        await resolver.Received(1).ResolveAsync(version, Arg.Any<CancellationToken>());
        Assert.Single(resolver.ReceivedCalls());
    }

    private static OrchestrationVersionArtifactSnapshotBuilder Builder(
        OrchestrationVersion version, IOrchestrationSchemaBindingSnapshotResolver resolver)
    {
        var triggers = Substitute.For<ITriggerBindingRepository>();
        triggers.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(version.TriggerBindings);
        var variables = Substitute.For<IVariableDefinitionRepository>();
        variables.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(Array.Empty<VariableDefinition>());
        var stages = Substitute.For<IStageRepository>();
        stages.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(version.StageDefinitions);
        var tasks = Substitute.For<ITaskRepository>();
        // Each fixture stage has a distinct id, so each repository query returns only its own tasks.
        for (var index = 0; index < version.StageDefinitions.Count; index++)
        {
            var stage = version.StageDefinitions[index];
            stage.Id = Id.New();
            tasks.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(stage.TaskDefinitions);
        }
        var groups = Substitute.For<IParallelGroupRepository>();
        groups.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ParallelGroupDefinition>());
        var branches = Substitute.For<IBranchRuleRepository>();
        branches.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<BranchRuleDefinition>());
        var compensation = Substitute.For<ICompensationPlanRepository>();
        compensation.GetByVersionId(version.Id, Arg.Any<CancellationToken>()).Returns(version.CompensationPlan);
        return new(triggers, variables, stages, tasks, groups, branches, resolver,
            compensationPlanRepository: compensation);
    }

    private static string PathFor(int location) => location switch
    {
        0 => "TriggerBindings[0].TriggerChannel.Topic",
        1 => "StageDefinitions[0].TaskDefinitions[0].Configuration.Topic",
        2 => "StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration.Topic",
        3 => "TriggerBindings[0].CompensationDefinition.Configuration.Topic",
        _ => "CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration.Topic"
    };

    private static OrchestrationVersion VersionWithBinding(int location, string topic)
    {
        var version = new OrchestrationVersion
        {
            Checksum = new Checksum("fixture"), CreatedBy = "test", Status = OrchestrationVersionStatus.Draft,
            TriggerBindings = [Trigger(location == 0 ? topic : "Orders.Created")],
            StageDefinitions = [new StageDefinition { Key = "Publish", Name = "Publish", TaskDefinitions = [CreateTask(location == 1 ? topic : "Orders.Publish")] }]
        };
        if (location == 2) version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition = Compensation(topic);
        if (location == 3) version.TriggerBindings[0].CompensationDefinition = Compensation(topic);
        if (location == 4) version.CompensationPlan = new CompensationPlanDefinition
        {
            StageDefinitions = [new CompensationStageDefinition { Key = "Undo", Name = "Undo", TaskDefinitions = [new CompensationTaskDefinition { Key = "UndoTask", Name = "UndoTask", Configuration = Messaging(topic), Kind = TaskKind.Messaging }] }]
        };
        return version;
    }

    private static TriggerBinding Trigger(string topic) => new() { Key = "Start", IsEnabled = true, TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = topic } };
    private static TaskDefinition CreateTask(string topic) => new() { Key = "Send", Name = "Send", IsEnabled = true, Kind = TaskKind.Messaging, Configuration = Messaging(topic) };
    private static MessagingTaskConfiguration Messaging(string topic) => new() { Topic = topic };
    private static CompensationDefinition Compensation(string topic) => new() { CompensationTaskKind = TaskKind.Messaging, Configuration = Messaging(topic) };
}
