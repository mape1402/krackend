using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies optional schema references and validation policies across persisted model reloads.</summary>
public sealed class SchemaBindingPersistenceTests
{
    /// <summary>Reloads absent or disabled empty schema storage markers without creating a configured reference.</summary>
    [Theory]
    [InlineData(0,false)][InlineData(0,true)][InlineData(1,false)][InlineData(1,true)]
    [InlineData(2,false)][InlineData(2,true)][InlineData(3,false)][InlineData(3,true)]
    [InlineData(4,false)][InlineData(4,true)]
    public async Task AbsentOrDisabledEmptyStorageMarkerReloadsAsNoBinding(int location,bool legacyNull)
    {
        var catalog=Substitute.For<ISchemaContractResolverCatalog>();
        var stored=legacyNull?null:new SchemaBindingJsonModel{IsValidationEnabled=false,ContractKind=SchemaContractKind.CommandResponse};
        var model=await Reload(location,stored);
        Assert.Null(model.Binding);
        if(model.Trigger is not null) await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveTriggerAsync(model.Trigger);
        if(model.Task is not null) await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveTaskAsync(model.Task);
        catalog.DidNotReceiveWithAnyArgs().GetResolver(default!);
    }

    /// <summary>Preserves configured or required empty references so format validation still rejects them.</summary>
    [Theory]
    [InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
    [InlineData(6)][InlineData(7)][InlineData(8)][InlineData(9)][InlineData(10)][InlineData(11)]
    public async Task ConfiguredOrRequiredEmptyKeyIsPreservedAndRejected(int marker)
    {
        var json=new SchemaBindingJsonModel(); var id=Id.New().ToString();
        switch(marker)
        {
            case 0:json.Id=id;break;
            case 1:json.ElementId=id;break;
            case 2:json.ContractId=id;break;
            case 3:json.RegistryProviderId=id;break;
            case 4:json.ContractVersion="0.0.0";break;
            case 5:json.ContractKey=" ";break;
            case 6:json.ContractKey="\t";break;
            case 7:json.RegistryProviderKey=" ";break;
            case 8:json.RegistryProviderKey="provider";break;
            case 9:json.StrictMode=true;break;
            case 10:json.IsValidationEnabled=true;break;
            case 11:json.Snapshot=new SchemaContractSnapshotJsonModel();break;
        }
        var model=await Reload(0,json); Assert.NotNull(model.Binding);
        Assert.Equal(json.ContractKey??string.Empty,model.Binding.ContractKey);
        Assert.Equal(json.StrictMode,model.Binding.StrictMode); Assert.Equal(json.IsValidationEnabled,model.Binding.IsValidationEnabled);
        var catalog=Substitute.For<ISchemaContractResolverCatalog>();
        var failure=await Assert.ThrowsAsync<ValidationException>(()=>new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveTriggerAsync(model.Trigger!));
        Assert.Contains(failure.Errors,x=>x.PropertyName=="TriggerChannel.SchemaBinding.ContractKey" && (x.ErrorCode=="BindingRequired" || x.ErrorCode=="BindingControlCharacter"));
        catalog.DidNotReceiveWithAnyArgs().GetResolver(default!);
    }

    /// <summary>Retains valid optional references and reports unconfigured or unavailable lookup warnings.</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ValidDisabledReferenceRemainsConfiguredAndReportsLookupWarning(bool configured)
    {
        var model=await Reload(0,new(){ContractKey="Orders.Created",ContractVersion="1.0.0",RegistryProviderKey=configured?"fixture":"",IsValidationEnabled=false});
        Assert.NotNull(model.Binding); Assert.Equal("Orders.Created",model.Binding.ContractKey);
        var catalog=Substitute.For<ISchemaContractResolverCatalog>();
        var provider=Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(),Arg.Any<CancellationToken>()).Returns(SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Unavailable,"fixture"));
        var version=new OrchestrationVersion{Id=Id.New(),OrchestrationDefinitionId=Id.New(),CreatedBy="fixture",Checksum=new Checksum("fixture"),TriggerBindings=[model.Trigger!]};
        var diagnostics=await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveWithDiagnosticsAsync(version);
        Assert.Contains(diagnostics,x=>x.Code==(configured?"BindingLookupUnavailable":"BindingUnverified"));
        if(configured) catalog.Received(1).GetResolver(Arg.Any<SchemaContractReference>());
        else catalog.DidNotReceiveWithAnyArgs().GetResolver(default!);
        Assert.Null(model.Binding.Snapshot);
    }

    private static async Task<Loaded> Reload(int location,SchemaBindingJsonModel? binding)
    {
        var id=Id.New();var options=new DbContextOptionsBuilder<ControlPlaneDbContext>().UseInMemoryDatabase("schema-marker-"+Guid.NewGuid()).Options;
        await using(var writer=new ControlPlaneDbContext(options))
        {
            if(location==0)
                writer.TriggerBindings.Add(new TriggerBindingEntity{Id=id,OrchestrationVersionId=Id.New(),Key="event",IsEnabled=true,TriggerType=TriggerType.Event,TriggerChannel=new(){Type="event",Event=new(){Topic="Orders.Created",SchemaBinding=binding}}});
            else
            {
                var config=new TaskConfigurationEnvelopeJsonModel();
                if(location==4){config.Type="http";config.Http=new(){SchemaBinding=binding};}
                else{config.Type="messaging";config.Messaging=new(){Topic="Orders.Publish",SchemaBinding=location==1?binding:null,RequestSchemaBinding=location==2?binding:null,ResponseSchemaBinding=location==3?binding:null};}
                writer.TaskDefinitions.Add(new TaskDefinitionEntity{Id=id,StageDefinitionId=Id.New(),Key="task",Name="Task",IsEnabled=true,Kind=location==4?TaskKind.Http:TaskKind.Messaging,Configuration=config});
            }
            await writer.SaveChangesAsync();
        }
        await using var reader=new ControlPlaneDbContext(options);
        if(location==0)
        {
            var trigger=await new TriggerBindingRepository(reader).GetById(id);
            return new(((EventTriggerChannel)trigger.TriggerChannel).SchemaBinding,trigger,null);
        }
        var task=await new TaskRepository(reader).GetById(id);
        SchemaBinding? value=task.Configuration switch
        {
            HttpTaskConfiguration http=>http.SchemaBinding,
            MessagingTaskConfiguration msg=>location switch{1=>msg.SchemaBinding,2=>msg.RequestSchemaBinding,_=>msg.ResponseSchemaBinding},
            _=>throw new InvalidOperationException()
        };
        return new(value,null,task);
    }
    private sealed record Loaded(SchemaBinding? Binding,TriggerBinding? Trigger,TaskDefinition? Task);
}
