using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class SchemaBindingResolutionDiagnosticTests
{
    public static IEnumerable<object[]> OptionalOutcomes()
    {
        for (var location = 0; location < 5; location++)
            for (var outcome = 0; outcome < 6; outcome++)
                yield return [location, outcome];
    }

    [Theory]
    [MemberData(nameof(OptionalOutcomes))]
    public async Task OptionalLookupReturnsSafeWarningAtStoredField(int location, int outcome)
    {
        var (version, binding, path) = Version(location);
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(outcome));
        using var cancellation = new CancellationTokenSource();

        var diagnostic = Assert.Single(await resolver.ResolveWithDiagnosticsAsync(version, cancellation.Token));

        Assert.Equal(path, diagnostic.FieldPath);
        Assert.Equal(outcome == 2 ? "BindingUnverified" : "BindingLookupUnavailable", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.DoesNotContain("provider-internal-message", diagnostic.Message);
        Assert.Null(binding.Snapshot);
        await provider.Received(1).ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(r => !r.RequireRemoteResolution), cancellation.Token);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task DisabledParentDoesNotResolveOrWarn(int location)
    {
        var (version, _, _) = Version(location);
        if (location is 0 or 3) version.TriggerBindings[0].IsEnabled = false;
        else if (location == 4) version.CompensationPlan.StageDefinitions[0].IsEnabled = false;
        else version.StageDefinitions[0].IsEnabled = false;
        var (resolver, provider) = Resolver();

        Assert.Empty(await resolver.ResolveWithDiagnosticsAsync(version));
        await provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Theory]
    [InlineData(false, 0)] [InlineData(true, 0)]
    [InlineData(false, 2)] [InlineData(true, 2)]
    [InlineData(false, 3)] [InlineData(true, 3)]
    public async Task RequiredUnresolvedLookupStillThrows(bool validationEnabled, int outcome)
    {
        var (version, binding, _) = Version(0);
        binding.StrictMode = !validationEnabled;
        binding.IsValidationEnabled = validationEnabled;
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(outcome));
        await Assert.ThrowsAsync<SchemaRegistryException>(() => resolver.ResolveWithDiagnosticsAsync(version));
        Assert.Null(binding.Snapshot);
    }

    [Theory]
    [InlineData(SchemaContractResolutionStatus.NotFound)]
    [InlineData(SchemaContractResolutionStatus.Invalid)]
    public async Task ConfirmedRejectionStillThrowsForOptionalOrdinaryReference(SchemaContractResolutionStatus status)
    {
        var (version, _, _) = Version(0);
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Failed(status, "provider-internal-message"));
        var exception = await Assert.ThrowsAsync<ValidationException>(() => resolver.ResolveWithDiagnosticsAsync(version));
        Assert.Equal(status == SchemaContractResolutionStatus.NotFound ? "BindingNotFound" : "BindingInvalid", Assert.Single(exception.Errors).ErrorCode);
    }

    [Fact]
    public async Task MissingOptionalProviderWarnsWithoutLookup()
    {
        var (version, binding, path) = Version(0);
        binding.RegistryProviderKey = "";
        var (resolver, provider) = Resolver();
        var warning = Assert.Single(await resolver.ResolveWithDiagnosticsAsync(version));
        Assert.Equal(path, warning.FieldPath);
        Assert.Equal("BindingUnverified", warning.Code);
        await provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public async Task OptionalCommandResponseMissingWarnsWithoutChangingPolicy()
    {
        var (version, binding, _) = Version(1);
        binding.ContractKind = SchemaContractKind.Command;
        binding.StrictMode = true;
        var messaging = (MessagingTaskConfiguration)version.StageDefinitions[0].TaskDefinitions[0].Configuration;
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            call.Arg<SchemaContractResolutionRequest>().Reference.Kind == SchemaContractKind.CommandResponse
                ? SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "provider-internal-message")
                : Resolved(call.Arg<SchemaContractResolutionRequest>()));

        var warning = Assert.Single(await resolver.ResolveWithDiagnosticsAsync(version));
        Assert.Equal("BindingOptionalResponseMissing", warning.Code);
        Assert.Equal("StageDefinitions[0].TaskDefinitions[0].Configuration.ResponseSchemaBinding.ContractKey", warning.FieldPath);
        Assert.NotNull(messaging.RequestSchemaBinding.Snapshot);
        Assert.Null(messaging.ResponseSchemaBinding.Snapshot);
        Assert.False(messaging.ResponseSchemaBinding.StrictMode);
    }

    [Fact]
    public async Task ResultsAreReadOnlyAndDoNotLeakAcrossCallsOrLegacyUse()
    {
        var (first, _, _) = Version(0);
        var (second, _, _) = Version(1);
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(3));
        var firstWarnings = await resolver.ResolveWithDiagnosticsAsync(first);
        var collection = Assert.IsAssignableFrom<ICollection<BindingReferenceDiagnostic>>(firstWarnings);
        Assert.Throws<NotSupportedException>(() => collection.Clear());
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Resolved(call.Arg<SchemaContractResolutionRequest>()));
        Assert.Empty(await resolver.ResolveWithDiagnosticsAsync(second));
        Assert.Single(firstWarnings);
        IOrchestrationSchemaBindingSnapshotResolver legacy = resolver;
        await legacy.ResolveAsync(first);
        Assert.Single(firstWarnings);
        Assert.Empty(await resolver.ResolveWithDiagnosticsAsync(first));
    }

    [Fact]
    public async Task ConcurrentCallsKeepDiagnosticsSeparate()
    {
        var (first, firstBinding, firstPath) = Version(0);
        firstBinding.ContractKey = "First";
        var (second, secondBinding, _) = Version(1);
        secondBinding.ContractKey = "Second";
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var request = call.Arg<SchemaContractResolutionRequest>();
            if (request.Reference.ContractKey == "First") { await gate.Task; return Unresolved(3); }
            gate.TrySetResult();
            return Resolved(request);
        });
        var pending = resolver.ResolveWithDiagnosticsAsync(first);
        Assert.Empty(await resolver.ResolveWithDiagnosticsAsync(second));
        Assert.Equal(firstPath, Assert.Single(await pending).FieldPath);
        Assert.Null(firstBinding.Snapshot);
        Assert.NotNull(secondBinding.Snapshot);
    }

    [Fact]
    public async Task CancellationAndFormatErrorsAreNotConvertedToWarnings()
    {
        var (version, binding, _) = Version(0);
        var (resolver, provider) = Resolver();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveWithDiagnosticsAsync(version, cancellation.Token));
        await provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
        binding.ContractKey = "Invalid\nReference";
        await Assert.ThrowsAsync<ValidationException>(() => resolver.ResolveWithDiagnosticsAsync(version));
        await provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public async Task StoredIndexesAreNotCompactedWhenEarlierParentsAreDisabled()
    {
        var (version, _, _) = Version(1);
        var activeStage = version.StageDefinitions[0];
        var activeTask = activeStage.TaskDefinitions[0];
        activeStage.TaskDefinitions.Insert(0, new TaskDefinition { Key = "DisabledTask", Name = "Disabled", IsEnabled = false });
        version.StageDefinitions.Insert(0, new StageDefinition { Key = "DisabledStage", Name = "Disabled", IsEnabled = false });
        var (resolver, provider) = Resolver();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(3));
        Assert.Equal("StageDefinitions[1].TaskDefinitions[1].Configuration.SchemaBinding.ContractKey",
            Assert.Single(await resolver.ResolveWithDiagnosticsAsync(version)).FieldPath);
        Assert.Same(activeTask, version.StageDefinitions[1].TaskDefinitions[1]);
    }

    [Fact]
    public async Task ProviderCancellationPropagatesWithoutWarningResult()
    {
        var (version, _, _) = Version(0);
        var (resolver, provider) = Resolver();
        using var cancellation = new CancellationTokenSource();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<SchemaContractResolutionResult>(call.Arg<CancellationToken>());
        });
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveWithDiagnosticsAsync(version, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    private static SchemaContractResolutionResult Unresolved(int outcome) => outcome switch
    {
        0 => null!,
        1 => new() { Status = SchemaContractResolutionStatus.Unspecified, Message = "provider-internal-message" },
        2 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotConfigured, "provider-internal-message"),
        3 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Unavailable, "provider-internal-message"),
        4 => new() { Status = SchemaContractResolutionStatus.Resolved, Message = "provider-internal-message" },
        5 => new() { Status = (SchemaContractResolutionStatus)999, Message = "provider-internal-message" },
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };

    private static SchemaContractResolutionResult Resolved(SchemaContractResolutionRequest request) =>
        SchemaContractResolutionResult.Resolved(new global::Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
        { Reference = request.Reference, ContentHash = "resolved-fixture", SchemaFormat = "json-schema", SchemaJson = "{}" });

    private static (IOrchestrationSchemaBindingDiagnosticResolver Resolver, ISchemaContractResolver Provider) Resolver()
    {
        var provider = Substitute.For<ISchemaContractResolver>();
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        return (new OrchestrationSchemaBindingSnapshotResolver(catalog), provider);
    }

    private static (OrchestrationVersion Version, SchemaBinding Binding, string Path) Version(int location)
    {
        var binding = new SchemaBinding { ElementType = ElementType.Orchestration, ContractId = Id.New(), ContractKey = "Orders.Contract", ContractVersion = new SemanticVersion(1, 0, 0), RegistryProviderKey = "knowl" };
        var trigger = new TriggerBinding { Key = "Start", IsEnabled = true, TriggerChannel = new EventTriggerChannel() };
        var task = new TaskDefinition { Key = "Send", Name = "Send", IsEnabled = true };
        var version = new OrchestrationVersion { Checksum = new Checksum("fixture"), CreatedBy = "fixture", TriggerBindings = [trigger], StageDefinitions = [new StageDefinition { Key = "Stage", Name = "Stage", IsEnabled = true, TaskDefinitions = [task] }] };
        var configuration = new MessagingTaskConfiguration { Topic = "Orders.Valid", SchemaBinding = binding };
        switch (location)
        {
            case 0: ((EventTriggerChannel)trigger.TriggerChannel).SchemaBinding = binding; break;
            case 1: task.Configuration = configuration; break;
            case 2: task.CompensationDefinition = new CompensationDefinition { Configuration = configuration }; break;
            case 3: trigger.CompensationDefinition = new CompensationDefinition { Configuration = configuration }; break;
            case 4: version.CompensationPlan = new CompensationPlanDefinition { StageDefinitions = [new CompensationStageDefinition { Key = "Undo", Name = "Undo", IsEnabled = true, TaskDefinitions = [new CompensationTaskDefinition { Key = "UndoTask", Name = "UndoTask", IsEnabled = true, Configuration = configuration }] }] }; break;
        }
        var path = location switch
        {
            0 => "TriggerBindings[0].TriggerChannel.SchemaBinding.ContractKey",
            1 => "StageDefinitions[0].TaskDefinitions[0].Configuration.SchemaBinding.ContractKey",
            2 => "StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration.SchemaBinding.ContractKey",
            3 => "TriggerBindings[0].CompensationDefinition.Configuration.SchemaBinding.ContractKey",
            _ => "CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration.SchemaBinding.ContractKey"
        };
        return (version, binding, path);
    }
}
