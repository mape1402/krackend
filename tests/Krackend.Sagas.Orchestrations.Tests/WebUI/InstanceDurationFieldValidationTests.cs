using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using NSubstitute;
using CatalogPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.DetailsModel;
using RoadmapPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.OrchestrationVersions.DetailsModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks duration field errors, retained input and unchanged technical boundaries on both version editors.</summary>
public sealed class InstanceDurationFieldValidationTests
{
    /// <summary>Invalid duration fields are typed and do not mutate the loaded version before rejection.</summary>
    [Theory]
    [InlineData(-5, 1, "MaxInstanceDurationSeconds")]
    [InlineData(0, 0, "IdleDurationSeconds")]
    [InlineData(0, -1, "IdleDurationSeconds")]
    public async Task HandlerRejectsInvalidDurationWithoutMutatingVersion(int maximum, int idle, string field)
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var current = new OrchestrationVersion { Id = Id.New(), VersionLabel = "Original", Checksum = new Checksum("before"), CreatedBy = "original" };
        repository.GetById(current.Id, Arg.Any<CancellationToken>()).Returns(current);
        var command = new UpdateOrchestrationVersionCommand(current.Id.ToString(), "Changed", "Changed", "after", "Changed", "actor")
        { UpdateInstanceDurations = true, MaxInstanceDurationSeconds = maximum, IdleDurationSeconds = idle };

        var error = await Assert.ThrowsAsync<ValidationException>(() => new UpdateOrchestrationVersionCommandHandler(repository).Handle(command, default));

        Assert.Equal(field, Assert.Single(error.Errors).PropertyName);
        Assert.Equal("Original", current.VersionLabel);
        Assert.Equal(new Checksum("before"), current.Checksum);
        await repository.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Blank defaults, disabled maximum expiration and the existing integer boundary remain supported.</summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData(0, 1)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public async Task HandlerPreservesExistingValidDurationContracts(int? maximum, int? idle)
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var current = new OrchestrationVersion { Id = Id.New(), Checksum = new Checksum("before"), CreatedBy = "original" };
        repository.GetById(current.Id, Arg.Any<CancellationToken>()).Returns(current);
        var command = new UpdateOrchestrationVersionCommand(current.Id.ToString(), "Captured", "Description", "checksum", "Notes", "actor")
        { UpdateInstanceDurations = true, MaxInstanceDurationSeconds = maximum, IdleDurationSeconds = idle };

        Assert.True(await new UpdateOrchestrationVersionCommandHandler(repository).Handle(command, default));

