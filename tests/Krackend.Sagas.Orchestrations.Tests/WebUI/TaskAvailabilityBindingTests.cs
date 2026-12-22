namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

using System.Globalization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationStages;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NSubstitute;

/// <summary>Verifies explicit and omitted availability through the MVC form binder and task handler.</summary>
public sealed class TaskAvailabilityBindingTests
{
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(false, "true", true)]
    [InlineData(true, "false", false)]
    [InlineData(false, "false", false)]
    [InlineData(true, "true", true)]
    public async Task EditUsesExplicitAvailabilityAndPreservesOmittedState(bool current, string? posted, bool expected)
    {
        var service = Substitute.For<ITaskApplicationService>();
        service.GetById(Arg.Any<GetTaskDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(new TaskDefinitionModel { Id = "task-A", IsEnabled = current });
        service.Update(Arg.Any<UpdateTaskDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
        var model = await BindModel(service, posted);

        Assert.IsType<JsonResult>(await model.OnPostCreateTaskAsync("orch-A", "version-A", "task-A"));

        await service.Received(1).Update(Arg.Is<UpdateTaskDefinitionCommand>(command => command.IsEnabled == expected),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task CreateUsesExplicitAvailabilityOrItsExistingDefault(string? posted, bool expected)
    {
        var service = Substitute.For<ITaskApplicationService>();
        service.GetAll(Arg.Any<GetTaskDefinitionsQuery>(), Arg.Any<CancellationToken>()).Returns([]);
        service.Create(Arg.Any<CreateTaskDefinitionCommand>(), Arg.Any<CancellationToken>()).Returns("task-A");
        var model = await BindModel(service, posted);

        Assert.IsType<JsonResult>(await model.OnPostCreateTaskAsync("orch-A", "version-A"));

        await service.Received(1).Create(Arg.Is<CreateTaskDefinitionCommand>(command => command.IsEnabled == expected),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvalidAvailabilityDoesNotReachEitherMutation()
    {
        var service = Substitute.For<ITaskApplicationService>();
        var model = await BindModel(service, "invalid");

        Assert.IsType<BadRequestObjectResult>(await model.OnPostCreateTaskAsync("orch-A", "version-A", "task-A"));

        await service.DidNotReceive().Update(Arg.Any<UpdateTaskDefinitionCommand>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().Create(Arg.Any<CreateTaskDefinitionCommand>(), Arg.Any<CancellationToken>());
    }

    private async Task<DetailsModel> BindModel(ITaskApplicationService service, string? availability)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvc();
        using var provider = services.BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Request.Headers.Accept = "application/json";
        var fields = new Dictionary<string, StringValues>
        {
            ["NewTask.StageId"] = "stage-A", ["NewTask.Key"] = "task.key", ["NewTask.Name"] = "Task",
            ["NewTask.MessagingTopic"] = "Task.Topic", ["NewTask.MessagingVersion"] = "1.0.0"
        };
        if (availability is not null) fields["NewTask.IsEnabled"] = availability;
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var metadata = provider.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(typeof(DetailsModel.CreateTaskInput));
        var binding = DefaultModelBindingContext.CreateBindingContext(action,
            new FormValueProvider(BindingSource.Form, new FormCollection(fields), CultureInfo.InvariantCulture),
            metadata, bindingInfo: null, modelName: "NewTask");
        binding.Model = new DetailsModel.CreateTaskInput();
        var binder = provider.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext { Metadata = metadata });
        await binder.BindModelAsync(binding);
        provider.GetRequiredService<IObjectModelValidator>().Validate(action, validationState: null,
            prefix: "NewTask", model: binding.Result.Model!);
        if (availability != "invalid")
            Assert.True(action.ModelState.IsValid, string.Join("; ", action.ModelState.SelectMany(entry =>
                entry.Value!.Errors.Select(error => $"{entry.Key}: {error.ErrorMessage}"))));
        var model = new DetailsModel(Substitute.For<IStageApplicationService>(), service,
            Substitute.For<IParallelGroupApplicationService>(), Substitute.For<IOrchestrationVersionApplicationService>(),
            Substitute.For<IOrchestrationSchemaContextApplicationService>(), Substitute.For<ISchemaContractCatalog>(),
            Options.Create(new OrchestratorDesignWebUIOptions()));
        model.PageContext = new PageContext(action);
        model.NewTask = Assert.IsType<DetailsModel.CreateTaskInput>(binding.Result.Model);
        return model;
    }
}
