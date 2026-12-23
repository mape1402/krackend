using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;

namespace Krackend.Sagas.Orchestrations.Tests.Distribution;

/// <summary>Verifies recorded provenance and honest legacy-data fallback.</summary>
public sealed class ArtifactAuditMetadataTests
{
    [Fact]
    public void RecordedActorIsReadWithoutChangingMetadata()
    {
        var artifact = new ArtifactModel { Metadata = """{"actor":"hydra-admin","sourceEvent":"deployed"}""" };

        Assert.Equal("hydra-admin", artifact.GetRecordedActor());
        Assert.Equal("""{"actor":"hydra-admin","sourceEvent":"deployed"}""", artifact.Metadata);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not-json")]
    [InlineData("{\"actor\":null}")]
    [InlineData("{\"actor\":42}")]
    [InlineData("{\"actor\":\" \"}")]
    [InlineData("{\"actor\":\"bad\\nactor\"}")]
    public void MissingOrUnusableActorIsNeverInferred(string? metadata)
    {
        var artifact = new ArtifactModel { Metadata = metadata! };

        Assert.Empty(artifact.GetRecordedActor());
    }
}
