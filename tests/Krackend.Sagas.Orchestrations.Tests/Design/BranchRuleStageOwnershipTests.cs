using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.ConditionConfigurations;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Retains the original ownership cases on independent InMemory and SQLite stores.</summary>
public sealed class BranchRuleStageOwnershipTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CreateTaskOriginUsesItsPersistedOwningStage(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);
        await new BranchRuleRepository(f.Db).Create(branch);
        await using var reader=f.Reader();
        Assert.Equal(f.FirstStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==branch.Id);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UpdateBetweenTaskOriginsChangesTheStoredOwner(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromId=f.SecondTask;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.FirstStage));
        Assert.Single(await new BranchRuleRepository(reader).GetAll(f.SecondStage));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UpdateFromStageToTaskReplacesTheStoredOwner(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromType=ElementType.Task;branch.FromId=f.SecondTask;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UpdateFromTaskToStageKeepsStageOriginBehavior(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Task,f.FirstTask);var repo=new BranchRuleRepository(f.Db);
        await repo.Create(branch);branch.FromType=ElementType.Stage;branch.FromId=f.SecondStage;await repo.Update(branch);
        await using var reader=f.Reader();Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MissingTaskCreateIsRejectedBeforeWritingABranch(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();
        await Assert.ThrowsAsync<KeyNotFoundException>(()=>new BranchRuleRepository(f.Db).Create(f.Branch(ElementType.Task,Id.New())));
        await using var reader=f.Reader();Assert.Empty(await reader.BranchRuleDefinitions.ToArrayAsync());
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MissingTaskUpdateLeavesThePersistedBranchUnchanged(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);var repo=new BranchRuleRepository(f.Db);await repo.Create(branch);
        branch.FromType=ElementType.Task;branch.FromId=Id.New();await Assert.ThrowsAsync<KeyNotFoundException>(()=>repo.Update(branch));
        await using var reader=f.Reader();var row=await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync();
        Assert.Equal(ElementType.Stage,row.FromType);Assert.Equal(f.FirstStage,row.FromId);Assert.Equal(f.FirstStage,row.StageDefinitionId);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacyDefaultOwnerIsReadByTaskOwnershipWithoutMutatingStorage(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var id=await f.Legacy(default);
        await using var reader=f.Reader();Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==id);
        Assert.Contains((await new StageRepository(reader).GetById(f.FirstStage)).BranchRules,x=>x.Id==id);
        Assert.Equal(default,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacyStaleOwnerDoesNotLeakIntoAnotherStage(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var id=await f.Legacy(f.SecondStage);
        await using var reader=f.Reader();Assert.Contains(await new BranchRuleRepository(reader).GetAll(f.FirstStage),x=>x.Id==id);
        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.SecondStage));
        Assert.Empty((await new StageRepository(reader).GetById(f.SecondStage)).BranchRules);
        Assert.Equal(f.SecondStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StageOriginStillUsesItsExistingOwnerContract(bool relational)
    {
        await using var f=new Fixture(relational);await f.Seed();var branch=f.Branch(ElementType.Stage,f.FirstStage);await new BranchRuleRepository(f.Db).Create(branch);
        await using var reader=f.Reader();Assert.Equal(f.FirstStage,(await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync()).StageDefinitionId);
        Assert.Single(await new BranchRuleRepository(reader).GetAll(f.FirstStage));
    }

    /// <summary>A dangling task cannot acquire ownership from a stale stored stage.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DanglingTaskOriginIsNotRepairedOrAssignedToItsStoredStage(bool relational)
    {
        await using var f = new Fixture(relational);
        await f.Seed();
        var missingTask = Id.New();
        var id = await f.Legacy(f.FirstStage, missingTask);
        await using var reader = f.Reader();

        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.FirstStage));
        Assert.Empty(await new BranchRuleRepository(reader).GetAll(f.SecondStage));
        Assert.Empty((await new StageRepository(reader).GetById(f.FirstStage)).BranchRules);
        var unchanged = await reader.BranchRuleDefinitions.AsNoTracking().SingleAsync();
        Assert.Equal(id, unchanged.Id);
        Assert.Equal(missingTask, unchanged.FromId);
        Assert.Equal(f.FirstStage, unchanged.StageDefinitionId);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<ControlPlaneDbContext> _options;
        private readonly SqliteConnection _connection = null!;
        internal ControlPlaneDbContext Db{get;}
        internal readonly Id FirstStage=Id.New(),SecondStage=Id.New(),FirstTask=Id.New(),SecondTask=Id.New();
        internal Fixture(bool relational)
        {
            var builder = new DbContextOptionsBuilder<ControlPlaneDbContext>();
            if (relational)
            {
                _connection = new SqliteConnection("Data Source=:memory:");
                _connection.Open();
                builder.UseSqlite(_connection);
            }
            else builder.UseInMemoryDatabase("branch-owner-" + Guid.NewGuid());
            _options = builder.Options;
            Db = new(_options);
            Db.Database.EnsureCreated();
        }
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
        internal Task<Id> Legacy(Id owner) => Legacy(owner, FirstTask);
        internal async Task<Id> Legacy(Id owner, Id origin)
        {
            var id=Id.New();Db.BranchRuleDefinitions.Add(new BranchRuleDefinitionEntity{Id=id,StageDefinitionId=owner,FromType=ElementType.Task,FromId=origin,NavigateToType=ElementType.Stage,NavigateToId=SecondStage});await Db.SaveChangesAsync();return id;
        }
        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            if (_connection is not null) await _connection.DisposeAsync();
        }
    }
}
