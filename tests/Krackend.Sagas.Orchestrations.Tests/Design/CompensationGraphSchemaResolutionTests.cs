using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies schema-provider traversal of enabled independent compensation graphs.</summary>
public sealed class CompensationGraphSchemaResolutionTests
{
    /// <summary>Resolves both sides through the configured provider and embeds the real returned snapshots.</summary>
    [Fact]
    public async Task IndependentRequestAndResponseAreResolvedBeforeArtifactSerialization()
    {
        var messaging = Messaging();
        messaging.ResponseSchemaBinding = Binding("Orders.Undo.Response");
        var version = Version(messaging);
        var (catalog, provider) = Provider();
        using var cancellation = new CancellationTokenSource();

        await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(version, cancellation.Token);

        Assert.NotNull(messaging.RequestSchemaBinding.Snapshot);
        Assert.NotNull(messaging.ResponseSchemaBinding.Snapshot);
        Assert.Equal("Orders.Undo.Request", messaging.RequestSchemaBinding.Snapshot.ContractKey);
        Assert.Equal(SchemaContractKind.CommandRequest, messaging.RequestSchemaBinding.Snapshot.ContractKind);
        Assert.Equal("Orders.Undo.Response", messaging.ResponseSchemaBinding.Snapshot.ContractKey);
        Assert.Equal(SchemaContractKind.CommandResponse, messaging.ResponseSchemaBinding.Snapshot.ContractKind);
        Assert.Equal(2, provider.ReceivedCalls().Count());
        await provider.Received(2).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), cancellation.Token);
    }

    /// <summary>Reports provider-confirmed rejection at the exact compensation graph field.</summary>
    [Theory]
    [InlineData(false, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(true, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(false, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    [InlineData(true, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    public async Task InvalidIndependentReferenceBlocksTheSnapshot(bool response, SchemaContractResolutionStatus status, string code)
    {
        var messaging = Messaging();
        if (response) { messaging.ResponseSchemaBinding = messaging.RequestSchemaBinding; messaging.RequestSchemaBinding = null; }
        var (catalog, _) = Provider(status);
        var error = await Assert.ThrowsAsync<ValidationException>(() => new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(Version(messaging)));
        Assert.Contains(error.Errors, failure => failure.PropertyName == Field(response) && failure.ErrorCode == code);
    }

    /// <summary>Rejects malformed stored references before any provider access, even with cached snapshots.</summary>
    [Theory]
    [InlineData("", false, "BindingRequired")]
    [InlineData("Orders\nUndo", false, "BindingControlCharacter")]
    [InlineData("Orders\nUndo", true, "BindingControlCharacter")]
    public async Task MalformedGraphReferenceCannotBypassTheGuard(string key, bool cached, string code)
    {
        var messaging = Messaging(); messaging.RequestSchemaBinding.ContractKey = key;
        if (cached) messaging.RequestSchemaBinding.Snapshot = new() { ContentHash = "existing", ContractKind = SchemaContractKind.CommandRequest };
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var error = await Assert.ThrowsAsync<ValidationException>(() => new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(Version(messaging)));
        Assert.Contains(error.Errors, failure => failure.PropertyName == Field(false) && failure.ErrorCode == code);
        Assert.Empty(catalog.ReceivedCalls());
    }

    /// <summary>Retains strict schema failure behavior for independent tasks.</summary>
    [Fact]
    public async Task StrictIndependentReferenceRetainsRegistryException()
    {
        var messaging = Messaging(); messaging.RequestSchemaBinding.StrictMode = true;
        var (catalog, _) = Provider(SchemaContractResolutionStatus.NotFound);
        var error = await Assert.ThrowsAsync<SchemaRegistryException>(() => new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(Version(messaging)));
        Assert.Contains(Field(false), error.Message);
    }

    /// <summary>Uses the same command-side expansion rules in the independent compensation graph.</summary>
    [Fact]
    public async Task IndependentCommandBindingExpandsBothSides()
    {
        var messaging = new MessagingTaskConfiguration { Topic = "Orders.Undo", SchemaBinding = Binding("Orders.Undo"), HasResponseValidation = true };
        messaging.SchemaBinding.ContractKind = SchemaContractKind.Command;
        var (catalog, provider) = Provider();
        await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(Version(messaging));
        Assert.NotNull(messaging.RequestSchemaBinding);
        Assert.NotNull(messaging.ResponseSchemaBinding);
        Assert.NotNull(messaging.RequestSchemaBinding.Snapshot);
        Assert.NotNull(messaging.ResponseSchemaBinding.Snapshot);
        Assert.Equal(SchemaContractKind.CommandRequest, messaging.RequestSchemaBinding.Snapshot.ContractKind);
        Assert.Equal(SchemaContractKind.CommandResponse, messaging.ResponseSchemaBinding.Snapshot.ContractKind);
        Assert.Equal(2, provider.ReceivedCalls().Count());
    }

    /// <summary>Preserves the optional generated command-reply policy.</summary>
    [Fact]
    public async Task IndependentCommandMayOmitAnOptionalReply()
    {
        var messaging = new MessagingTaskConfiguration { Topic = "Orders.Undo", SchemaBinding = Binding("Orders.Undo"), HasResponseValidation = false };
        messaging.SchemaBinding.ContractKind = SchemaContractKind.Command;
        var (catalog, provider) = Provider();
        provider.ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(request => request.Reference.Kind == SchemaContractKind.CommandResponse), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "No optional reply"));
        await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(Version(messaging));
        Assert.NotNull(messaging.RequestSchemaBinding?.Snapshot);
        Assert.NotNull(messaging.ResponseSchemaBinding);
        Assert.Null(messaging.ResponseSchemaBinding.Snapshot);
    }

    /// <summary>Never queries disabled compensation tasks or tasks under disabled stages.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DisabledCompensationElementsAreNotResolved(bool disableStage)
    {
        var version = Version(Messaging()); var stage = version.CompensationPlan.StageDefinitions[0];
        if (disableStage) stage.IsEnabled = false; else stage.TaskDefinitions[0].IsEnabled = false;
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(version);
        Assert.Empty(catalog.ReceivedCalls());
    }

    /// <summary>Does not let inactive forward-stage bindings block an active artifact.</summary>
    [Fact]
    public async Task DisabledForwardStageDoesNotQueryItsEnabledTasks()
    {
        var version = Version(Messaging()); version.CompensationPlan = null;
        version.StageDefinitions.Add(new StageDefinition { Key = "Disabled", Name = "Disabled", IsEnabled = false,
            TaskDefinitions = [new TaskDefinition { Key = "Inactive", Name = "Inactive", IsEnabled = true, Configuration = Messaging() }] });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        await new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(version);
        Assert.Empty(catalog.ReceivedCalls());
    }

    /// <summary>Preserves graph indexes in diagnostics when earlier stages and tasks are disabled.</summary>
    [Fact]
    public async Task DiagnosticsReferToTheStoredGraphIndexes()
    {
        var version = Version(Messaging());
        version.CompensationPlan.StageDefinitions[0].TaskDefinitions.Insert(0, new CompensationTaskDefinition { Key = "Disabled", Name = "Disabled", IsEnabled = false });
        version.CompensationPlan.StageDefinitions.Insert(0, new CompensationStageDefinition { Key = "Disabled", Name = "Disabled", IsEnabled = false });
        var (catalog, _) = Provider(SchemaContractResolutionStatus.NotFound);
        var error = await Assert.ThrowsAsync<ValidationException>(() => new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveAsync(version));
        Assert.Contains(error.Errors, failure => failure.PropertyName == "CompensationPlan.StageDefinitions[1].TaskDefinitions[1].Configuration.RequestSchemaBinding.ContractKey");
    }

    private static string Field(bool response) => "CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration." + (response ? "ResponseSchemaBinding" : "RequestSchemaBinding") + ".ContractKey";
    private static MessagingTaskConfiguration Messaging() => new() { Topic = "Orders.Undo", RequestSchemaBinding = Binding("Orders.Undo.Request") };
    private static SchemaBinding Binding(string key) => new() { ElementType = ElementType.Task, ContractId = Id.New(), ContractKey = key, ContractVersion = new SemanticVersion(1, 0, 0), RegistryProviderKey = "knowl" };
    private static OrchestrationVersion Version(MessagingTaskConfiguration configuration) => new()
    {
        Checksum = new Checksum("compensation-graph-fixture"), CreatedBy = "test",
        CompensationPlan = new CompensationPlanDefinition { StageDefinitions = [new CompensationStageDefinition { Key = "Undo", Name = "Undo",
            TaskDefinitions = [new CompensationTaskDefinition { Key = "UndoTask", Name = "UndoTask", Kind = TaskKind.Messaging, Configuration = configuration }] }] }
    };
    private static (ISchemaContractResolverCatalog, ISchemaContractResolver) Provider(SchemaContractResolutionStatus? failure = null)
    {
        var catalog = Substitute.For<ISchemaContractResolverCatalog>(); var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call => failure.HasValue
            ? SchemaContractResolutionResult.Failed(failure.Value, "Provider graph fixture")
            : SchemaContractResolutionResult.Resolved(new Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
            { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "provider-graph-evidence" }));
        return (catalog, provider);
    }
}
