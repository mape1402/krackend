using Krackend.Sagas.Orchestrations.ControlPlane.Auditing;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies explicit validated status actor and time values.</summary>
public sealed class StatusChangeAuditTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("actor\nforged")]
    [InlineData("oversized")]
    public void InvalidActorIsRejected(string? actor)
    {
        if (actor == "oversized") actor = new string('a', 129);
        Assert.Throws<ArgumentException>(() => new StatusChangeAudit(actor!, DateTime.UtcNow));
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void NonUtcTimestampIsRejected(DateTimeKind kind)
        => Assert.Throws<ArgumentException>(() => new StatusChangeAudit("operator", new DateTime(2026, 12, 22, 11, 0, 0, kind)));

    [Fact]
    public void ValidValuePreservesTheExplicitActorAndUtcTime()
    {
        var time = new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);
        var actor = new string('a', 128);
        var value = new StatusChangeAudit(actor, time);
        Assert.Equal(actor, value.Actor);
        Assert.Equal(time, value.OccurredOnUtc);
    }
}
