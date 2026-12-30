using System.Security.Claims;
using Krackend.Sagas.Orchestrations.Abstractions.Authorization;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Security.Storage;
using Krackend.Sagas.Orchestrations.WolfAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using WolfAuth;
using Microsoft.AspNetCore.Builder;
using Krackend.Sagas.Orchestrations.ControlPlane.Application;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework;
using Microsoft.EntityFrameworkCore;

namespace Krackend.Sagas.Orchestrations.Tests.Security;

/// <summary>Verifies explicit host, WolfAuth and development authorization modes.</summary>
public sealed class KrackendAuthorizationAdapterTests
{
    private static readonly ClaimsPrincipal Principal = new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "subject-1")], "test"));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FullControlPlaneWiresOwnershipInEitherAuthorizationOrder(bool authorizationFirst, bool withWolfAuth)
    {
        var services = WebApplication.CreateBuilder().Services;
        services.AddOrchestratorControlPlaneStorageEntityFramework(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        if (!authorizationFirst) services.AddOrchestratorControlPlaneApplication();
        if (withWolfAuth)
        {
            services.AddSingleton(Substitute.For<IWolfAuthSubjectResolver>());
            services.AddSingleton(Substitute.For<IWolfAuthEvaluator>());
            services.UseWolfAuth();
        }
        else services.AddKrackendAuthorization();
        if (authorizationFirst) services.AddOrchestratorControlPlaneApplication();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true, ValidateScopes = true
        });
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<KrackendOrchestrationOwnershipService>());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ExplicitOwnershipWithAMissingRepositoryFailsProviderValidation(bool definitions, bool members)
    {
        var services = new ServiceCollection();
        services.AddKrackendControlPlaneOwnership();
        if (definitions) services.AddSingleton(Substitute.For<IOrchestrationDefinitionRepository>());
        if (members) services.AddSingleton(Substitute.For<ITeamMemberRepository>());
        Assert.Throws<AggregateException>(() => services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true, ValidateScopes = true
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RuntimeOnlyHostValidatesWithoutControlPlaneOwnershipRepositories(bool withWolfAuth)
    {
        var services = WebApplication.CreateBuilder().Services;
        if (withWolfAuth)
        {
            services.AddSingleton(Substitute.For<IWolfAuthSubjectResolver>());
            services.AddSingleton(Substitute.For<IWolfAuthEvaluator>());
            services.UseWolfAuth();
        }
        else
            services.AddKrackendAuthorization();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true, ValidateScopes = true
        });
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<KrackendAuthorizationService>());
        Assert.Null(scope.ServiceProvider.GetService<KrackendOrchestrationOwnershipService>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControlPlaneHostValidatesWithExplicitOwnershipWiring(bool withWolfAuth)
    {
        var services = WebApplication.CreateBuilder().Services;
        services.AddSingleton(Substitute.For<ITeamMemberRepository>());
        services.AddSingleton(Substitute.For<IOrchestrationDefinitionRepository>());
        if (withWolfAuth)
        {
            services.AddSingleton(Substitute.For<IWolfAuthSubjectResolver>());
            services.AddSingleton(Substitute.For<IWolfAuthEvaluator>());
            services.UseWolfAuth();
        }
        else
            services.AddSingleton(Substitute.For<IKrackendAuthorizationAdapter>());
        services.AddKrackendControlPlaneOwnership();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true, ValidateScopes = true
        });
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<KrackendOrchestrationOwnershipService>());
    }

    [Fact]
    public void ReviewerRoleAloneHasApprovePermission()
    {
        var catalog = new KrackendPermissionCatalog();
        var approve = catalog.ForAction("approve");
        var reviewer = Assert.Single(catalog.Roles, role => role.Key == "reviewer");
        var contributor = Assert.Single(catalog.Roles, role => role.Key == "contributor");
        var administrator = Assert.Single(catalog.Roles, role => role.Key == "administrator");

        Assert.Contains(approve, reviewer.PermissionKeys);
        Assert.DoesNotContain(approve, contributor.PermissionKeys);
        Assert.Contains(KrackendPermissionCatalog.OwnershipBypassKey, administrator.PermissionKeys);
        Assert.DoesNotContain(KrackendPermissionCatalog.OwnershipBypassKey, reviewer.PermissionKeys);
        Assert.Equal(11, catalog.Permissions.Count);
    }

    [Fact]
    public void WolfAuthRegistryReceivesReviewerButNotContributorApproval()
    {
        var registry = new WolfAuthPermissionRegistryBuilder().AddKrackendPermissions().Build();

        Assert.True(registry.TryGetRole(new WolfAuthRoleKey("krackend-reviewer"), out var reviewer));
        Assert.True(registry.TryGetRole(new WolfAuthRoleKey("krackend-contributor"), out var contributor));
        Assert.True(registry.TryGetRole(new WolfAuthRoleKey("krackend-administrator"), out var administrator));
        Assert.Contains(reviewer!.Permissions, grant => grant.PermissionKey == new WolfAuthPermissionKey("krackend.approve"));
        Assert.DoesNotContain(contributor!.Permissions, grant => grant.PermissionKey == new WolfAuthPermissionKey("krackend.approve"));
        Assert.Contains(administrator!.Permissions, grant => grant.PermissionKey == new WolfAuthPermissionKey(KrackendPermissionCatalog.OwnershipBypassKey));
    }

    [Fact]
    public async Task MissingAdapterAndAnonymousPrincipalFailClosed()
    {
        var request = new KrackendAuthorizationRequest(Principal, "krackend.review.approve");
        Assert.False(await new KrackendAuthorizationService().CanAsync(request));

        var adapter = Substitute.For<IKrackendAuthorizationAdapter>();
        var anonymous = request with { Principal = new ClaimsPrincipal() };
        Assert.False(await new KrackendAuthorizationService(adapter).CanAsync(anonymous));
        Assert.Empty(adapter.ReceivedCalls());
    }

    [Fact]
    public async Task HostAdapterDecisionIsUsedWhenRegistered()
    {
        var adapter = Substitute.For<IKrackendAuthorizationAdapter>();
        adapter.CanAsync(Arg.Any<KrackendAuthorizationRequest>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
        var services = new ServiceCollection();
        services.AddSingleton(adapter);
        services.AddKrackendAuthorization();
        using var provider = services.BuildServiceProvider();

        var allowed = await provider.GetRequiredService<KrackendAuthorizationService>().CanAsync(
            new KrackendAuthorizationRequest(Principal, "krackend.review.approve"));

        Assert.True(allowed);
    }

    [Fact]
    public async Task WolfAuthAdapterDelegatesPermissionAndRejectsUnresolvedOrResourceRequests()
    {
        var subject = new WolfAuthSubject
        {
            SubjectId = new WolfAuthSubjectId("subject-1"), Provider = new WolfAuthProviderKey("test"),
            ExternalUserId = new WolfAuthExternalUserId("external-1")
        };
        var subjects = Substitute.For<IWolfAuthSubjectResolver>();
        subjects.ResolveAsync(Principal, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(WolfAuthSubjectResolutionResult.Success(subject)));
        var evaluator = Substitute.For<IWolfAuthEvaluator>();
        evaluator.CanAsync(Arg.Any<WolfAuthEvaluationContext>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(WolfAuthEvaluationResult.Allow(WolfAuthEvaluationReason.AllowedByRole)));
        var adapter = new WolfAuthKrackendAuthorizationAdapter(subjects, evaluator);

        Assert.True(await adapter.CanAsync(new KrackendAuthorizationRequest(Principal, "krackend.review.approve")));
        await evaluator.Received(1).CanAsync(Arg.Is<WolfAuthEvaluationContext>(context =>
            context.PermissionKey == new WolfAuthPermissionKey("krackend.review.approve")), Arg.Any<CancellationToken>());
        Assert.False(await adapter.CanAsync(new KrackendAuthorizationRequest(
            Principal, "krackend.review.approve", "orchestration", "resource-1")));
        subjects.ResolveAsync(Principal, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(WolfAuthSubjectResolutionResult.Failure(
                WolfAuthSubjectResolutionFailureReason.MissingSubjectIdClaim)));
        Assert.False(await adapter.CanAsync(new KrackendAuthorizationRequest(Principal, "krackend.review.approve")));
    }

    [Fact]
    public async Task WolfAuthIdentityUsesResolvedExternalUserIdForOwnerTeams()
    {
        var subjects = Substitute.For<IWolfAuthSubjectResolver>();
        subjects.ResolveAsync(Principal, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(
            WolfAuthSubjectResolutionResult.Success(new WolfAuthSubject
            {
                SubjectId = new WolfAuthSubjectId("internal-1"), Provider = new WolfAuthProviderKey("test"),
                ExternalUserId = new WolfAuthExternalUserId("external-owner")
            })));
        var resolver = new WolfAuthKrackendSubjectIdentityResolver(subjects);

        Assert.Equal("external-owner", await resolver.ResolveExternalUserIdAsync(Principal));
        Assert.Null(await resolver.ResolveExternalUserIdAsync(new ClaimsPrincipal()));
        await subjects.Received(1).ResolveAsync(Principal, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WolfAuthActionGrantStillRequiresResolvedOwnerTeamMembership()
    {
        var orchestrationId = Id.New();
        var teamId = Id.New();
        var subject = new WolfAuthSubject
        {
            SubjectId = new WolfAuthSubjectId("internal-1"), Provider = new WolfAuthProviderKey("test"),
            ExternalUserId = new WolfAuthExternalUserId("external-owner")
        };
        var subjects = Substitute.For<IWolfAuthSubjectResolver>();
        subjects.ResolveAsync(Principal, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(WolfAuthSubjectResolutionResult.Success(subject)));
        var evaluator = Substitute.For<IWolfAuthEvaluator>();
        evaluator.CanAsync(Arg.Any<WolfAuthEvaluationContext>(), Arg.Any<CancellationToken>())
            .Returns(call => ValueTask.FromResult(
                call.Arg<WolfAuthEvaluationContext>().PermissionKey == new WolfAuthPermissionKey("krackend.view")
                    ? WolfAuthEvaluationResult.Allow(WolfAuthEvaluationReason.AllowedByRole)
                    : WolfAuthEvaluationResult.Deny(WolfAuthEvaluationReason.DeniedMissingPermission)));
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(orchestrationId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationDefinition { Id = orchestrationId, Key = "orders", Name = "Orders",
                CreatedBy = "creator", OwnerTeamId = teamId });
        var members = Substitute.For<ITeamMemberRepository>();
        members.Exists(teamId, "external-owner", Arg.Any<CancellationToken>()).Returns(true);
        var ownership = new KrackendOrchestrationOwnershipService(
            new KrackendAuthorizationService(new WolfAuthKrackendAuthorizationAdapter(subjects, evaluator)),
            new WolfAuthKrackendSubjectIdentityResolver(subjects), members, definitions);

        Assert.True(await ownership.CanAsync(Principal, "view", orchestrationId.ToString()));
        members.Exists(teamId, "external-owner", Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await ownership.CanAsync(Principal, "view", orchestrationId.ToString()));
        await members.Received(2).Exists(teamId, "external-owner", Arg.Any<CancellationToken>());
        await members.DidNotReceive().Exists(teamId, "internal-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PermissiveModeRequiresExplicitDevelopmentHost()
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Production");
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection()
            .UseDevelopmentPermissiveKrackendAuthorization(environment));

        environment.EnvironmentName.Returns("Development");
        var services = new ServiceCollection();
        services.UseDevelopmentPermissiveKrackendAuthorization(environment);
        using var provider = services.BuildServiceProvider();
        Assert.True(await provider.GetRequiredService<KrackendAuthorizationService>().CanAsync(
            new KrackendAuthorizationRequest(Principal, "krackend.review.approve")));
    }
}
