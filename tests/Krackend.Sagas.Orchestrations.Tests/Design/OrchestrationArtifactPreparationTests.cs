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

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task PopulatedRepositoriesRetainValuesAndIsolateReturnedAndRepeatedSnapshots(int category)
    {
        var (input, source, builder) = PopulatedPreparation();
        var expected = PopulatedProjection(source, category);
        var sourceTasks = source.StageDefinitions[0].TaskDefinitions;
        var sourceGroups = source.StageDefinitions[0].ParallelGroups;
        var sourceRules = source.StageDefinitions[0].BranchRules;
        var prepared = await builder.Prepare(input);
        var first = prepared.CreateSnapshot();
        Assert.Equal(expected, PopulatedProjection(first, category));
        AssertPopulatedAliasesAreSeparate(source, first, category);
        Assert.Same(sourceTasks, source.StageDefinitions[0].TaskDefinitions);
        Assert.Same(sourceGroups, source.StageDefinitions[0].ParallelGroups);
        Assert.Same(sourceRules, source.StageDefinitions[0].BranchRules);
        Assert.Empty(input.VariableDefinitions); Assert.Empty(input.MetadataDescriptors); Assert.Empty(input.StageDefinitions);

        MutatePopulated(first, category, "returned-copy");
        Assert.Equal(expected, PopulatedProjection(prepared.CreateSnapshot(), category));
        MutatePopulated(source, category, "repository-update");
        var changed = PopulatedProjection(source, category);
        Assert.NotEqual(expected, changed);
        Assert.Equal(expected, PopulatedProjection(prepared.CreateSnapshot(), category));
        var repeated = await builder.Prepare(input);
        Assert.Equal(changed, PopulatedProjection(repeated.CreateSnapshot(), category));
        Assert.Equal(expected, PopulatedProjection(prepared.CreateSnapshot(), category));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task PopulatedRepositoriesAndEarlierResultSurviveFailedPreparation(int category)
    {
        var fail = false;
        var resolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        resolver.ResolveAsync(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (!fail) return Task.CompletedTask;
            MutatePopulated(call.Arg<OrchestrationVersion>(), category, "failed-owned-mutation");
            return Task.FromException(new InvalidOperationException("fixture preparation failure"));
        });
        var (input, source, builder) = PopulatedPreparation(resolver);
        var expected = PopulatedProjection(source, category);
        var earlier = await builder.Prepare(input);
        var stageTasks = source.StageDefinitions[0].TaskDefinitions;
        var stageGroups = source.StageDefinitions[0].ParallelGroups;
        var stageBranches = source.StageDefinitions[0].BranchRules;
        fail = true;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => builder.Prepare(input));
        Assert.Equal("fixture preparation failure", error.Message);
        Assert.Equal(expected, PopulatedProjection(source, category));
        Assert.Equal(expected, PopulatedProjection(earlier.CreateSnapshot(), category));
        Assert.Same(stageTasks, source.StageDefinitions[0].TaskDefinitions);
        Assert.Same(stageGroups, source.StageDefinitions[0].ParallelGroups);
        Assert.Same(stageBranches, source.StageDefinitions[0].BranchRules);
        Assert.Empty(input.VariableDefinitions); Assert.Empty(input.MetadataDescriptors); Assert.Empty(input.StageDefinitions);
    }

    private static (OrchestrationVersion Input, OrchestrationVersion Source, OrchestrationVersionArtifactSnapshotBuilder Builder)
        PopulatedPreparation(IOrchestrationSchemaBindingSnapshotResolver resolver = null)
    {
        var source = VersionWithBinding(4, "Orders.Valid");
        source.Id = Id.New(); source.OrchestrationDefinitionId = Id.New(); source.Version = new SemanticVersion(1, 2, 3);
        var stage = source.StageDefinitions[0]; stage.Id = Id.New();
        var task = stage.TaskDefinitions[0]; task.Id = Id.New(); task.StageDefinitionId = stage.Id;
        var compensation = source.CompensationPlan.StageDefinitions[0]; compensation.Id = Id.New();
        var compensationTask = compensation.TaskDefinitions[0]; compensationTask.Id = Id.New();
        source.VariableDefinitions = [new() { Id = Id.New(), OrchestrationVersionId = source.Id, Key = "B.Variable", DisplayName = "Variable B", Description = "fixture description", DefaultValue = "17", Scope = VariableScope.Environment, ValueType = VariableValueType.Number, IsRequired = true, IsSensitive = true },
            new() { Id = Id.New(), OrchestrationVersionId = source.Id, Key = "A.Variable", DisplayName = "Variable A", DefaultValue = "false", Scope = VariableScope.Instance, ValueType = VariableValueType.Boolean }];
        source.MetadataDescriptors = [new() { Id = Id.New(), Key = "B.Metadata", SourceKey = "fixture-source-b", DisplayName = "Metadata B", Description = "fixture metadata", SchemaJson = "{\"type\":\"object\"}", ContentHash = "fixture-hash-b", CreatedOnUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), UpdatedOnUtc = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc) },
            new() { Id = Id.New(), Key = "A.Metadata", SourceKey = "fixture-source-a", DisplayName = "Metadata A", SchemaJson = "{\"type\":\"string\"}", ContentHash = "fixture-hash-a", CreatedOnUtc = new(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) }];
        stage.ParallelGroups = [new() { Id = Id.New(), StageDefinitionId = stage.Id, Name = "B.Group", Order = 3, JoinPolicy = ParallelJoinPolicy.WaitAll, MaxParallelAgents = 7, HasExecutionCondition = true, ExecutionCondition = PopulatedCondition("true") },
            new() { Id = Id.New(), StageDefinitionId = stage.Id, Name = "A.Group", Order = 2, MaxParallelAgents = 4, HasExecutionCondition = true, ExecutionCondition = PopulatedCondition("false") }];
        task.ParallelGroupId = stage.ParallelGroups[0].Id;
        stage.BranchRules = [new() { Id = Id.New(), FromType = ElementType.Task, FromId = task.Id, Condition = PopulatedCondition("true"), NavigateToType = ElementType.Stage, NavigateToId = stage.Id }];
        compensation.ParallelGroups = [new() { Id = Id.New(), CompensationStageDefinitionId = compensation.Id, Name = "Undo.Group", Order = 5, ForwardParallelGroupId = stage.ParallelGroups[0].Id, InsertBeforeForwardTaskId = task.Id, JoinPolicy = ParallelJoinPolicy.WaitAll, MaxParallelAgents = 9, HasExecutionCondition = true, ExecutionCondition = PopulatedCondition("true") }];
        compensation.BranchRules = [new() { Id = Id.New(), CompensationStageDefinitionId = compensation.Id, FromType = ElementType.Task, FromId = compensationTask.Id, Condition = PopulatedCondition("false"), NavigateToType = ElementType.Task, NavigateToId = compensationTask.Id }];

        var triggers = Substitute.For<ITriggerBindingRepository>(); triggers.GetAll(source.Id, Arg.Any<CancellationToken>()).Returns(source.TriggerBindings);
        var variables = Substitute.For<IVariableDefinitionRepository>(); variables.GetAll(source.Id, Arg.Any<CancellationToken>()).Returns(source.VariableDefinitions);
        var metadata = Substitute.For<IMetadataDescriptorRepository>(); metadata.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns(source.MetadataDescriptors);
        var stages = Substitute.For<IStageRepository>(); stages.GetAll(source.Id, Arg.Any<CancellationToken>()).Returns(source.StageDefinitions);
        var tasks = Substitute.For<ITaskRepository>(); tasks.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(stage.TaskDefinitions);
        var groups = Substitute.For<IParallelGroupRepository>(); groups.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(stage.ParallelGroups);
        var branches = Substitute.For<IBranchRuleRepository>(); branches.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(stage.BranchRules);
        var plans = Substitute.For<ICompensationPlanRepository>(); plans.GetByVersionId(source.Id, Arg.Any<CancellationToken>()).Returns(source.CompensationPlan);
        resolver ??= new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>());
        var builder = new OrchestrationVersionArtifactSnapshotBuilder(triggers, variables, stages, tasks, groups, branches, resolver, metadata, plans);
        var input = new OrchestrationVersion { Id = source.Id, OrchestrationDefinitionId = source.OrchestrationDefinitionId, Version = source.Version, Checksum = source.Checksum, CreatedBy = "test" };
        return (input, source, builder);
    }

    private static ExecutionCondition PopulatedCondition(string expression) => new() { Engine = EngineType.DSL,
        Configuration = new global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations.DslConditionConfiguration { Expression = new Expression(expression) } };

    private static string ConditionValue(ExecutionCondition value) =>
        ((global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations.DslConditionConfiguration)value.Configuration).Expression.Value;

    private static string PopulatedProjection(OrchestrationVersion version, int category)
    {
        object values = category switch
        {
            0 => version.VariableDefinitions.OrderBy(v => v.Key, StringComparer.Ordinal).ToArray(),
            1 => version.MetadataDescriptors.OrderBy(v => v.Key, StringComparer.Ordinal).ToArray(),
            2 => version.StageDefinitions[0].ParallelGroups.OrderBy(g => g.Name, StringComparer.Ordinal).Select(g => new { Group = g, Dsl = ConditionValue(g.ExecutionCondition) }).ToArray(),
            3 => version.StageDefinitions[0].BranchRules.Select(b => new { Rule = b, Dsl = ConditionValue(b.Condition) }).ToArray(),
            4 => version.CompensationPlan.StageDefinitions[0].ParallelGroups.Select(g => new { Group = g, Dsl = ConditionValue(g.ExecutionCondition) }).ToArray(),
            _ => version.CompensationPlan.StageDefinitions[0].BranchRules.Select(b => new { Rule = b, Dsl = ConditionValue(b.Condition) }).ToArray()
        };
        return System.Text.Json.JsonSerializer.Serialize(values);
    }

    private static void MutatePopulated(OrchestrationVersion version, int category, string marker)
    {
        switch (category)
        {
            case 0: version.VariableDefinitions[0].DefaultValue = marker; break;
            case 1: version.MetadataDescriptors[0].SchemaJson = marker; version.MetadataDescriptors[0].ContentHash = marker; break;
            case 2: MutateCondition(version.StageDefinitions[0].ParallelGroups[0].ExecutionCondition, marker); break;
            case 3: MutateCondition(version.StageDefinitions[0].BranchRules[0].Condition, marker); break;
            case 4: MutateCondition(version.CompensationPlan.StageDefinitions[0].ParallelGroups[0].ExecutionCondition, marker); break;
            case 5: MutateCondition(version.CompensationPlan.StageDefinitions[0].BranchRules[0].Condition, marker); break;
        }
    }

    private static void MutateCondition(ExecutionCondition condition, string marker) =>
        ((global::Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations.DslConditionConfiguration)condition.Configuration).Expression = new Expression(marker);

    private static void AssertPopulatedAliasesAreSeparate(OrchestrationVersion source, OrchestrationVersion copy, int category)
    {
        switch (category)
        {
            case 0: Assert.NotSame(source.VariableDefinitions.Single(v => v.Key == "B.Variable"), copy.VariableDefinitions.Single(v => v.Key == "B.Variable")); break;
            case 1: Assert.NotSame(source.MetadataDescriptors.Single(v => v.Key == "B.Metadata"), copy.MetadataDescriptors.Single(v => v.Key == "B.Metadata")); break;
            case 2: Assert.NotSame(source.StageDefinitions[0].ParallelGroups.Single(g => g.Name == "B.Group").ExecutionCondition.Configuration, copy.StageDefinitions[0].ParallelGroups.Single(g => g.Name == "B.Group").ExecutionCondition.Configuration); break;
            case 3: Assert.NotSame(source.StageDefinitions[0].BranchRules[0].Condition.Configuration, copy.StageDefinitions[0].BranchRules[0].Condition.Configuration); break;
            case 4: Assert.NotSame(source.CompensationPlan.StageDefinitions[0].ParallelGroups[0].ExecutionCondition.Configuration, copy.CompensationPlan.StageDefinitions[0].ParallelGroups[0].ExecutionCondition.Configuration); break;
            case 5: Assert.NotSame(source.CompensationPlan.StageDefinitions[0].BranchRules[0].Condition.Configuration, copy.CompensationPlan.StageDefinitions[0].BranchRules[0].Condition.Configuration); break;
        }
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
