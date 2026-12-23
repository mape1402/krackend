using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NSubstitute;
using TeamPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Security.Areas.OrchestratorSecurity.Pages.Teams.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks team key field validation while preserving the separate membership form and technical failures.</summary>
public sealed class TeamFieldValidationTests
{
    /// <summary>A create or edit collision identifies the key before a repository write.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateHandlerReturnsTypedKeyFailureBeforeWrite(bool editing)
    {
        var repository = Substitute.For<ITeamRepository>();
        repository.GetByKey("platform", Arg.Any<CancellationToken>())
            .Returns(new Team { Id = Id.New(), Key = "platform", DisplayName = "Existing" });
        var handler = new UpsertTeamCommandHandler(repository);
        var command = new UpsertTeamCommand(editing ? Id.New().ToString() : "", " platform ", "Captured", "Retained", "web-ui");

        var error = await Assert.ThrowsAsync<ValidationException>(() => handler.Handle(command, CancellationToken.None));

        var field = Assert.Single(error.Errors);
        Assert.Equal("Key", field.PropertyName);
        Assert.Equal("DuplicateKey", field.ErrorCode);
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    /// <summary>The real handler collision returns the submitted create or edit form with attempted capture intact.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicatePagePreservesCaptureAndAllowsCorrectedRetry(bool editing)
    {
        var repository = Substitute.For<ITeamRepository>();
        repository.GetByKey("platform", Arg.Any<CancellationToken>())
            .Returns(new Team { Id = Id.New(), Key = "platform", DisplayName = "Existing" });
        var handler = new UpsertTeamCommandHandler(repository);
        var service = Substitute.For<ITeamApplicationService>();
        service.Upsert(Arg.Any<UpsertTeamCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => handler.Handle(call.Arg<UpsertTeamCommand>(), call.Arg<CancellationToken>()));
        var id = editing ? Id.New().ToString() : "";
        var input = new TeamPage.TeamInput { TeamId = id, Key = "platform", DisplayName = "Captured", Description = "Retained" };
        var page = new TeamPage(service) { Input = input };
        page.ModelState.SetModelValue("Input.Key", "platform", "platform");
        page.ModelState.MarkFieldValid("Input.Key");
        page.ModelState.AddModelError("MemberInput.ExternalUserId", "Separate member validation.");

        Assert.IsType<PageResult>(await page.OnPostUpsertAsync());

        Assert.Contains("already exists", Assert.Single(page.ModelState["Input.Key"]!.Errors).ErrorMessage);
        Assert.Equal("platform", page.ModelState["Input.Key"]!.AttemptedValue);
        Assert.Same(input, page.Input);
        Assert.Equal(id, page.Input.TeamId);
        Assert.Equal("Captured", page.Input.DisplayName);
        Assert.Equal("Retained", page.Input.Description);
        Assert.False(page.ModelState.ContainsKey("MemberInput.ExternalUserId"));
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);

        var retry = new TeamPage(service)
        {
            Input = new() { TeamId = id, Key = "platform-new", DisplayName = input.DisplayName, Description = input.Description }
        };
        Assert.IsType<RedirectToPageResult>(await retry.OnPostUpsertAsync());
        await repository.Received(1).Upsert(Arg.Is<Team>(value => value.Key == "platform-new"), Arg.Any<CancellationToken>());
    }

    /// <summary>Unmapped typed failures remain visible to the complete team form summary.</summary>
    [Fact]
    public async Task UnmappedFailureIsRetainedForSummary()
    {
        var service = Substitute.For<ITeamApplicationService>();
        service.Upsert(Arg.Any<UpsertTeamCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new ValidationException([new ValidationFailure("TeamPolicy", "Review team policy.")])));
        var page = CreatePage(service);

        Assert.IsType<PageResult>(await page.OnPostUpsertAsync());

        Assert.Equal("Review team policy.", Assert.Single(page.ModelState["Input.TeamPolicy"]!.Errors).ErrorMessage);
    }

    /// <summary>A similar generic failure is not interpreted as user input validation.</summary>
    [Fact]
    public async Task GenericFailurePropagatesWithoutFieldErrors()
    {
        var service = Substitute.For<ITeamApplicationService>();
        var error = new InvalidOperationException("Team key 'platform' already exists.");
        service.Upsert(Arg.Any<UpsertTeamCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(error));
        var page = CreatePage(service);

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => page.OnPostUpsertAsync()));
        Assert.True(page.ModelState.IsValid);
    }

    /// <summary>Cancellation retains its identity and token through the form handler.</summary>
    [Fact]
    public async Task CancellationPropagatesWithoutFieldErrors()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = new OperationCanceledException(cancellation.Token);
        var service = Substitute.For<ITeamApplicationService>();
        service.Upsert(Arg.Any<UpsertTeamCommand>(), cancellation.Token)
            .Returns(Task.FromException<string>(error));
        var page = CreatePage(service);

        Assert.Same(error, await Assert.ThrowsAsync<OperationCanceledException>(() => page.OnPostUpsertAsync(cancellation.Token)));
        Assert.True(page.ModelState.IsValid);
    }

    /// <summary>Invalid membership retains its own errors and never invokes team upsert.</summary>
    [Fact]
    public async Task InvalidMemberKeepsItsSeparateValidationState()
    {
        var service = Substitute.For<ITeamApplicationService>();
        service.SearchMembers(Arg.Any<SearchTeamMembersQuery>(), Arg.Any<CancellationToken>())
            .Returns(new ApplicationPagedResult<TeamMemberModel>(1, 0, 0, 25, Array.Empty<TeamMemberModel>()));
        var page = CreatePage(service);
        page.MemberInput.TeamId = "member-team";
        page.MemberInput.ExternalUserId = "captured-user";
        page.ModelState.AddModelError("Input.Key", "Unrelated team error.");
        page.ModelState.AddModelError("MemberInput.ExternalUserId", "Member is invalid.");

        Assert.IsType<PageResult>(await page.OnPostAddMemberAsync());

        Assert.False(page.ModelState.ContainsKey("Input.Key"));
        Assert.Equal("Member is invalid.", Assert.Single(page.ModelState["MemberInput.ExternalUserId"]!.Errors).ErrorMessage);
        Assert.Equal("captured-user", page.MemberInput.ExternalUserId);
        Assert.Equal("member-team", page.TeamId);
        await service.DidNotReceiveWithAnyArgs().Upsert(default!, default);
        await service.DidNotReceiveWithAnyArgs().AddMember(default!, default);
    }

    /// <summary>Annotation failures preserve submitted values without invoking the application.</summary>
    [Fact]
    public async Task InvalidTeamFormRetainsInputWithoutWriting()
    {
        var service = Substitute.For<ITeamApplicationService>();
        var page = CreatePage(service);
        page.ModelState.AddModelError("Input.Key", "Invalid key format.");

        Assert.IsType<PageResult>(await page.OnPostUpsertAsync());

        Assert.Equal("Captured", page.Input.DisplayName);
        Assert.Equal("Retained", page.Input.Description);
        await service.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    private static TeamPage CreatePage(ITeamApplicationService service) => new(service)
    {
        Input = new() { Key = "platform", DisplayName = "Captured", Description = "Retained" }
    };
}
