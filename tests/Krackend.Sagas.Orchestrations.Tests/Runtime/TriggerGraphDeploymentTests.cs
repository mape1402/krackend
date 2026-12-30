namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Extensions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Runtime.Distribution;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching.Messaging;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Validation;
using NSubstitute;

public sealed partial class TriggerPortRuntimeTests
{
    [Theory]
    [InlineData("supported", null)]
    [InlineData("missing-marker", "TriggerGraphCapabilityMissing")]
    [InlineData("missing-validator", "TriggerGraphValidatorMissing")]
    [InlineData("unsupported-version", "TriggerGraphCapabilityUnsupported")]
    [InlineData("conflicting-version", "TriggerGraphCapabilityUnsupported")]
    [InlineData("invalid-plan", "TriggerGraphInvalid")]
    [InlineData("callable-entry", null)]
    public async Task DeploymentRequiresTheExactGraphContractAndRuntimeSupport(string scenario, string? expectedError)
    {
        var artifact = Build(true) with { RequiredCapabilities = [TriggerGraphRequirements.Capability] };
        var future = new RequiredCapabilityArtifact(TriggerGraphRequirements.ExtensionKey,
            TriggerGraphRequirements.CapabilityKey, new SemanticVersion(2, 0, 0), "Orchestration");
        if (scenario == "missing-marker") artifact = artifact with { RequiredCapabilities = [] };
        if (scenario == "unsupported-version") artifact = artifact with { RequiredCapabilities = [future] };
        if (scenario == "conflicting-version") artifact = artifact with { RequiredCapabilities = [TriggerGraphRequirements.Capability, future] };
        if (scenario == "invalid-plan") artifact = artifact with { TriggerEventPlans = [] };
        if (scenario == "callable-entry")
        {
            var trigger = artifact.TriggerBindings.Single();
            var graph = artifact.TriggerPathGraph with
            {
                Entries = [],
                CallableEntries = [new(trigger.Id, artifact.TriggerPathGraph.Entries.Single().Entry,
                    Schema, Schema, [Id.New()])]
            };
            artifact = artifact with { TriggerBindings = [], TriggerPathGraph = graph };
        }
        var validator = new MessagingRuntimeArtifactCompatibilityValidator(
            new TaskRuntimeAdapterRegistry([new MessagingTaskRuntimeAdapter()]),
            new DefaultOrchestrationArtifactMigrator(), null!, scenario == "missing-validator"
                ? null! : Substitute.For<IOrchestrationSchemaSnapshotValidator>());
        var result = await validator.ValidateAsync(JsonSerializer.SerializeToNode(artifact,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!);
        Assert.Equal(expectedError is null, result.Succeeded);
        Assert.Equal(expectedError ?? "", result.ErrorCode);
    }
}
