using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution.Areas.OrchestratorDistribution.Pages.Environments;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks environment code collisions, field mapping and recovery without replacing submitted values.</summary>
public sealed class EnvironmentFieldValidationTests
{
    /// <summary>Create and edit reject another environment's normalized code before any repository write.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateCodeReturnsTypedFieldFailureBeforeWrite(bool editing)
    {
        var repository = Substitute.For<IDistributionEnvironmentRepository>();
        var occupied = new DistributionEnvironment { Id = Id.New(), Name = "Occupied", Code = "qa" };
        repository.GetByCode("qa", Arg.Any<CancellationToken>()).Returns(occupied);
        var service = new DistributionEnvironmentApplicationService(repository);
        var input = new UpsertDistributionEnvironmentInput(editing ? Id.New().ToString() : "", "Captured", " qa ", "Retain description", false);

        var error = await Assert.ThrowsAsync<ValidationException>(() => service.Upsert(input));

        var field = Assert.Single(error.Errors);
        Assert.Equal("Code", field.PropertyName);
        Assert.Equal("DuplicateCode", field.ErrorCode);
        await repository.DidNotReceiveWithAnyArgs().Create(default!, default);
        await repository.DidNotReceiveWithAnyArgs().Update(default!, default);
        Assert.Equal(" qa ", input.Code);
    }

    /// <summary>Editing the same environment keeps its existing code and reaches exactly one update.</summary>
    [Fact]
    public async Task SameEnvironmentCodeIsAllowed()
    {
        var repository = Substitute.For<IDistributionEnvironmentRepository>();
        var existing = new DistributionEnvironment { Id = Id.New(), Name = "Existing", Code = "qa" };
        repository.GetByCode("qa", Arg.Any<CancellationToken>()).Returns(existing);
        repository.GetById(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await new DistributionEnvironmentApplicationService(repository).Upsert(
            new(existing.Id.ToString(), "Updated", " qa ", "Retain", true));

        Assert.Equal(existing.Id.ToString(), result);
        await repository.Received(1).Update(Arg.Is<DistributionEnvironment>(value => value.Id == existing.Id && value.Code == "qa"), Arg.Any<CancellationToken>());
        await repository.DidNotReceiveWithAnyArgs().Create(default!, default);
    }

    /// <summary>Expected service validation stays on the page, retains attempted capture and allows a fresh corrected request.</summary>
    [Fact]
    public async Task DuplicateFieldFailureRetainsCaptureAndAllowsRetry()
    {
        var service = Substitute.For<IDistributionEnvironmentApplicationService>();
        service.Upsert(Arg.Any<UpsertDistributionEnvironmentInput>(), Arg.Any<CancellationToken>()).Returns(
            Task.FromException<string>(new ValidationException([new ValidationFailure("Code", "Code is occupied.") { ErrorCode = "DuplicateCode" }])),
            Task.FromResult("saved-environment"));
        var model = CreateModel(service);
        model.Input = new() { Name = "Captured", Code = "qa", Description = "Retained", IsEnabled = false };
        model.ModelState.SetModelValue("Input.Code", "qa", "qa");
        model.ModelState.MarkFieldValid("Input.Code");

        Assert.IsType<PageResult>(await model.OnPostUpsertAsync());

        Assert.Equal("Code is occupied.", Assert.Single(model.ModelState["Input.Code"]!.Errors).ErrorMessage);
        Assert.Equal("qa", model.ModelState["Input.Code"]!.AttemptedValue);
        Assert.Equal("Captured", model.Input.Name);
        Assert.Equal("Retained", model.Input.Description);
        Assert.False(model.Input.IsEnabled);
        Assert.Null(model.TempData["OrchestratorMessage.Title"]);
        var retry = CreateModel(service);
        retry.Input = new() { Name = "Captured", Code = "qa-new", Description = "Retained", IsEnabled = false };

        Assert.IsType<RedirectToPageResult>(await retry.OnPostUpsertAsync());
        await service.Received(2).Upsert(Arg.Any<UpsertDistributionEnvironmentInput>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Unmapped field failures remain in ModelState for the complete inline summary.</summary>
    [Fact]
    public async Task UnmappedFailureRemainsAvailableToValidationSummary()
    {
        var service = Substitute.For<IDistributionEnvironmentApplicationService>();
        service.Upsert(Arg.Any<UpsertDistributionEnvironmentInput>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new ValidationException([new ValidationFailure("HostPolicy", "Review the host policy.")])));
        var model = CreateModel(service);
        model.Input = new() { Name = "Captured", Code = "qa" };

        Assert.IsType<PageResult>(await model.OnPostUpsertAsync());

        Assert.Equal("Review the host policy.", Assert.Single(model.ModelState["Input.HostPolicy"]!.Errors).ErrorMessage);
        Assert.False(model.ModelState.IsValid);
    }

    private static IndexModel CreateModel(IDistributionEnvironmentApplicationService service)
        => new(service)
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() },
            TempData = new TempDataDictionary(new DefaultHttpContext(), Substitute.For<ITempDataProvider>())
        };
}
