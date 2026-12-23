using System.Security.Claims;
using Krackend.Sagas.Orchestrations.WebUI.Shell.Authentication;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Verifies trusted audit identity selection and validation.</summary>
public sealed class OrchestratorActorTests
{
    [Theory]
    [InlineData("oid")]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData("sub")]
    [InlineData(ClaimTypes.Name)]
    public void AuthenticatedIdentifiersBecomeTheActor(string claimType)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(claimType, "hydra-admin")], "host"));

        Assert.Equal("hydra-admin", principal.GetOrchestratorActor());
    }

    [Fact]
    public void StableIdentifierTakesPrecedenceOverDisplayName()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "Display name"), new Claim(ClaimTypes.NameIdentifier, "user-id")], "host"));

        Assert.Equal("user-id", principal.GetOrchestratorActor());
    }

    [Fact]
    public void UnauthenticatedIdentityCannotOverrideTheAuthenticatedActor()
    {
        var principal = new ClaimsPrincipal([
            new ClaimsIdentity([new Claim("oid", "untrusted")]),
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "trusted")], "host")
        ]);

        Assert.Equal("trusted", principal.GetOrchestratorActor());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("operator\nforged")]
    public void InvalidAuthenticatedActorCannotFallBackToTheSharedUiActor(string value)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, value)], "host"));

        Assert.Throws<InvalidOperationException>(() => principal.GetOrchestratorActor());
    }

    [Fact]
    public void OversizedAuthenticatedActorIsRejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", new string('a', 129))], "host"));

        Assert.Throws<InvalidOperationException>(() => principal.GetOrchestratorActor());
    }

    [Fact]
    public void AuthenticatedIdentityWithoutIdentifierIsRejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([], "host"));

        Assert.Throws<InvalidOperationException>(() => principal.GetOrchestratorActor());
    }

    [Fact]
    public void AnonymousHostUsesTheExplicitLegacyActorWithoutTrustingClaims()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "untrusted")]));

        Assert.Equal("web-ui", principal.GetOrchestratorActor());
    }
}
