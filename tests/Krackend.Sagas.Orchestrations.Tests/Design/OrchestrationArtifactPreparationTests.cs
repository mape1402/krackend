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

public sealed class OrchestrationArtifactPreparationTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task PrepareRetainsWarningPathsAndOwnsAllRepositoryGraphs(int location)
    {
        var version = VersionWithBinding(location, "Orders.Valid");
        version.Id = Id.New(); version.Version = new SemanticVersion(1, 2, 3);
        var binding = InstallBinding(version, location);
        var originalTasks = version.StageDefinitions[0].TaskDefinitions;
        var (resolver, provider) = DiagnosticResolver(false);
        var builder = Builder(version, resolver);

        var prepared = await builder.Prepare(version);
        var snapshot = prepared.CreateSnapshot();

        Assert.True(prepared.SchemaLookupDiagnosticsAvailable);
        var warning = Assert.Single(prepared.Diagnostics);
        Assert.Equal(PathFor(location).Replace(".Topic", ".SchemaBinding.ContractKey"), warning.FieldPath);
        Assert.Equal("BindingLookupUnavailable", warning.Code);
        Assert.Equal(version.Id, snapshot.Id);
        Assert.Equal(version.Version, snapshot.Version);
        Assert.Equal(version.Checksum.Value, snapshot.Checksum.Value);
        Assert.NotSame(originalTasks, snapshot.StageDefinitions[0].TaskDefinitions);
        Assert.Same(originalTasks, version.StageDefinitions[0].TaskDefinitions);
        Assert.Null(binding.Snapshot);
        binding.ContractKey = "Changed.After.Prepare";
        version.CreatedBy = "changed";
        snapshot.TriggerBindings.Clear();
        var again = prepared.CreateSnapshot();
        Assert.Single(again.TriggerBindings);
        Assert.Equal("Orders.Contract", GetBinding(again, location).ContractKey);
        Assert.Equal("test", again.CreatedBy);
        await provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task ResolvedSnapshotIsOwnedAndRetainsSerializedArtifact(int location)
    {
        var version = VersionWithBinding(location, "Orders.Valid");
        version.Id = Id.New(); version.OrchestrationDefinitionId = Id.New(); version.Version = new SemanticVersion(1, 2, 3);
        var originalBinding = InstallBinding(version, location);
        var (resolver, provider) = DiagnosticResolver(true);
        var prepared = await Builder(version, resolver).Prepare(version);
        var snapshot = prepared.CreateSnapshot();
        Assert.Empty(prepared.Diagnostics);
        Assert.Null(originalBinding.Snapshot);
        Assert.Equal("prepared-fixture", GetBinding(snapshot, location).Snapshot.ContentHash);
        var definition = new OrchestrationDefinition { Id = version.OrchestrationDefinitionId, Key = "Orders", Name = "Orders", Domain = "Orders", CreatedBy = "test" };
        var factory = new OrchestrationArtifactPayloadFactory();
        var payload = factory.CreatePayloadJson(definition, snapshot);
        Assert.Contains("prepared-fixture", payload);
        Assert.Contains("prepared-fixture", factory.CreatePayloadJson(definition, prepared.CreateSnapshot()));
        Assert.DoesNotContain("$snapshotType", payload);
        Assert.Equal("Orders.Contract", GetBinding(prepared.CreateSnapshot(), location).ContractKey);
        await provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LegacyResolverCoverageIsUnknownAndInvocationIsNotDuplicated()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        InstallBinding(version, 0);
        var legacy = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        legacy.ResolveAsync(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call =>
        { call.Arg<OrchestrationVersion>().Notes = "custom-owned-mutation"; return Task.CompletedTask; });
        var prepared = await Builder(version, legacy).Prepare(version);
        Assert.False(prepared.SchemaLookupDiagnosticsAvailable);
        Assert.Equal("SchemaResolutionDiagnosticsUnavailable", Assert.Single(prepared.Diagnostics).Code);
        Assert.Equal("custom-owned-mutation", prepared.CreateSnapshot().Notes);
        Assert.NotEqual("custom-owned-mutation", version.Notes);
        await legacy.Received(1).ResolveAsync(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FailedPreparationDoesNotLeakEarlierSuccessfulLookupIntoTrackedEntities()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        var first = InstallBinding(version, 0);
        var second = InstallBinding(version, 1);
        second.StrictMode = true; second.ContractKey = "Required.Second";
        var (resolver, provider) = DiagnosticResolver(true);
        provider.ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(r => r.Reference.ContractKey == "Required.Second"), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Unavailable, "unavailable"));
        var stages = version.StageDefinitions;
        var tasks = stages[0].TaskDefinitions;
        await Assert.ThrowsAsync<SchemaRegistryException>(() => Builder(version, resolver).Prepare(version));
        Assert.Null(first.Snapshot); Assert.Null(second.Snapshot);
        Assert.Same(stages, version.StageDefinitions); Assert.Same(tasks, stages[0].TaskDefinitions);
    }

    [Fact]
    public void PreparedResultCopiesCallerDiagnosticsAndSnapshot()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        var diagnostics = new List<global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingReferenceDiagnostic>
        { new("Field", "Code", "Message", global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingDiagnosticSeverity.Warning) };
        var result = new OrchestrationVersionArtifactPreparation(version, diagnostics, false);
        diagnostics.Clear(); version.TriggerBindings.Clear();
        Assert.Single(result.Diagnostics); Assert.Single(result.CreateSnapshot().TriggerBindings);
        Assert.Throws<NotSupportedException>(() => ((ICollection<global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingReferenceDiagnostic>)result.Diagnostics).Clear());
    }

    [Fact]
    public async Task CancellationIsNotReturnedAsUnknownCoverage()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        var legacy = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Builder(version, legacy).Prepare(version, cancellation.Token));
        await legacy.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public void UnsupportedCustomPolymorphicConfigurationFailsWithoutSilentlyDroppingData()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        version.StageDefinitions[0].TaskDefinitions[0].Configuration = Substitute.For<ITaskConfiguration>();
        Assert.Throws<NotSupportedException>(() => new OrchestrationVersionArtifactPreparation(version, [], false));
    }

    [Fact]
    public async Task ConcurrentPreparationsOwnSeparateGraphsWithoutSharedLookupState()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        var binding = InstallBinding(version, 0);
        var (resolver, provider) = DiagnosticResolver(true);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
            await Task.Yield();
            return SchemaContractResolutionResult.Resolved(new global::Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
            { Reference = reference, ContentHash = "concurrent-fixture", SchemaFormat = "json-schema", SchemaJson = "{}" });
        });
        var builder = Builder(version, resolver);
        var results = await Task.WhenAll(builder.Prepare(version), builder.Prepare(version));
        var first = results[0].CreateSnapshot();
        GetBinding(first, 0).Snapshot.ContentHash = "mutated-copy";
        Assert.Equal("concurrent-fixture", GetBinding(results[1].CreateSnapshot(), 0).Snapshot.ContentHash);
        Assert.Equal("concurrent-fixture", GetBinding(results[0].CreateSnapshot(), 0).Snapshot.ContentHash);
        Assert.Null(binding.Snapshot);
        await provider.Received(2).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CancellationIgnoredByCustomResolverStillPreventsReturningPreparedResult()
    {
        var version = VersionWithBinding(0, "Orders.Valid");
        using var cancellation = new CancellationTokenSource();
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        resolver.ResolveAsync(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call =>
        { call.Arg<OrchestrationVersion>().Notes = "owned"; cancellation.Cancel(); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Builder(version, resolver).Prepare(version, cancellation.Token));
        Assert.NotEqual("owned", version.Notes);
    }

    public static IEnumerable<object[]> SupportedConfigurations() => new[]
    {
        typeof(HttpTaskConfiguration), typeof(MessagingTaskConfiguration), typeof(PluginTaskConfiguration), typeof(HumanApprovalTaskConfiguration),
        typeof(EventTriggerChannel),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations.DslConditionConfiguration),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations.DslTransformationConfiguration),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations.DslValidationConfiguration),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies.FixedRetryStrategy),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies.FailTimeoutBehaviorPolicy),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies.WaitTimeoutBehaviorPolicy),
        typeof(global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies.ReconcileTimeoutBehaviorPolicy)
    }.Select(type => new object[] { type });

    [Theory]
    [MemberData(nameof(SupportedConfigurations))]
    public void OwnedSnapshotPreservesSupportedPolymorphicConfigurationValues(Type type)
    {
        var value = Activator.CreateInstance(type)!;
        foreach (var property in type.GetProperties().Where(p => p.CanWrite))
        {
            if (property.PropertyType == typeof(string)) property.SetValue(value, "fixture-" + property.Name);
            else if (property.PropertyType == typeof(Duration)) property.SetValue(value, Duration.FromSeconds(17));
            else if (property.PropertyType == typeof(Expression)) property.SetValue(value, new Expression("fixture-expression"));
        }
        var version = VersionWithBinding(0, "Orders.Valid");
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        switch (value)
        {
            case ITaskConfiguration config: task.Configuration = config; break;
            case ITriggerChannel channel: version.TriggerBindings[0].TriggerChannel = channel; break;
            case IConditionConfiguration condition: task.ExecutionCondition = new() { Engine = default, Configuration = condition }; break;
            case ITransformationConfiguration transform: task.Transformation = new() { Engine = default, Configuration = transform }; break;
            case IValidationConfiguration validation: ((MessagingTaskConfiguration)task.Configuration).RequestValidation = new() { Engine = default, Configuration = validation }; break;
            case IRetryStrategy retry: task.RetryPolicy = new() { StrategyType = default, Strategy = retry }; break;
            case ITimeoutBehaviorPolicy timeout: task.TimeoutPolicy = new() { Timeout = Duration.FromSeconds(23), TimeoutBehaviorPolicy = timeout }; break;
        }
        var snapshot = new OrchestrationVersionArtifactPreparation(version, [], false).CreateSnapshot();
        var copiedTask = snapshot.StageDefinitions[0].TaskDefinitions[0];
        object copied = value switch
        {
            ITaskConfiguration => copiedTask.Configuration,
            ITriggerChannel => snapshot.TriggerBindings[0].TriggerChannel,
            IConditionConfiguration => copiedTask.ExecutionCondition.Configuration,
            ITransformationConfiguration => copiedTask.Transformation.Configuration,
            IValidationConfiguration => ((MessagingTaskConfiguration)copiedTask.Configuration).RequestValidation.Configuration,
            IRetryStrategy => copiedTask.RetryPolicy.Strategy,
            _ => copiedTask.TimeoutPolicy.TimeoutBehaviorPolicy
        };
        Assert.Equal(type, copied.GetType());
        Assert.NotSame(value, copied);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(value, type), System.Text.Json.JsonSerializer.Serialize(copied, type));
        if (value is ITimeoutBehaviorPolicy) Assert.Equal(Duration.FromSeconds(23), copiedTask.TimeoutPolicy.Timeout);
    }

    private static SchemaBinding InstallBinding(OrchestrationVersion version, int location)
    {
        var binding = new SchemaBinding { ElementType = ElementType.Orchestration, ContractId = Id.New(), RegistryProviderKey = "knowl", ContractKey = "Orders.Contract", ContractVersion = new SemanticVersion(1, 0, 0) };
        if (location == 0) ((EventTriggerChannel)version.TriggerBindings[0].TriggerChannel).SchemaBinding = binding;
        else MessagingAt(version, location).SchemaBinding = binding;
        return binding;
    }

    private static SchemaBinding GetBinding(OrchestrationVersion version, int location) => location == 0
        ? ((EventTriggerChannel)version.TriggerBindings[0].TriggerChannel).SchemaBinding : MessagingAt(version, location).SchemaBinding;

    private static MessagingTaskConfiguration MessagingAt(OrchestrationVersion version, int location) => (MessagingTaskConfiguration)(location switch
    {
        1 => version.StageDefinitions[0].TaskDefinitions[0].Configuration,
        2 => version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration,
        3 => version.TriggerBindings[0].CompensationDefinition.Configuration,
        _ => version.CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration
    });

    private static (OrchestrationSchemaBindingSnapshotResolver Resolver, ISchemaContractResolver Provider) DiagnosticResolver(bool resolves)
    {
        var provider = Substitute.For<ISchemaContractResolver>();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call => resolves
            ? SchemaContractResolutionResult.Resolved(new global::Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
                { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "prepared-fixture", SchemaFormat = "json-schema", SchemaJson = "{}" })
            : SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Unavailable, "unavailable"));
        var catalog = Substitute.For<ISchemaContractResolverCatalog>(); catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        return (new(catalog), provider);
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
