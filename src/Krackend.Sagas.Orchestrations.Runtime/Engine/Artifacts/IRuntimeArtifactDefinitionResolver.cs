using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;

// A definition-only lookup does not promise a current RuntimeArtifact record.
// Keeping it separate allows the complete lookup to return fresh metadata.
internal interface IRuntimeArtifactDefinitionResolver
{
    Task<OrchestrationArtifact> ResolveDefinitionAsync(string artifactId, CancellationToken cancellationToken = default);
}

internal static class RuntimeArtifactDefinitionResolverExtensions
{
    internal static async Task<OrchestrationArtifact> ResolveDefinitionOrFullAsync(
        this IRuntimeArtifactResolver resolver, string artifactId, CancellationToken cancellationToken = default)
        => resolver is IRuntimeArtifactDefinitionResolver definitions
            ? await definitions.ResolveDefinitionAsync(artifactId, cancellationToken)
            : (await resolver.ResolveAsync(artifactId, cancellationToken)).Artifact;
}
