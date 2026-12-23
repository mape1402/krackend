using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TransformationConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Populated actual Create/default-preparation integration; repositories and writes are substituted.</summary>
public sealed class PopulatedCreatePreparationTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task PopulatedClonePreservesValuesRemapsIdsAndSeparatesSourceAndTarget(int category)
    {
        var fixture = new Fixture();
        var source = fixture.Source;
        var before = Projection(source, category);
        var id = await fixture.Clone();
        var target = fixture.Target!;
        Assert.Equal(id, target.Id.ToString());
        Assert.Equal(OrchestrationVersionStatus.Draft, target.Status); Assert.Null(target.Version);
        Assert.Equal(source.OrchestrationDefinitionId, target.OrchestrationDefinitionId);
        Assert.Equal(source.MaxInstanceDurationSeconds, target.MaxInstanceDurationSeconds);
        Assert.Equal(source.IdleDurationSeconds, target.IdleDurationSeconds);
        Assert.Equal(before, Projection(target, category));
        AssertRemappingAndAliases(source, target);
        Mutate(target, category, "target-change");
        var targetAfter = Projection(target, category);
        Assert.Equal(before, Projection(source, category));
        Mutate(source, category, "source-change");
        Assert.Equal(targetAfter, Projection(target, category));
        Assert.NotEqual(before, Projection(source, category));
        fixture.Catalog.DidNotReceiveWithAnyArgs().GetResolver(default!);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task FailedCloneWriteCannotMutatePopulatedRepositoryGraphThroughOwnedArguments(int category)
    {
        var fixture = new Fixture { FailCategory = category };
        var before = Projection(fixture.Source, category);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Clone());
        Assert.True(fixture.FailureReached);
        Assert.Equal(before, Projection(fixture.Source, category));
        Assert.NotNull(fixture.Target);
        // The callback and repository writes are fakes: this does not prove database rollback.
    }

    private static string Projection(OrchestrationVersion graph, int category)
    {
        var stage = graph.StageDefinitions.Single();
        var compensation = graph.CompensationPlan.StageDefinitions.Single(value => value.Key == "undo");
        object value = category switch
        {
            0 => graph.VariableDefinitions.OrderBy(item => item.Key).Select(item => new
                { item.Key, item.DisplayName, item.Description, item.Scope, item.ValueType, item.DefaultValue, item.IsRequired, item.IsSensitive }).ToArray(),
            1 => stage.ParallelGroups.OrderBy(item => item.Name).Select(item => new
                { item.Name, item.Order, item.JoinPolicy, item.MaxParallelAgents, item.HasExecutionCondition, Condition = Text(item.ExecutionCondition) }).ToArray(),
            2 => stage.BranchRules.OrderBy(item => Text(item.Condition)).Select(item => new
                { item.FromType, item.NavigateToType, Condition = Text(item.Condition) }).ToArray(),
            3 => compensation.ParallelGroups.Select(item => new
                { item.Name, item.Order, item.JoinPolicy, item.MaxParallelAgents, item.HasExecutionCondition, Condition = Text(item.ExecutionCondition) }).ToArray(),
            4 => compensation.BranchRules.Select(item => new
                { item.FromType, item.NavigateToType, Condition = Text(item.Condition) }).ToArray(),
            _ => new
            {
                Trigger = ((EventTriggerChannel)graph.TriggerBindings.Single().TriggerChannel).Topic,
                StageCondition = Text(stage.ExecutionCondition),
                Tasks = stage.TaskDefinitions.OrderBy(item => item.Key).Select(item => new { item.Key, item.Name, item.Order, item.Notes,
                    item.Kind, item.ExecutionMode, item.DispatchType, item.IsEnabled, item.HasExecutionCondition,
                    Topic = ((MessagingTaskConfiguration)item.Configuration).Topic,
                    Condition = item.ExecutionCondition is null ? null : Text(item.ExecutionCondition),
                    Transform = item.Transformation is null ? null : ((DslTransformationConfiguration)item.Transformation.Configuration).Dsl }).ToArray(),
                Compensation = graph.CompensationPlan.StageDefinitions.OrderBy(item => item.Key).Select(item => new { item.Key, item.Name, item.Order, item.IsEnabled,
                    Tasks = item.TaskDefinitions.Select(task => new { task.Key, task.Name, task.IsEnabled, task.ExecutionMode, Topic = ((MessagingTaskConfiguration)task.Configuration).Topic }).ToArray() }).ToArray(),
                Relations = graph.CompensationPlan.Relations.OrderBy(item => item.ForwardElementType).Select(item => new { item.ForwardElementType, item.ActivationPolicy }).ToArray()
            }
        };
        return JsonSerializer.Serialize(value);
    }

    private static void Mutate(OrchestrationVersion graph, int category, string marker)
    {
        var stage = graph.StageDefinitions.Single();
        var compensation = graph.CompensationPlan.StageDefinitions.Single(value => value.Key == "undo");
        switch (category)
        {
            case 0: graph.VariableDefinitions.Single(value => value.Key == "B.Variable").DefaultValue = marker; break;
            case 1: Change(stage.ParallelGroups.Single(value => value.Name == "B.Group").ExecutionCondition, marker); break;
            case 2: Change(stage.BranchRules.First().Condition, marker); break;
            case 3: Change(compensation.ParallelGroups.Single().ExecutionCondition, marker); break;
            case 4: Change(compensation.BranchRules.Single().Condition, marker); break;
            default:
                ((MessagingTaskConfiguration)stage.TaskDefinitions.First().Configuration).Topic = marker;
                ((MessagingTaskConfiguration)compensation.TaskDefinitions.Single().Configuration).Topic = marker;
                ((EventTriggerChannel)graph.TriggerBindings.Single().TriggerChannel).Topic = marker;
                graph.CompensationPlan.Relations.First().ActivationPolicy = CompensationActivationPolicy.AnyCompleted;
                break;
        }
    }

    private static void AssertRemappingAndAliases(OrchestrationVersion source, OrchestrationVersion target)
    {
        Assert.NotEqual(source.Id, target.Id);
        var ss = source.StageDefinitions.Single(); var ts = target.StageDefinitions.Single();
        Assert.NotEqual(ss.Id, ts.Id); Assert.Equal(target.Id, ts.OrchestrationVersionId);
        Assert.NotSame(ss.ExecutionCondition.Configuration, ts.ExecutionCondition.Configuration);
        var sourceTrigger = source.TriggerBindings.Single(); var targetTrigger = target.TriggerBindings.Single();
        Assert.NotEqual(sourceTrigger.Id, targetTrigger.Id); Assert.Equal(target.Id, targetTrigger.OrchestrationVersionId);
        Assert.NotSame(sourceTrigger.TriggerChannel, targetTrigger.TriggerChannel);
        foreach (var variable in source.VariableDefinitions)
        {
            var copy = target.VariableDefinitions.Single(value => value.Key == variable.Key);
            Assert.NotEqual(variable.Id, copy.Id); Assert.Equal(target.Id, copy.OrchestrationVersionId); Assert.NotSame(variable, copy);
        }
        foreach (var group in ss.ParallelGroups)
        {
            var copy = ts.ParallelGroups.Single(value => value.Name == group.Name);
            Assert.NotEqual(group.Id, copy.Id); Assert.Equal(ts.Id, copy.StageDefinitionId);
            Assert.NotSame(group.ExecutionCondition.Configuration, copy.ExecutionCondition.Configuration);
        }
        foreach (var task in ss.TaskDefinitions)
        {
            var copy = ts.TaskDefinitions.Single(value => value.Key == task.Key);
            Assert.NotEqual(task.Id, copy.Id); Assert.Equal(ts.Id, copy.StageDefinitionId); Assert.NotSame(task.Configuration, copy.Configuration);
            if (task.ParallelGroupId.HasValue)
            {
                var name = ss.ParallelGroups.Single(group => group.Id == task.ParallelGroupId).Name;
                Assert.Equal(ts.ParallelGroups.Single(group => group.Name == name).Id, copy.ParallelGroupId);
            }
            if (task.ExecutionCondition is not null) Assert.NotSame(task.ExecutionCondition.Configuration, copy.ExecutionCondition.Configuration);
            if (task.Transformation is not null) Assert.NotSame(task.Transformation.Configuration, copy.Transformation.Configuration);
        }
        foreach (var branch in ss.BranchRules)
        {
            var copy = ts.BranchRules.Single(value => Text(value.Condition) == Text(branch.Condition));
            Assert.NotEqual(branch.Id, copy.Id);
            Assert.Equal(Remap(branch.FromType, branch.FromId, ss, ts), copy.FromId);
            Assert.Equal(Remap(branch.NavigateToType, branch.NavigateToId, ss, ts), copy.NavigateToId);
            Assert.NotSame(branch.Condition.Configuration, copy.Condition.Configuration);
        }
        var sp = source.CompensationPlan; var tp = target.CompensationPlan;
        Assert.NotEqual(sp.Id, tp.Id); Assert.Equal(target.Id, tp.OrchestrationVersionId);
        foreach (var stage in sp.StageDefinitions)
        {
            var copy = tp.StageDefinitions.Single(value => value.Key == stage.Key);
            Assert.NotEqual(stage.Id, copy.Id); Assert.Equal(tp.Id, copy.CompensationPlanId);
            if (stage.ForwardStageId.HasValue) Assert.Equal(ts.Id, copy.ForwardStageId);
            if (stage.InsertBeforeForwardStageId.HasValue) Assert.Equal(ts.Id, copy.InsertBeforeForwardStageId);
            foreach (var group in stage.ParallelGroups)
            {
                var cg = copy.ParallelGroups.Single(value => value.Name == group.Name);
                Assert.NotEqual(group.Id, cg.Id); Assert.Equal(copy.Id, cg.CompensationStageDefinitionId);
                var forwardName = ss.ParallelGroups.Single(value => value.Id == group.ForwardParallelGroupId).Name;
                Assert.Equal(ts.ParallelGroups.Single(value => value.Name == forwardName).Id, cg.ForwardParallelGroupId);
                Assert.Equal(Remap(ElementType.Task, group.InsertBeforeForwardTaskId!.Value, ss, ts), cg.InsertBeforeForwardTaskId);
                Assert.NotSame(group.ExecutionCondition.Configuration, cg.ExecutionCondition.Configuration);
            }
            foreach (var task in stage.TaskDefinitions)
            {
                var ct = copy.TaskDefinitions.Single(value => value.Key == task.Key);
                Assert.NotEqual(task.Id, ct.Id); Assert.Equal(copy.Id, ct.CompensationStageDefinitionId); Assert.NotSame(task.Configuration, ct.Configuration);
                if (task.ParallelGroupId.HasValue) Assert.Equal(copy.ParallelGroups.Single().Id, ct.ParallelGroupId);
                if (task.InsertBeforeForwardTaskId.HasValue) Assert.Equal(Remap(ElementType.Task, task.InsertBeforeForwardTaskId.Value, ss, ts), ct.InsertBeforeForwardTaskId);
            }
            foreach (var branch in stage.BranchRules)
            {
                var cb = copy.BranchRules.Single(); Assert.NotEqual(branch.Id, cb.Id); Assert.Equal(copy.Id, cb.CompensationStageDefinitionId);
                Assert.Equal(CompensationId(branch.FromType, branch.FromId, sp, tp), cb.FromId);
                Assert.Equal(CompensationId(branch.NavigateToType, branch.NavigateToId, sp, tp), cb.NavigateToId);
                Assert.NotSame(branch.Condition.Configuration, cb.Condition.Configuration);
            }
        }
        foreach (var relation in sp.Relations)
        {
            var copy = tp.Relations.Single(value => value.ForwardElementType == relation.ForwardElementType);
            Assert.NotEqual(relation.Id, copy.Id); Assert.Equal(tp.Id, copy.CompensationPlanId);
            Assert.Equal(relation.ForwardElementType == ForwardElementType.Trigger ? targetTrigger.Id : Remap(ElementType.Task, relation.ForwardElementId, ss, ts), copy.ForwardElementId);
            Assert.Equal(CompensationId(ElementType.Task, relation.CompensationTaskId, sp, tp), copy.CompensationTaskId);
            Assert.Equal(relation.ActivationPolicy, copy.ActivationPolicy);
        }
    }

    private static Id Remap(ElementType type, Id id, StageDefinition source, StageDefinition target)
        => type == ElementType.Stage ? target.Id : target.TaskDefinitions.Single(value => value.Key == source.TaskDefinitions.Single(task => task.Id == id).Key).Id;
    private static Id CompensationId(ElementType type, Id id, CompensationPlanDefinition source, CompensationPlanDefinition target)
        => type == ElementType.Stage ? target.StageDefinitions.Single(value => value.Key == source.StageDefinitions.Single(stage => stage.Id == id).Key).Id
            : target.StageDefinitions.SelectMany(value => value.TaskDefinitions).Single(value => value.Key == source.StageDefinitions.SelectMany(stage => stage.TaskDefinitions).Single(task => task.Id == id).Key).Id;
    private static ExecutionCondition Condition(string text) => new() { Engine = EngineType.DSL, Configuration = new DslConditionConfiguration { Expression = new Expression(text) } };
    private static string Text(ExecutionCondition condition) => ((DslConditionConfiguration)condition.Configuration).Expression.Value;
    private static void Change(ExecutionCondition condition, string text) => ((DslConditionConfiguration)condition.Configuration).Expression = new Expression(text);

    private sealed class Fixture
    {
        internal OrchestrationVersion Source { get; } = Seed();
        internal OrchestrationVersion? Target;
        internal int? FailCategory;
        internal bool FailureReached;
        internal readonly ISchemaContractResolverCatalog Catalog = Substitute.For<ISchemaContractResolverCatalog>();
        private readonly CreateOrchestrationVersionCommandHandler _handler;
        internal Fixture()
        {
            var versions = Substitute.For<IOrchestrationVersionRepository>(); var stages = Substitute.For<IStageRepository>();
            var tasks = Substitute.For<ITaskRepository>(); var groups = Substitute.For<IParallelGroupRepository>();
            var branches = Substitute.For<IBranchRuleRepository>(); var triggers = Substitute.For<ITriggerBindingRepository>();
            var variables = Substitute.For<IVariableDefinitionRepository>(); var plans = Substitute.For<ICompensationPlanRepository>();
            var unit = Substitute.For<IControlPlaneUnitOfWork>(); var sourceStage = Source.StageDefinitions.Single();
            versions.GetLatestByOrchestrationDefinitionId(Source.OrchestrationDefinitionId, Arg.Any<Id?>(), Arg.Any<CancellationToken>()).Returns(Source);
            versions.Create(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call => { Target = call.Arg<OrchestrationVersion>(); return Task.CompletedTask; });
            unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>()).Returns(async call => await call.Arg<Func<CancellationToken, Task>>()(call.Arg<CancellationToken>()));
            stages.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns(Source.StageDefinitions);
            tasks.GetAll(sourceStage.Id, Arg.Any<CancellationToken>()).Returns(sourceStage.TaskDefinitions);
            groups.GetAll(sourceStage.Id, Arg.Any<CancellationToken>()).Returns(sourceStage.ParallelGroups);
            branches.GetAll(sourceStage.Id, Arg.Any<CancellationToken>()).Returns(sourceStage.BranchRules);
            triggers.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns(Source.TriggerBindings);
            variables.GetAll(Source.Id, Arg.Any<CancellationToken>()).Returns(Source.VariableDefinitions);
            plans.GetByVersionId(Source.Id, Arg.Any<CancellationToken>()).Returns(Source.CompensationPlan);
            triggers.Create(Arg.Any<TriggerBinding>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.TriggerBindings.Add(call.Arg<TriggerBinding>()); return Task.CompletedTask; });
            variables.Create(Arg.Any<VariableDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.VariableDefinitions.Add(call.Arg<VariableDefinition>()); Fail(0); return Task.CompletedTask; });
            stages.Create(Arg.Any<StageDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.StageDefinitions.Add(call.Arg<StageDefinition>()); return Task.CompletedTask; });
            tasks.Create(Arg.Any<TaskDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.StageDefinitions.Single().TaskDefinitions.Add(call.Arg<TaskDefinition>()); return Task.CompletedTask; });
            groups.Create(Arg.Any<ParallelGroupDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.StageDefinitions.Single().ParallelGroups.Add(call.Arg<ParallelGroupDefinition>()); Fail(1); return Task.CompletedTask; });
            branches.Create(Arg.Any<BranchRuleDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.StageDefinitions.Single().BranchRules.Add(call.Arg<BranchRuleDefinition>()); Fail(2); return Task.CompletedTask; });
            plans.Upsert(Arg.Any<CompensationPlanDefinition>(), Arg.Any<CancellationToken>()).Returns(call => { Target!.CompensationPlan = call.Arg<CompensationPlanDefinition>(); if (FailCategory >= 3) Fail(FailCategory.Value); return Task.CompletedTask; });
            var builder = new OrchestrationVersionArtifactSnapshotBuilder(triggers, variables, stages, tasks, groups, branches,
                new OrchestrationSchemaBindingSnapshotResolver(Catalog), compensationPlanRepository: plans);
            _handler = new(versions, stages, tasks, groups, branches, triggers, variables, builder, unit, plans);
        }
        private void Fail(int category)
        {
            if (FailCategory != category) return;
            // Conditions are model data here; these markers are not executed as DSL.
            if (category == 0) Target!.VariableDefinitions.Single().DefaultValue = "failed-write";
            else if (category == 1) Change(Target!.StageDefinitions.Single().ParallelGroups.Single().ExecutionCondition, "failed-write");
            else if (category == 2) Change(Target!.StageDefinitions.Single().BranchRules.Single().Condition, "failed-write");
            else Mutate(Target!, category, "failed-write");
            FailureReached = true; throw new InvalidOperationException("Fixture write failure.");
        }
        internal Task<string> Clone() => _handler.Handle(new(Source.OrchestrationDefinitionId.ToString(), "", OrchestrationVersionStatus.Draft, "", "", "", "", "fixture"), default);
    }

    private static OrchestrationVersion Seed()
    {
        var root = new OrchestrationVersion { Id = Id.New(), OrchestrationDefinitionId = Id.New(), CreatedBy = "fixture", Version = new SemanticVersion(1, 2, 3),
            Checksum = new Checksum("source"), Status = OrchestrationVersionStatus.Deployed, MaxInstanceDurationSeconds = 3600, IdleDurationSeconds = 1800 };
        var stage = new StageDefinition { Id = Id.New(), OrchestrationVersionId = root.Id, Key = "main", Name = "Main", IsEnabled = true, HasExecutionCondition = true, ExecutionCondition = Condition("payload.enabled") };
        var first = new TaskDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Key = "first", Name = "First", Notes = "task notes", Order = 1,
            Kind = TaskKind.Messaging, IsEnabled = true, ExecutionMode = TaskExecutionMode.Parallel, Configuration = new MessagingTaskConfiguration { Topic = "Orders.Send" },
            HasExecutionCondition = true, ExecutionCondition = Condition("payload.send"), HasTransformation = true,
            Transformation = new() { Engine = EngineType.DSL, Configuration = new DslTransformationConfiguration { Dsl = "map request" } } };
        var second = new TaskDefinition { Id = Id.New(), StageDefinitionId = stage.Id, Key = "second", Name = "Second", Order = 2, Kind = TaskKind.Messaging,
            IsEnabled = false, Configuration = new MessagingTaskConfiguration { Topic = "Orders.Disabled" } };
        stage.TaskDefinitions = [first, second];
        stage.ParallelGroups = [new() { Id = Id.New(), StageDefinitionId = stage.Id, Name = "B.Group", Order = 3, JoinPolicy = ParallelJoinPolicy.WaitAll, MaxParallelAgents = 7, HasExecutionCondition = true, ExecutionCondition = Condition("true") },
            new() { Id = Id.New(), StageDefinitionId = stage.Id, Name = "A.Group", Order = 2, MaxParallelAgents = 4, HasExecutionCondition = true, ExecutionCondition = Condition("false") }];
        first.ParallelGroupId = stage.ParallelGroups[0].Id;
        stage.BranchRules = [new() { Id = Id.New(), FromType = ElementType.Task, FromId = first.Id, NavigateToType = ElementType.Stage, NavigateToId = stage.Id, Condition = Condition("payload.routeA") },
            new() { Id = Id.New(), FromType = ElementType.Stage, FromId = stage.Id, NavigateToType = ElementType.Task, NavigateToId = second.Id, Condition = Condition("payload.routeB") }];
        root.StageDefinitions = [stage];
        root.TriggerBindings = [new() { Id = Id.New(), OrchestrationVersionId = root.Id, Key = "start", IsEnabled = true, TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = "Orders.Created" } }];
        root.VariableDefinitions = [new() { Id = Id.New(), OrchestrationVersionId = root.Id, Key = "B.Variable", DisplayName = "Number", Description = "fixture", Scope = VariableScope.Environment, ValueType = VariableValueType.Number, DefaultValue = "17", IsRequired = true, IsSensitive = true },
            new() { Id = Id.New(), OrchestrationVersionId = root.Id, Key = "A.Variable", DisplayName = "Flag", Scope = VariableScope.Instance, ValueType = VariableValueType.Boolean, DefaultValue = "false" }];
        var plan = new CompensationPlanDefinition { Id = Id.New(), OrchestrationVersionId = root.Id };
        var undo = new CompensationStageDefinition { Id = Id.New(), CompensationPlanId = plan.Id, Key = "undo", Name = "Undo", Order = 1, ForwardStageId = stage.Id, IsEnabled = true };
        var notify = new CompensationStageDefinition { Id = Id.New(), CompensationPlanId = plan.Id, Key = "notify", Name = "Notify", Order = 2, InsertBeforeForwardStageId = stage.Id, IsEnabled = false };
        undo.ParallelGroups = [new() { Id = Id.New(), CompensationStageDefinitionId = undo.Id, Name = "Undo.Group", Order = 5, ForwardParallelGroupId = stage.ParallelGroups[0].Id,
            InsertBeforeForwardTaskId = first.Id, JoinPolicy = ParallelJoinPolicy.WaitAll, MaxParallelAgents = 9, HasExecutionCondition = true, ExecutionCondition = Condition("payload.undo") }];
        var undoTask = new CompensationTaskDefinition { Id = Id.New(), CompensationStageDefinitionId = undo.Id, Key = "undo-task", Name = "Undo task", IsEnabled = false,
            Kind = TaskKind.Messaging, ExecutionMode = TaskExecutionMode.Parallel, ParallelGroupId = undo.ParallelGroups[0].Id, InsertBeforeForwardTaskId = second.Id, Configuration = new MessagingTaskConfiguration { Topic = "Orders.Undo" } };
        var notifyTask = new CompensationTaskDefinition { Id = Id.New(), CompensationStageDefinitionId = notify.Id, Key = "notify-task", Name = "Notify task", IsEnabled = true, Kind = TaskKind.Messaging, Configuration = new MessagingTaskConfiguration { Topic = "Orders.Notify" } };
        undo.TaskDefinitions = [undoTask]; notify.TaskDefinitions = [notifyTask];
        undo.BranchRules = [new() { Id = Id.New(), CompensationStageDefinitionId = undo.Id, FromType = ElementType.Task, FromId = undoTask.Id, NavigateToType = ElementType.Stage, NavigateToId = notify.Id, Condition = Condition("payload.compRoute") }];
        plan.StageDefinitions = [undo, notify];
        plan.Relations = [new() { Id = Id.New(), CompensationPlanId = plan.Id, ForwardElementType = ForwardElementType.Trigger, ForwardElementId = root.TriggerBindings[0].Id, CompensationTaskId = undoTask.Id, ActivationPolicy = CompensationActivationPolicy.AllCompleted },
            new() { Id = Id.New(), CompensationPlanId = plan.Id, ForwardElementType = ForwardElementType.Task, ForwardElementId = first.Id, CompensationTaskId = notifyTask.Id, ActivationPolicy = CompensationActivationPolicy.AllCompleted }];
        root.CompensationPlan = plan;
        return root;
    }
}
