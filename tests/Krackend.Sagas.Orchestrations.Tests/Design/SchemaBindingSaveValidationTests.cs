using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Exercises actual command handlers and registry resolution before repository writes.</summary>
public sealed class SchemaBindingSaveValidationTests
{
    private const string ValidId = "01JMJGBJ0R7WFN9QBG3CCBEVM1";

    /// <summary>Rejects explicit references that the configured provider confirms are absent or invalid.</summary>
    [Theory]
    [InlineData(0, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(1, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(2, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(3, SchemaContractResolutionStatus.NotFound, "BindingNotFound")]
    [InlineData(0, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    [InlineData(1, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    [InlineData(2, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    [InlineData(3, SchemaContractResolutionStatus.Invalid, "BindingInvalid")]
    public async Task ExplicitProviderRejectionCannotReachRepositoryWrite(int operation, SchemaContractResolutionStatus status, string code)
    {
        var binding = Binding("Orders.Created");
        var (catalog, provider) = Provider(status);
        var tasks = Tasks(); var triggers = Triggers();
        var error = await Assert.ThrowsAsync<ValidationException>(() => Save(operation, binding, catalog, tasks, triggers));
        Assert.Contains(error.Errors, failure => failure.PropertyName == FieldFor(operation) && failure.ErrorCode == code);
        await provider.Received(1).ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(request =>
            request.Reference.ContractKey == "Orders.Created" && !request.RequireRemoteResolution), Arg.Any<CancellationToken>());
        await AssertNoWrite(tasks, triggers);
    }

    /// <summary>Rejects malformed contract keys before catalog access, including cached bindings.</summary>
    [Theory]
    [InlineData(0, "", false, "BindingRequired")]
    [InlineData(1, "", false, "BindingRequired")]
    [InlineData(2, "", false, "BindingRequired")]
    [InlineData(3, "", false, "BindingRequired")]
    [InlineData(0, "Orders\nCreated", false, "BindingControlCharacter")]
    [InlineData(1, "Orders\nCreated", false, "BindingControlCharacter")]
    [InlineData(2, "Orders\nCreated", false, "BindingControlCharacter")]
    [InlineData(3, "Orders\nCreated", false, "BindingControlCharacter")]
    [InlineData(0, "Orders\nCreated", true, "BindingControlCharacter")]
    [InlineData(2, "Orders\nCreated", true, "BindingControlCharacter")]
    public async Task MalformedContractKeysCannotBypassValidation(int operation, string key, bool cached, string code)
    {
        var binding = Binding(key);
        if (cached) binding.Snapshot = new() { ContentHash = "existing", ContractKind = operation < 2 ? SchemaContractKind.CommandRequest : SchemaContractKind.Event };
        var catalog = Substitute.For<ISchemaContractResolverCatalog>(); var tasks = Tasks(); var triggers = Triggers();
        var error = await Assert.ThrowsAsync<ValidationException>(() => Save(operation, binding, catalog, tasks, triggers));
        Assert.Contains(error.Errors, failure => failure.PropertyName == FieldFor(operation) && failure.ErrorCode == code);
        Assert.Empty(catalog.ReceivedCalls());
        await AssertNoWrite(tasks, triggers);
    }

    /// <summary>Rejects malformed provider keys before choosing a resolver.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task MalformedProviderKeysAreFieldSpecific(int operation)
    {
        var binding = Binding("Orders.Created"); binding.RegistryProviderKey = "knowl\n";
        var catalog = Substitute.For<ISchemaContractResolverCatalog>(); var tasks = Tasks(); var triggers = Triggers();
        var error = await Assert.ThrowsAsync<ValidationException>(() => Save(operation, binding, catalog, tasks, triggers));
        Assert.Contains(error.Errors, failure => failure.PropertyName == FieldFor(operation).Replace("ContractKey", "RegistryProviderKey") && failure.ErrorCode == "BindingControlCharacter");
        Assert.Empty(catalog.ReceivedCalls()); await AssertNoWrite(tasks, triggers);
    }

    /// <summary>Includes trigger compensation references in create and update save validation.</summary>
    [Theory]
    [InlineData(2, SchemaContractResolutionStatus.NotFound)]
    [InlineData(3, SchemaContractResolutionStatus.NotFound)]
    [InlineData(2, SchemaContractResolutionStatus.Invalid)]
    [InlineData(3, SchemaContractResolutionStatus.Invalid)]
    public async Task TriggerCompensationUsesTheConfiguredResolver(int operation, SchemaContractResolutionStatus status)
    {
        var (catalog, provider) = Provider(status); var tasks = Tasks(); var triggers = Triggers();
        var error = await Assert.ThrowsAsync<ValidationException>(() => Save(operation, Binding("Orders.Undo"), catalog, tasks, triggers, compensation: true));
        Assert.Contains(error.Errors, failure => failure.PropertyName == "CompensationDefinition.Configuration.RequestSchemaBinding.ContractKey");
        await provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
        await AssertNoWrite(tasks, triggers);
    }

    /// <summary>Persists the actual provider snapshot and preserves the cancellation token and exact key.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task SuccessfulProviderResolutionPrecedesTheRepositoryWrite(int operation)
    {
        var binding = Binding("Orders-QA.Events_v1"); var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>(); catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            SchemaContractResolutionResult.Resolved(new Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
            { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "provider-evidence" }));
        var tasks = Tasks(); var triggers = Triggers(); using var cancellation = new CancellationTokenSource();
        await Save(operation, binding, catalog, tasks, triggers, token: cancellation.Token);
        Assert.Equal("provider-evidence", binding.Snapshot.ContentHash);
        Assert.Equal("Orders-QA.Events_v1", binding.ContractKey);
        await provider.Received(1).ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(request => request.Reference.ContractKey == binding.ContractKey), cancellation.Token);
        if (operation == 0) await tasks.Received(1).Create(Arg.Any<TaskDefinition>(), cancellation.Token);
        if (operation == 1) await tasks.Received(1).Update(Arg.Any<TaskDefinition>(), cancellation.Token);
        if (operation == 2) await triggers.Received(1).Create(Arg.Any<TriggerBinding>(), cancellation.Token);
        if (operation == 3) await triggers.Received(1).Update(Arg.Any<TriggerBinding>(), cancellation.Token);
    }

    /// <summary>Does not misclassify an unavailable or unconfigured non-strict provider as confirmed absence.</summary>
    [Theory]
    [InlineData(0, SchemaContractResolutionStatus.Unavailable)]
    [InlineData(1, SchemaContractResolutionStatus.Unavailable)]
    [InlineData(2, SchemaContractResolutionStatus.Unavailable)]
    [InlineData(3, SchemaContractResolutionStatus.Unavailable)]
    [InlineData(0, SchemaContractResolutionStatus.NotConfigured)]
    [InlineData(1, SchemaContractResolutionStatus.NotConfigured)]
    [InlineData(2, SchemaContractResolutionStatus.NotConfigured)]
    [InlineData(3, SchemaContractResolutionStatus.NotConfigured)]
    public async Task UnknownLookupOutcomesAreNotReportedAsMissing(int operation, SchemaContractResolutionStatus status)
    {
        var binding = Binding("Orders.Created"); var (catalog, provider) = Provider(status);
        await Save(operation, binding, catalog, Tasks(), Triggers());
        Assert.Null(binding.Snapshot);
        await provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Exercises four incomplete provider responses across forward and compensation saves.</summary>
    public static IEnumerable<object[]> IncompleteResolutionCases()
    {
        for (var boundary = 0; boundary < 6; boundary++)
        for (var response = 0; response < 4; response++)
        for (var requirement = 0; requirement < 3; requirement++)
            yield return [boundary, response, requirement];
    }

    /// <summary>Required bindings cannot persist without a complete resolution; optional unknowns remain unresolved.</summary>
    [Theory]
    [MemberData(nameof(IncompleteResolutionCases))]
    public async Task IncompleteProviderResultsRespectRequiredSnapshotPolicy(int boundary, int response, int requirement)
    {
        var operation = boundary < 4 ? boundary : boundary - 2;
        var compensation = boundary >= 4;
        var binding = Binding("Orders-QA.Events_v1");
        binding.StrictMode = requirement == 1;
        binding.IsValidationEnabled = requirement == 2;
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        SchemaContractResolutionResult result = response switch
        {
            0 => null!,
            1 => new(),
            2 => SchemaContractResolutionResult.Resolved(null!),
            _ => SchemaContractResolutionResult.Failed((SchemaContractResolutionStatus)999, "Provider response")
        };
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(result);
        var tasks = Tasks(); var triggers = Triggers();
        using var cancellation = new CancellationTokenSource();
        if (requirement != 0)
        {
            var error = await Assert.ThrowsAsync<SchemaRegistryException>(() => Save(operation, binding, catalog, tasks, triggers, compensation, cancellation.Token));
            Assert.Contains(compensation ? "CompensationDefinition.Configuration.RequestSchemaBinding.ContractKey" : FieldFor(operation), error.Message);
            Assert.Contains("incomplete", error.Message, StringComparison.OrdinalIgnoreCase);
            await AssertNoWrite(tasks, triggers);
        }
        else
        {
            await Save(operation, binding, catalog, tasks, triggers, compensation, cancellation.Token);
            if (operation == 0) await tasks.Received(1).Create(Arg.Any<TaskDefinition>(), cancellation.Token);
            if (operation == 1) await tasks.Received(1).Update(Arg.Any<TaskDefinition>(), cancellation.Token);
            if (operation == 2) await triggers.Received(1).Create(Arg.Any<TriggerBinding>(), cancellation.Token);
            if (operation == 3) await triggers.Received(1).Update(Arg.Any<TriggerBinding>(), cancellation.Token);
        }
        Assert.Null(binding.Snapshot);
        Assert.Equal("Orders-QA.Events_v1", binding.ContractKey);
        await provider.Received(1).ResolveAsync(Arg.Is<SchemaContractResolutionRequest>(request =>
            request.RequireRemoteResolution == (requirement != 0)), cancellation.Token);
    }

    /// <summary>Provider cancellation propagates without conversion to an optional incomplete response.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task ProviderCancellationCannotReachPersistence(int operation)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<SchemaContractResolutionResult>(cancellation.Token));
        var tasks = Tasks(); var triggers = Triggers();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Save(operation, Binding("Orders.Created"), catalog, tasks, triggers, token: cancellation.Token));
        await AssertNoWrite(tasks, triggers);
    }

    private static string FieldFor(int operation) => operation < 2 ? "Configuration.RequestSchemaBinding.ContractKey" : "TriggerChannel.SchemaBinding.ContractKey";
    private static ITaskRepository Tasks()
    {
        var repository = Substitute.For<ITaskRepository>();
        repository.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(new TaskDefinition { Key = "Before", Name = "Before" });
        return repository;
    }
    private static ITriggerBindingRepository Triggers()
    {
        var repository = Substitute.For<ITriggerBindingRepository>();
        repository.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(new TriggerBinding { TriggerChannel = new EventTriggerChannel { Topic = "Before" } });
        return repository;
    }
    private static async Task AssertNoWrite(ITaskRepository tasks, ITriggerBindingRepository triggers)
    {
        await tasks.DidNotReceiveWithAnyArgs().Create(default!, default);
        await tasks.DidNotReceiveWithAnyArgs().Update(default!, default);
        await triggers.DidNotReceiveWithAnyArgs().Create(default!, default);
        await triggers.DidNotReceiveWithAnyArgs().Update(default!, default);
    }
    private static (ISchemaContractResolverCatalog, ISchemaContractResolver) Provider(SchemaContractResolutionStatus status)
    {
        var catalog = Substitute.For<ISchemaContractResolverCatalog>(); var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(SchemaContractResolutionResult.Failed(status, "Provider test result"));
        return (catalog, provider);
    }
    private static SchemaBinding Binding(string key) => new()
    {
        ElementType = ElementType.Task, ContractId = Id.New(), ContractKey = key, ContractVersion = new SemanticVersion(1, 0, 0), RegistryProviderKey = "knowl"
    };
    private static Task Save(int operation, SchemaBinding binding, ISchemaContractResolverCatalog catalog, ITaskRepository tasks, ITriggerBindingRepository triggers, bool compensation = false, CancellationToken token = default)
    {
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);
        var configuration = new MessagingTaskConfiguration { Topic = "Orders.Publish", RequestSchemaBinding = binding };
        if (operation == 0) return new CreateTaskDefinitionCommandHandler(tasks, resolver).Handle(new(ValidId, "Orders.Publish", "Publish", 0, "", TaskKind.Messaging, TaskExecutionMode.Sequential, "", null, null, configuration, null, null, OnErrorPolicy.Stop, null, TaskDispatchType.FireAndForget, true), token);
        if (operation == 1) return new UpdateTaskDefinitionCommandHandler(tasks, resolver).Handle(new(ValidId, "Orders.Publish", "Publish", 0, "", TaskKind.Messaging, TaskExecutionMode.Sequential, "", null, null, configuration, null, null, OnErrorPolicy.Stop, null, TaskDispatchType.FireAndForget, true), token);
        var channel = new EventTriggerChannel { Topic = "Orders.Created", SchemaBinding = compensation ? null : binding };
        var undo = compensation ? new CompensationDefinition { CompensationTaskKind = TaskKind.Messaging, Configuration = configuration } : null;
        return operation == 2
            ? new CreateTriggerBindingCommandHandler(triggers, resolver).Handle(new(ValidId, "Orders.Start", TriggerType.Event, channel, true, "", undo), token)
            : new UpdateTriggerBindingCommandHandler(triggers, resolver).Handle(new(ValidId, "Orders.Start", TriggerType.Event, channel, true, "", undo), token);
    }
}