        await repository.Received(1).Update(Arg.Is<OrchestrationVersion>(x =>
            x.MaxInstanceDurationSeconds == maximum && x.IdleDurationSeconds == idle && x.UpdatedBy == "actor"), default);
    }

    /// <summary>Both invalid fields are retained when the application rejects a single update.</summary>
    [Fact]
    public async Task HandlerReportsBothInvalidFields()
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var current = new OrchestrationVersion { Id = Id.New(), Checksum = new Checksum("before"), CreatedBy = "original" };
        repository.GetById(current.Id, Arg.Any<CancellationToken>()).Returns(current);
        var command = new UpdateOrchestrationVersionCommand(current.Id.ToString(), "", "", "checksum", "", "actor")
        { UpdateInstanceDurations = true, MaxInstanceDurationSeconds = -1, IdleDurationSeconds = 0 };

        var error = await Assert.ThrowsAsync<ValidationException>(() => new UpdateOrchestrationVersionCommandHandler(repository).Handle(command, default));

        Assert.Equal(["MaxInstanceDurationSeconds", "IdleDurationSeconds"], error.Errors.Select(x => x.PropertyName));
        await repository.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Updates which do not opt into duration changes keep the stored policy intact.</summary>
    [Fact]
    public async Task NonPolicyUpdateKeepsStoredDurations()
    {
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var current = new OrchestrationVersion { Id = Id.New(), Checksum = new Checksum("before"), CreatedBy = "original", MaxInstanceDurationSeconds = 10, IdleDurationSeconds = 5 };
        repository.GetById(current.Id, Arg.Any<CancellationToken>()).Returns(current);
        var command = new UpdateOrchestrationVersionCommand(current.Id.ToString(), "", "", "checksum", "", "actor")
        { MaxInstanceDurationSeconds = -1, IdleDurationSeconds = 0 };

        Assert.True(await new UpdateOrchestrationVersionCommandHandler(repository).Handle(command, default));

        Assert.Equal(10, current.MaxInstanceDurationSeconds);
        Assert.Equal(5, current.IdleDurationSeconds);
    }

    /// <summary>The real form returns its drawer and attempted value instead of a plain-text response.</summary>
    [Theory]
    [InlineData(-5, 1, "maxInstanceDurationSeconds", "-5")]
    [InlineData(0, 0, "idleDurationSeconds", "0")]
    [InlineData(0, -1, "idleDurationSeconds", "-1")]
    public async Task RoadmapFormKeepsInvalidFieldForCorrection(int maximum, int idle, string field, string attempted)
    {
        var fixture = new Fixture();
        var page = fixture.Roadmap();
        page.ModelState.SetModelValue(field, attempted, attempted);

        Assert.IsType<PageResult>(await page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, maximum, idle));

        Assert.True(page.ShowInstanceDurationValidation);
        Assert.Single(page.ModelState[field]!.Errors);
        Assert.Equal(attempted, page.ModelState[field]!.AttemptedValue);
        Assert.Equal(fixture.OrchestrationId, page.OrchestrationId);
        Assert.Equal(fixture.VersionId, page.VersionId);
        await fixture.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Unsubmitted drawers cannot add required-field noise to policy correction.</summary>
    [Theory]
    [InlineData("NewStage.Key")]
    [InlineData("NewStage.Name")]
    [InlineData("TriggerInput.EventTopic")]
    [InlineData("Key")]
    [InlineData("Name")]
    [InlineData("EventTopic")]
    public async Task RoadmapPolicyIgnoresUnsubmittedDrawerValidation(string unrelatedField)
    {
        var fixture = new Fixture();
        var page = fixture.Roadmap();
        page.ModelState.SetModelValue(unrelatedField, "Retained", "Retained");
        page.ModelState.AddModelError(unrelatedField, "Unsubmitted drawer field is required.");
        page.ModelState.AddModelError("HostPolicy", "Retain the actual policy failure.");

        Assert.IsType<PageResult>(await page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, -1, 1));

        Assert.Empty(page.ModelState[unrelatedField]!.Errors);
        Assert.Equal("Retained", page.ModelState[unrelatedField]!.AttemptedValue);
        Assert.Single(page.ModelState["maxInstanceDurationSeconds"]!.Errors);
        Assert.Single(page.ModelState["HostPolicy"]!.Errors);
    }

    /// <summary>An unrepresentable whole number retains its binding error and complete attempted text.</summary>
    [Fact]
    public async Task RoadmapFormKeepsUnrepresentableDuration()
    {
        var fixture = new Fixture();
        var page = fixture.Roadmap();
        page.ModelState.SetModelValue("maxInstanceDurationSeconds", "999999999999", "999999999999");
        page.ModelState.AddModelError("maxInstanceDurationSeconds", "Enter a valid whole number of seconds.");

        Assert.IsType<PageResult>(await page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, null, 1));

        Assert.True(page.ShowInstanceDurationValidation);
        Assert.Equal("999999999999", page.ModelState["maxInstanceDurationSeconds"]!.AttemptedValue);
        await fixture.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Binding failures cannot bypass the existing version-to-orchestration membership check.</summary>
    [Fact]
    public async Task RoadmapBindingErrorsPreserveMembershipBoundary()
    {
        var fixture = new Fixture();
        fixture.Versions.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(new OrchestrationVersionModel { Id = fixture.VersionId, OrchestrationDefinitionId = "other", Status = OrchestrationVersionStatus.Draft });
        var page = fixture.Roadmap();
        page.ModelState.AddModelError("maxInstanceDurationSeconds", "Enter a whole number.");

        Assert.IsType<NotFoundResult>(await page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, null, 1));

        Assert.False(page.ShowInstanceDurationValidation);
        await fixture.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Typed application errors remain available to the full form summary without swallowing unknown fields.</summary>
    [Fact]
    public async Task RoadmapFormMapsTypedValidationAndRetainsAttemptedValue()
    {
        var fixture = new Fixture();
        fixture.Versions.Update(Arg.Any<UpdateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ValidationException([new ValidationFailure("DurationPolicy", "Review the policy.")])));
        var page = fixture.Roadmap();
        page.ModelState.SetModelValue("idleDurationSeconds", "5", "5");

        Assert.IsType<PageResult>(await page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, 0, 5));

        Assert.Equal("Review the policy.", Assert.Single(page.ModelState["DurationPolicy"]!.Errors).ErrorMessage);
        Assert.Equal("5", page.ModelState["idleDurationSeconds"]!.AttemptedValue);
    }

    /// <summary>A technical refresh failure retains its exception identity rather than becoming input validation.</summary>
    [Fact]
    public async Task RoadmapValidationRefreshPropagatesTechnicalFailure()
    {
        var fixture = new Fixture();
        var failure = new InvalidOperationException("technical sentinel");
        fixture.Orchestrations.GetById(Arg.Any<GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OrchestrationDefinitionModel>(failure));
        var page = fixture.Roadmap();

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() =>
            page.OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, -5, 1)));
    }

    /// <summary>The catalog returns structured field errors while keeping the submitted request intact.</summary>
    [Theory]
    [InlineData(-5, 1, "MaxInstanceDurationSeconds")]
    [InlineData(0, 0, "IdleDurationSeconds")]
    [InlineData(0, -1, "IdleDurationSeconds")]
    public async Task CatalogReturnsDurationFieldErrors(int maximum, int idle, string field)
    {
        var fixture = new Fixture();
        var request = fixture.Request(maximum, idle);

        var result = Assert.IsType<BadRequestObjectResult>(await fixture.Catalog().OnPostSaveVersionPropertiesAsync(request));

        Assert.Single(Assert.IsType<ValidationProblemDetails>(result.Value).Errors[field]);
        Assert.Equal("Captured label", request.VersionLabel);
        Assert.Equal("Captured notes", request.Notes);
        await fixture.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>JSON integer binding errors remain field-addressable even when deserialization cannot produce a request.</summary>
    [Fact]
    public async Task CatalogReturnsBindingErrorsForUnrepresentableDuration()
    {
        var fixture = new Fixture();
        var page = fixture.Catalog();
        page.ModelState.AddModelError("$.maxInstanceDurationSeconds", "Enter a valid whole number of seconds.");

        var result = Assert.IsType<BadRequestObjectResult>(await page.OnPostSaveVersionPropertiesAsync(null!));

        Assert.Single(Assert.IsType<ValidationProblemDetails>(result.Value).Errors["$.maxInstanceDurationSeconds"]);
        await fixture.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
    }

    /// <summary>Typed application failures return all fields for the catalog summary and inline renderer.</summary>
    [Fact]
    public async Task CatalogReturnsTypedApplicationErrors()
    {
        var fixture = new Fixture();
        fixture.Versions.Update(Arg.Any<UpdateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ValidationException([new ValidationFailure("IdleDurationSeconds", "Review the idle window.")])));

        var result = Assert.IsType<BadRequestObjectResult>(await fixture.Catalog().OnPostSaveVersionPropertiesAsync(fixture.Request(0, 1)));

        Assert.Equal("Review the idle window.", Assert.Single(Assert.IsType<ValidationProblemDetails>(result.Value).Errors["IdleDurationSeconds"]));
    }

    /// <summary>Both editors preserve cancellation identity rather than reporting a field error.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditorsPreserveCancellation(bool catalog)
    {
        var fixture = new Fixture();
        var cancellation = new OperationCanceledException();
        fixture.Versions.Update(Arg.Any<UpdateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(cancellation));

        async Task Submit()
        {
            if (catalog) await fixture.Catalog().OnPostSaveVersionPropertiesAsync(fixture.Request(0, 1));
            else await fixture.Roadmap().OnPostInstanceDurationsAsync(fixture.OrchestrationId, fixture.VersionId, 0, 1);
        }

        Assert.Same(cancellation, await Assert.ThrowsAsync<OperationCanceledException>(Submit));
    }

    private sealed class Fixture
    {
        internal readonly string OrchestrationId = Id.New().ToString();
        internal readonly string VersionId = Id.New().ToString();
        internal readonly IOrchestrationApplicationService Orchestrations = Substitute.For<IOrchestrationApplicationService>();
        internal readonly IOrchestrationVersionApplicationService Versions = Substitute.For<IOrchestrationVersionApplicationService>();
        private readonly IOrchestrationVersionReviewApplicationService _reviews = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        private readonly IStageApplicationService _stages = Substitute.For<IStageApplicationService>();
        private readonly ITaskApplicationService _tasks = Substitute.For<ITaskApplicationService>();
        private readonly ITriggerBindingApplicationService _triggers = Substitute.For<ITriggerBindingApplicationService>();

        internal Fixture()
        {
            Orchestrations.GetById(Arg.Any<GetOrchestrationDefinitionByIdQuery>(), Arg.Any<CancellationToken>())
                .Returns(new OrchestrationDefinitionModel { Id = OrchestrationId, Key = "flow", Name = "Captured orchestration" });
            Versions.GetById(Arg.Any<GetOrchestrationVersionByIdQuery>(), Arg.Any<CancellationToken>())
                .Returns(new OrchestrationVersionModel { Id = VersionId, OrchestrationDefinitionId = OrchestrationId, Status = OrchestrationVersionStatus.Draft, Checksum = "checksum", Version = "" });
            Versions.Update(Arg.Any<UpdateOrchestrationVersionCommand>(), Arg.Any<CancellationToken>()).Returns(true);
            _stages.GetAll(Arg.Any<GetStageDefinitionsQuery>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<StageDefinitionModel>());
            _triggers.GetAll(Arg.Any<GetTriggerBindingsQuery>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TriggerBindingModel>());
        }

        internal RoadmapPage Roadmap() => new(Orchestrations, Versions, _reviews, _stages, _tasks, _triggers,
            Substitute.For<ISchemaContractCatalog>(), Options.Create(new OrchestratorDesignWebUIOptions()));

        internal CatalogPage Catalog() => new(Orchestrations, Versions, _reviews,
            Substitute.For<IOrchestrationVersionPackageService>(), _stages, _tasks, _triggers);

        internal CatalogPage.SaveVersionPropertiesRequest Request(int maximum, int idle) => new()
        {
            OrchestrationId = OrchestrationId, VersionId = VersionId, VersionLabel = "Captured label",
            Description = "Captured description", Notes = "Captured notes", MaxInstanceDurationSeconds = maximum, IdleDurationSeconds = idle
        };
    }
}
