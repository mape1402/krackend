using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class OrchestrationVersionPackageServiceTests
{
    [Fact]
    public async Task ImportRejectsSwitchGatesWithoutAGraph()
    {
        var service = CreateService();
        var inspection = service.Inspect(CreatePackageJson(includeSwitch: true));
        Assert.False(inspection.IsValid);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ImportAsync(Id.New().ToString(), CreatePackageJson(includeSwitch: true), "operator"));
        Assert.Contains("switch requires a trigger graph", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PackageWithNormalizationGateIsReportedAsImportable()
    {
        var service = CreateService();
        var package = CreatePackageJson(includeGates: true);
        var inspection = service.Inspect(package);
        Assert.True(inspection.IsValid);
    }

    [Fact]
    public void InspectAcceptsACurrentIntegrityProtectedPackage()
    {
        var service = CreateService();

        var result = service.Inspect(CreatePackageJson());

        Assert.True(result.IsValid);
        Assert.Equal("sales.sale.created", result.OrchestrationKey);
        Assert.Equal(1, result.StageCount);
        Assert.Equal(1, result.TaskCount);
    }

    [Fact]
    public void InspectRejectsAPackageWhoseArtifactChecksumWasChanged()
    {
        var service = CreateService();
        var packageJson = CreatePackageJson().Replace("sha256:", "sha256:changed", StringComparison.Ordinal);

        var result = service.Inspect(packageJson);

        Assert.False(result.IsValid);
        Assert.Contains("checksum", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InspectRejectsAnUnknownPackageSchema()
    {
        var service = CreateService();
        var packageJson = CreatePackageJson().Replace("\"SchemaVersion\":2", "\"SchemaVersion\":99", StringComparison.Ordinal);

        var result = service.Inspect(packageJson);

        Assert.False(result.IsValid);
        Assert.Contains("not supported", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InspectRejectsAPackageWithoutSourceVersionIdentity()
    {
        var service = CreateService();
        var package = JsonNode.Parse(CreatePackageJson())!.AsObject();
        package["Source"] = null;

        var result = service.Inspect(package.ToJsonString());

        Assert.False(result.IsValid);
        Assert.Contains("source orchestration version", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportCreatesDraftInsideTheExistingOrchestrationAsOneTransaction(bool linked)
    {
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var unitOfWork = Substitute.For<IControlPlaneUnitOfWork>();
        var createdVersions = new List<OrchestrationVersion>();
        var createdStages = new List<StageDefinition>();
        var createdTasks = new List<TaskDefinition>();

        var definitionId = Id.New();
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId));
        versions.GetAll(definitionId, Arg.Any<PagedSettings>(), Arg.Any<CancellationToken>()).Returns(EmptyVersions());
        versions.Create(Arg.Do<OrchestrationVersion>(createdVersions.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var stages = Substitute.For<IStageRepository>();
        stages.Create(Arg.Do<StageDefinition>(createdStages.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var tasks = Substitute.For<ITaskRepository>();
        tasks.Create(Arg.Do<TaskDefinition>(createdTasks.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        unitOfWork.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<CancellationToken, Task>>(0)(call.ArgAt<CancellationToken>(1)));

        var service = CreateService(definitions, versions, stages, unitOfWork, taskDefinitions: tasks);

        var target = new BackendMapVersion(Guid.NewGuid(), "sales.create", "1.0.0", "orders");
        var context = new BackendMapVersion(Guid.NewGuid(), "sales", "1", "domain");
        var pin = linked ? new BackendMapBinding("command", new BackendMapEntry(target, context, null)) : null;
        var importedVersionId = await service.ImportAsync(definitionId.ToString(), pin is null ? CreatePackageJson() : CreateLinkedPackageJson(pin), "operator");

        var version = Assert.Single(createdVersions);
        Assert.Equal(definitionId, version.OrchestrationDefinitionId);
        Assert.Equal(OrchestrationVersionStatus.Draft, version.Status);
        Assert.Equal(version.Id.ToString(), importedVersionId);
        Assert.Single(createdStages);
        var importedTask = Assert.Single(createdTasks);
        var messaging = Assert.IsType<MessagingTaskConfiguration>(importedTask.Configuration);
        Assert.Equal("sales-commands", messaging.RoutingScope);
        Assert.Equal(pin, messaging.SchemaBinding?.BackendMap);
        Assert.Equal(pin, messaging.RequestSchemaBinding?.BackendMap);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportRemapsTriggerGraphToImportedStagesAndTasks(bool includeSwitch)
    {
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var unitOfWork = Substitute.For<IControlPlaneUnitOfWork>();
        var stages = Substitute.For<IStageRepository>();
        var tasks = Substitute.For<ITaskRepository>();
        var createdVersions = new List<OrchestrationVersion>();
        var createdStages = new List<StageDefinition>();
        var createdTasks = new List<TaskDefinition>();
        var definitionId = Id.New();
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId));
        versions.GetAll(definitionId, Arg.Any<PagedSettings>(), Arg.Any<CancellationToken>()).Returns(EmptyVersions());
        versions.Create(Arg.Do<OrchestrationVersion>(createdVersions.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        stages.Create(Arg.Do<StageDefinition>(createdStages.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        tasks.Create(Arg.Do<TaskDefinition>(createdTasks.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        unitOfWork.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<CancellationToken, Task>>(0)(call.ArgAt<CancellationToken>(1)));
        var packageJson = CreatePackageJson(includeGraph: true, includeGates: true, includeSwitch: includeSwitch);
        var original = JsonSerializer.Deserialize<OrchestrationArtifact>(
            JsonSerializer.Deserialize<OrchestrationVersionPackage>(packageJson)!.ArtifactJson)!;

        await CreateService(definitions, versions, stages, unitOfWork, taskDefinitions: tasks)
            .ImportAsync(definitionId.ToString(), packageJson, "operator");

        var graph = Assert.Single(createdVersions).TriggerPathGraph;
        Assert.Equal(Assert.Single(createdStages).Id, graph.Entries[0].Entry);
        var gate = Assert.Single(Assert.Single(createdVersions).NormalizationGates);
        Assert.Equal(gate.Id, graph.Edges[0].To);
        if (includeSwitch)
        {
            var branch = Assert.Single(createdVersions.Single().SwitchGates);
            var option = Assert.Single(branch.Options);
            Assert.NotEqual(original.SwitchGates.Single().Id, branch.Id);
            Assert.NotEqual(original.SwitchGates.Single().Options.Single().Id, option.Id);
            Assert.Equal(branch.Id, option.PayloadSchema.ElementId);
            Assert.Equal(branch.Id, graph.Edges[1].To);
            Assert.Equal(Assert.Single(createdTasks).Id, graph.Edges[2].To);
            Assert.Equal(option.Target, graph.Edges[2].To);
            var join = Assert.Single(graph.Joins);
            Assert.Equal(option.Target, join.Target.Element);
            Assert.Equal(branch.Id, join.PayloadSource);
            Assert.Equal(new[] { gate.Id, branch.Id }, join.Sources);
            Assert.Equal(branch.Id, join.CanonicalPayload.ElementId);
            Assert.Equal(original.TriggerPathGraph.Joins.Single().CanonicalPayload.ContractId, join.CanonicalPayload.ContractId);
            Assert.NotEqual(original.TriggerPathGraph.Joins.Single().CanonicalPayload.Id, join.CanonicalPayload.Id);
        }
        else
        {
            Assert.Equal(Assert.Single(createdTasks).Id, graph.Edges[1].To);
            Assert.Null(graph.Joins);
        }
        Assert.Equal(Assert.Single(createdTasks).Id, Assert.Single(graph.Terminals).Node);
        Assert.Equal(TriggerPathTerminalOutcome.Success, Assert.Single(graph.Terminals).Outcome);
        Assert.NotEqual(original.NormalizationGates[0].Id, gate.Id);
        Assert.Equal(original.NormalizationGates[0].CanonicalOutput.ContractId, gate.CanonicalOutput.ContractId);
        Assert.Equal(gate.Id, gate.CanonicalOutput.ElementId);
        Assert.Equal(Assert.Single(createdTasks).Id, gate.Inputs[0].InputSchema.ElementId);
        Assert.Equal(original.NormalizationGates[0].Inputs[0].InputSchema.ContractId, gate.Inputs[0].InputSchema.ContractId);
        Assert.NotEqual(original.TriggerPathGraph.Entries[0].Trigger, graph.Entries[0].Trigger);
        await versions.Received(1).Update(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportRejectsAPackageForADifferentOrchestrationBeforeWritingAnything()
    {
        var definitionId = Id.New();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId, "inventory.stock.updated"));

        var service = CreateService(definitions: definitions, versions: versions);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ImportAsync(definitionId.ToString(), CreatePackageJson(), "operator"));

        Assert.Contains("different orchestration key", exception.Message, StringComparison.OrdinalIgnoreCase);
        await versions.DidNotReceive().Create(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportRejectsWhenTheDestinationAlreadyHasAnActiveDraft()
    {
        var definitionId = Id.New();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId));
        versions.GetAll(definitionId, Arg.Any<PagedSettings>(), Arg.Any<CancellationToken>()).Returns(
            new PagedResult<OrchestrationVersion>(
                1,
                1,
                1,
                1000,
                [CreateVersion(Id.New(), definitionId, OrchestrationVersionStatus.Draft)]));

        var service = CreateService(definitions: definitions, versions: versions);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ImportAsync(definitionId.ToString(), CreatePackageJson(), "operator"));

        Assert.Contains("active Draft", exception.Message, StringComparison.OrdinalIgnoreCase);
        await versions.DidNotReceive().Create(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportKeepsTheSourceLifecycleAsAuditOnlyAndAlwaysCreatesADraft()
    {
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var unitOfWork = Substitute.For<IControlPlaneUnitOfWork>();
        var createdVersions = new List<OrchestrationVersion>();
        var definitionId = Id.New();
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId));
        versions.GetAll(definitionId, Arg.Any<PagedSettings>(), Arg.Any<CancellationToken>()).Returns(
            EmptyVersions());
        versions.Create(Arg.Do<OrchestrationVersion>(createdVersions.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        unitOfWork.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<CancellationToken, Task>>(0)(call.ArgAt<CancellationToken>(1)));

        var service = CreateService(definitions: definitions, versions: versions, unitOfWork: unitOfWork);
        var deployedSource = CreatePackageJson()
            .Replace("\"Version\":\"\"", "\"Version\":\"2.4.1\"", StringComparison.Ordinal)
            .Replace("\"Status\":\"Draft\"", "\"Status\":\"Deployed\"", StringComparison.Ordinal);

        await service.ImportAsync(definitionId.ToString(), deployedSource, "operator");

        var imported = Assert.Single(createdVersions);
        Assert.Equal(OrchestrationVersionStatus.Draft, imported.Status);
        Assert.Null(imported.Version);
        Assert.Contains("2.4.1", imported.Notes, StringComparison.Ordinal);
        Assert.Contains("Deployed", imported.Notes, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectRejectsAnAbandonedSourceVersion()
    {
        var service = CreateService();
        var packageJson = CreatePackageJson().Replace("\"Status\":\"Draft\"", "\"Status\":\"Abandoned\"", StringComparison.Ordinal);

        var result = service.Inspect(packageJson);

        Assert.False(result.IsValid);
        Assert.Contains("Abandoned", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportRejectsAnAbandonedVersionBeforeItBuildsTheGraph()
    {
        var versionId = Id.New();
        var definitionId = Id.New();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(versionId, Arg.Any<CancellationToken>()).Returns(CreateVersion(versionId, definitionId, OrchestrationVersionStatus.Abandoned));

        var service = CreateService(versions: versions);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportAsync(versionId.ToString()));

        Assert.Contains("Abandoned", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportAllowsNonAbandonedVersionAndKeepsSourceVersionAsInformationalData()
    {
        var versionId = Id.New();
        var definitionId = Id.New();
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        var payloads = Substitute.For<IOrchestrationArtifactPayloadFactory>();
        var version = CreateVersion(versionId, definitionId, OrchestrationVersionStatus.Deployed);
        var node = Id.New();
        version.TriggerPathGraph = new TriggerPathGraphArtifact([node], [], [new(Id.New(), node)]);
        version.Version = new SemanticVersion(2, 4, 1);
        version.VersionLabel = "stable";
        versions.GetById(versionId, Arg.Any<CancellationToken>()).Returns(version);
        definitions.GetById(definitionId, Arg.Any<CancellationToken>()).Returns(CreateDefinition(definitionId));
        payloads.CreatePayloadJson(Arg.Any<OrchestrationDefinition>(), Arg.Any<OrchestrationVersion>()).Returns("{\"kind\":\"portable\"}");

        var service = CreateService(definitions: definitions, versions: versions, payloadFactory: payloads);

        var package = await service.ExportAsync(versionId.ToString());

        Assert.Equal(OrchestrationVersionPackage.CurrentSchemaVersion, package.SchemaVersion);
        Assert.Equal(OrchestrationVersionPackage.Kind, package.PackageKind);
        Assert.Equal("2.4.1", package.Source.Version);
        Assert.Equal("Deployed", package.Source.Status);
        Assert.Equal("stable", package.Source.Label);
        Assert.Equal("sha256:66dbce477a155b8d58cc5c4a007df1d37b2fb7cbc22b2a0664bafce51ba78334", package.ArtifactChecksum);
        payloads.Received(1).CreatePayloadJson(Arg.Any<OrchestrationDefinition>(),
            Arg.Is<OrchestrationVersion>(copy => copy.TriggerPathGraph == version.TriggerPathGraph));
    }

    private static OrchestrationVersionPackageService CreateService(
        IOrchestrationDefinitionRepository? definitions = null,
        IOrchestrationVersionRepository? versions = null,
        IStageRepository? stages = null,
        IControlPlaneUnitOfWork? unitOfWork = null,
        IOrchestrationArtifactPayloadFactory? payloadFactory = null,
        ITaskRepository? taskDefinitions = null)
    {
        var triggers = Substitute.For<ITriggerBindingRepository>();
        var variables = Substitute.For<IVariableDefinitionRepository>();
        taskDefinitions ??= Substitute.For<ITaskRepository>();
        var groups = Substitute.For<IParallelGroupRepository>();
        var branches = Substitute.For<IBranchRuleRepository>();
        var metadata = Substitute.For<IMetadataDescriptorRepository>();
        triggers.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<TriggerBinding>>([]));
        variables.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<VariableDefinition>>([]));
        (stages ??= Substitute.For<IStageRepository>()).GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<StageDefinition>>([]));
        taskDefinitions.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<TaskDefinition>>([]));
        groups.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<ParallelGroupDefinition>>([]));
        branches.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<BranchRuleDefinition>>([]));
        metadata.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyCollection<MetadataDescriptor>>([]));
        return new(
            definitions ?? Substitute.For<IOrchestrationDefinitionRepository>(),
            versions ?? Substitute.For<IOrchestrationVersionRepository>(),
            triggers,
            variables,
            stages,
            taskDefinitions,
            groups,
            branches,
            metadata,
            payloadFactory ?? Substitute.For<IOrchestrationArtifactPayloadFactory>(),
            unitOfWork ?? Substitute.For<IControlPlaneUnitOfWork>());
    }

    private static string CreateLinkedPackageJson(BackendMapBinding pin)
    {
        var package = JsonNode.Parse(CreatePackageJson())!.AsObject();
        var artifact = JsonNode.Parse(package["ArtifactJson"]!.GetValue<string>())!;
        var task = artifact["StageDefinitions"]![0]!["TaskDefinitions"]![0]!;
        var configuration = task["Configuration"]!;
        var binding = new SchemaBindingArtifact(Id.New(), ElementType.Task, Id.New(), Id.New(),
            "sales.create", new SemanticVersion(1, 0, 0), Id.New(), false)
        {
            ContractKind = SchemaContractKind.CommandRequest,
            BackendMap = pin
        };
        configuration["SchemaBinding"] = JsonSerializer.SerializeToNode(binding);
        configuration["RequestSchemaBinding"] = JsonSerializer.SerializeToNode(binding);
        var json = artifact.ToJsonString();
        package["ArtifactJson"] = json;
        package["ArtifactChecksum"] = $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant()}";
        return package.ToJsonString();
    }

    private static OrchestrationDefinition CreateDefinition(Id id, string key = "sales.sale.created") => new()
    {
        Id = id,
        Key = key,
        Name = "Sale created",
        CreatedBy = "test"
    };

    private static OrchestrationVersion CreateVersion(Id id, Id definitionId, OrchestrationVersionStatus status) => new()
    {
        Id = id,
        OrchestrationDefinitionId = definitionId,
        Status = status,
        Checksum = new Checksum("test"),
        CreatedBy = "test"
    };

    private static PagedResult<OrchestrationVersion> EmptyVersions() => new(1, 1, 0, 1000, []);

    private static string CreatePackageJson(bool includeGraph = false, bool includeGates = false, bool includeSwitch = false)
    {
        var task = new TaskArtifact(
            Id.New(), "sales.create", "Create sale", 0, string.Empty, TaskKind.Messaging,
            TaskExecutionMode.Sequential, null, null!, null!,
            new MessagingTaskConfigurationArtifact("sales.create", new SemanticVersion(1, 0, 0), null!)
            {
                RoutingScope = "sales-commands"
            },
            null!, null!, OnErrorPolicy.Stop, null!, TaskDispatchType.FireAndForget, true);
        var artifact = new OrchestrationArtifact(
            Id.New(), Id.New(), "sales.sale.created", "Sale created", "Sales", new SemanticVersion(0, 0, 0),
            new Checksum("draft:portable"), [], [],
            [new StageArtifact(Id.New(), "sales", "Sales", 0, true, null!, [task], [], [])]);
        if (includeGraph)
        {
            var trigger = new TriggerBindingArtifact(Id.New(), TriggerType.Event,
                new EventTriggerChannelArtifact(null!, "events.sales", new SemanticVersion(1, 0, 0)), true);
            var stage = artifact.StageDefinitions[0];
            artifact = artifact with
            {
                TriggerBindings = [trigger],
                TriggerPathGraph = new TriggerPathGraphArtifact([stage.Id, task.Id],
                    [new(stage.Id, task.Id)], [new(trigger.Id, stage.Id)])
                {
                    Terminals = [new(task.Id, TriggerPathTerminalOutcome.Success)]
                }
            };
        }
        if (includeGates)
        {
            var gateId = Id.New();
            var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(),
                "input", new SemanticVersion(1, 0, 0), Id.New(), false);
            var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
            var inputSchema = schema with { Id = Id.New(), ElementType = ElementType.Task, ElementId = task.Id };
            artifact = artifact with { NormalizationGates = [new NormalizationGateArtifact(gateId, "normalize", schema,
                [new NormalizationInputArtifact("v1", inputSchema, mapping)])] };
            if (artifact.TriggerPathGraph is { } graph)
            {
                var gate = artifact.NormalizationGates[0];
                var oldEdge = graph.Edges[0];
                artifact = artifact with { TriggerPathGraph = new TriggerPathGraphArtifact(
                    [.. graph.Nodes, gate.Id], [new(oldEdge.From, gate.Id), new(gate.Id, oldEdge.To)], graph.Entries)
                    { Terminals = graph.Terminals } };
            }
        }
        if (includeSwitch)
        {
            var gateId = Id.New();
            var schema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, gateId, Id.New(), "payload", new SemanticVersion(1, 0, 0), Id.New(), false);
            var condition = new ExecutionConditionArtifact(EngineType.DSL, new DslConditionConfigurationArtifact(new Expression("true"))) { IsEnabled = true };
            artifact = artifact with { SwitchGates = [new SwitchGateArtifact(gateId, "switch", [new(Id.New(), "yes", condition, task.Id, schema)])] };
            if (artifact.TriggerPathGraph is { } graph)
            {
                var origin = graph.Edges.Last().From;
                artifact = artifact with
                {
                    TriggerPathGraph = graph with
                    {
                        Nodes = [.. graph.Nodes, gateId],
                        Edges = [.. graph.Edges.SkipLast(1), new(origin, gateId), new(gateId, task.Id), new(origin, task.Id)],
                        Joins = [new(new(task.Id, TriggerEventPortKind.TaskStarted), [origin, gateId],
                            TriggerJoinMode.AllActive, schema, gateId)]
                    }
                };
            }
        }
        var artifactJson = JsonSerializer.Serialize(artifact);
        var package = new OrchestrationVersionPackage
        {
            Source = new("sales.sale.created", Id.New().ToString(), string.Empty, "Draft", string.Empty),
            ArtifactJson = artifactJson,
            ArtifactChecksum = $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(artifactJson))).ToLowerInvariant()}",
        };
        return JsonSerializer.Serialize(package);
    }
}
