using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.RetryStrategies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TimeoutBehaviorPolicies;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;

namespace Krackend.Sagas.Orchestrations.Tests.Storage;

public sealed class ControlPlaneEntityFrameworkDesignRepositoryTests
{
    [Fact]
    public async Task VersionRepositoryRoundTripsAndUpdatesTriggerGraphInRelationalStore()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationVersionRepository>();
        var version = Version(Id.New(), 1);
        var trigger = Id.New();
        var first = Id.New();
        var second = Id.New();
        version.TriggerPathGraph = new TriggerPathGraphArtifact([first, second],
            [new(first, second)], [new(trigger, first)]);
        var inputSchema = new SchemaBindingArtifact(Id.New(), ElementType.Orchestration, version.Id, Id.New(),
            "input", new SemanticVersion(1, 0, 0), Id.New(), false);
        var mapping = new TransformationArtifact(EngineType.DSL, new DslTransformationConfigurationArtifact { Dsl = "{}" }) { IsEnabled = true };
        version.NormalizationGates = [new NormalizationGateArtifact(Id.New(), "normalize", inputSchema,
            [new NormalizationInputArtifact("v1", inputSchema, mapping)])];
        await repository.Create(version);

        var reloaded = await repository.GetById(version.Id);
        Assert.True(reloaded.TriggerPathGraph.ToGraph().ReachableFrom(trigger).SetEquals([first, second]));
        Assert.Equal("normalize", Assert.Single(reloaded.NormalizationGates).Key);
        Assert.Single(reloaded.NormalizationGates).Validate();
        reloaded.TriggerPathGraph = null!;
        reloaded.NormalizationGates = null!;
        await repository.Update(reloaded);
        Assert.Null((await repository.GetById(version.Id)).TriggerPathGraph);
        Assert.Null((await repository.GetById(version.Id)).NormalizationGates);
    }

    [Fact]
    public async Task ActiveSuggestionsFilterBeforeRelationalPaging()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>().Database.EnsureCreatedAsync();
        var domains = scope.ServiceProvider.GetRequiredService<IDomainRepository>();
        var teams = scope.ServiceProvider.GetRequiredService<Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage.ITeamRepository>();
        foreach (var (key, active) in new[] { ("match_1", false), ("match_2", true), ("match_3", true), ("other", true) })
        {
            await domains.Upsert(new Domain { Id = Id.New(), Key = key, DisplayName = key, Description = "", IsActive = active, CreatedOnUtc = DateTime.UtcNow });
            await teams.Upsert(new Krackend.Sagas.Orchestrations.ControlPlane.Security.Core.Team { Id = Id.New(), Key = key, DisplayName = key, Description = "", IsActive = active, CreatedOnUtc = DateTime.UtcNow });
        }

        var settings = new PagedSettings(1, 1, [], [new QuerySort("displayName", false), new QuerySort("key", false)]);
        var domainPage = await domains.SearchActive(settings, "match");
        var teamPage = await teams.SearchActive(1, 1, "match");
        Assert.Equal(2, domainPage.TotalRows);
        Assert.Equal("match_2", Assert.Single(domainPage.Rows).Key);
        Assert.Equal(2, teamPage.TotalRows);
        Assert.Equal("match_2", Assert.Single(teamPage.Rows).Key);
        Assert.Equal("match_3", Assert.Single((await teams.SearchActive(2, 1, "match")).Rows).Key);
        Assert.Equal(2, (await domains.SearchActive(settings, "MATCH")).TotalRows);
        Assert.Equal(2, (await teams.SearchActive(1, 1, "MATCH")).TotalRows);
        Assert.Equal(3, (await teams.GetAll(1, 10, "MATCH")).TotalRows);
        Assert.Equal(0, (await domains.GetAll(settings, "%")).TotalRows);
        Assert.Equal(0, (await teams.GetAll(1, 10, "%")).TotalRows);
    }

    [Fact]
    public async Task VersionSearchAndOrderingAreAppliedBeforeRelationalPaging()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDbContext>();
        await context.Database.EnsureCreatedAsync();
        var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationVersionRepository>();
        var definitionId = Id.New();
        var first = Version(definitionId, 1); first.Status = OrchestrationVersionStatus.Deployed; first.VersionLabel = "First release";
        first.MaxInstanceDurationSeconds = 172800; first.IdleDurationSeconds = 3600;
        var second = Version(definitionId, 2); second.Status = OrchestrationVersionStatus.Deployed; second.VersionLabel = "Second release";
        var draft = Version(definitionId, 3); draft.Version = null; draft.VersionLabel = string.Empty;
        first.CreatedOnUtc = DateTime.UtcNow.AddMinutes(-1); second.CreatedOnUtc = DateTime.UtcNow;
        await repository.Create(first);
        var savedPolicy = await repository.GetById(first.Id);
        Assert.Equal(172800, savedPolicy.MaxInstanceDurationSeconds);
        Assert.Equal(3600, savedPolicy.IdleDurationSeconds);
        await repository.Create(second);
        await repository.Create(draft);
        var settings = new PagedSettings(1, 1, [],
            [new QuerySort("createdOnUtc", true), new QuerySort("id", true)]);
        var result = await repository.Search(definitionId, settings, "release");
        Assert.Equal(2, result.TotalRows);
        Assert.Equal(second.Id, Assert.Single(result.Rows).Id);
        var byVersion = await repository.Search(definitionId, new PagedSettings(1, 10,
            [], [new QuerySort("createdOnUtc", true)]), "1.0");
        Assert.Equal(first.Id, Assert.Single(byVersion.Rows).Id);
        var byDraft = await repository.Search(definitionId, new PagedSettings(1, 10, [], [new QuerySort("createdOnUtc", true)]), "dra");
        Assert.Equal(draft.Id, Assert.Single(byDraft.Rows).Id);
    }

    [Fact]
    public async Task OrchestrationSearchFiltersBeforePaging()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationDefinitionRepository>();
        foreach (var key in new[] { "alpha", "sale_one", "sale_two", "sale_three" })
            await repository.Create(new OrchestrationDefinition
            {
                Id = Id.New(), Key = key, Name = key, Description = "test", Domain = "test",
                IsActive = true, CreatedOnUtc = DateTime.UtcNow, CreatedBy = "tests"
            });

        var result = await repository.Search(new PagedSettings(2, 2, [], [new QuerySort("key", false)]), "sale");

        Assert.Equal(3, result.TotalRows);
        Assert.Equal("sale_two", Assert.Single(result.Rows).Key);
    }

    [Fact]
    public async Task DesignRepositoriesPersistAndReadCompleteMessagingDefinition()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        var domainRepository = services.GetRequiredService<IDomainRepository>();
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var taskRepository = services.GetRequiredService<ITaskRepository>();
        var triggerRepository = services.GetRequiredService<ITriggerBindingRepository>();
        var variableRepository = services.GetRequiredService<IVariableDefinitionRepository>();
        var parallelRepository = services.GetRequiredService<IParallelGroupRepository>();
        var branchRepository = services.GetRequiredService<IBranchRuleRepository>();

        var domain = new Domain
        {
            Id = Id.New(),
            Key = "sales",
            DisplayName = "Sales",
            Description = "Sales domain",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
        };

        await domainRepository.Upsert(domain);

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "sales.sale.created",
            Name = "Sale Created",
            Description = "Happy path",
            Domain = domain.Key,
            DomainId = domain.Id,
            IsActive = true,
            Tags = ["sales", "messaging"],
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
        };

        await definitionRepository.Create(definition);

        var version = new OrchestrationVersion
        {
            Id = Id.New(),
            OrchestrationDefinitionId = definition.Id,
            Version = new SemanticVersion(1, 2, 3),
            Status = OrchestrationVersionStatus.Draft,
            VersionLabel = "1.2.3",
            Description = "Version under test",
            Checksum = new Checksum("sha256:definition"),
            Notes = "Roundtrip",
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
        };

        await versionRepository.Create(version);

        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "fulfillment",
            Name = "Fulfillment",
            Description = "Reserves inventory and charges payment",
            Order = 2,
            HasExecutionCondition = true,
            ExecutionCondition = DslCondition("$trigger.ShouldFulfill"),
        };

        await stageRepository.Create(stage);

        var parallelGroup = new ParallelGroupDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Name = "External operations",
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = null,
        };

        await parallelRepository.Create(parallelGroup);

        var messagingTask = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "inventories.reserve",
            Name = "Reserve inventory",
            Order = 1,
            Notes = "Uses request and response schemas",
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Parallel,
            ParallelGroupId = parallelGroup.Id,
            HasExecutionCondition = true,
            ExecutionCondition = DslCondition("$trigger.CanReserve"),
            HasTransformation = true,
            Transformation = DslTransformation("map reserve request"),
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "inventories.reserve",
                Version = new SemanticVersion(1, 0, 0),
                HasSchemaValidation = true,
                RequestSchemaBinding = SchemaBinding(messagingTaskId: null, ElementType.Task, SchemaContractKind.CommandRequest, "inventories.reserve.request"),
                ResponseSchemaBinding = SchemaBinding(messagingTaskId: null, ElementType.Task, SchemaContractKind.CommandResponse, "inventories.reserve.response"),
                HasRequestValidation = true,
                RequestValidation = DslValidation("validate reserve request", "ReserveRequestInvalid"),
                HasResponseValidation = true,
                ResponseValidation = DslValidation("validate reserve response", "ReserveResponseInvalid"),
            },
            RetryPolicy = RetryPolicy(),
            TimeoutPolicy = TimeoutFailPolicy(),
            OnErrorPolicy = OnErrorPolicy.StopAndCompensate,
            CompensationDefinition = new CompensationDefinition
            {
                CompensationTaskKind = TaskKind.Messaging,
                DispatchType = TaskDispatchType.FireAndWaitCallback,
                HasTransformation = true,
                Transformation = DslTransformation("map release inventory"),
                HasExecutionCondition = true,
                ExecutionCondition = DslCondition("$tasks['inventories.reserve'].Succeeded"),
                Configuration = new MessagingTaskConfiguration
                {
                    Topic = "inventories.release",
                    Version = new SemanticVersion(1, 0, 0),
                    RequestSchemaBinding = SchemaBinding(null, ElementType.Task, SchemaContractKind.CommandRequest, "inventories.release.request"),
                    HasRequestValidation = true,
                    RequestValidation = DslValidation("validate release request", "ReleaseRequestInvalid"),
                },
                RetryPolicy = RetryPolicy(),
                TimeoutPolicy = TimeoutWaitPolicy(),
            },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true,
        };

        var requestBinding = ((MessagingTaskConfiguration)messagingTask.Configuration).RequestSchemaBinding;
        var responseBinding = ((MessagingTaskConfiguration)messagingTask.Configuration).ResponseSchemaBinding;
        requestBinding.ElementId = messagingTask.Id;
        responseBinding.ElementId = messagingTask.Id;

        await taskRepository.Create(messagingTask);

        var httpTask = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "notifications.email",
            Name = "Send email",
            Order = 2,
            Kind = TaskKind.Http,
            ExecutionMode = TaskExecutionMode.Sequential,
            HasTransformation = false,
            Configuration = new HttpTaskConfiguration
            {
                BaseUrlVariableRef = "notifications.base-url",
                RelativePath = "/api/email",
                Method = "POST",
                HeadersTemplate = JsonNode.Parse("""{"x-flow":"sale"}"""),
                QueryTemplate = JsonNode.Parse("""{"priority":"normal"}"""),
                ExpectedStatusCodes = [200, 202],
                AllowSyncResponse = true,
                HasSchemaValidation = true,
                SchemaBinding = SchemaBinding(null, ElementType.Task, SchemaContractKind.CommandRequest, "notifications.email.request"),
            },
            DispatchType = TaskDispatchType.FireAndWait,
            IsEnabled = true,
        };

        ((HttpTaskConfiguration)httpTask.Configuration).SchemaBinding.ElementId = httpTask.Id;

        await taskRepository.Create(httpTask);

        var pluginTask = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "audit.plugin",
            Name = "Audit plugin",
            Order = 3,
            Kind = TaskKind.Plugin,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new PluginTaskConfiguration { PluginId = Id.New() },
            DispatchType = TaskDispatchType.FireAndForget,
            IsEnabled = true,
        };

        await taskRepository.Create(pluginTask);

        var humanTask = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "approval.manual",
            Name = "Manual approval",
            Order = 4,
            Kind = TaskKind.HumanApproval,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new HumanApprovalTaskConfiguration(),
            DispatchType = TaskDispatchType.FireAndForget,
            IsEnabled = false,
        };

        await taskRepository.Create(humanTask);

        var branchRule = new BranchRuleDefinition
        {
            Id = Id.New(),
            FromType = ElementType.Stage,
            FromId = stage.Id,
            Condition = DslCondition("$tasks['inventories.reserve'].Succeeded"),
            NavigateToType = ElementType.Task,
            NavigateToId = httpTask.Id,
        };

        await branchRepository.Create(branchRule);

        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "sale-created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            Description = "Sale created event",
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.sales.sale.created",
                Version = new SemanticVersion(1, 2, 3),
                HasSchemaValidation = true,
                SchemaBinding = SchemaBinding(null, ElementType.Orchestration, SchemaContractKind.Event, "sales.sale.created"),
                HasValidation = true,
                Validation = DslValidation("validate trigger", "SaleCreatedInvalid"),
            },
        };

        trigger.TriggerChannel.SchemaBinding.ElementId = version.Id;
        await triggerRepository.Create(trigger);

        var variable = new VariableDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "notifications.base-url",
            DisplayName = "Notifications base url",
            Description = "HTTP endpoint",
            Scope = VariableScope.Definition,
            ValueType = VariableValueType.String,
            DefaultValue = "https://notifications.local",
            IsRequired = true,
            IsSensitive = false,
        };

        await variableRepository.Create(variable);

        var persistedDefinition = await definitionRepository.GetById(definition.Id);
        var persistedVersion = await versionRepository.GetById(version.Id);
        var persistedStage = await stageRepository.GetById(stage.Id);
        var persistedTasks = (await taskRepository.GetAll(stage.Id)).ToArray();
        var persistedTrigger = await triggerRepository.GetById(trigger.Id);
        var persistedVariables = (await variableRepository.GetAll(version.Id)).ToArray();
        var persistedBranches = (await branchRepository.GetAll(stage.Id)).ToArray();

        Assert.Equal("Sales", persistedDefinition.DomainDisplayName);
        Assert.Equal(new SemanticVersion(1, 2, 3).ToString(), persistedVersion.Version.ToString());
        Assert.True(persistedStage.HasExecutionCondition);
        Assert.Equal(4, persistedTasks.Length);
        Assert.Single(persistedStage.ParallelGroups);
        Assert.Single(persistedStage.BranchRules);
        Assert.Single(persistedBranches);
        Assert.Single(persistedVariables);

        var persistedMessaging = Assert.IsType<MessagingTaskConfiguration>(persistedTasks[0].Configuration);
        Assert.Equal("inventories.reserve", persistedMessaging.Topic);
        Assert.True(persistedMessaging.HasRequestValidation);
        Assert.True(persistedMessaging.HasResponseValidation);
        Assert.Equal(SchemaContractKind.CommandRequest, persistedMessaging.RequestSchemaBinding.ContractKind);
        Assert.Equal(SchemaContractKind.CommandResponse, persistedMessaging.ResponseSchemaBinding.ContractKind);
        Assert.Equal("ReserveResponseInvalid", persistedMessaging.ResponseValidation.ErrorCode);
        Assert.Equal(2, persistedTasks[0].RetryPolicy.MaxRetries);
        Assert.IsType<FailTimeoutBehaviorPolicy>(persistedTasks[0].TimeoutPolicy.TimeoutBehaviorPolicy);
        Assert.IsType<MessagingTaskConfiguration>(persistedTasks[0].CompensationDefinition.Configuration);

        var persistedHttp = Assert.IsType<HttpTaskConfiguration>(persistedTasks[1].Configuration);
        Assert.True(persistedHttp.AllowSyncResponse);
        Assert.Equal([200, 202], persistedHttp.ExpectedStatusCodes);
        Assert.Equal(SchemaContractKind.CommandRequest, persistedHttp.SchemaBinding.ContractKind);

        Assert.IsType<PluginTaskConfiguration>(persistedTasks[2].Configuration);
        Assert.IsType<HumanApprovalTaskConfiguration>(persistedTasks[3].Configuration);

        var eventChannel = Assert.IsType<EventTriggerChannel>(persistedTrigger.TriggerChannel);
        Assert.Equal("events.sales.sale.created", eventChannel.Topic);
        Assert.True(eventChannel.HasValidation);
        Assert.Equal(SchemaContractKind.Event, eventChannel.SchemaBinding.ContractKind);
    }

    [Fact]
    public async Task DesignRepositoriesUpdateDeleteAndPageDefinitions()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        var domainRepository = services.GetRequiredService<IDomainRepository>();
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var taskRepository = services.GetRequiredService<ITaskRepository>();
        var triggerRepository = services.GetRequiredService<ITriggerBindingRepository>();
        var variableRepository = services.GetRequiredService<IVariableDefinitionRepository>();
        var parallelRepository = services.GetRequiredService<IParallelGroupRepository>();
        var branchRepository = services.GetRequiredService<IBranchRuleRepository>();

        var domain = new Domain
        {
            Id = Id.New(),
            Key = "billing",
            DisplayName = "Billing",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
        };

        await domainRepository.Upsert(domain);
        await domainRepository.SetIsActive(domain.Id, false);

        var inactiveDomain = await domainRepository.GetByKey("billing");
        Assert.False(inactiveDomain.IsActive);

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "billing.invoice.created",
            Name = "Invoice Created",
            Domain = domain.Key,
            DomainId = domain.Id,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
            IsActive = true,
        };

        await definitionRepository.Create(definition);
        definition.Name = "Invoice Created Updated";
        definition.Tags = ["billing", "updated"];
        await definitionRepository.Update(definition);
        await definitionRepository.SetIsActive(definition.Id, false);

        var versionOne = Version(definition.Id, 1);
        var versionTwo = Version(definition.Id, 2);
        await versionRepository.Create(versionOne);
        await versionRepository.SetStatus(versionOne.Id, OrchestrationVersionStatus.Deployed);
        await versionRepository.Create(versionTwo);
        await versionRepository.SetStatus(versionTwo.Id, OrchestrationVersionStatus.Deployed);

        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = versionTwo.Id,
            Key = "capture",
            Name = "Capture",
            Order = 1,
        };

        await stageRepository.Create(stage);
        await stageRepository.SetExecutionCondition(stage.Id, DslCondition("$trigger.ShouldCapture"));

        var parallelGroup = new ParallelGroupDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Name = "Capture group",
            Order = 3,
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = 4,
            HasExecutionCondition = true,
            ExecutionCondition = DslCondition("$trigger.captureGroup"),
        };
        await parallelRepository.Create(parallelGroup);
        parallelGroup.MaxParallelAgents = 8;
        await parallelRepository.Update(parallelGroup);

        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "payments.capture",
            Name = "Capture payment",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "payments.capture",
                Version = new SemanticVersion(1, 0, 0),
            },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true,
        };

        await taskRepository.Create(task);
        await taskRepository.SetIsEnabled(task.Id, false);
        await taskRepository.SetExecutionCondition(task.Id, DslCondition("$trigger.Total > 0"));
        await taskRepository.SetTransformation(task.Id, DslTransformation("map capture"));

        var branch = new BranchRuleDefinition
        {
            Id = Id.New(),
            FromType = ElementType.Stage,
            FromId = stage.Id,
            Condition = DslCondition("$tasks['payments.capture'].Succeeded"),
            NavigateToType = ElementType.Task,
            NavigateToId = task.Id,
        };
        await branchRepository.Create(branch);
        branch.Condition = DslCondition("$tasks['payments.capture'].Status == 'Succeeded'");
        await branchRepository.Update(branch);

        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = versionTwo.Id,
            Key = "invoice-created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.billing.invoice.created",
                Version = new SemanticVersion(2, 0, 0),
            },
        };
        await triggerRepository.Create(trigger);
        await triggerRepository.SetIsEnabled(trigger.Id, false);

        var variable = new VariableDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = versionTwo.Id,
            Key = "payment.timeout",
            Scope = VariableScope.Definition,
            ValueType = VariableValueType.TimeSpan,
            DefaultValue = "00:00:30",
            IsRequired = true,
        };
        await variableRepository.Create(variable);
        variable.DefaultValue = "00:01:00";
        await variableRepository.Update(variable);

        var paged = await definitionRepository.GetAll(new PagedSettings(1, 10, [], []));
        var versions = await versionRepository.GetAll(definition.Id, new PagedSettings(1, 10, [], []));
        var latest = await versionRepository.GetLatestByOrchestrationDefinitionId(definition.Id, versionTwo.Id);
        var persistedTask = await taskRepository.GetById(task.Id);
        var persistedBranch = await branchRepository.GetById(branch.Id);
        var persistedParallelGroup = await parallelRepository.GetById(parallelGroup.Id);
        var persistedTrigger = await triggerRepository.GetById(trigger.Id);
        var persistedVariable = await variableRepository.GetById(variable.Id);

        Assert.Single(paged.Rows);
        Assert.False(paged.Rows.Single().IsActive);
        Assert.Equal(2, versions.Rows.Count());
        Assert.Equal(versionOne.Id, latest.Id);
        Assert.False(persistedTask.IsEnabled);
        Assert.True(persistedTask.HasExecutionCondition);
        Assert.True(persistedTask.HasTransformation);
        Assert.NotNull(persistedBranch.Condition);
        Assert.Equal(8, persistedParallelGroup.MaxParallelAgents);
        Assert.Equal(3, persistedParallelGroup.Order);
        Assert.True(persistedParallelGroup.HasExecutionCondition);
        Assert.Equal("$trigger.captureGroup",
            Assert.IsType<DslConditionConfiguration>(persistedParallelGroup.ExecutionCondition.Configuration).Expression.ToString());
        Assert.False(persistedTrigger.IsEnabled);
        Assert.Equal("00:01:00", persistedVariable.DefaultValue);

        await branchRepository.Delete(branch.Id);
        await parallelRepository.Delete(parallelGroup.Id);
        await triggerRepository.Delete(trigger.Id);
        await variableRepository.Delete(variable.Id);
        await taskRepository.Delete(task.Id);
        await stageRepository.Delete(stage.Id);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => stageRepository.GetById(stage.Id));
        Assert.Empty(await taskRepository.GetAll(stage.Id));
        Assert.Empty(await triggerRepository.GetAll(versionTwo.Id));
        Assert.Empty(await variableRepository.GetAll(versionTwo.Id));
    }

    [Fact]
    public async Task VersionRepositoryPreventsMultipleOpenDraftsWithoutCallerManagedSlots()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IOrchestrationVersionRepository>();
        var definitionId = Id.New();

        var first = Version(definitionId, 1);
        await repository.Create(first);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.Create(Version(definitionId, 2)));

        Assert.Contains("already has an open draft", exception.Message, StringComparison.Ordinal);
        var persisted = await repository.GetById(first.Id);
        Assert.Equal($"open:{definitionId}", persisted.DraftSlot);
    }

    [Fact]
    public async Task DesignRepositoriesPreserveDisabledOptionalConfigurationAndValidationDefaults()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var taskRepository = services.GetRequiredService<ITaskRepository>();
        var triggerRepository = services.GetRequiredService<ITriggerBindingRepository>();
        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "sales.sale.cancelled",
            Name = "Sale Cancelled",
            Domain = "sales",
            DomainId = Id.New(),
            OwnerTeam = "fulfillment",
            OwnerTeamId = Id.New(),
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
            IsActive = true,
            Tags = null,
        };
        await definitionRepository.Create(definition);
        var version = Version(definition.Id, 9);
        await versionRepository.Create(version);
        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "cancel",
            Name = "Cancel",
            Order = 1,
            HasExecutionCondition = false,
            ExecutionCondition = DslCondition("$trigger.ShouldCancel"),
        };
        await stageRepository.Create(stage);
        var requestBinding = SchemaBinding(null, ElementType.Task, SchemaContractKind.CommandRequest, "sales.cancel.request");
        var responseBinding = SchemaBinding(null, ElementType.Task, SchemaContractKind.CommandResponse, "sales.cancel.response");
        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "sales.cancel",
            Name = "Cancel sale",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            HasExecutionCondition = false,
            ExecutionCondition = DslCondition("$trigger.Total > 0"),
            HasTransformation = false,
            Transformation = DslTransformation("should stay disabled"),
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "sales.cancel",
                Version = new SemanticVersion(9, 0, 0),
                HasSchemaValidation = false,
                SchemaBinding = requestBinding,
                RequestSchemaBinding = requestBinding,
                ResponseSchemaBinding = responseBinding,
                HasRequestValidation = true,
                RequestValidation = null,
                HasResponseValidation = true,
                ResponseValidation = null,
            },
            RetryPolicy = null,
            TimeoutPolicy = TimeoutReconcilePolicy(),
            CompensationDefinition = new CompensationDefinition
            {
                CompensationTaskKind = TaskKind.Http,
                DispatchType = TaskDispatchType.FireAndWait,
                HasTransformation = false,
                HasExecutionCondition = false,
                Configuration = new HttpTaskConfiguration
                {
                    BaseUrlVariableRef = "sales.base-url",
                    RelativePath = "/api/cancel/undo",
                    Method = "POST",
                    ExpectedStatusCodes = [],
                    AllowSyncResponse = false,
                    HasSchemaValidation = false,
                    SchemaBinding = SchemaBinding(null, ElementType.Task, SchemaContractKind.CommandRequest, "sales.cancel.undo.request"),
                },
                TimeoutPolicy = TimeoutReconcilePolicy(),
            },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true,
        };
        requestBinding.ElementId = task.Id;
        responseBinding.ElementId = task.Id;
        await taskRepository.Create(task);
        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "sale-cancelled",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.sales.sale.cancelled",
                Version = new SemanticVersion(9, 0, 0),
                HasSchemaValidation = false,
                SchemaBinding = SchemaBinding(null, ElementType.Orchestration, SchemaContractKind.Event, "sales.sale.cancelled"),
                HasValidation = false,
                Validation = DslValidation("disabled trigger validation", string.Empty),
            },
        };
        trigger.TriggerChannel.SchemaBinding.ElementId = version.Id;
        await triggerRepository.Create(trigger);

        var persistedDefinition = await definitionRepository.GetById(definition.Id);
        var persistedStage = await stageRepository.GetById(stage.Id);
        var persistedTask = await taskRepository.GetById(task.Id);
        var persistedTrigger = await triggerRepository.GetById(trigger.Id);

        Assert.Empty(persistedDefinition.Tags);
        Assert.Equal("fulfillment", persistedDefinition.OwnerTeamDisplayName);
        Assert.False(persistedStage.HasExecutionCondition);
        Assert.Equal("$trigger.ShouldCancel", Assert.IsType<DslConditionConfiguration>(persistedStage.ExecutionCondition!.Configuration).Expression.ToString());
        Assert.False(persistedTask.HasExecutionCondition);
        Assert.Equal("$trigger.Total > 0", Assert.IsType<DslConditionConfiguration>(persistedTask.ExecutionCondition!.Configuration).Expression.ToString());
        Assert.False(persistedTask.HasTransformation);
        Assert.Equal("should stay disabled", Assert.IsType<DslTransformationConfiguration>(persistedTask.Transformation!.Configuration).Dsl);
        Assert.Null(persistedTask.RetryPolicy);
        Assert.IsType<ReconcileTimeoutBehaviorPolicy>(persistedTask.TimeoutPolicy.TimeoutBehaviorPolicy);
        var persistedMessaging = Assert.IsType<MessagingTaskConfiguration>(persistedTask.Configuration);
        Assert.True(persistedMessaging.HasSchemaValidation);
        Assert.True(persistedMessaging.HasRequestValidation);
        Assert.True(persistedMessaging.HasResponseValidation);
        Assert.Equal("RequestValidationFailed", persistedMessaging.RequestValidation.ErrorCode);
        Assert.Equal("ResponseValidationFailed", persistedMessaging.ResponseValidation.ErrorCode);
        Assert.Equal(SchemaContractKind.CommandRequest, persistedMessaging.RequestSchemaBinding.ContractKind);
        Assert.Equal(SchemaContractKind.CommandResponse, persistedMessaging.ResponseSchemaBinding.ContractKind);
        var compensationHttp = Assert.IsType<HttpTaskConfiguration>(persistedTask.CompensationDefinition.Configuration);
        Assert.False(compensationHttp.HasSchemaValidation);
        Assert.Empty(compensationHttp.ExpectedStatusCodes);
        Assert.IsType<ReconcileTimeoutBehaviorPolicy>(persistedTask.CompensationDefinition.TimeoutPolicy.TimeoutBehaviorPolicy);
        var persistedEvent = Assert.IsType<EventTriggerChannel>(persistedTrigger.TriggerChannel);
        Assert.False(persistedEvent.HasSchemaValidation);
        Assert.False(persistedEvent.HasValidation);
        Assert.Null(persistedEvent.Validation);
    }

    [Fact]
    public async Task MetadataDescriptorRepositoryUpsertsSearchesAndPagesDescriptors()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMetadataDescriptorRepository>();

        var descriptor = new MetadataDescriptor
        {
            Id = Id.New(),
            Key = "audit",
            SourceKey = "AuditMetadata",
            DisplayName = "Audit metadata",
            Description = "Original audit schema",
            SchemaJson = """{"type":"object","properties":{"userId":{"type":"string"}}}""",
            ContentHash = "audit-hash",
            CreatedOnUtc = DateTime.UtcNow
        };

        await repository.Upsert(descriptor);

        descriptor.DisplayName = "Audit context";
        descriptor.Description = "Cross-cutting audit schema";
        descriptor.SchemaJson = """{"type":"object","properties":{"userId":{"type":"string"},"traceId":{"type":"string"}}}""";
        descriptor.ContentHash = "audit-hash-v2";
        await repository.Upsert(descriptor);

        await repository.Upsert(new MetadataDescriptor
        {
            Id = Id.New(),
            Key = "security",
            SourceKey = "SecurityMetadata",
            DisplayName = "Security metadata",
            Description = "Security schema",
            SchemaJson = """{"type":"object","properties":{"tenantId":{"type":"string"}}}""",
            ContentHash = "security-hash",
            CreatedOnUtc = DateTime.UtcNow
        });

        var byId = await repository.GetById(descriptor.Id);
        var byKey = await repository.GetByKey("audit");
        var descriptors = await repository.GetAllDescriptors();
        var search = await repository.GetAll(new PagedSettings(1, 10, [], []), "cross-cutting");
        var searchBySource = await repository.GetAll(new PagedSettings(1, 10, [], []), "AuditMetadata");
        var secondPage = await repository.GetAll(new PagedSettings(2, 1, [], [new QuerySort("DisplayName", false)]));

        Assert.Equal("Audit context", byId.DisplayName);
        Assert.Equal("AuditMetadata", byId.SourceKey);
        Assert.Equal("audit", byKey.Key);
        Assert.Equal(2, descriptors.Count);
        Assert.Contains(descriptors, x => x.Key == "audit");
        Assert.Contains(descriptors, x => x.Key == "security");
        Assert.Single(search.Rows);
        Assert.Single(searchBySource.Rows);
        Assert.Equal("audit-hash-v2", search.Rows.Single().ContentHash);
        Assert.Equal(2, secondPage.TotalRows);
        Assert.Equal(2, secondPage.TotalPages);
        Assert.Equal(2, secondPage.PageNumber);
        Assert.Null(await repository.GetByKey(" "));

        await repository.Delete(descriptor.Id);
        Assert.Null(await repository.GetByKey("audit"));
        Assert.Single((await repository.GetAll(new PagedSettings(1, 10, [], []))).Rows);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.GetById(Id.New()));
    }

    [Fact]
    public async Task VersionRepositoryLatestIgnoresArchivedVersions()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "sales.sale.created",
            Name = "Sale Created",
            Domain = "sales",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests"
        };
        await definitionRepository.Create(definition);

        var usable = Version(definition.Id, 1);
        usable.Version = new SemanticVersion(1, 0, 2);
        usable.Status = OrchestrationVersionStatus.Deployed;
        usable.CreatedOnUtc = new DateTime(2026, 9, 29, 10, 0, 0, DateTimeKind.Utc);

        var archived = Version(definition.Id, 2);
        archived.Version = new SemanticVersion(1, 0, 3);
        archived.Status = OrchestrationVersionStatus.Archived;
        archived.CreatedOnUtc = new DateTime(2026, 9, 29, 11, 0, 0, DateTimeKind.Utc);

        await versionRepository.Create(usable);
        await versionRepository.Create(archived);

        Assert.False(await versionRepository.Exists(definition.Id, new SemanticVersion(1, 0, 3)));

        var replacement = Version(definition.Id, 3);
        replacement.Version = new SemanticVersion(1, 0, 3);
        replacement.Status = OrchestrationVersionStatus.Draft;
        replacement.CreatedOnUtc = new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);

        await versionRepository.Create(replacement);

        Assert.True(await versionRepository.Exists(definition.Id, new SemanticVersion(1, 0, 3)));

        var latest = await versionRepository.GetLatestByOrchestrationDefinitionId(definition.Id);
        var latestBeforeReplacement = await versionRepository.GetLatestByOrchestrationDefinitionId(definition.Id, replacement.Id);

        Assert.Equal(replacement.Id, latest.Id);
        Assert.Equal(usable.Id, latestBeforeReplacement.Id);
        Assert.Equal("1.0.2", latestBeforeReplacement.Version.ToString());
    }

    [Fact]
    public async Task DomainRepositoryUpdatesSearchesAndPagesDomains()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDomainRepository>();

        var domain = new Domain
        {
            Id = Id.New(),
            Key = "sales",
            DisplayName = "Sales",
            Description = "Original description",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
        };

        await repository.Upsert(domain);

        domain.DisplayName = "Sales Operations";
        domain.Description = "Commerce orchestration domain";
        domain.IsActive = false;
        await repository.Upsert(domain);

        await repository.Upsert(new Domain
        {
            Id = Id.New(),
            Key = "inventory",
            DisplayName = "Inventory",
            Description = "Stock orchestration domain",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
        });

        await repository.Upsert(new Domain
        {
            Id = Id.New(),
            Key = "payments",
            DisplayName = "Payments",
            Description = "Payment orchestration domain",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
        });

        var byId = await repository.GetById(domain.Id);
        var byKey = await repository.GetByKey("sales");
        var search = await repository.GetAll(new PagedSettings(1, 10, [], []), "commerce");
        var secondPage = await repository.GetAll(new PagedSettings(2, 1, [], [new QuerySort("DisplayName", false)]));

        Assert.Equal("Sales Operations", byId.DisplayName);
        Assert.False(byKey.IsActive);
        Assert.Single(search.Rows);
        Assert.Equal("sales", search.Rows.Single().Key);
        Assert.Equal(3, secondPage.TotalRows);
        Assert.Equal(3, secondPage.TotalPages);
        Assert.Equal(2, secondPage.PageNumber);
        Assert.Equal("Payments", secondPage.Rows.Single().DisplayName);
        Assert.Null(await repository.GetByKey(" "));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.GetById(Id.New()));
    }

    [Fact]
    public async Task TaskRepositoryUpdateReplacesCompleteTaskDefinition()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var taskRepository = services.GetRequiredService<ITaskRepository>();

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "shipping.order.created",
            Name = "Order Created",
            Domain = "shipping",
            DomainId = Id.New(),
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
            IsActive = true,
        };
        await definitionRepository.Create(definition);

        var version = Version(definition.Id, 3);
        await versionRepository.Create(version);

        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "shipping",
            Name = "Shipping",
            Order = 1,
        };
        await stageRepository.Create(stage);

        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "shipping.prepare",
            Name = "Prepare shipment",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "shipping.prepare",
                Version = new SemanticVersion(1, 0, 0),
            },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true,
        };
        await taskRepository.Create(task);

        var updatedRequestBinding = SchemaBinding(task.Id, ElementType.Task, SchemaContractKind.CommandRequest, "shipping.dispatch.request");
        var updatedResponseBinding = SchemaBinding(task.Id, ElementType.Task, SchemaContractKind.CommandResponse, "shipping.dispatch.response");
        task.Key = "shipping.dispatch";
        task.Name = "Dispatch shipment";
        task.Order = 5;
        task.ExecutionMode = TaskExecutionMode.Parallel;
        task.OnErrorPolicy = OnErrorPolicy.StopAndCompensate;
        task.DispatchType = TaskDispatchType.FireAndForget;
        task.IsEnabled = false;
        task.Notes = "Updated through repository";
        task.HasExecutionCondition = true;
        task.ExecutionCondition = DslCondition("$trigger.ShouldShip");
        task.HasTransformation = true;
        task.Transformation = DslTransformation("map dispatch request");
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "shipping.dispatch",
            Version = new SemanticVersion(3, 1, 0),
            RequestSchemaBinding = updatedRequestBinding,
            ResponseSchemaBinding = updatedResponseBinding,
            HasRequestValidation = true,
            RequestValidation = DslValidation("validate dispatch request", "DispatchRequestInvalid"),
            HasResponseValidation = true,
            ResponseValidation = DslValidation("validate dispatch response", "DispatchResponseInvalid"),
        };
        task.RetryPolicy = RetryPolicy();
        task.TimeoutPolicy = TimeoutFailPolicy();
        task.CompensationDefinition = new CompensationDefinition
        {
            CompensationTaskKind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            HasTransformation = true,
            Transformation = DslTransformation("map dispatch compensation"),
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "shipping.cancel",
                Version = new SemanticVersion(3, 1, 0),
                RequestSchemaBinding = SchemaBinding(task.Id, ElementType.Task, SchemaContractKind.CommandRequest, "shipping.cancel.request"),
            },
            RetryPolicy = RetryPolicy(),
            TimeoutPolicy = TimeoutWaitPolicy(),
        };

        await taskRepository.Update(task);

        var persisted = await taskRepository.GetById(task.Id);
        var persistedConfiguration = Assert.IsType<MessagingTaskConfiguration>(persisted.Configuration);
        var persistedCompensation = Assert.IsType<MessagingTaskConfiguration>(persisted.CompensationDefinition.Configuration);

        Assert.Equal("shipping.dispatch", persisted.Key);
        Assert.Equal("Dispatch shipment", persisted.Name);
        Assert.Equal(5, persisted.Order);
        Assert.Equal(TaskExecutionMode.Parallel, persisted.ExecutionMode);
        Assert.Equal(OnErrorPolicy.StopAndCompensate, persisted.OnErrorPolicy);
        Assert.Equal(TaskDispatchType.FireAndForget, persisted.DispatchType);
        Assert.False(persisted.IsEnabled);
        Assert.True(persisted.HasExecutionCondition);
        Assert.True(persisted.HasTransformation);
        Assert.Equal("shipping.dispatch", persistedConfiguration.Topic);
        Assert.Equal("3.1.0", persistedConfiguration.Version.ToString());
        Assert.Equal("DispatchRequestInvalid", persistedConfiguration.RequestValidation.ErrorCode);
        Assert.Equal("DispatchResponseInvalid", persistedConfiguration.ResponseValidation.ErrorCode);
        Assert.Equal(2, persisted.RetryPolicy.MaxRetries);
        Assert.IsType<FailTimeoutBehaviorPolicy>(persisted.TimeoutPolicy.TimeoutBehaviorPolicy);
        Assert.Equal("shipping.cancel", persistedCompensation.Topic);
        Assert.IsType<WaitTimeoutBehaviorPolicy>(persisted.CompensationDefinition.TimeoutPolicy.TimeoutBehaviorPolicy);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => taskRepository.Update(new TaskDefinition
        {
            Id = Id.New(),
            Key = "missing",
            Name = "Missing",
        }));
    }

    [Fact]
    public async Task TaskAndTriggerRepositoriesSetDefaultCompensationPipelines()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var taskRepository = services.GetRequiredService<ITaskRepository>();
        var triggerRepository = services.GetRequiredService<ITriggerBindingRepository>();

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "returns.requested",
            Name = "Return Requested",
            Domain = "returns",
            DomainId = Id.New(),
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
            IsActive = true,
        };
        await definitionRepository.Create(definition);

        var version = Version(definition.Id, 7);
        await versionRepository.Create(version);

        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "returns",
            Name = "Returns",
            Order = 1,
        };
        await stageRepository.Create(stage);

        var task = new TaskDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Key = "returns.reserve-credit",
            Name = "Reserve credit",
            Order = 1,
            Kind = TaskKind.Messaging,
            ExecutionMode = TaskExecutionMode.Sequential,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "returns.reserve-credit",
                Version = new SemanticVersion(1, 0, 0),
            },
            DispatchType = TaskDispatchType.FireAndWaitCallback,
            IsEnabled = true,
        };
        await taskRepository.Create(task);

        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "return-requested",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.returns.requested",
                Version = new SemanticVersion(1, 0, 0),
            }
        };
        await triggerRepository.Create(trigger);

        await taskRepository.SetCompensationExecutionCondition(task.Id, DslCondition("$tasks['returns.reserve-credit'].Failed"));
        await taskRepository.SetCompensationTransformation(task.Id, DslTransformation("map task compensation"));
        await triggerRepository.SetCompensationExecutionCondition(trigger.Id, DslCondition("$trigger.Source == 'web'"));
        await triggerRepository.SetCompensationTransformation(trigger.Id, DslTransformation("map trigger compensation"));

        var persistedTask = await taskRepository.GetById(task.Id);
        var persistedTrigger = await triggerRepository.GetById(trigger.Id);

        Assert.True(persistedTask.CompensationDefinition.HasExecutionCondition);
        Assert.True(persistedTask.CompensationDefinition.HasTransformation);
        Assert.Equal(TaskKind.Messaging, persistedTask.CompensationDefinition.CompensationTaskKind);
        Assert.Equal(TaskDispatchType.FireAndForget, persistedTask.CompensationDefinition.DispatchType);
        Assert.Equal(string.Empty, Assert.IsType<MessagingTaskConfiguration>(persistedTask.CompensationDefinition.Configuration).Topic);
        Assert.True(persistedTrigger.CompensationDefinition.HasExecutionCondition);
        Assert.True(persistedTrigger.CompensationDefinition.HasTransformation);
        Assert.Equal(TaskKind.Messaging, persistedTrigger.CompensationDefinition.CompensationTaskKind);
        Assert.Equal(TaskDispatchType.FireAndForget, persistedTrigger.CompensationDefinition.DispatchType);
        Assert.Equal(string.Empty, Assert.IsType<MessagingTaskConfiguration>(persistedTrigger.CompensationDefinition.Configuration).Topic);

        await taskRepository.SetCompensationExecutionCondition(task.Id, null!);
        await taskRepository.SetCompensationTransformation(task.Id, null!);
        await triggerRepository.SetCompensationExecutionCondition(trigger.Id, null!);
        await triggerRepository.SetCompensationTransformation(trigger.Id, null!);

        persistedTask = await taskRepository.GetById(task.Id);
        persistedTrigger = await triggerRepository.GetById(trigger.Id);
        Assert.False(persistedTask.CompensationDefinition.HasExecutionCondition);
        Assert.False(persistedTask.CompensationDefinition.HasTransformation);
        Assert.False(persistedTrigger.CompensationDefinition.HasExecutionCondition);
        Assert.False(persistedTrigger.CompensationDefinition.HasTransformation);
    }

    [Fact]
    public async Task DesignRepositoriesUpdateStagesVersionsTriggersAndReadCollections()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        var domainRepository = services.GetRequiredService<IDomainRepository>();
        var definitionRepository = services.GetRequiredService<IOrchestrationDefinitionRepository>();
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var stageRepository = services.GetRequiredService<IStageRepository>();
        var triggerRepository = services.GetRequiredService<ITriggerBindingRepository>();
        var parallelRepository = services.GetRequiredService<IParallelGroupRepository>();

        var domain = new Domain
        {
            Id = Id.New(),
            Key = "sales",
            DisplayName = "Sales",
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow
        };
        await domainRepository.Upsert(domain);

        var definition = new OrchestrationDefinition
        {
            Id = Id.New(),
            Key = "sales.sale.created",
            Name = "Sale Created",
            Domain = "sales",
            DomainId = domain.Id,
            IsActive = true,
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests"
        };
        await definitionRepository.Create(definition);

        var version = Version(definition.Id, 1);
        var secondVersion = Version(definition.Id, 2);
        await versionRepository.Create(version);
        await versionRepository.SetStatus(version.Id, OrchestrationVersionStatus.Deployed);
        await versionRepository.Create(secondVersion);

        version.VersionLabel = "v1-updated";
        version.Description = "updated version";
        version.Notes = "notes";
        version.Status = OrchestrationVersionStatus.InReview;
        await versionRepository.Update(version);

        var stage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "inventory",
            Name = "Inventory",
            Description = "original",
            Order = 5,
            HasExecutionCondition = true,
            ExecutionCondition = DslCondition("$trigger.total > 0")
        };
        var secondStage = new StageDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "payment",
            Name = "Payment",
            Order = 1
        };
        await stageRepository.Create(stage);
        await stageRepository.Create(secondStage);

        stage.Key = "inventory.updated";
        stage.Name = "Inventory Updated";
        stage.Description = "updated";
        stage.Order = 0;
        stage.ExecutionCondition = DslCondition("$trigger.canReserve");
        await stageRepository.Update(stage);

        var parallelGroup = new ParallelGroupDefinition
        {
            Id = Id.New(),
            StageDefinitionId = stage.Id,
            Name = "Group A",
            JoinPolicy = ParallelJoinPolicy.WaitAll,
            MaxParallelAgents = 3
        };
        await parallelRepository.Create(parallelGroup);
        parallelGroup.Name = "Group Updated";
        parallelGroup.JoinPolicy = ParallelJoinPolicy.WaitAll;
        parallelGroup.MaxParallelAgents = null;
        await parallelRepository.Update(parallelGroup);

        var trigger = new TriggerBinding
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id,
            Key = "sale-created",
            TriggerType = TriggerType.Event,
            IsEnabled = true,
            Description = "original",
            TriggerChannel = new EventTriggerChannel
            {
                Topic = "events.sales.sale.created",
                Version = new SemanticVersion(1, 0, 0)
            }
        };
        await triggerRepository.Create(trigger);

        trigger.Key = "sale-created-updated";
        trigger.Description = "updated";
        trigger.IsEnabled = false;
        trigger.TriggerChannel = new EventTriggerChannel
        {
            Topic = "events.sales.sale.created.v2",
            Version = new SemanticVersion(2, 0, 0),
            HasValidation = true,
            Validation = DslValidation("validate trigger", "TriggerInvalid")
        };
        await triggerRepository.Update(trigger);

        var persistedVersion = await versionRepository.GetById(version.Id);
        var versionPage = await versionRepository.GetAll(definition.Id, new PagedSettings(1, 10, [], []));
        var persistedStage = await stageRepository.GetById(stage.Id);
        var stages = (await stageRepository.GetAll(version.Id)).ToArray();
        var persistedGroup = await parallelRepository.GetById(parallelGroup.Id);
        var groups = (await parallelRepository.GetAll(stage.Id)).ToArray();
        var persistedTrigger = await triggerRepository.GetById(trigger.Id);
        var triggers = (await triggerRepository.GetAll(version.Id)).ToArray();

        Assert.Equal("v1-updated", persistedVersion.VersionLabel);
        Assert.Equal(2, versionPage.TotalRows);
        Assert.Equal("inventory.updated", persistedStage.Key);
        Assert.Equal([stage.Id, secondStage.Id], stages.Select(item => item.Id).ToArray());
        Assert.Equal("Group Updated", persistedGroup.Name);
        Assert.Null(persistedGroup.MaxParallelAgents);
        Assert.Single(groups);
        Assert.Equal("sale-created-updated", persistedTrigger.Key);
        Assert.False(persistedTrigger.IsEnabled);
        Assert.Single(triggers);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => versionRepository.Update(Version(definition.Id, 9)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => stageRepository.Update(new StageDefinition
        {
            Id = Id.New(),
            Key = "missing",
            Name = "Missing"
        }));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => triggerRepository.Update(new TriggerBinding
        {
            Id = Id.New(),
            Key = "missing",
            TriggerChannel = new EventTriggerChannel { Topic = "missing", Version = new SemanticVersion(1, 0, 0) }
        }));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => parallelRepository.Update(new ParallelGroupDefinition { Id = Id.New() }));
    }

    [Fact]
    public async Task CompensationPlanRepositoryRoundTripsTheCompleteIndependentGraph()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        var versionRepository = services.GetRequiredService<IOrchestrationVersionRepository>();
        var repository = services.GetRequiredService<ICompensationPlanRepository>();
        var version = Version(Id.New(), 1);
        await versionRepository.Create(version);

        var planId = Id.New();
        var firstStageId = Id.New();
        var secondStageId = Id.New();
        var groupId = Id.New();
        var forwardStageId = Id.New();
        var insertBeforeStageId = Id.New();
        var forwardTaskId = Id.New();
        var insertBeforeTaskId = Id.New();
        var forwardGroupId = Id.New();
        var taskId = Id.New();
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = version.Id,
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = firstStageId,
                    CompensationPlanId = planId,
                    Key = "release-reservation",
                    Name = "Release reservation",
                    Order = 0,
                    ForwardStageId = forwardStageId,
                    InsertBeforeForwardStageId = insertBeforeStageId,
                    IsEnabled = false,
                    HasExecutionCondition = true,
                    ExecutionCondition = DslCondition("$trigger.release == true"),
                    ParallelGroups =
                    [
                        new CompensationParallelGroupDefinition
                        {
                            Id = groupId,
                            CompensationStageDefinitionId = firstStageId,
                            Name = "Release concurrently",
                            Order = 4,
                            ForwardParallelGroupId = forwardGroupId,
                            InsertBeforeForwardTaskId = insertBeforeTaskId,
                            JoinPolicy = ParallelJoinPolicy.WaitAll,
                            MaxParallelAgents = 2,
                            HasExecutionCondition = true,
                            ExecutionCondition = DslCondition("$trigger.releaseGroup")
                        }
                    ],
                    TaskDefinitions =
                    [
                        new CompensationTaskDefinition
                        {
                            Id = taskId,
                            CompensationStageDefinitionId = firstStageId,
                            Key = "release-stock",
                            Name = "Release stock",
                            Order = 0,
                            InsertBeforeForwardTaskId = forwardTaskId,
                            Kind = TaskKind.Messaging,
                            ExecutionMode = TaskExecutionMode.Parallel,
                            ParallelGroupId = groupId,
                            HasExecutionCondition = true,
                            ExecutionCondition = DslCondition("$tasks.reserve.Completed"),
                            Configuration = new MessagingTaskConfiguration
                            {
                                Topic = "commands.stock.release",
                                Version = new SemanticVersion(1, 0, 0)
                            },
                            DispatchType = TaskDispatchType.FireAndForget,
                            OnErrorPolicy = OnErrorPolicy.Continue,
                            IsEnabled = false
                        }
                    ],
                    BranchRules =
                    [
                        new CompensationBranchRuleDefinition
                        {
                            Id = Id.New(),
                            CompensationStageDefinitionId = firstStageId,
                            FromType = ElementType.Task,
                            FromId = taskId,
                            Condition = DslCondition("true"),
                            NavigateToType = ElementType.Stage,
                            NavigateToId = secondStageId
                        }
                    ]
                },
                new CompensationStageDefinition
                {
                    Id = secondStageId,
                    CompensationPlanId = planId,
                    Key = "notify",
                    Name = "Notify",
                    Order = 1,
                    IsEnabled = true
                }
            ],
            Relations =
            [
                new CompensationRelation
                {
                    Id = Id.New(),
                    CompensationPlanId = planId,
                    ForwardElementType = ForwardElementType.Task,
                    ForwardElementId = Id.New(),
                    CompensationTaskId = taskId,
                    ActivationPolicy = CompensationActivationPolicy.AllCompleted
                }
            ]
        };

        await repository.Upsert(plan);
        var persisted = await repository.GetByVersionId(version.Id);

        Assert.Equal(planId, persisted.Id);
        Assert.Equal(2, persisted.StageDefinitions.Count);
        var persistedStage = persisted.StageDefinitions[0];
        Assert.False(persistedStage.IsEnabled);
        Assert.Equal(forwardStageId, persistedStage.ForwardStageId);
        Assert.Equal(insertBeforeStageId, persistedStage.InsertBeforeForwardStageId);
        Assert.True(persistedStage.HasExecutionCondition);
        var persistedGroup = Assert.Single(persistedStage.ParallelGroups);
        Assert.Equal(2, persistedGroup.MaxParallelAgents);
        Assert.Equal(4, persistedGroup.Order);
        Assert.Equal(forwardGroupId, persistedGroup.ForwardParallelGroupId);
        Assert.Equal(insertBeforeTaskId, persistedGroup.InsertBeforeForwardTaskId);
        Assert.True(persistedGroup.HasExecutionCondition);
        Assert.Equal("$trigger.releaseGroup",
            Assert.IsType<DslConditionConfiguration>(persistedGroup.ExecutionCondition.Configuration).Expression.ToString());
        var persistedTask = Assert.Single(persistedStage.TaskDefinitions);
        Assert.False(persistedTask.IsEnabled);
        Assert.Equal(groupId, persistedTask.ParallelGroupId);
        Assert.Equal(forwardTaskId, persistedTask.InsertBeforeForwardTaskId);
        Assert.Equal("commands.stock.release", Assert.IsType<MessagingTaskConfiguration>(persistedTask.Configuration).Topic);
        Assert.Equal(secondStageId, Assert.Single(persistedStage.BranchRules).NavigateToId);
        Assert.Equal(CompensationActivationPolicy.AllCompleted, Assert.Single(persisted.Relations).ActivationPolicy);

        persistedStage.Name = "Release reservation updated";
        await repository.Upsert(persisted);
        Assert.Equal("Release reservation updated", (await repository.GetByVersionId(version.Id)).StageDefinitions[0].Name);

        await repository.DeleteByVersionId(version.Id);
        Assert.Null(await repository.GetByVersionId(version.Id));
    }

    [Fact]
    public async Task CompensationPlanRepositoryRejectsInvalidOwnershipTopologyAndRelations()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICompensationPlanRepository>();

        CompensationPlanDefinition ValidPlan()
        {
            var planId = Id.New();
            var firstStageId = Id.New();
            var secondStageId = Id.New();
            var taskId = Id.New();
            return new CompensationPlanDefinition
            {
                Id = planId,
                OrchestrationVersionId = Id.New(),
                StageDefinitions =
                [
                    new CompensationStageDefinition
                    {
                        Id = firstStageId,
                        CompensationPlanId = planId,
                        Key = "rollback",
                        Name = "Rollback",
                        Order = 0,
                        TaskDefinitions =
                        [
                            new CompensationTaskDefinition
                            {
                                Id = taskId,
                                CompensationStageDefinitionId = firstStageId,
                                Key = "undo",
                                Name = "Undo",
                                Kind = TaskKind.Messaging,
                                ExecutionMode = TaskExecutionMode.Sequential,
                                Configuration = new MessagingTaskConfiguration { Topic = "commands.undo" },
                                DispatchType = TaskDispatchType.FireAndForget,
                            }
                        ],
                        BranchRules =
                        [
                            new CompensationBranchRuleDefinition
                            {
                                Id = Id.New(),
                                CompensationStageDefinitionId = firstStageId,
                                FromType = ElementType.Task,
                                FromId = taskId,
                                Condition = DslCondition("true"),
                                NavigateToType = ElementType.Stage,
                                NavigateToId = secondStageId,
                            }
                        ]
                    },
                    new CompensationStageDefinition
                    {
                        Id = secondStageId,
                        CompensationPlanId = planId,
                        Key = "cleanup",
                        Name = "Cleanup",
                        Order = 1,
                    }
                ],
                Relations =
                [
                    new CompensationRelation
                    {
                        Id = Id.New(),
                        CompensationPlanId = planId,
                        ForwardElementType = ForwardElementType.Task,
                        ForwardElementId = Id.New(),
                        CompensationTaskId = taskId,
                    }
                ]
            };
        }

        async Task AssertInvalid(Action<CompensationPlanDefinition> mutate)
        {
            var plan = ValidPlan();
            mutate(plan);
            await Assert.ThrowsAsync<InvalidOperationException>(() => repository.Upsert(plan));
        }

        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.Upsert(null!));
        await AssertInvalid(plan => plan.Id = default);
        await AssertInvalid(plan => plan.OrchestrationVersionId = default);
        await AssertInvalid(plan => plan.StageDefinitions[0].CompensationPlanId = Id.New());
        await AssertInvalid(plan => plan.StageDefinitions[0].TaskDefinitions[0].CompensationStageDefinitionId = Id.New());
        await AssertInvalid(plan => plan.Relations[0].CompensationPlanId = Id.New());
        await AssertInvalid(plan => plan.Relations[0].CompensationTaskId = Id.New());
        await AssertInvalid(plan => plan.StageDefinitions[1].Id = plan.StageDefinitions[0].Id);
        await AssertInvalid(plan => plan.StageDefinitions[1].Key = "ROLLBACK");
        await AssertInvalid(plan => plan.StageDefinitions[1].TaskDefinitions.Add(
            new CompensationTaskDefinition
            {
                Id = plan.StageDefinitions[0].TaskDefinitions[0].Id,
                CompensationStageDefinitionId = plan.StageDefinitions[1].Id,
                Key = "duplicate-id",
                Name = "Duplicate",
                Configuration = new MessagingTaskConfiguration { Topic = "commands.duplicate" },
            }));

        await AssertInvalid(plan => plan.StageDefinitions[0].ParallelGroups.Add(
            new CompensationParallelGroupDefinition
            {
                Id = Id.New(),
                CompensationStageDefinitionId = Id.New(),
                MaxParallelAgents = 1,
            }));
        await AssertInvalid(plan => plan.StageDefinitions[0].ParallelGroups.Add(
            new CompensationParallelGroupDefinition
            {
                Id = Id.New(),
                CompensationStageDefinitionId = plan.StageDefinitions[0].Id,
                MaxParallelAgents = 0,
            }));
        await AssertInvalid(plan =>
        {
            var group = new CompensationParallelGroupDefinition
            {
                Id = Id.New(),
                CompensationStageDefinitionId = plan.StageDefinitions[0].Id,
                MaxParallelAgents = 1,
            };
            plan.StageDefinitions[0].ParallelGroups.AddRange([group, group]);
        });
        await AssertInvalid(plan => plan.StageDefinitions[0].TaskDefinitions[0].ParallelGroupId = Id.New());
        await AssertInvalid(plan => plan.StageDefinitions[0].TaskDefinitions[0].ExecutionMode = TaskExecutionMode.Parallel);
        await AssertInvalid(plan =>
        {
            var stage = plan.StageDefinitions[0];
            var group = new CompensationParallelGroupDefinition
            {
                Id = Id.New(),
                CompensationStageDefinitionId = stage.Id,
                MaxParallelAgents = 1,
            };
            stage.ParallelGroups.Add(group);
            stage.TaskDefinitions[0].ParallelGroupId = group.Id;
        });

        await AssertInvalid(plan => plan.StageDefinitions[0].BranchRules[0].CompensationStageDefinitionId = Id.New());
        await AssertInvalid(plan => plan.StageDefinitions[0].BranchRules[0].FromType = ElementType.Orchestration);
        await AssertInvalid(plan => plan.StageDefinitions[0].BranchRules[0].FromId = Id.New());
        await AssertInvalid(plan => plan.StageDefinitions[0].BranchRules[0].NavigateToType = ElementType.Task);
        await AssertInvalid(plan => plan.StageDefinitions[0].BranchRules[0].NavigateToId = Id.New());
        await AssertInvalid(plan =>
        {
            var branch = plan.StageDefinitions[0].BranchRules[0];
            branch.NavigateToId = plan.StageDefinitions[0].Id;
        });
        await AssertInvalid(plan => plan.Relations[0].ForwardElementId = default);
        await AssertInvalid(plan => plan.Relations.Add(new CompensationRelation
        {
            Id = Id.New(),
            CompensationPlanId = plan.Id,
            ForwardElementType = ForwardElementType.Trigger,
            ForwardElementId = Id.New(),
            CompensationTaskId = plan.Relations[0].CompensationTaskId,
            ActivationPolicy = CompensationActivationPolicy.AllCompleted,
        }));

        await repository.DeleteByVersionId(Id.New());
    }

    [Fact]
    public async Task CompensationPlanRepositoryAcceptsNullOptionalCollectionsAndRejectsANullContext()
    {
        await using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICompensationPlanRepository>();
        var planId = Id.New();
        var stageId = Id.New();
        var plan = new CompensationPlanDefinition
        {
            Id = planId,
            OrchestrationVersionId = Id.New(),
            StageDefinitions =
            [
                new CompensationStageDefinition
                {
                    Id = stageId,
                    CompensationPlanId = planId,
                    Key = "empty",
                    Name = "Empty",
                    TaskDefinitions = null!,
                    ParallelGroups = null!,
                    BranchRules = null!,
                }
            ],
            Relations = null!,
        };

        await repository.Upsert(plan);
        var persisted = await repository.GetByVersionId(plan.OrchestrationVersionId);

        Assert.Single(persisted.StageDefinitions);
        Assert.Empty(persisted.StageDefinitions[0].TaskDefinitions);
        Assert.Empty(persisted.Relations);

        var emptyPlan = new CompensationPlanDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = Id.New(),
            StageDefinitions = null!,
            Relations = null!,
        };
        await repository.Upsert(emptyPlan);
        Assert.Empty((await repository.GetByVersionId(emptyPlan.OrchestrationVersionId)).StageDefinitions);

        Assert.Throws<ArgumentNullException>(() => new CompensationPlanRepository(null!));
    }

    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<Sieve.Models.SieveOptions>(_ => { });
        services.AddOrchestratorControlPlaneStorageEntityFramework(options =>
            options.UseInMemoryDatabase($"control-plane-design-{Guid.NewGuid():N}"));
        return services.BuildServiceProvider();
    }

    private static OrchestrationVersion Version(Id definitionId, int major)
        => new()
        {
            Id = Id.New(),
            OrchestrationDefinitionId = definitionId,
            Version = new SemanticVersion(major, 0, 0),
            Status = OrchestrationVersionStatus.Draft,
            VersionLabel = $"{major}.0.0",
            Checksum = new Checksum($"sha256:{major}"),
            CreatedOnUtc = DateTime.UtcNow,
            CreatedBy = "tests",
        };

    private static ExecutionCondition DslCondition(string expression)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(expression) },
        };

    private static TransformationDefinition DslTransformation(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration
            {
                Dsl = dsl,
                SourceContextHash = "source",
                TargetSchemaHash = "target",
                SemanticDiagnosticsJson = """{"valid":true}""",
            },
        };

    private static ValidationDefinition DslValidation(string dsl, string errorCode)
        => new()
        {
            Engine = EngineType.DSL,
            ErrorCode = errorCode,
            Configuration = new DslValidationConfiguration
            {
                Dsl = dsl,
                SchemaHash = "schema",
                SemanticDiagnosticsJson = """{"valid":true}""",
            },
        };

    private static RetryPolicy RetryPolicy()
        => new()
        {
            MaxRetries = 2,
            StrategyType = RetryStrategyType.Fixed,
            Strategy = new FixedRetryStrategy { Delay = Duration.FromSeconds(3) },
            RetryableErrorCodes = ["Timeout", "Transient"],
            StopOnNonRetryableError = true,
        };

    private static TimeoutPolicy TimeoutFailPolicy()
        => new()
        {
            Timeout = Duration.FromMinutes(5),
            TimeoutBehavior = TimeoutBehavior.Fail,
            TimeoutBehaviorPolicy = new FailTimeoutBehaviorPolicy { ErrorCode = "TaskTimeout" },
        };

    private static TimeoutPolicy TimeoutWaitPolicy()
        => new()
        {
            Timeout = Duration.FromMinutes(1),
            TimeoutBehavior = TimeoutBehavior.Wait,
            TimeoutBehaviorPolicy = new WaitTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Block,
                WaitingTime = Duration.FromSeconds(30),
            },
        };

    private static TimeoutPolicy TimeoutReconcilePolicy()
        => new()
        {
            Timeout = Duration.FromMinutes(2),
            TimeoutBehavior = TimeoutBehavior.Reconcile,
            TimeoutBehaviorPolicy = new ReconcileTimeoutBehaviorPolicy
            {
                OrchestrationAction = OrchestrationActionOnTimeout.Continue,
                RetryPolicy = RetryPolicy(),
            },
        };

    private static SchemaBinding SchemaBinding(
        Id? messagingTaskId,
        ElementType elementType,
        SchemaContractKind contractKind,
        string contractKey)
        => new()
        {
            Id = Id.New(),
            ElementType = elementType,
            ElementId = messagingTaskId ?? Id.New(),
            ContractId = Id.New(),
            ContractKey = contractKey,
            ContractVersion = new SemanticVersion(1, 0, 0),
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "knowl",
            ContractKind = contractKind,
            StrictMode = true,
            IsValidationEnabled = true,
            Snapshot = new DesignSchemaContractSnapshot
            {
                ContractKind = contractKind,
                RegistryProviderId = "knowl",
                RegistryProviderKey = "knowl",
                ContractId = contractKey,
                ContractKey = contractKey,
                ContractVersion = "1.0.0",
                SchemaFormat = "ButterMorph",
                SchemaJson = """{"type":"object"}""",
                ContentHash = $"hash-{contractKey}",
                SourceArtifactId = $"artifact-{contractKey}",
                ResolvedBy = "tests",
                ResolvedAtUtc = DateTimeOffset.UtcNow,
            },
        };
}
