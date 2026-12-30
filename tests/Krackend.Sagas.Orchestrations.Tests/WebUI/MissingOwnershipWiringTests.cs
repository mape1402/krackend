using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Security;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Catalog = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.IndexModel;
using Details = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Orchestrations.DetailsModel;
using Reviews = Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.Areas.OrchestratorDesign.Pages.Reviews.IndexModel;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Rejects protected catalogs and mutations before incomplete ownership can become an unrestricted scope.</summary>
public sealed class MissingOwnershipWiringTests
{
    [Fact]
    public async Task ProtectedReviewCatalogCannotReadUnrestrictedTotalsWithoutOwnership()
    {
        var reviews = Substitute.For<IOrchestrationVersionReviewApplicationService>();
        var page = new Reviews(reviews, Substitute.For<IOrchestrationVersionApplicationService>(),
            Substitute.For<IOrchestrationApplicationService>(), authorization: Authorization());

        Assert.Equal(503, Assert.IsType<StatusCodeResult>(await page.OnGetListAsync()).StatusCode);
        Assert.Empty(reviews.ReceivedCalls());
    }

    [Fact]
    public async Task ProtectedOrchestrationCatalogCannotReadUnrestrictedTotalsWithoutOwnership()
    {
        var orchestrations = Substitute.For<IOrchestrationApplicationService>();
        var page = new Catalog(orchestrations, Substitute.For<IDomainApplicationService>(),
            Substitute.For<ITeamApplicationService>(), Authorization());

        Assert.Equal(403, Assert.IsType<StatusCodeResult>(await page.OnGetListAsync()).StatusCode);
        Assert.Empty(orchestrations.ReceivedCalls());
    }

    [Fact]
    public async Task ProtectedJsonMutationCannotReadOrUpdateAVersionWithoutOwnership()
    {
        var versions = Substitute.For<IOrchestrationVersionApplicationService>();
        var page = new Details(Substitute.For<IOrchestrationApplicationService>(), versions,
            Substitute.For<IOrchestrationVersionReviewApplicationService>(),
            Substitute.For<IOrchestrationVersionPackageService>(), Substitute.For<IStageApplicationService>(),
            Substitute.For<ITaskApplicationService>(), Substitute.For<ITriggerBindingApplicationService>(), Authorization());

        var result = await page.OnPostSaveVersionPropertiesAsync(new Details.SaveVersionPropertiesRequest
        {
            OrchestrationId = Ulid.NewUlid().ToString(), VersionId = Ulid.NewUlid().ToString()
        });

        Assert.Equal(403, Assert.IsType<StatusCodeResult>(result).StatusCode);
        Assert.Empty(versions.ReceivedCalls());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task NestedPageRejectsEitherMissingRepositoryBeforeTheHandlerRuns(bool definitions, bool members)
    {
        var services = new ServiceCollection();
        services.AddKrackendControlPlaneOwnership();
        if (definitions) services.AddSingleton(Substitute.For<IOrchestrationDefinitionRepository>());
        if (members) services.AddSingleton(Substitute.For<ITeamMemberRepository>());
        await using var provider = services.BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = provider,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "subject")], "test"))
        };
        http.Request.Method = "GET";
        var page = new PageContext(new ActionContext(http, new RouteData(),
            new CompiledPageActionDescriptor { ViewEnginePath = "/OrchestrationVersions/Details" }));
        var filters = new List<IFilterMetadata>();
        var context = new PageHandlerExecutingContext(page, filters, null, new Dictionary<string, object>(), new object());
        var invoked = false;

        await new DesignActionAuthorizationFilter(Authorization()).OnPageHandlerExecutionAsync(context, () =>
        {
            invoked = true;
            return Task.FromResult(new PageHandlerExecutedContext(page, filters, null, new object()));
        });

        Assert.False(invoked);
        Assert.Equal(503, Assert.IsType<StatusCodeResult>(context.Result).StatusCode);
    }

    private KrackendAuthorizationService Authorization() => new(new AllowAdapter());

    private sealed class AllowAdapter : IKrackendAuthorizationAdapter
    {
        public ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(true);
    }
}
