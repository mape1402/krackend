namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

using global::ButterMorph.Json.Schema;
using global::ButterMorph.SchemaDesign;
using global::ButterMorph.Web.Razor;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;
using global::ButterMorph.Design;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ValidationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;

public sealed class OrchestrationButterMorphCompensationDesignerHostTests
{
    [Fact]
    public void TransformationAndValidationHostsRejectNullDependencies()
    {
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var stageApplicationService = Substitute.For<IStageApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var parser = Substitute.For<IOrchestrationButterMorphDesignerContextParser>();
        var importer = Substitute.For<IOrchestrationButterMorphSchemaImporter>();
        var metadataFactory = Substitute.For<IOrchestrationButterMorphSourceMetadataFactory>();

        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            null!,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            null!,
            triggerBindingApplicationService,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            null!,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            null!,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            null!,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            importer,
            null!));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            null!,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            null!,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            null!,
            triggerBindingApplicationService,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            null!,
            parser,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            null!,
            importer,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            null!,
            metadataFactory));
        Assert.Throws<ArgumentNullException>(() => new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            importer,
            null!));
    }

    [Fact]
    public void SourceMetadataFactoryBuildsDisplayDescriptionsTagsAndFallbacks()
    {
        var factory = new OrchestrationButterMorphSourceMetadataFactory();
        var metadataBinding = CreateBinding("AuditMetadata", "metadata-hash");
        var blankMetadataBinding = CreateBinding(" ", "metadata-blank-hash");

        var empty = factory.Create(null!);
        var result = factory.Create(new OrchestrationSchemaContext
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "inventory",
            TaskKey = "inventories.reserve",
            Signature = "signature",
            Sources =
            [
                new OrchestrationSchemaSource
                {
                    Alias = "trigger",
                    SourceKind = OrchestrationSchemaContextSourceKind.Trigger
                },
                new OrchestrationSchemaSource
                {
                    Alias = "trigger_metadata",
                    SourceKind = OrchestrationSchemaContextSourceKind.TriggerMetadata
                },
                new OrchestrationSchemaSource
                {
                    Alias = "metadata",
                    SourceKind = OrchestrationSchemaContextSourceKind.Metadata,
                    SchemaBinding = metadataBinding
                },
                new OrchestrationSchemaSource
                {
                    Alias = "metadata_fallback",
                    SourceKind = OrchestrationSchemaContextSourceKind.Metadata,
                    SchemaBinding = blankMetadataBinding
                },
                new OrchestrationSchemaSource
                {
                    Alias = "request",
                    SourceKind = OrchestrationSchemaContextSourceKind.TaskRequest,
                    StageKey = "inventory",
                    TaskKey = "inventories.reserve"
                },
                new OrchestrationSchemaSource
                {
                    Alias = "reply",
                    SourceKind = OrchestrationSchemaContextSourceKind.TaskResponse,
                    StageKey = "inventory",
                    TaskKey = "inventories.reserve"
                },
                new OrchestrationSchemaSource
                {
                    Alias = "custom",
                    SourceKind = (OrchestrationSchemaContextSourceKind)999
                }
            ]
        });

        Assert.Empty(empty);
        Assert.Equal("Trigger event", result["trigger"].DisplayName);
        Assert.Contains("Initial orchestration", result["trigger"].Description, StringComparison.Ordinal);
        Assert.Equal("Trigger Metadata", result["trigger_metadata"].DisplayName);
        Assert.Equal("AuditMetadata", result["metadata"].DisplayName);
        Assert.Equal("metadata_fallback", result["metadata_fallback"].DisplayName);
        Assert.Equal("inventories.reserve request", result["request"].DisplayName);
        Assert.Equal("inventories.reserve reply", result["reply"].DisplayName);
        Assert.Equal("custom", result["custom"].DisplayName);
        Assert.Empty(result["custom"].Description);
        Assert.Contains("inventory", result["request"].Tags);
        Assert.Contains("inventories.reserve", result["request"].Tags);
    }

    [Fact]
    public void ParserFormatsAndParsesCompensationContexts()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();

        var taskTransformationKey = parser.FormatTaskCompensationTransformation(" version-1 ", " task-1 ");
        var triggerTransformationKey = parser.FormatTriggerCompensationTransformation("version-2", "trigger-1");
        var taskConditionKey = parser.FormatTaskCompensationExecutionCondition("version-3", "task-2");
        var triggerConditionKey = parser.FormatTriggerCompensationExecutionCondition("version-4", "trigger-2");
        var groupConditionKey = parser.FormatParallelGroupExecutionCondition("version-5", "group-1");
        var compensationGroupConditionKey = parser.FormatCompensationPlanParallelGroupExecutionCondition("version-6", "group-2");

        Assert.Equal("orchestration-task-compensation-transform:version-1:task-1", taskTransformationKey);
        Assert.True(parser.TryParseTaskCompensationTransformation(taskTransformationKey, out var taskTransformation));
        Assert.Equal("version-1", taskTransformation.OrchestrationVersionId);
        Assert.Equal("task-1", taskTransformation.TaskDefinitionId);

        Assert.True(parser.TryParseTriggerCompensationTransformation(triggerTransformationKey, out var triggerTransformation));
        Assert.Equal("version-2", triggerTransformation.OrchestrationVersionId);
        Assert.Equal("trigger-1", triggerTransformation.TriggerBindingId);

        Assert.True(parser.TryParseTaskCompensationExecutionCondition(taskConditionKey, out var taskCondition));
        Assert.Equal("version-3", taskCondition.OrchestrationVersionId);
        Assert.Equal("task-2", taskCondition.TaskDefinitionId);

        Assert.True(parser.TryParseTriggerCompensationExecutionCondition(triggerConditionKey, out var triggerCondition));
        Assert.Equal("version-4", triggerCondition.OrchestrationVersionId);
        Assert.Equal("trigger-2", triggerCondition.TriggerBindingId);

        Assert.True(parser.TryParseParallelGroupExecutionCondition(groupConditionKey, out var groupCondition));
        Assert.Equal("version-5", groupCondition.OrchestrationVersionId);
        Assert.Equal("group-1", groupCondition.ParallelGroupDefinitionId);
        Assert.True(parser.TryParseCompensationPlanParallelGroupExecutionCondition(compensationGroupConditionKey, out var compensationGroupCondition));
        Assert.Equal("version-6", compensationGroupCondition.OrchestrationVersionId);
        Assert.Equal("group-2", compensationGroupCondition.ParallelGroupDefinitionId);

        Assert.False(parser.TryParseTriggerCompensationTransformation(taskTransformationKey, out _));
        Assert.False(parser.TryParseParallelGroupExecutionCondition(compensationGroupConditionKey, out _));
        Assert.False(parser.TryParseTaskCompensationExecutionCondition("wrong-prefix:version-1:task-1", out _));
        Assert.False(parser.TryParseTaskCompensationExecutionCondition("orchestration-task-compensation-execution-condition:missing", out _));
        Assert.Throws<ArgumentException>(() => parser.FormatTaskCompensationTransformation(string.Empty, "task-1"));
        Assert.Throws<ArgumentException>(() => parser.FormatTriggerCompensationExecutionCondition("version-1", " "));
    }

    [Fact]
    public async Task TransformationHostLoadsAndSavesForwardTaskTransformation()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTask(
                Arg.Is<GetTaskSchemaContextQuery>(x =>
                    x.OrchestrationVersionId == "version-1" &&
                    x.TaskDefinitionId == "task-1"))
            .Returns(CreateSchemaContextWithBindings());
        taskApplicationService.GetById(Arg.Is<GetTaskDefinitionByIdQuery>(x => x.Id == "task-1"))
            .Returns(new TaskDefinitionModel
            {
                Id = "task-1",
                Transformation = CreateTransformation("map existing")
            });
        taskApplicationService.SetTransformation(Arg.Any<SetTaskTransformationCommand>())
            .Returns(true);

        var load = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });
        var save = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1"),
            DslContent = "map updated"
        });

        Assert.Empty(load.Message);
        Assert.Equal("map existing", load.InitialDslContent);
        Assert.False(load.ShowSchemaActions);
        Assert.NotNull(load.TargetSchema);
        Assert.Contains("trigger", load.SourceSchemas.Keys);
        Assert.Contains("trigger", load.SourceMetadata.Keys);
        Assert.True(save.Succeeded);
        Assert.Equal("Transformation saved.", save.Message);
        await taskApplicationService.Received(1).SetTransformation(
            Arg.Is<SetTaskTransformationCommand>(x =>
                MatchesTransformation(x, "task-1", "map updated", "schema-signature", "target-hash")));
    }

    [Fact]
    public async Task TransformationHostSavesTaskAndTriggerCompensationTransformations()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            Substitute.For<IOrchestrationButterMorphSchemaImporter>(),
            Substitute.For<IOrchestrationButterMorphSourceMetadataFactory>());

        schemaContextService.GetForTaskCompensation(
                Arg.Is<GetTaskCompensationSchemaContextQuery>(x =>
                    x.OrchestrationVersionId == "version-1" &&
                    x.TaskDefinitionId == "task-1"))
            .Returns(CreateSchemaContext());
        schemaContextService.GetForTriggerCompensation(
                Arg.Is<GetTriggerCompensationSchemaContextQuery>(x =>
                    x.OrchestrationVersionId == "version-1" &&
                    x.TriggerBindingId == "trigger-1"))
            .Returns(CreateSchemaContext());
        taskApplicationService.SetCompensationTransformation(Arg.Any<SetTaskCompensationTransformationCommand>())
            .Returns(true);
        triggerBindingApplicationService.SetCompensationTransformation(Arg.Any<SetTriggerCompensationTransformationCommand>())
            .Returns(true);

        var taskResult = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskCompensationTransformation("version-1", "task-1"),
            DslContent = "map task compensation"
        });
        var triggerResult = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = parser.FormatTriggerCompensationTransformation("version-1", "trigger-1"),
            DslContent = "map trigger compensation"
        });

        Assert.True(taskResult.Succeeded);
        Assert.True(triggerResult.Succeeded);
        await taskApplicationService.Received(1).SetCompensationTransformation(
            Arg.Is<SetTaskCompensationTransformationCommand>(x =>
                MatchesTransformation(x, "task-1", "map task compensation")));
        await triggerBindingApplicationService.Received(1).SetCompensationTransformation(
            Arg.Is<SetTriggerCompensationTransformationCommand>(x =>
                MatchesTransformation(x, "trigger-1", "map trigger compensation")));
    }

    [Fact]
    public async Task TransformationHostLoadsCompensationTransformationsAndRejectsInvalidContexts()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        schemaContextService.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(new TaskDefinitionModel
            {
                Id = "task-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasTransformation = true,
                    Transformation = CreateTransformation("map task compensation existing")
                }
            });
        triggerBindingApplicationService.GetById(Arg.Any<GetTriggerBindingByIdQuery>())
            .Returns(new TriggerBindingModel
            {
                Id = "trigger-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasTransformation = true,
                    Transformation = CreateTransformation("map trigger compensation existing")
                }
            });

        var taskLoad = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationTransformation("version-1", "task-1")
        });
        var triggerLoad = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTriggerCompensationTransformation("version-1", "trigger-1")
        });
        var invalidLoad = await host.Load(new ButterMorphDesignerLoadRequest { ContextKey = "invalid" });
        var invalidSave = await host.Save(new ButterMorphDesignerSaveRequest { ContextKey = "invalid" });

        Assert.Equal("map task compensation existing", taskLoad.InitialDslContent);
        Assert.Equal("map trigger compensation existing", triggerLoad.InitialDslContent);
        Assert.NotNull(taskLoad.TargetSchema);
        Assert.NotNull(triggerLoad.TargetSchema);
        Assert.Contains("Invalid orchestration transformation context.", invalidLoad.Message);
        Assert.False(invalidSave.Succeeded);
        Assert.Contains("Invalid orchestration transformation context.", invalidSave.Message);
    }

    [Fact]
    public async Task TransformationHostLoadsBlankDslWhenCompensationTransformationsAreDisabledOrMissing()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        schemaContextService.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(
                new TaskDefinitionModel
                {
                    Id = "task-1",
                    CompensationDefinition = new CompensationDefinition
                    {
                        HasTransformation = false,
                        Transformation = CreateTransformation("should not load")
                    }
                },
                new TaskDefinitionModel
                {
                    Id = "task-1",
                    CompensationDefinition = null
                });
        triggerBindingApplicationService.GetById(Arg.Any<GetTriggerBindingByIdQuery>())
            .Returns(new TriggerBindingModel
            {
                Id = "trigger-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasTransformation = false,
                    Transformation = CreateTransformation("should not load")
                }
            });

        var disabledTask = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationTransformation("version-1", "task-1")
        });
        var missingTaskCompensation = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationTransformation("version-1", "task-1")
        });
        var disabledTrigger = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTriggerCompensationTransformation("version-1", "trigger-1")
        });

        Assert.Equal("should not load", disabledTask.InitialDslContent);
        Assert.Empty(missingTaskCompensation.InitialDslContent);
        Assert.Equal("should not load", disabledTrigger.InitialDslContent);
    }

    [Fact]
    public async Task ExplicitCompensationPlanHostsLoadSaveAndViewEveryButtermorphGate()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var versionId = Id.New();
        var stageId = Id.New();
        var taskId = Id.New();
        var groupId = Id.New();
        var messaging = new MessagingTaskConfiguration
        {
            Topic = "commands.rollback",
            Version = new SemanticVersion(1, 0, 0),
            HasRequestValidation = true,
            RequestValidation = CreateValidation("validate { assert true: \"request\" }") ,
            HasResponseValidation = true,
            ResponseValidation = CreateValidation("validate { assert true: \"response\" }")
        };
        var task = new CompensationTaskDefinition
        {
            Id = taskId,
            CompensationStageDefinitionId = stageId,
            Key = "rollback",
            Name = "Rollback",
            Kind = TaskKind.Messaging,
            IsEnabled = true,
            HasExecutionCondition = true,
            ExecutionCondition = CreateCondition("validate { assert true: \"task\" }"),
            HasTransformation = true,
            Transformation = CreateTransformation("map existing compensation"),
            Configuration = messaging
        };
        var stage = new CompensationStageDefinition
        {
            Id = stageId,
            CompensationPlanId = Id.New(),
            Key = "rollback-stage",
            Name = "Rollback stage",
            IsEnabled = true,
            HasExecutionCondition = true,
            ExecutionCondition = CreateCondition("validate { assert true: \"stage\" }"),
            TaskDefinitions = [task],
            ParallelGroups =
            [
                new CompensationParallelGroupDefinition
                {
                    Id = groupId,
                    CompensationStageDefinitionId = stageId,
                    Name = "rollback-group",
                    HasExecutionCondition = true,
                    ExecutionCondition = CreateCondition("validate { assert true: \"group\" }")
                }
            ]
        };
        var plan = new CompensationPlanDefinition
        {
            Id = stage.CompensationPlanId,
            OrchestrationVersionId = versionId,
            StageDefinitions = [stage]
        };
        var plans = Substitute.For<ICompensationPlanRepository>();
        plans.GetByVersionId(versionId).Returns(plan);
        plans.Upsert(plan).Returns(Task.CompletedTask);
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemaContexts.GetForCompensationPlanTask(Arg.Any<GetCompensationPlanTaskSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        schemaContexts.GetForCompensationPlanStage(Arg.Any<GetCompensationPlanStageSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());

        var transformationHost = new OrchestrationButterMorphDesignerHost(
            schemaContexts,
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory(),
            plans);
        var transformationKey = parser.FormatCompensationPlanTaskTransformation(
            versionId.ToString(), taskId.ToString());
        var transformationLoad = await transformationHost.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = transformationKey
        });
        var transformationSave = await transformationHost.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = transformationKey,
            DslContent = "map updated compensation"
        });

        Assert.Equal("map existing compensation", transformationLoad.InitialDslContent);
        Assert.True(transformationSave.Succeeded);
        Assert.Equal("map updated compensation",
            Assert.IsType<DslTransformationConfiguration>(task.Transformation.Configuration).Dsl);

        var validationHost = new OrchestrationButterMorphValidationDesignerHost(
            schemaContexts,
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory(),
            plans);
        var stageKey = parser.FormatCompensationPlanStageExecutionCondition(versionId.ToString(), stageId.ToString());
        var groupKey = parser.FormatCompensationPlanParallelGroupExecutionCondition(versionId.ToString(), groupId.ToString());
        var taskKey = parser.FormatCompensationPlanTaskExecutionCondition(versionId.ToString(), taskId.ToString());
        var requestKey = parser.FormatCompensationPlanTaskRequestValidation(versionId.ToString(), taskId.ToString());
        var responseKey = parser.FormatCompensationPlanTaskResponseValidation(versionId.ToString(), taskId.ToString());

        Assert.Contains("stage", (await validationHost.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = stageKey
        })).InitialDslContent);
        Assert.Contains("task", (await validationHost.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = taskKey
        })).InitialDslContent);
        Assert.Contains("group", (await validationHost.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = groupKey
        })).InitialDslContent);
        Assert.Contains("request", (await validationHost.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = requestKey
        })).InitialDslContent);
        Assert.Contains("response", (await validationHost.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = responseKey
        })).InitialDslContent);

        Assert.True((await validationHost.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = stageKey,
            DslContent = "stage updated"
        })).Succeeded);
        Assert.True((await validationHost.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = taskKey,
            DslContent = "task updated"
        })).Succeeded);
        Assert.True((await validationHost.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = groupKey,
            DslContent = "group updated"
        })).Succeeded);
        Assert.True((await validationHost.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = requestKey,
            DslContent = "request updated"
        })).Succeeded);
        Assert.True((await validationHost.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = responseKey,
            DslContent = "response updated"
        })).Succeeded);

        var dslParser = Substitute.For<IDslParser>();
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(Substitute.For<IValidationDocument>());
        var viewer = new OrchestrationButterMorphValidationViewerHost(
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            dslParser,
            plans);
        Assert.Equal("request updated", (await viewer.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = requestKey
        })).DslContent);
        Assert.Equal("response updated", (await viewer.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = responseKey
        })).DslContent);
        Assert.Equal("group updated", (await viewer.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = groupKey
        })).DslContent);
        Assert.Equal("group updated",
            Assert.IsType<DslConditionConfiguration>(stage.ParallelGroups.Single().ExecutionCondition.Configuration).Expression.ToString());
        await plans.Received(6).Upsert(plan);
    }

    [Fact]
    public async Task TransformationHostReportsDiagnosticsForMissingSnapshotsAndImportFailures()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            new SelectiveSchemaImporter(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["events.sales.reply"] = "source unavailable",
                ["commands.sales.reserve"] = "target unavailable"
            }),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(
                CreateSchemaContextWithoutTargetBinding(),
                CreateSchemaContextWithMissingSnapshots(),
                CreateSchemaContextWithImportFailures(),
                CreateSchemaContextWithBindings(includeTarget: false));
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(new TaskDefinitionModel { Id = "task-1" });

        var noTarget = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });
        var missingSnapshots = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });
        var importFailures = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });
        var missingTarget = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Null(noTarget.TargetSchema);
        Assert.Contains("The current task does not define a request schema target.", noTarget.Message);
        Assert.Contains("The current task does not have a usable request schema target.", noTarget.Message);
        Assert.Null(missingSnapshots.TargetSchema);
        Assert.Contains("Target 'request' does not have a stored schema snapshot", missingSnapshots.Message);
        Assert.Contains("Source 'metadata' does not have a stored schema snapshot for unknown contract", missingSnapshots.Message);
        Assert.Contains("Source 'previous' does not have a stored schema snapshot", missingSnapshots.Message);
        Assert.Null(importFailures.TargetSchema);
        Assert.Empty(importFailures.SourceSchemas);
        Assert.Contains("reply: source unavailable", importFailures.Message);
        Assert.Contains("request: target unavailable", importFailures.Message);
        Assert.Contains("The current task does not have a usable request schema target.", importFailures.Message);
        Assert.Null(missingTarget.TargetSchema);
        Assert.Contains("The current task does not define a request schema target.", missingTarget.Message);
    }

    [Fact]
    public async Task TransformationHostHandlesLoadAndSaveExceptions()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(Task.FromException<OrchestrationSchemaContext>(new InvalidOperationException("schema offline")));

        var load = await host.Load(new ButterMorphDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1")
        });
        var save = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1"),
            DslContent = "map updated"
        });

        Assert.Equal("schema offline", load.Message);
        Assert.False(save.Succeeded);
        Assert.Equal("schema offline", save.Message);
    }

    [Fact]
    public async Task TransformationHostSavesBlankDslAsClearedTransformation()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var host = new OrchestrationButterMorphDesignerHost(
            schemaContextService,
            taskApplicationService,
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings());
        SetTaskTransformationCommand? captured = null;
        taskApplicationService.SetTransformation(Arg.Do<SetTaskTransformationCommand>(x => captured = x))
            .Returns(false);

        var result = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskTransformation("version-1", "task-1"),
            DslContent = " "
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Transformation could not be saved.", result.Message);
        Assert.NotNull(captured);
        Assert.Equal("task-1", captured!.Id);
        Assert.Null(captured.Transformation);
    }

    [Fact]
    public void TransformationHostBuildsLoadFailureMessages()
    {
        var method = typeof(OrchestrationButterMorphDesignerHost).GetMethod(
            "BuildLoadFailureMessage",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.Equal(
            "ButterMorph could not load the orchestration schema context.",
            method.Invoke(null, [Array.Empty<string>()]));
        Assert.Equal(
            $"first{Environment.NewLine}second",
            method.Invoke(null, [new[] { "first", "first", "second" }]));
    }

    [Fact]
    public async Task ValidationHostSavesTaskAndTriggerCompensationConditions()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphValidationDesignerHost(
            Substitute.For<IOrchestrationSchemaContextApplicationService>(),
            Substitute.For<IStageApplicationService>(),
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            Substitute.For<IOrchestrationButterMorphSchemaImporter>(),
            Substitute.For<IOrchestrationButterMorphSourceMetadataFactory>());

        taskApplicationService.SetCompensationExecutionCondition(Arg.Any<SetTaskCompensationExecutionConditionCommand>())
            .Returns(true);
        triggerBindingApplicationService.SetCompensationExecutionCondition(Arg.Any<SetTriggerCompensationExecutionConditionCommand>())
            .Returns(true);

        var taskResult = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskCompensationExecutionCondition("version-1", "task-1"),
            DslContent = "task.reply.ok == true"
        });
        var triggerResult = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTriggerCompensationExecutionCondition("version-1", "trigger-1"),
            DslContent = "trigger.metadata.retryable == true"
        });

        Assert.True(taskResult.Succeeded);
        Assert.True(triggerResult.Succeeded);
        await taskApplicationService.Received(1).SetCompensationExecutionCondition(
            Arg.Is<SetTaskCompensationExecutionConditionCommand>(x =>
                MatchesCondition(x, "task-1", "task.reply.ok == true")));
        await triggerBindingApplicationService.Received(1).SetCompensationExecutionCondition(
            Arg.Is<SetTriggerCompensationExecutionConditionCommand>(x =>
                MatchesCondition(x, "trigger-1", "trigger.metadata.retryable == true")));
    }

    [Fact]
    public async Task ValidationHostLoadsAndSavesStageAndTaskConditions()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var stageApplicationService = Substitute.For<IStageApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForStage(Arg.Any<GetStageSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        stageApplicationService.GetById(Arg.Any<GetStageDefinitionByIdQuery>())
            .Returns(new StageDefinitionModel
            {
                Id = "stage-1",
                HasExecutionCondition = true,
                ExecutionCondition = CreateCondition("stage.ready == true")
            });
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(new TaskDefinitionModel
            {
                Id = "task-1",
                HasExecutionCondition = true,
                ExecutionCondition = CreateCondition("task.input != null")
            });
        stageApplicationService.SetExecutionCondition(Arg.Any<SetStageExecutionConditionCommand>())
            .Returns(true);
        taskApplicationService.SetExecutionCondition(Arg.Any<SetTaskExecutionConditionCommand>())
            .Returns(true);

        var stageLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1")
        });
        var taskLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskExecutionCondition("version-1", "task-1")
        });
        var stageSave = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1"),
            DslContent = "stage.saved"
        });
        var taskSave = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskExecutionCondition("version-1", "task-1"),
            DslContent = "task.saved"
        });

        Assert.Equal("stage.ready == true", stageLoad.InitialDslContent);
        Assert.Equal("task.input != null", taskLoad.InitialDslContent);
        Assert.Contains("trigger", stageLoad.SourceSchemas.Keys);
        Assert.Contains("trigger", taskLoad.SourceMetadata.Keys);
        Assert.True(stageSave.Succeeded);
        Assert.True(taskSave.Succeeded);
        await stageApplicationService.Received(1).SetExecutionCondition(
            Arg.Is<SetStageExecutionConditionCommand>(x => MatchesCondition(x, "stage-1", "stage.saved")));
        await taskApplicationService.Received(1).SetExecutionCondition(
            Arg.Is<SetTaskExecutionConditionCommand>(x => MatchesCondition(x, "task-1", "task.saved")));
    }

    [Fact]
    public async Task ValidationHostLoadsAndSavesParallelGroupConditions()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var groups = Substitute.For<IParallelGroupApplicationService>();
        schemas.GetForStage(Arg.Any<GetStageSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        groups.GetById(Arg.Any<GetParallelGroupDefinitionByIdQuery>())
            .Returns(new ParallelGroupDefinitionModel
            {
                Id = "group-1",
                StageDefinitionId = "stage-1",
                HasExecutionCondition = true,
                ExecutionCondition = CreateCondition("group.ready")
            });
        groups.SetExecutionCondition(Arg.Any<SetParallelGroupExecutionConditionCommand>()).Returns(true);
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemas,
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory(),
            parallelGroupApplicationService: groups);
        var context = parser.FormatParallelGroupExecutionCondition("version-1", "group-1");

        var load = await host.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = context });
        var save = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = context,
            DslContent = "group.saved"
        });

        Assert.Equal("group.ready", load.InitialDslContent);
        Assert.Contains("trigger", load.SourceSchemas.Keys);
        Assert.True(save.Succeeded);
        await groups.Received(1).SetExecutionCondition(
            Arg.Is<SetParallelGroupExecutionConditionCommand>(command =>
                command.Id == "group-1" &&
                command.ExecutionCondition != null &&
                command.ExecutionCondition.Configuration.GetType() == typeof(DslConditionConfiguration) &&
                ((DslConditionConfiguration)command.ExecutionCondition.Configuration).Expression.ToString() == "group.saved"));
    }

    [Fact]
    public async Task ValidationHostReportsMissingParallelGroupDesignServices()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var host = new OrchestrationButterMorphValidationDesignerHost(
            Substitute.For<IOrchestrationSchemaContextApplicationService>(),
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());
        var context = parser.FormatParallelGroupExecutionCondition("version-1", "group-1");

        var load = await host.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = context });
        var save = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = context,
            DslContent = "group.saved"
        });

        Assert.Contains("not configured", load.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(save.Succeeded);
        Assert.Contains("not configured", save.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ValidationHostLoadsAndSavesTaskPayloadValidations()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var messaging = new MessagingTaskConfiguration
        {
            Topic = "commands.inventory.reserve",
            Version = new SemanticVersion(1, 0, 0),
            HasRequestValidation = true,
            RequestValidation = new ValidationDefinition
            {
                Engine = EngineType.DSL,
                ErrorCode = "InvalidRequest",
                Configuration = new DslValidationConfiguration { Dsl = "request.original" }
            },
            HasResponseValidation = true,
            ResponseValidation = new ValidationDefinition
            {
                Engine = EngineType.DSL,
                ErrorCode = "InvalidResponse",
                Configuration = new DslValidationConfiguration { Dsl = "response.original" }
            }
        };
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            Key = "reserve",
            Name = "Reserve inventory",
            Configuration = messaging
        });
        tasks.Update(Arg.Any<UpdateTaskDefinitionCommand>()).Returns(true);
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(CreateSchemaContextWithBindings(includeTarget: false));
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemas,
            Substitute.For<IStageApplicationService>(),
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        var requestLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskRequestValidation("version-1", "task-1")
        });
        var responseLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskResponseValidation("version-1", "task-1")
        });
        var requestSave = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskRequestValidation("version-1", "task-1"),
            DslContent = "request.updated"
        });
        var responseSave = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskResponseValidation("version-1", "task-1"),
            DslContent = " "
        });

        Assert.Equal("request.original", requestLoad.InitialDslContent);
        Assert.Equal("response.original", responseLoad.InitialDslContent);
        Assert.True(requestSave.Succeeded);
        Assert.True(responseSave.Succeeded);
        Assert.True(messaging.HasRequestValidation);
        Assert.Equal("request.updated", ((DslValidationConfiguration)messaging.RequestValidation.Configuration).Dsl);
        Assert.False(messaging.HasResponseValidation);
        Assert.Null(messaging.ResponseValidation);
        await tasks.Received(2).Update(Arg.Any<UpdateTaskDefinitionCommand>());
    }

    [Fact]
    public async Task ValidationHostLoadsAndSavesTriggerInputValidation()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var channel = new EventTriggerChannel
        {
            Topic = "events.sales.created",
            Version = new SemanticVersion(1, 0, 0),
            SchemaBinding = CreateBinding("events.sales.created", "trigger-schema"),
            HasValidation = true,
            Validation = new ValidationDefinition
            {
                Engine = EngineType.DSL,
                ErrorCode = "InvalidTrigger",
                Configuration = new DslValidationConfiguration { Dsl = "trigger.original" }
            }
        };
        triggers.GetById(Arg.Any<GetTriggerBindingByIdQuery>()).Returns(new TriggerBindingModel
        {
            Id = "trigger-1",
            Key = "sales-created",
            TriggerChannel = channel,
            IsEnabled = true
        });
        triggers.Update(Arg.Any<UpdateTriggerBindingCommand>()).Returns(true);
        var host = new OrchestrationButterMorphValidationDesignerHost(
            Substitute.For<IOrchestrationSchemaContextApplicationService>(),
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            triggers,
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        var loaded = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTriggerInputValidation("version-1", "trigger-1")
        });
        var saved = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTriggerInputValidation("version-1", "trigger-1"),
            DslContent = "trigger.updated"
        });

        Assert.Equal("trigger.original", loaded.InitialDslContent);
        Assert.Contains("trigger", loaded.SourceSchemas.Keys);
        Assert.True(saved.Succeeded);
        Assert.True(channel.HasValidation);
        Assert.Equal("trigger.updated", ((DslValidationConfiguration)channel.Validation.Configuration).Dsl);
        await triggers.Received(1).Update(Arg.Is<UpdateTriggerBindingCommand>(command => command.Id == "trigger-1"));
    }

    [Fact]
    public void ValidationContextParserRoundTripsPayloadGateContexts()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();

        Assert.True(parser.TryParseTaskRequestValidation(
            parser.FormatTaskRequestValidation("version-1", "task-1"), out var request));
        Assert.True(parser.TryParseTaskResponseValidation(
            parser.FormatTaskResponseValidation("version-1", "task-2"), out var response));
        Assert.True(parser.TryParseTriggerInputValidation(
            parser.FormatTriggerInputValidation("version-1", "trigger-1"), out var trigger));

        Assert.Equal("task-1", request.TaskDefinitionId);
        Assert.Equal("task-2", response.TaskDefinitionId);
        Assert.Equal("trigger-1", trigger.TriggerBindingId);
        Assert.Equal("version-1", trigger.OrchestrationVersionId);
    }

    [Fact]
    public async Task ValidationHostLoadsCompensationConditionsAndRejectsInvalidContexts()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            Substitute.For<IStageApplicationService>(),
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        schemaContextService.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(new TaskDefinitionModel
            {
                Id = "task-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasExecutionCondition = true,
                    ExecutionCondition = CreateCondition("task.compensate == true")
                }
            });
        triggerBindingApplicationService.GetById(Arg.Any<GetTriggerBindingByIdQuery>())
            .Returns(new TriggerBindingModel
            {
                Id = "trigger-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasExecutionCondition = true,
                    ExecutionCondition = CreateCondition("trigger.compensate == true")
                }
            });

        var taskLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationExecutionCondition("version-1", "task-1")
        });
        var triggerLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTriggerCompensationExecutionCondition("version-1", "trigger-1")
        });
        var invalidLoad = await host.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = "invalid" });
        var invalidSave = await host.Save(new ButterMorphValidationDesignerSaveRequest { ContextKey = "invalid" });

        Assert.Equal("task.compensate == true", taskLoad.InitialDslContent);
        Assert.Equal("trigger.compensate == true", triggerLoad.InitialDslContent);
        Assert.Contains("trigger", taskLoad.SourceSchemas.Keys);
        Assert.Contains("Invalid orchestration execution condition context.", invalidLoad.Message);
        Assert.False(invalidSave.Succeeded);
        Assert.Contains("Invalid orchestration execution condition context.", invalidSave.Message);
    }

    [Fact]
    public async Task ValidationHostLoadsBlankDslWhenConditionsAreDisabledOrMissing()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var stageApplicationService = Substitute.For<IStageApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            CreateImporter(),
            new OrchestrationButterMorphSourceMetadataFactory());

        schemaContextService.GetForStage(Arg.Any<GetStageSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        schemaContextService.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        schemaContextService.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>())
            .Returns(CreateSchemaContextWithBindings(includeTarget: false));
        stageApplicationService.GetById(Arg.Any<GetStageDefinitionByIdQuery>())
            .Returns(new StageDefinitionModel
            {
                Id = "stage-1",
                HasExecutionCondition = false,
                ExecutionCondition = CreateCondition("stage.ready")
            });
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(
                new TaskDefinitionModel
                {
                    Id = "task-1",
                    HasExecutionCondition = false,
                    ExecutionCondition = CreateCondition("task.ready")
                },
                new TaskDefinitionModel
                {
                    Id = "task-1",
                    CompensationDefinition = new CompensationDefinition
                    {
                        HasExecutionCondition = false,
                        ExecutionCondition = CreateCondition("task.compensate")
                    }
                },
                new TaskDefinitionModel
                {
                    Id = "task-1",
                    CompensationDefinition = null
                });
        triggerBindingApplicationService.GetById(Arg.Any<GetTriggerBindingByIdQuery>())
            .Returns(new TriggerBindingModel
            {
                Id = "trigger-1",
                CompensationDefinition = new CompensationDefinition
                {
                    HasExecutionCondition = false,
                    ExecutionCondition = CreateCondition("trigger.compensate")
                }
            });

        var stage = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1")
        });
        var task = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskExecutionCondition("version-1", "task-1")
        });
        var taskCompensationDisabled = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationExecutionCondition("version-1", "task-1")
        });
        var taskCompensationMissing = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskCompensationExecutionCondition("version-1", "task-1")
        });
        var triggerCompensation = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTriggerCompensationExecutionCondition("version-1", "trigger-1")
        });

        Assert.Equal("stage.ready", stage.InitialDslContent);
        Assert.Equal("task.ready", task.InitialDslContent);
        Assert.Equal("task.compensate", taskCompensationDisabled.InitialDslContent);
        Assert.Empty(taskCompensationMissing.InitialDslContent);
        Assert.Equal("trigger.compensate", triggerCompensation.InitialDslContent);
    }

    [Fact]
    public async Task ValidationHostReportsSchemaDiagnosticsAndRuntimeFailures()
    {
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContextService = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var stageApplicationService = Substitute.For<IStageApplicationService>();
        var taskApplicationService = Substitute.For<ITaskApplicationService>();
        var triggerBindingApplicationService = Substitute.For<ITriggerBindingApplicationService>();
        SetTaskCompensationExecutionConditionCommand? capturedClearCondition = null;
        var host = new OrchestrationButterMorphValidationDesignerHost(
            schemaContextService,
            stageApplicationService,
            taskApplicationService,
            triggerBindingApplicationService,
            parser,
            new SelectiveSchemaImporter(new Dictionary<string, string>
            {
                ["events.sales.reply"] = "reply schema could not be imported"
            }),
            new OrchestrationButterMorphSourceMetadataFactory());

        var missingSnapshotContext = CreateSchemaContextWithMissingSnapshots();
        schemaContextService.GetForStage(Arg.Any<GetStageSchemaContextQuery>())
            .Returns(
                _ => Task.FromResult(missingSnapshotContext),
                _ => Task.FromException<OrchestrationSchemaContext>(new InvalidOperationException("schema context is unavailable")));
        schemaContextService.GetForTask(Arg.Any<GetTaskSchemaContextQuery>())
            .Returns(CreateSchemaContextWithImportFailures());
        stageApplicationService.GetById(Arg.Any<GetStageDefinitionByIdQuery>())
            .Returns(new StageDefinitionModel { Id = "stage-1" });
        taskApplicationService.GetById(Arg.Any<GetTaskDefinitionByIdQuery>())
            .Returns(new TaskDefinitionModel { Id = "task-1" });
        stageApplicationService.SetExecutionCondition(Arg.Any<SetStageExecutionConditionCommand>())
            .Returns(_ => Task.FromException<bool>(new InvalidOperationException("stage condition is locked")));
        taskApplicationService
            .SetCompensationExecutionCondition(Arg.Do<SetTaskCompensationExecutionConditionCommand>(command => capturedClearCondition = command))
            .Returns(_ => Task.FromResult(true));

        var missingSnapshots = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1")
        });
        var importFailure = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatTaskExecutionCondition("version-1", "task-1")
        });
        var loadFailure = await host.Load(new ButterMorphValidationDesignerLoadRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1")
        });
        var saveFailure = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatStageExecutionCondition("version-1", "stage-1"),
            DslContent = "stage.ready"
        });
        var clearCondition = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = parser.FormatTaskCompensationExecutionCondition("version-1", "task-1"),
            DslContent = " "
        });

        Assert.Contains("unknown contract", missingSnapshots.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("events.sales.reply v1.0.0", missingSnapshots.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reply schema could not be imported", importFailure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("schema context is unavailable", loadFailure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(saveFailure.Succeeded);
        Assert.Contains("stage condition is locked", saveFailure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(clearCondition.Succeeded);
        Assert.NotNull(capturedClearCondition);
        Assert.Null(capturedClearCondition!.ExecutionCondition);
    }

    [Theory]
    [InlineData("orchestration-task-transform", true)]
    [InlineData("orchestration-task-compensation-transform", true)]
    [InlineData("orchestration-trigger-compensation-transform", true)]
    [InlineData("orchestration-task-execution-condition", false)]
    [InlineData("orchestration-task-compensation-execution-condition", false)]
    [InlineData("orchestration-trigger-compensation-execution-condition", false)]
    [InlineData("orchestration-stage-execution-condition", false)]
    public async Task ChangedSchemaRejectsStaleDesignerSave(string kind, bool isMapping)
    {
        var schema = CreateSchemaContextWithBindings();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(_ => schema);
        schemas.GetForStage(Arg.Any<GetStageSchemaContextQuery>()).Returns(_ => schema);
        schemas.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>()).Returns(_ => schema);
        schemas.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>()).Returns(_ => schema);
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var stages = Substitute.For<IStageApplicationService>();
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var context = $"{kind}:version-1:element-1";
        var mapping = new OrchestrationButterMorphDesignerHost(schemas, tasks, triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        var validation = new OrchestrationButterMorphValidationDesignerHost(schemas, stages, tasks, triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());

        if (isMapping)
        {
            var initial = await mapping.Load(new ButterMorphDesignerLoadRequest { ContextKey = context });
            Assert.True(initial.HasSchemaSnapshot);
            Assert.NotEmpty(initial.DesignRevision);
            schema = schema with { Signature = "updated-schema" };
            var result = await mapping.Save(new ButterMorphDesignerSaveRequest
            {
                ContextKey = context, DslContent = "local work",
                ExpectedSchemaRevision = initial.SchemaRevision, ExpectedDesignRevision = initial.DesignRevision
            });
            Assert.False(result.Succeeded);
            Assert.True(result.IsConflict);
            Assert.Equal("updated-schema", result.SchemaRevision);
        }
        else
        {
            var initial = await validation.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = context });
            Assert.NotEmpty(initial.DesignRevision);
            schema = schema with { Signature = "updated-schema" };
            var result = await validation.Save(new ButterMorphValidationDesignerSaveRequest
            {
                ContextKey = context, DslContent = "local work",
                ExpectedSchemaRevision = initial.SchemaRevision, ExpectedDesignRevision = initial.DesignRevision
            });
            Assert.False(result.Succeeded);
            Assert.True(result.IsConflict);
            Assert.Equal("updated-schema", result.SchemaRevision);
        }

        await tasks.DidNotReceiveWithAnyArgs().SetTransformation(default!);
        await tasks.DidNotReceiveWithAnyArgs().SetExecutionCondition(default!);
        await tasks.DidNotReceiveWithAnyArgs().SetCompensationTransformation(default!);
        await tasks.DidNotReceiveWithAnyArgs().SetCompensationExecutionCondition(default!);
        await triggers.DidNotReceiveWithAnyArgs().SetCompensationTransformation(default!);
        await triggers.DidNotReceiveWithAnyArgs().SetCompensationExecutionCondition(default!);
        await stages.DidNotReceiveWithAnyArgs().SetExecutionCondition(default!);
    }

    [Fact]
    public async Task MappingHostDetectsChangedDesignAndClearsRemovedSchemas()
    {
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var schema = CreateSchemaContextWithBindings();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(_ => schema);
        var tasks = Substitute.For<ITaskApplicationService>();
        var dsl = "first mapping";
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(_ => new TaskDefinitionModel { Transformation = CreateTransformation(dsl) });
        var host = new OrchestrationButterMorphDesignerHost(schemas, tasks, Substitute.For<ITriggerBindingApplicationService>(),
            new OrchestrationButterMorphDesignerContextParser(), CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        const string context = "orchestration-task-transform:version-1:task-1";

        var initial = await host.Load(new ButterMorphDesignerLoadRequest { ContextKey = context });
        Assert.True(initial.HasSchemaSnapshot);
        Assert.Single(initial.SourceSchemas);
        Assert.NotNull(initial.TargetSchema);
        dsl = "changed elsewhere";
        var conflict = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = context, DslContent = "local work",
            ExpectedSchemaRevision = initial.SchemaRevision, ExpectedDesignRevision = initial.DesignRevision
        });
        Assert.True(conflict.IsConflict);
        await tasks.DidNotReceiveWithAnyArgs().SetTransformation(default!);

        schema = schema with { Sources = [], Target = null, Signature = "removed" };
        var refreshed = await host.Load(new ButterMorphDesignerLoadRequest { ContextKey = context });
        Assert.True(refreshed.HasSchemaSnapshot);
        Assert.Empty(refreshed.SourceSchemas);
        Assert.Null(refreshed.TargetSchema);
        Assert.Equal("changed elsewhere", refreshed.InitialDslContent);
    }

    [Fact]
    public async Task ValidationHostReturnsNewRevisionAfterSaveAndRejectsChangedDesign()
    {
        var schema = CreateSchemaContext();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(schema);
        var tasks = Substitute.For<ITaskApplicationService>();
        var dsl = "original";
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(_ => new TaskDefinitionModel { ExecutionCondition = CreateCondition(dsl) });
        tasks.SetExecutionCondition(Arg.Any<SetTaskExecutionConditionCommand>()).Returns(true);
        var host = new OrchestrationButterMorphValidationDesignerHost(schemas, Substitute.For<IStageApplicationService>(), tasks,
            Substitute.For<ITriggerBindingApplicationService>(), new OrchestrationButterMorphDesignerContextParser(),
            CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        const string context = "orchestration-task-execution-condition:version-1:task-1";
        var initial = await host.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = context });
        var saved = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = context, DslContent = "updated", ExpectedSchemaRevision = initial.SchemaRevision, ExpectedDesignRevision = initial.DesignRevision
        });
        Assert.True(saved.Succeeded);
        Assert.Equal(initial.SchemaRevision, saved.SchemaRevision);
        Assert.NotEqual(initial.DesignRevision, saved.DesignRevision);

        dsl = "changed by another editor";
        var conflict = await host.Save(new ButterMorphValidationDesignerSaveRequest
        {
            ContextKey = context, DslContent = "local", ExpectedSchemaRevision = initial.SchemaRevision, ExpectedDesignRevision = initial.DesignRevision
        });
        Assert.True(conflict.IsConflict);
        await tasks.Received(1).SetExecutionCondition(Arg.Any<SetTaskExecutionConditionCommand>());
    }

    [Fact]
    public async Task MappingHostReportsConflictWhenTheAtomicWriteLosesARace()
    {
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(CreateSchemaContextWithBindings());
        var tasks = Substitute.For<ITaskApplicationService>();
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel { Transformation = CreateTransformation("original") });
        tasks.SetTransformation(Arg.Any<SetTaskTransformationCommand>())
            .Returns(_ => Task.FromException<bool>(new OrchestrationDesignerConcurrencyException()));
        var host = new OrchestrationButterMorphDesignerHost(schemas, tasks, Substitute.For<ITriggerBindingApplicationService>(),
            new OrchestrationButterMorphDesignerContextParser(), CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        const string context = "orchestration-task-transform:version-1:task-1";
        var snapshot = await host.Load(new ButterMorphDesignerLoadRequest { ContextKey = context });
        var result = await host.Save(new ButterMorphDesignerSaveRequest
        {
            ContextKey = context, DslContent = "unsaved", ExpectedSchemaRevision = snapshot.SchemaRevision, ExpectedDesignRevision = snapshot.DesignRevision
        });
        Assert.False(result.Succeeded);
        Assert.True(result.IsConflict);
        Assert.Equal(snapshot.SchemaRevision, result.SchemaRevision);
        await tasks.Received(1).SetTransformation(Arg.Is<SetTaskTransformationCommand>(command => command.ExpectedDesignRevision == snapshot.DesignRevision));
    }

    [Fact]
    public async Task UpdatedContractsChangeMappingAndConditionFields()
    {
        var schema = CreateSchemaContextWithBindings();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(_ => schema);
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var mapping = new OrchestrationButterMorphDesignerHost(schemas, tasks, triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        var validation = new OrchestrationButterMorphValidationDesignerHost(schemas, Substitute.For<IStageApplicationService>(), tasks,
            triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        const string mappingContext = "orchestration-task-transform:version-1:task-1";
        const string conditionContext = "orchestration-task-execution-condition:version-1:task-1";
        var initial = await mapping.Load(new ButterMorphDesignerLoadRequest { ContextKey = mappingContext });
        Assert.Contains(initial.SourceSchemas["trigger"].Root.Children, node => node.Name == "id");

        schema.Sources[0].SchemaBinding.Snapshot.SchemaJson = schema.Sources[0].SchemaBinding.Snapshot.SchemaJson.Replace("\"id\"", "\"customerId\"");
        schema.Target.SchemaBinding.Snapshot.SchemaJson = schema.Target.SchemaBinding.Snapshot.SchemaJson.Replace("\"id\"", "\"requestId\"");
        schema = schema with { Signature = "updated-contracts" };
        var updated = await mapping.Load(new ButterMorphDesignerLoadRequest { ContextKey = mappingContext });
        var condition = await validation.Load(new ButterMorphValidationDesignerLoadRequest { ContextKey = conditionContext });
        Assert.True(updated.HasSchemaSnapshot);
        Assert.Contains(updated.SourceSchemas["trigger"].Root.Children, node => node.Name == "customerId");
        Assert.DoesNotContain(updated.SourceSchemas["trigger"].Root.Children, node => node.Name == "id");
        Assert.Contains(updated.TargetSchema.Root.Children, node => node.Name == "requestId");
        Assert.Contains(condition.SourceSchemas["trigger"].Root.Children, node => node.Name == "customerId");
        Assert.Equal("updated-contracts", condition.SchemaRevision);
    }

    [Fact]
    public async Task DesignerPagesReloadChangedTriggerAndTaskContractsThroughHttp()
    {
        var schema = CreateSchemaContextWithBindings();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(_ => schema);
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var parser = new OrchestrationButterMorphDesignerContextParser();
        var mapping = new OrchestrationButterMorphDesignerHost(schemas, tasks, triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        var validation = new OrchestrationButterMorphValidationDesignerHost(schemas, Substitute.For<IStageApplicationService>(), tasks,
            triggers, parser, CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ServiceCollectionExtensions.AddOrchestratorDesignWebUI(builder.Services);
        builder.Services.AddRazorPages().AddApplicationPart(typeof(DesignerModel).Assembly);
        builder.Services.RemoveAll<IButterMorphDesignerHost>();
        builder.Services.RemoveAll<IButterMorphValidationDesignerHost>();
        builder.Services.AddSingleton<IButterMorphDesignerHost>(mapping);
        builder.Services.AddSingleton<IButterMorphValidationDesignerHost>(validation);
        await using var app = builder.Build();
        app.MapButterMorphDesigner("/buttermorph");
        await app.StartAsync();
        var client = app.GetTestClient();
        const string mappingUrl = "/buttermorph/designer?context=orchestration-task-transform%3Aversion-1%3Atask-1&session=editor-one";
        const string validationUrl = "/buttermorph/validations/designer?context=orchestration-task-execution-condition%3Aversion-1%3Atask-1&session=editor-two";
        var before = await client.GetStringAsync(mappingUrl);
        Assert.Contains("id", before, StringComparison.Ordinal);

        schema.Sources[0].SchemaBinding.Snapshot.SchemaJson = schema.Sources[0].SchemaBinding.Snapshot.SchemaJson.Replace("\"id\"", "\"customerId\"");
        schema.Target.SchemaBinding.Snapshot.SchemaJson = schema.Target.SchemaBinding.Snapshot.SchemaJson.Replace("\"id\"", "\"requestId\"");
        schema = schema with { Signature = "updated-contracts" };
        var updatedMapping = await client.GetStringAsync(mappingUrl);
        var updatedCondition = await client.GetStringAsync(validationUrl);
        Assert.Contains("customerId", updatedMapping, StringComparison.Ordinal);
        Assert.Contains("requestId", updatedMapping, StringComparison.Ordinal);
        Assert.Contains("customerId", updatedCondition, StringComparison.Ordinal);
        var hostScript = await client.GetStringAsync("/_content/ButterMorph.Web.Razor/buttermorph/buttermorph-host.js?v=2.1.5");
        Assert.Contains("CloseSession", hostScript, StringComparison.Ordinal);
        await app.StopAsync();
    }

    [Fact]
    public async Task DesignerRefreshesRealHostSchemasWithoutLosingDirtyMappingAndClosesSession()
    {
        var schema = CreateSchemaContextWithBindings();
        var schemas = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        schemas.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(_ => schema);
        var host = new OrchestrationButterMorphDesignerHost(schemas, Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(), new OrchestrationButterMorphDesignerContextParser(),
            CreateImporter(), new OrchestrationButterMorphSourceMetadataFactory());
        var services = new ServiceCollection();
        services.AddLogging();
        Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ServiceCollectionExtensions.AddOrchestratorDesignWebUI(services);
        services.RemoveAll<IButterMorphDesignerHost>();
        services.AddSingleton<IButterMorphDesignerHost>(host);
        await using var provider = services.BuildServiceProvider();
        const string context = "orchestration-task-transform:version-1:task-1";
        const string editor = "editor-one";
        var handle = new ButterMorphDesignerSessionHandle { Kind = ButterMorphDesignerSessionKind.Mapping, ContextKey = context, SessionId = editor };

        DesignerModel Page(string session)
        {
            var http = new DefaultHttpContext { RequestServices = provider };
            http.Request.QueryString = QueryString.Create(new Dictionary<string, string?> { ["context"] = context, ["session"] = session });
            var model = ActivatorUtilities.CreateInstance<DesignerModel>(provider);
            model.PageContext = new PageContext { HttpContext = http };
            return model;
        }

        await Page(editor).OnGet();
        var manager = provider.GetRequiredService<IButterMorphDesignerSessionManager>();
        var store = provider.GetRequiredService<IMappingDesignSessionStore>();
        var session = store.GetOrCreate(handle.StorageKey);
        var mapping = session.AddPathMapping("$trigger.id", "id");
        Assert.True(mapping.Succeeded);
        manager.MarkDirty(handle);
        schema = schema with { Sources = [], Target = null, Signature = "removed" };

        var refreshed = Page(editor);
        await refreshed.OnGet();
        Assert.Empty(session.Document.SourceSchemas);
        Assert.True(string.IsNullOrEmpty(session.Document.TargetSchema.Key));
        Assert.Empty(session.Document.TargetSchema.Root.Children);
        Assert.NotEmpty(session.Document.Mappings);
        Assert.True(manager.GetSnapshot(handle).HasPendingRemoteChanges);

        await Page("editor-two").OnGet();
        var second = new ButterMorphDesignerSessionHandle { Kind = ButterMorphDesignerSessionKind.Mapping, ContextKey = context, SessionId = "editor-two" };
        Assert.NotSame(session, store.GetOrCreate(second.StorageKey));
        Assert.False(manager.GetSnapshot(second).IsDirty);
        refreshed.OnPostCloseSession();
        Assert.Null(manager.GetSnapshot(handle));
        Assert.NotSame(session, store.GetOrCreate(handle.StorageKey));
    }

    [Fact]
    public async Task SessionCapacityAndAbandonedEditorCleanupUseButterMorphPolicy()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ServiceCollectionExtensions.AddOrchestratorDesignWebUI(services);
        services.Configure<ButterMorphRazorDesignerOptions>(options =>
        {
            options.Sessions.MaximumSessions = 1;
            options.Sessions.HeartbeatTimeout = TimeSpan.FromMinutes(3);
            options.Sessions.InactiveTimeout = TimeSpan.FromMinutes(20);
        });
        await using var provider = services.BuildServiceProvider();
        var manager = provider.GetRequiredService<IButterMorphDesignerSessionManager>();
        var store = provider.GetRequiredService<IMappingDesignSessionStore>();
        var first = new ButterMorphDesignerSessionHandle { Kind = ButterMorphDesignerSessionKind.Mapping, ContextKey = "context", SessionId = "first" };
        var second = new ButterMorphDesignerSessionHandle { Kind = ButterMorphDesignerSessionKind.Mapping, ContextKey = "context", SessionId = "second" };
        manager.Acquire(first);
        var oldSession = store.GetOrCreate(first.StorageKey);
        Assert.Throws<ButterMorphDesignerSessionCapacityException>(() => manager.Acquire(second));
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(0, manager.SweepExpired(now.AddMinutes(4)));
        Assert.False(manager.GetSnapshot(first).IsActive);
        Assert.Equal(1, manager.SweepExpired(now.AddMinutes(25)));
        Assert.Null(manager.GetSnapshot(first));
        Assert.NotSame(oldSession, store.GetOrCreate(first.StorageKey));
        Assert.NotNull(manager.Acquire(second));
    }

    private static OrchestrationSchemaContext CreateSchemaContext()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature"
        };

    private static OrchestrationSchemaContext CreateSchemaContextWithBindings(bool includeTarget = true)
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Sources =
            [
                new OrchestrationSchemaSource
                {
                    Alias = "trigger",
                    SourceKind = OrchestrationSchemaContextSourceKind.Trigger,
                    SchemaBinding = CreateBinding("events.sales.sale.created", "source-hash")
                }
            ],
            Target = includeTarget
                ? new OrchestrationSchemaTarget
                {
                    Alias = "request",
                    StageKey = "stage-1",
                    TaskKey = "task-1",
                    SchemaBinding = CreateBinding("commands.sales.reserve", "target-hash")
                }
                : null
        };

    private static OrchestrationSchemaContext CreateSchemaContextWithoutTargetBinding()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Sources = [],
            Target = new OrchestrationSchemaTarget
            {
                Alias = "request",
                StageKey = "stage-1",
                TaskKey = "task-1"
            }
        };

    private static OrchestrationSchemaContext CreateSchemaContextWithMissingSnapshots()
    {
        var targetBinding = CreateBinding("commands.sales.reserve", "target-hash");
        targetBinding.Snapshot = null;
        var sourceBinding = CreateBinding("events.sales.reply", "source-hash");
        sourceBinding.Snapshot = null;

        return new OrchestrationSchemaContext
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Sources =
            [
                new OrchestrationSchemaSource
                {
                    Alias = "metadata",
                    SourceKind = OrchestrationSchemaContextSourceKind.Metadata
                },
                new OrchestrationSchemaSource
                {
                    Alias = "previous",
                    SourceKind = OrchestrationSchemaContextSourceKind.TaskResponse,
                    StageKey = "stage-1",
                    TaskKey = "task-previous",
                    SchemaBinding = sourceBinding
                }
            ],
            Target = new OrchestrationSchemaTarget
            {
                Alias = "request",
                StageKey = "stage-1",
                TaskKey = "task-1",
                SchemaBinding = targetBinding
            }
        };
    }

    private static OrchestrationSchemaContext CreateSchemaContextWithImportFailures()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Sources =
            [
                new OrchestrationSchemaSource
                {
                    Alias = "reply",
                    SourceKind = OrchestrationSchemaContextSourceKind.TaskResponse,
                    StageKey = "stage-1",
                    TaskKey = "task-previous",
                    SchemaBinding = CreateBinding("events.sales.reply", "source-hash")
                }
            ],
            Target = new OrchestrationSchemaTarget
            {
                Alias = "request",
                StageKey = "stage-1",
                TaskKey = "task-1",
                SchemaBinding = CreateBinding("commands.sales.reserve", "target-hash")
            }
        };

    private static OrchestrationButterMorphSchemaImporter CreateImporter()
        => new(
            new JsonSchemaImporter(),
            new PayloadSchemaDefinitionHydrator(),
            new PayloadSchemaBuilder());

    private static SchemaBinding CreateBinding(string contractKey, string contentHash)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = contractKey,
            ContractVersion = new SemanticVersion(1, 0, 0),
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "knowl",
            ContractKind = SchemaContractKind.CommandRequest,
            Snapshot = new DesignSchemaContractSnapshot
            {
                ContractKind = SchemaContractKind.CommandRequest,
                RegistryProviderKey = "knowl",
                ContractId = $"knowl:{contractKey}",
                ContractKey = contractKey,
                ContractVersion = "1.0.0",
                SchemaFormat = "JsonSchema",
                SchemaJson = $$"""
                {
                  "$schema": "https://json-schema.org/draft/2020-12/schema",
                  "title": "{{contractKey}}",
                  "type": "object",
                  "properties": {
                    "id": {
                      "type": "string"
                    }
                  },
                  "required": [ "id" ]
                }
                """,
                ContentHash = contentHash
            }
        };

    private static ValidationDefinition CreateValidation(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslValidationConfiguration { Dsl = dsl }
        };

    private static TransformationDefinition CreateTransformation(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration
            {
                Dsl = dsl,
                SourceContextHash = "schema-signature",
                TargetSchemaHash = "target-hash",
                SemanticDiagnosticsJson = "{}"
            }
        };

    private static ExecutionCondition CreateCondition(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration
            {
                Expression = new Expression(dsl)
            }
        };

    private static bool MatchesTransformation(
        SetTaskTransformationCommand command,
        string id,
        string dsl,
        string sourceContextHash,
        string targetSchemaHash)
        => command.Id == id &&
            command.Transformation.Configuration is DslTransformationConfiguration configuration &&
            configuration.Dsl == dsl &&
            configuration.SourceContextHash == sourceContextHash &&
            configuration.TargetSchemaHash == targetSchemaHash;

    private static bool MatchesTransformation(
        SetTaskCompensationTransformationCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.Transformation.Configuration is DslTransformationConfiguration configuration &&
            configuration.Dsl == dsl &&
            configuration.SourceContextHash == "schema-signature";

    private static bool MatchesTransformation(
        SetTriggerCompensationTransformationCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.Transformation.Configuration is DslTransformationConfiguration configuration &&
            configuration.Dsl == dsl &&
            configuration.SourceContextHash == "schema-signature";

    private static bool MatchesCondition(
        SetStageExecutionConditionCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.ExecutionCondition.Configuration is DslConditionConfiguration configuration &&
            configuration.Expression.ToString() == dsl;

    private static bool MatchesCondition(
        SetTaskExecutionConditionCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.ExecutionCondition.Configuration is DslConditionConfiguration configuration &&
            configuration.Expression.ToString() == dsl;

    private static bool MatchesCondition(
        SetTaskCompensationExecutionConditionCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.ExecutionCondition.Configuration is DslConditionConfiguration configuration &&
            configuration.Expression.ToString() == dsl;

    private static bool MatchesCondition(
        SetTriggerCompensationExecutionConditionCommand command,
        string id,
        string dsl)
        => command.Id == id &&
            command.ExecutionCondition.Configuration is DslConditionConfiguration configuration &&
            configuration.Expression.ToString() == dsl;

    private sealed class SelectiveSchemaImporter : IOrchestrationButterMorphSchemaImporter
    {
        private readonly IReadOnlyDictionary<string, string> _failures;

        public SelectiveSchemaImporter(IReadOnlyDictionary<string, string> failures)
            => _failures = failures;

        public bool TryImport(
            SchemaBinding binding,
            out global::ButterMorph.Abstractions.IStructureSchema schema,
            out string message)
        {
            if (_failures.TryGetValue(binding.ContractKey, out var failureMessage))
            {
                schema = null!;
                message = failureMessage;
                return false;
            }

            schema = Substitute.For<global::ButterMorph.Abstractions.IStructureSchema>();
            message = string.Empty;
            return true;
        }
    }
}

public sealed class OrchestrationButterMorphViewerHostTests
{
    [Fact]
    public async Task MappingViewerLoadsStoredTransformationWhenTheMappingIsDisabled()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        var document = Substitute.For<ITransformationDocument>();
        var schemaContext = CreateSchemaContext();

        schemaContexts.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(schemaContext);
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            HasTransformation = false,
            Transformation = CreateTransformation("target { Result: $trigger.id }")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(document);

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            CreateImporter(),
            dslParser);

        var result = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Equal("Task transformation", result.Name);
        Assert.Equal("target { Result: $trigger.id }", result.DslContent);
        Assert.Same(document, result.Document);
        Assert.NotNull(result.TargetSchema);
        Assert.Empty(result.Message);
    }

    [Fact]
    public async Task MappingViewerReportsInvalidDslAndMissingTargetSnapshotWithoutThrowing()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        var context = CreateSchemaContext();
        context.Target.SchemaBinding.Snapshot = null;

        schemaContexts.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(context);
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            Transformation = CreateTransformation("invalid")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(_ => throw new InvalidOperationException("invalid DSL"));

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            CreateImporter(),
            dslParser);

        var result = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Null(result.Document);
        Assert.Null(result.TargetSchema);
        Assert.Contains("does not have a stored schema snapshot", result.Message);
        Assert.Contains("could not be parsed", result.Message);
    }

    [Fact]
    public async Task MappingViewerReportsTargetImportFailuresWithoutDiscardingTheStoredDsl()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var schemaContext = CreateSchemaContext();
        schemaContexts.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(schemaContext);
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            Transformation = CreateTransformation("target { Result: $trigger.id }")
        });

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            new FailingSchemaImporter("The target schema is invalid."),
            Substitute.For<IDslParser>());

        var result = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Null(result.TargetSchema);
        Assert.Equal("target { Result: $trigger.id }", result.DslContent);
        Assert.Contains("The target schema is invalid.", result.Message);
    }

    [Fact]
    public async Task MappingViewerReportsMissingTargetWhenTheSchemaContextIsUnavailable()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        schemaContexts.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns((OrchestrationSchemaContext)null!);

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            CreateImporter(),
            Substitute.For<IDslParser>());

        var result = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Null(result.TargetSchema);
        Assert.Contains("does not have a stored schema snapshot", result.Message);
    }

    [Fact]
    public async Task MappingViewerReportsMissingTargetWhenTheContextHasNoTarget()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var context = CreateSchemaContextWithoutTarget();
        schemaContexts.GetForTask(Arg.Any<GetTaskSchemaContextQuery>()).Returns(context);
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            Transformation = CreateTransformation("target { Result: $trigger.id }")
        });

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            CreateImporter(),
            Substitute.For<IDslParser>());

        var result = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskTransformation("version-1", "task-1")
        });

        Assert.Null(result.TargetSchema);
        Assert.Contains("does not have a stored schema snapshot", result.Message);
    }

    [Fact]
    public async Task MappingViewerLoadsStoredCompensationDefinitionsAndRejectsUnknownContext()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var schemaContexts = Substitute.For<IOrchestrationSchemaContextApplicationService>();
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(Substitute.For<ITransformationDocument>());
        schemaContexts.GetForTaskCompensation(Arg.Any<GetTaskCompensationSchemaContextQuery>()).Returns(CreateSchemaContext());
        schemaContexts.GetForTriggerCompensation(Arg.Any<GetTriggerCompensationSchemaContextQuery>()).Returns(CreateSchemaContext());
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            CompensationDefinition = new CompensationDefinition
            {
                HasTransformation = false,
                Transformation = CreateTransformation("target { Compensation: $trigger.id }")
            }
        });
        triggers.GetById(Arg.Any<GetTriggerBindingByIdQuery>()).Returns(new TriggerBindingModel
        {
            Id = "trigger-1",
            CompensationDefinition = new CompensationDefinition
            {
                HasTransformation = false,
                Transformation = CreateTransformation("target { Compensation: $trigger.id }")
            }
        });

        var host = new OrchestrationButterMorphMappingViewerHost(
            schemaContexts,
            tasks,
            triggers,
            contextParser,
            CreateImporter(),
            dslParser);

        var task = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskCompensationTransformation("version-1", "task-1")
        });
        var trigger = await host.Load(new ButterMorphMappingViewerLoadRequest
        {
            ContextKey = contextParser.FormatTriggerCompensationTransformation("version-1", "trigger-1")
        });
        var invalid = await host.Load(new ButterMorphMappingViewerLoadRequest { ContextKey = "invalid" });

        Assert.Equal("Task compensation transformation", task.Name);
        Assert.Equal("Trigger compensation transformation", trigger.Name);
        Assert.Equal("target { Compensation: $trigger.id }", task.DslContent);
        Assert.Equal("target { Compensation: $trigger.id }", trigger.DslContent);
        Assert.Contains("Invalid orchestration transformation context.", invalid.Message);
    }

    [Fact]
    public async Task ValidationViewerLoadsStoredConditionWhenItIsDisabled()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var tasks = Substitute.For<ITaskApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        var document = Substitute.For<IValidationDocument>();
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            HasExecutionCondition = false,
            ExecutionCondition = CreateCondition("validate { assert eq($trigger.state, \"ready\"): \"Ready\" }")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(document);

        var host = new OrchestrationButterMorphValidationViewerHost(
            Substitute.For<IStageApplicationService>(),
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            dslParser);

        var result = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskExecutionCondition("version-1", "task-1")
        });

        Assert.Equal("Task execution condition", result.Name);
        Assert.NotNull(result.Document);
        Assert.Contains("validate", result.DslContent);
        Assert.Empty(result.Message);
    }

    [Fact]
    public async Task ValidationViewerLoadsForwardParallelGroupCondition()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var groups = Substitute.For<IParallelGroupApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        groups.GetById(Arg.Any<GetParallelGroupDefinitionByIdQuery>()).Returns(new ParallelGroupDefinitionModel
        {
            Id = "group-1",
            StageDefinitionId = "stage-1",
            ExecutionCondition = CreateCondition("validate { assert true: \"group ready\" }")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(Substitute.For<IValidationDocument>());
        var host = new OrchestrationButterMorphValidationViewerHost(
            Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            dslParser,
            parallelGroupApplicationService: groups);

        var result = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatParallelGroupExecutionCondition("version-1", "group-1")
        });

        Assert.Equal("Parallel group execution condition", result.Name);
        Assert.Contains("group ready", result.DslContent);
        Assert.NotNull(result.Document);
    }

    [Fact]
    public async Task ValidationViewerKeepsExpressionConditionsReadableAndExplainsTheMissingVisualDocument()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var stages = Substitute.For<IStageApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        stages.GetById(Arg.Any<GetStageDefinitionByIdQuery>()).Returns(new StageDefinitionModel
        {
            Id = "stage-1",
            ExecutionCondition = CreateCondition("eq($trigger.state, \"ready\")")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(Substitute.For<ITransformationDocument>());

        var host = new OrchestrationButterMorphValidationViewerHost(
            stages,
            Substitute.For<ITaskApplicationService>(),
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            dslParser);

        var result = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatStageExecutionCondition("version-1", "stage-1")
        });

        Assert.Null(result.Document);
        Assert.Equal("eq($trigger.state, \"ready\")", result.DslContent);
        Assert.Contains("does not have a visual validation document", result.Message);
    }

    [Fact]
    public async Task ValidationViewerReportsStoredDslParsingFailuresWithoutDiscardingTheCondition()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var tasks = Substitute.For<ITaskApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            ExecutionCondition = CreateCondition("validate { assert true: \"ok\" }")
        });
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(_ => throw new InvalidOperationException("invalid condition DSL"));

        var host = new OrchestrationButterMorphValidationViewerHost(
            Substitute.For<IStageApplicationService>(),
            tasks,
            Substitute.For<ITriggerBindingApplicationService>(),
            contextParser,
            dslParser);

        var result = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskExecutionCondition("version-1", "task-1")
        });

        Assert.Null(result.Document);
        Assert.Contains("could not be parsed", result.Message);
        Assert.Contains("invalid condition DSL", result.Message);
        Assert.Contains("validate", result.DslContent);
    }

    [Fact]
    public async Task ValidationViewerLoadsCompensationDefinitionsAndHandlesInvalidContexts()
    {
        var contextParser = new OrchestrationButterMorphDesignerContextParser();
        var tasks = Substitute.For<ITaskApplicationService>();
        var triggers = Substitute.For<ITriggerBindingApplicationService>();
        var dslParser = Substitute.For<IDslParser>();
        dslParser.Parse(Arg.Any<DslDefinition>()).Returns(Substitute.For<IValidationDocument>());
        tasks.GetById(Arg.Any<GetTaskDefinitionByIdQuery>()).Returns(new TaskDefinitionModel
        {
            Id = "task-1",
            CompensationDefinition = new CompensationDefinition
            {
                HasExecutionCondition = false,
                ExecutionCondition = CreateCondition("validate { assert true: \"ok\" }")
            }
        });
        triggers.GetById(Arg.Any<GetTriggerBindingByIdQuery>()).Returns(new TriggerBindingModel
        {
            Id = "trigger-1",
            CompensationDefinition = new CompensationDefinition
            {
                HasExecutionCondition = false,
                ExecutionCondition = CreateCondition("validate { assert true: \"ok\" }")
            }
        });

        var host = new OrchestrationButterMorphValidationViewerHost(
            Substitute.For<IStageApplicationService>(),
            tasks,
            triggers,
            contextParser,
            dslParser);

        var task = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatTaskCompensationExecutionCondition("version-1", "task-1")
        });
        var trigger = await host.Load(new ButterMorphValidationViewerLoadRequest
        {
            ContextKey = contextParser.FormatTriggerCompensationExecutionCondition("version-1", "trigger-1")
        });
        var invalid = await host.Load(new ButterMorphValidationViewerLoadRequest { ContextKey = "invalid" });

        Assert.Equal("Task compensation execution condition", task.Name);
        Assert.Equal("Trigger compensation execution condition", trigger.Name);
        Assert.Contains("Invalid orchestration execution condition context.", invalid.Message);
    }

    [Fact]
    public void TransformationHostResolvesTargetHashAcrossOptionalSchemaParts()
    {
        var method = typeof(OrchestrationButterMorphDesignerHost).GetMethod(
            "GetTargetSchemaHash",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var complete = CreateSchemaContext();
        var withoutTarget = CreateSchemaContextWithoutTarget();
        var withoutBinding = CreateSchemaContextWithoutTargetBinding();
        var withoutSnapshot = CreateSchemaContext();
        withoutSnapshot.Target.SchemaBinding.Snapshot = null!;

        Assert.Equal("target-hash", method.Invoke(null, [complete]));
        Assert.Equal(string.Empty, method.Invoke(null, [withoutTarget]));
        Assert.Equal(string.Empty, method.Invoke(null, [withoutBinding]));
        Assert.Equal(string.Empty, method.Invoke(null, [withoutSnapshot]));
    }

    private static OrchestrationSchemaContext CreateSchemaContext()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Target = new OrchestrationSchemaTarget
            {
                Alias = "request",
                StageKey = "stage-1",
                TaskKey = "task-1",
                SchemaBinding = CreateBinding()
            }
        };

    private static OrchestrationSchemaContext CreateSchemaContextWithoutTarget()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Target = null
        };

    private static OrchestrationSchemaContext CreateSchemaContextWithoutTargetBinding()
        => new()
        {
            OrchestrationVersionId = "version-1",
            OrchestrationVersion = "1.0.0",
            StageKey = "stage-1",
            TaskKey = "task-1",
            Signature = "schema-signature",
            Target = new OrchestrationSchemaTarget
            {
                Alias = "request",
                StageKey = "stage-1",
                TaskKey = "task-1"
            }
        };

    private static SchemaBinding CreateBinding()
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = "commands.sales.reserve",
            ContractVersion = new SemanticVersion(1, 0, 0),
            Snapshot = new DesignSchemaContractSnapshot
            {
                SchemaFormat = "JsonSchema",
                SchemaJson = """
                    { "type": "object", "properties": { "id": { "type": "string" } } }
                    """,
                ContentHash = "target-hash"
            }
        };

    private static TransformationDefinition CreateTransformation(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslTransformationConfiguration { Dsl = dsl }
        };

    private static ExecutionCondition CreateCondition(string dsl)
        => new()
        {
            Engine = EngineType.DSL,
            Configuration = new DslConditionConfiguration { Expression = new Expression(dsl) }
        };

    private static OrchestrationButterMorphSchemaImporter CreateImporter()
        => new(new JsonSchemaImporter(), new PayloadSchemaDefinitionHydrator(), new PayloadSchemaBuilder());

    private sealed class FailingSchemaImporter(string message) : IOrchestrationButterMorphSchemaImporter
    {
        public bool TryImport(SchemaBinding binding, out IStructureSchema schema, out string error)
        {
            schema = null!;
            error = message;
            return false;
        }
    }
}
