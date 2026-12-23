using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies task-derived stage ownership for new, updated and legacy persisted branch rules.</summary>
public sealed class BranchRuleStageOwnershipTests
{
    /// <summary>Stores a task-origin branch under the referenced task's persisted stage.</summary>
    [Fact]
    public async Task CreateTaskOriginUsesItsPersistedOwningStage()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);
        await new BranchRuleRepository(f.Db).Create(branch);
        await using var reader=f.Reader();
        Assert.Equal(f.FirstStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==branch.Id);
    }
    /// <summary>Changes branch ownership when its origin moves to a task in another stage.</summary>
    [Fact]
    public async Task UpdateBetweenTaskOriginsChangesTheStoredOwner()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromId=f.SecondTask;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.FirstStage));
        Assert.Single(await new BranchRuleRepository(reader).GetAll(f.SecondStage));
    }
    /// <summary>Replaces the stored owner when a stage-origin branch changes to a task origin.</summary>
    [Fact]
    public async Task UpdateFromStageToTaskReplacesTheStoredOwner()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromType=ElementType.Task;branch.FromId=f.SecondTask;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    /// <summary>Preserves stage-origin ownership when changing a branch from a task to a stage.</summary>
    [Fact]
    public async Task UpdateFromTaskToStageKeepsStageOriginBehavior()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromType=ElementType.Stage;branch.FromId=f.SecondStage;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    /// <summary>Rejects a nonexistent task origin before inserting any branch row.</summary>
    [Fact]
    public async Task MissingTaskCreateIsRejectedBeforeWritingABranch()
    {
        await using var f=new Fixture();await f.Seed();
        await Assert.ThrowsAsync<KeyNotFoundException>(()=>new BranchRuleRepository(f.Db).Create(f.Branch(ElementType.Task,Id.New())));
        await using var reader=f.Reader();Assert.Empty(await reader.BranchRuleDefinitions.ToArrayAsync());
    }
    /// <summary>Leaves the stored branch unchanged when an update references a nonexistent task.</summary>
    [Fact]
    public async Task MissingTaskUpdateLeavesThePersistedBranchUnchanged()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);var repo=new BranchRuleRepository(f.Db);await repo.Create(branch);
        branch.FromType=ElementType.Task;branch.FromId=Id.New();await Assert.ThrowsAsync<KeyNotFoundException>(()=>repo.Update(branch));
        await using var reader=f.Reader();var row=await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync();
        Assert.Equal(ElementType.Stage,row.FromType);Assert.Equal(f.FirstStage,row.FromId);Assert.Equal(f.FirstStage,row.StageDefinitionId);
    }
    /// <summary>Reads legacy empty-owner rows through their task without rewriting storage.</summary>
    [Fact]
    public async Task LegacyDefaultOwnerIsReadByTaskOwnershipWithoutMutatingStorage()
    {
        await using var f=new Fixture();await f.Seed();var id=await f.Legacy(default);
        await using var reader=f.Reader();Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==id);
        Assert.Contains((await new StageRepository(reader).GetById(f.FirstStage)).BranchRules,x=>x.Id==id);
        Assert.Equal(default,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    /// <summary>Prevents a legacy stale-owner branch from appearing under another stage.</summary>
    [Fact]
    public async Task LegacyStaleOwnerDoesNotLeakIntoAnotherStage()
    {
        await using var f=new Fixture();await f.Seed();var id=await f.Legacy(f.SecondStage);
        await using var reader=f.Reader();Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==id);
        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.SecondStage));
        Assert.Empty((await new StageRepository(reader).GetById(f.SecondStage)).BranchRules);
        Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    /// <summary>Retains the existing ownership contract for a branch originating at a stage.</summary>
    [Fact]
    public async Task StageOriginStillUsesItsExistingOwnerContract()
    {
        await using var f=new Fixture();await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);await new BranchRuleRepository(f.Db).Create(branch);
        await using var reader=f.Reader();Assert.Equal(f.FirstStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Single(await new BranchRuleRepository(reader).GetAll(f.FirstStage));
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<ControlPlaneDbContext> _options=new DbContextOptionsBuilder<ControlPlaneDbContext>().UseInMemoryDatabase("branch-owner-"+Guid.NewGuid()).Options;
        internal ControlPlaneDbContext Db{get;}
        internal readonly Id FirstStage=Id.New(),SecondStage=Id.New(),FirstTask=Id.New(),SecondTask=Id.New();
        internal Fixture()=>Db=new(_options);
        internal ControlPlaneDbContext Reader()=>new(_options);
        internal async Task Seed()
        {
            var version=Id.New();
            await new StageRepository(Db).Create(new(){Id=FirstStage,OrchestrationVersionId=version,Key="first",Name="First",IsEnabled=true});
            await new StageRepository(Db).Create(new(){Id=SecondStage,OrchestrationVersionId=version,Key="second",Name="Second",IsEnabled=true});
            await new TaskRepository(Db).Create(new(){Id=FirstTask,StageDefinitionId=FirstStage,Key="first",Name="First",Kind=TaskKind.Messaging,Configuration=new MessagingTaskConfiguration{Topic="fixture.first"}});
            await new TaskRepository(Db).Create(new(){Id=SecondTask,StageDefinitionId=SecondStage,Key="second",Name="Second",Kind=TaskKind.Messaging,Configuration=new MessagingTaskConfiguration{Topic="fixture.second"}});
        }
        internal BranchRuleDefinition Branch(ElementType type,Id from)=>new(){Id=Id.New(),FromType=type,FromId=from,NavigateToType=ElementType.Stage,NavigateToId=SecondStage,Condition=new(){Engine=EngineType.DSL,Configuration=new DslConditionConfiguration{Expression=new Expression("payload.route")}}};
        internal async Task<Id> Legacy(Id owner)
        {
            var id=Id.New();Db.BranchRuleDefinitions.Add(new BranchRuleDefinitionEntity{Id=id,StageDefinitionId=owner,FromType=ElementType.Task,FromId=FirstTask,NavigateToType=ElementType.Stage,NavigateToId=SecondStage});await Db.SaveChangesAsync();return id;
        }
        /// <summary>Releases the fixture's owned Entity Framework context.</summary>
        public ValueTask DisposeAsync()=>Db.DisposeAsync();
    }
}
