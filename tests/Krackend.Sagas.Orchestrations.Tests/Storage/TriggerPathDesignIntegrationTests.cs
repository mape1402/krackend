namespace Krackend.Sagas.Orchestrations.Tests.Storage;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

public sealed class TriggerPathDesignIntegrationTests
{
    [Fact]
    public async Task SwitchGateSurvivesRelationalReloadAndArtifactProjection()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions(); services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var repository = sp.GetRequiredService<IOrchestrationVersionRepository>();
        var gateId = Id.New(); var targetId = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false);
        var condition = new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
        var gate = new SwitchGateArtifact(gateId, "switch", [new(Id.New(), "yes", condition, targetId, schema)]);
        var version = new OrchestrationVersion { Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = new SemanticVersion(1, 0, 0),
            Status = OrchestrationVersionStatus.Draft, VersionLabel = "1", Description = "", Notes = "", Checksum = new Checksum("draft"),
            CreatedBy = "test", CreatedOnUtc = DateTime.UtcNow, SwitchGates = [gate] };
        await repository.Create(version);
        sp.GetRequiredService<ControlPlaneDbContext>().ChangeTracker.Clear();
        var restored = await repository.GetById(version.Id);
        var restoredGate = Assert.Single(restored.SwitchGates);
        Assert.Equal(gateId, restoredGate.Id);
        Assert.Equal(targetId, Assert.Single(restoredGate.Options).Target);
        Assert.Equal(schema.ContractId, restoredGate.Options[0].PayloadSchema.ContractId);
        Assert.Equal("true", Assert.IsType<DslConditionConfigurationArtifact>(restoredGate.Options[0].Condition.Configuration).Expression.Value);
        var definition = new OrchestrationDefinition { Id = version.OrchestrationDefinitionId, Key = "test", Name = "Test", Domain = "test", CreatedBy = "test" };
        var artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, restored))!;
        Assert.Equal(gateId, Assert.Single(artifact.SwitchGates).Id);
        Assert.Throws<NotSupportedException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(artifact));
    }

    [Fact]
    public async Task GateUpdatePersistsAndRejectsRemovingAReferencedGate()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var versions = sp.GetRequiredService<IOrchestrationVersionRepository>();
        var triggers = sp.GetRequiredService<ITriggerBindingRepository>();
        var version = new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = new SemanticVersion(1, 0, 0),
            Status = OrchestrationVersionStatus.Draft, VersionLabel = "1", Description = "", Notes = "",
            Checksum = new Checksum("draft"), CreatedBy = "test", CreatedOnUtc = DateTime.UtcNow
        };
        await versions.Create(version);
        var trigger = new TriggerBinding { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "event", IsEnabled = true,
            TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "event", Version = new SemanticVersion(1, 0, 0) } };
        await triggers.Create(trigger);
        var builder = new OrchestrationVersionArtifactSnapshotBuilder(triggers,
            sp.GetRequiredService<IVariableDefinitionRepository>(), sp.GetRequiredService<IStageRepository>(), sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IParallelGroupRepository>(), sp.GetRequiredService<IBranchRuleRepository>(),
            Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>());
        var gateId = Id.New();
        var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        var gate = new NormalizationGateArtifact(gateId, "normalize", schema, [new NormalizationInputArtifact("v1", schema, mapping)]);
        var command = new UpdateOrchestrationVersionCommand(version.Id.ToString(), "1", "", "draft", "", "test")
        {
            UpdateNormalizationGates = true, NormalizationGates = [gate], UpdateTriggerPathGraph = true,
            TriggerPathGraph = new TriggerPathGraphArtifact([gateId], [], [new(trigger.Id, gateId)])
        };
        var handler = new UpdateOrchestrationVersionCommandHandler(versions, builder);
        await handler.Handle(command, CancellationToken.None);
        var loaded = await versions.GetById(version.Id);
        var storedGate = Assert.Single(loaded.NormalizationGates);
        Assert.Equal(gateId, storedGate.Id);
        Assert.Equal(schema.ContractId, storedGate.CanonicalOutput.ContractId);
        Assert.Equal("{}", Assert.IsType<DslTransformationConfigurationArtifact>(Assert.Single(storedGate.Inputs).Mapping.Configuration).Dsl);
        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(command with { UpdateTriggerPathGraph = false, NormalizationGates = [] }, CancellationToken.None));
        var afterRejection = await versions.GetById(version.Id);
        Assert.Equal(gateId, Assert.Single(afterRejection.NormalizationGates).Id);
        Assert.Equal(gateId, Assert.Single(afterRejection.TriggerPathGraph.Nodes));
    }

    [Fact]
    public async Task SavedPathsSurviveRelationalReloadAndArtifactProjection()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var versions = sp.GetRequiredService<IOrchestrationVersionRepository>();
        var stages = sp.GetRequiredService<IStageRepository>();
        var tasks = sp.GetRequiredService<ITaskRepository>();
        var triggers = sp.GetRequiredService<ITriggerBindingRepository>();
        var version = new OrchestrationVersion
        {
            Id = Id.New(), OrchestrationDefinitionId = Id.New(), Version = new SemanticVersion(1, 0, 0),
            Status = OrchestrationVersionStatus.Draft, VersionLabel = "1", Description = "", Notes = "",
            Checksum = new Checksum("draft"), CreatedBy = "test", CreatedOnUtc = DateTime.UtcNow
        };
        await versions.Create(version);
        var firstTrigger = new TriggerBinding { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "one", IsEnabled = true,
            TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "one", Version = new SemanticVersion(1, 0, 0) } };
        var secondTrigger = new TriggerBinding { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "two", IsEnabled = true,
            TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "two", Version = new SemanticVersion(1, 0, 0) } };
        await triggers.Create(firstTrigger);
        await triggers.Create(secondTrigger);
        var stage = new StageDefinition { Id = Id.New(), OrchestrationVersionId = version.Id, Key = "common", Name = "Common", IsEnabled = true };
        await stages.Create(stage);
        var first = new TaskDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Key = "first", Name = "First", Notes = "", IsEnabled = true,
            Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "first", Version = new SemanticVersion(1, 0, 0) } };
        var second = new TaskDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Key = "second", Name = "Second", Notes = "", IsEnabled = true,
            Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "second", Version = new SemanticVersion(1, 0, 0) } };
        var common = new TaskDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Key = "common", Name = "Common", Notes = "", IsEnabled = true,
            Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "common", Version = new SemanticVersion(1, 0, 0) } };
        await tasks.Create(first);
        await tasks.Create(second);
        await tasks.Create(common);
        var builder = new OrchestrationVersionArtifactSnapshotBuilder(triggers,
            sp.GetRequiredService<IVariableDefinitionRepository>(), stages, tasks,
            sp.GetRequiredService<IParallelGroupRepository>(), sp.GetRequiredService<IBranchRuleRepository>(),
            Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>());
        var graph = new TriggerPathGraphArtifact([first.Id, second.Id, common.Id],
            [new(first.Id, common.Id), new(second.Id, common.Id)],
            [new(firstTrigger.Id, first.Id), new(secondTrigger.Id, second.Id)]);
        var command = new UpdateOrchestrationVersionCommand(version.Id.ToString(), "1", "", "draft", "", "test")
        { UpdateTriggerPathGraph = true, TriggerPathGraph = graph };
        await new UpdateOrchestrationVersionCommandHandler(versions, builder).Handle(command, CancellationToken.None);
        var reloaded = await versions.GetById(version.Id);
        var complete = await builder.Build(reloaded);
        var definition = new OrchestrationDefinition { Id = version.OrchestrationDefinitionId, Key = "test", Name = "Test", Domain = "test", CreatedBy = "test" };
        var json = new OrchestrationArtifactPayloadFactory().CreatePayloadJson(definition, complete);
        var projected = JsonSerializer.Deserialize<OrchestrationArtifact>(json)!;

        Assert.True(projected.TriggerPathGraph.ToGraph().ReachableFrom(firstTrigger.Id).SetEquals([first.Id, common.Id]));
        Assert.True(projected.TriggerPathGraph.ToGraph().ReachableFrom(secondTrigger.Id).SetEquals([second.Id, common.Id]));
        Assert.Contains(projected.RequiredCapabilities, TriggerGraphRequirements.Matches);
        var invalid = Assert.Throws<ArgumentException>(() => new DefaultOrchestrationArtifactMigrator().Migrate(projected));
        Assert.Contains("terminal outcome", invalid.Message);
    }
}
