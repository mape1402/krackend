using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NSubstitute;
using DomainPage = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Domains.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks that a duplicate domain key remains a recoverable field error in the library form.</summary>
public sealed class DomainDuplicateValidationTests
{
    /// <summary>The actual duplicate handler must return the form with submitted values and no repository write.</summary>
    [Fact]
    public async Task DuplicateDomainKeyReturnsPageWithFieldErrorAndPreservesInput()
    {
        var repository = Substitute.For<IDomainRepository>();
        repository.GetByKey("Hydra", Arg.Any<CancellationToken>()).Returns(new Domain
        {
            Id = Id.New(), Key = "Hydra", DisplayName = "Existing domain", IsActive = true
        });
        var handler = new UpsertDomainCommandHandler(repository);
        var service = Substitute.For<IDomainApplicationService>();
        service.Upsert(Arg.Any<UpsertDomainCommand>(), Arg.Any<CancellationToken>())
            .Returns(call => handler.Handle(call.Arg<UpsertDomainCommand>(), call.Arg<CancellationToken>()));
        var input = new DomainPage.DomainInput
        {
            Key = "Hydra", DisplayName = "Submitted name", Description = "Retain this description"
        };
        var page = new DomainPage(service) { Input = input };

        Assert.IsType<PageResult>(await page.OnPostUpsertAsync());

        Assert.NotEmpty(page.ModelState["Input.Key"]!.Errors);
        Assert.Same(input, page.Input);
        Assert.Equal("Submitted name", page.Input.DisplayName);
        Assert.Equal("Retain this description", page.Input.Description);
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    /// <summary>Unexpected service failures remain visible to normal error handling.</summary>
    [Fact]
    public async Task UnexpectedFailureIsNotConvertedToAFieldError()
    {
        var service = Substitute.For<IDomainApplicationService>();
        var error = new InvalidOperationException("Storage failure");
        service.Upsert(Arg.Any<UpsertDomainCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(error));
        var page = new DomainPage(service)
        {
            Input = new DomainPage.DomainInput { Key = "Hydra", DisplayName = "Hydra" }
        };

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => page.OnPostUpsertAsync()));
        Assert.True(page.ModelState.IsValid);
    }
}
