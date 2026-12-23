using Microsoft.Extensions.DependencyInjection;
using Pelican.Mediator;
using FluentValidation;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;
using global::ButterMorph.Abstractions;
using global::ButterMorph.Core;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

public sealed class OrchestrationReviewDiagnosticOutcomeTests
{
    public static IEnumerable<object[]> OptionalDiagnosticCases()
    {
        foreach (var apply in new[] { false, true })
        {
            for (var outcome = 0; outcome < 6; outcome++) yield return [apply, 0, outcome];
            for (var location = 1; location < 5; location++) yield return [apply, location, 3];
        }
    }

    [Theory]
    [MemberData(nameof(OptionalDiagnosticCases))]
    public async Task CanonicalDiagnosticResultCarriesCurrentFieldWarningsOnce(bool apply, int location, int outcome)
    {
        var c = Fixture(apply, location, "Orders.Valid");
        Install(c.Version, location, false);
        c.Provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(outcome));
        var result = await ExecuteDiagnostic(c, apply);
        Assert.True(result.SnapshotPreparationPerformed);
        Assert.True(result.SchemaLookupDiagnosticsAvailable);
        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal(PathFor(location).Replace(".Topic", ".SchemaBinding.ContractKey"), warning.FieldPath);
        Assert.Equal(outcome == 2 ? "BindingUnverified" : "BindingLookupUnavailable", warning.Code);
        await c.Provider.Received(1).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), c.Cancellation.Token);
        await c.Unit.Received(1).ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), c.Cancellation.Token);
        await c.Versions.Received(1).Update(c.Version, c.Cancellation.Token);
        if (apply)
        {
            Assert.False(c.Latest()!.IsPublished);
            Assert.Equal(OrchestrationVersionReviewApplicationStatus.Applied, c.Review.ApplicationStatus);
            await c.Artifacts.Received(1).Create(c.Latest()!, c.Cancellation.Token);
        }
        else
        {
            Assert.Null(c.Latest());
            await c.Reviews.Received(1).Create(Arg.Any<OrchestrationVersionReview>(), c.Cancellation.Token);
        }
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task InvalidOrRequiredUnresolvedBindingStopsBeforeMutation(bool apply, bool strict)
    {
        var c = Fixture(apply, 0, "Orders.Valid");
        Install(c.Version, 0, strict);
        c.Provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(strict
            ? Unresolved(0) : SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "missing"));
        if (strict) await Assert.ThrowsAsync<SchemaRegistryException>(() => ExecuteDiagnostic(c, apply));
        else await Assert.ThrowsAsync<ValidationException>(() => ExecuteDiagnostic(c, apply));
        await AssertNoTransactionOrWrites(c, apply);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ApplyPreparesCurrentProviderOutcomeInsteadOfReusingRequestSnapshot(bool requestResolved)
    {
        var c = Fixture(false, 0, "Orders.Valid");
        var binding = Install(c.Version, 0, false);
        ConfigureResolution(c.Provider, requestResolved);
        var requested = await ((IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>)c.Request).Handle(new RequestOrchestrationVersionReviewWithDiagnosticsCommand(
            new(c.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "fixture-actor")), c.Cancellation.Token);
        var review = (OrchestrationVersionReview)Assert.Single(c.Reviews.ReceivedCalls(), call => call.GetMethodInfo().Name == "Create").GetArguments()[0]!;
        Assert.Equal(review.Id.ToString(), requested.Value);
        Assert.Equal(requestResolved ? 0 : 1, requested.Diagnostics.Count);
        Assert.Null(binding.Snapshot);
        review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Approved; // Synthetic technical fixture, not human acceptance.
        c.Reviews.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        ConfigureResolution(c.Provider, !requestResolved);
        var applied = await ((IRequestHandler<ApplyOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<bool>>)c.Apply).Handle(new ApplyOrchestrationVersionReviewWithDiagnosticsCommand(
            new(review.Id.ToString(), "fixture-actor", "1.2.3", "fixture", "", "")), c.Cancellation.Token);
        Assert.True(applied.Value);
        Assert.Equal(requestResolved ? 1 : 0, applied.Diagnostics.Count);
        if (!requestResolved) Assert.Contains("current-provider", c.Latest()!.Payload);
        Assert.Null(binding.Snapshot);
        Assert.False(c.Latest()!.IsPublished);
        await c.Provider.Received(2).ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), c.Cancellation.Token);
        await c.Unit.Received(2).ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), c.Cancellation.Token);
        await c.Versions.Received(2).Update(c.Version, c.Cancellation.Token);
        await c.Reviews.Received(1).Create(review, c.Cancellation.Token);
        await c.Artifacts.Received(1).Create(c.Latest()!, c.Cancellation.Token);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacySnapshotBuilderWarnsAboutUnavailablePreparationCoverage(bool apply)
    {
        var legacy = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        legacy.Build(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<OrchestrationVersion>());
        var c = Fixture(apply, 0, "Orders.Valid", snapshotOverride: legacy);
        var result = await ExecuteDiagnostic(c, apply);
        Assert.False(result.SnapshotPreparationPerformed); Assert.False(result.SchemaLookupDiagnosticsAvailable);
        Assert.Equal("SnapshotPreparationDiagnosticsUnavailable", Assert.Single(result.Diagnostics).Code);
        await legacy.Received(1).Build(c.Version, c.Cancellation.Token);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacySchemaResolverCoverageRemainsUnknownThroughCanonicalResult(bool apply)
    {
        var schema = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        var c = Fixture(apply, 0, "Orders.Valid", schemaOverride: schema);
        var result = await ExecuteDiagnostic(c, apply);
        Assert.True(result.SnapshotPreparationPerformed); Assert.False(result.SchemaLookupDiagnosticsAvailable);
        Assert.Equal("SchemaResolutionDiagnosticsUnavailable", Assert.Single(result.Diagnostics).Code);
        await schema.Received(1).ResolveAsync(Arg.Any<OrchestrationVersion>(), c.Cancellation.Token);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnapprovedOrStaleReviewStillBlocksNewCommand(bool stale)
    {
        var c = Fixture(true, 0, "Orders.Valid");
        if (stale) c.Review.ExpectedChecksum = "stale";
        else c.Review.ApprovalStatus = OrchestrationVersionReviewApprovalStatus.Pending;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExecuteDiagnostic(c, true));
        await AssertNoTransactionOrWrites(c, true);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationFromLegacyBuilderCannotBecomeSuccessfulWarningResult(bool apply)
    {
        var legacy = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        var c = Fixture(apply, 0, "Orders.Valid", snapshotOverride: legacy);
        legacy.Build(Arg.Any<OrchestrationVersion>(), Arg.Any<CancellationToken>()).Returns(call =>
        { c.Cancellation.Cancel(); return call.Arg<OrchestrationVersion>(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteDiagnostic(c, apply));
        await AssertNoTransactionOrWrites(c, apply);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, true, false)]
    [InlineData(true, false, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(false, true, true)]
    [InlineData(true, false, true)] [InlineData(true, true, true)]
    public async Task NonDeploymentOperationsPreserveLegacyFlowWithoutClaimingSchemaCoverage(bool apply, bool archive, bool diagnostic)
    {
        var builder = Substitute.For<IOrchestrationVersionArtifactSnapshotBuilder>();
        var c = Fixture(apply, 0, "Orders.Valid", snapshotOverride: builder);
        var operation = archive ? OrchestrationVersionReviewOperation.Archive : OrchestrationVersionReviewOperation.Deprecate;
        c.Version.Version = new SemanticVersion(1, 2, 3);
        c.Version.Status = apply
            ? (archive ? OrchestrationVersionStatus.PendingArchive : OrchestrationVersionStatus.PendingDeprecation)
            : (archive ? OrchestrationVersionStatus.Deprecated : OrchestrationVersionStatus.Deployed);
        c.Review.Operation = operation; c.Review.PendingStatus = c.Version.Status;
        c.Review.TargetStatus = archive ? OrchestrationVersionStatus.Archived : OrchestrationVersionStatus.Deprecated;
        if (diagnostic)
        {
            var result = await ExecuteDiagnostic(c, apply, operation);
            Assert.Empty(result.Diagnostics); Assert.False(result.SnapshotPreparationPerformed); Assert.False(result.SchemaLookupDiagnosticsAvailable);
        }
        else if (apply) Assert.True(await c.Apply.Handle(new(c.Review.Id.ToString(), "fixture-actor", "", "", "", ""), c.Cancellation.Token));
        else Assert.False(string.IsNullOrEmpty(await c.Request.Handle(new(c.Version.Id.ToString(), operation, "fixture-actor"), c.Cancellation.Token)));
        await builder.DidNotReceiveWithAnyArgs().Build(default!, default);
        await c.Unit.Received(1).ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), c.Cancellation.Token);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DiagnosticValidatorsPreserveExistingRulesAndFieldPaths(bool apply)
    {
        var request = new RequestOrchestrationVersionReviewCommand("bad-id", (OrchestrationVersionReviewOperation)999, "");
        var application = new ApplyOrchestrationVersionReviewCommand("bad-id", "", new string('v', 65), new string('l', 129), new string('d', 2001), new string('n', 2001));
        var oldResult = apply ? await new ApplyOrchestrationVersionReviewCommandValidator().ValidateAsync(application)
            : await new RequestOrchestrationVersionReviewCommandValidator().ValidateAsync(request);
        var newResult = apply ? await new ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator().ValidateAsync(new ApplyOrchestrationVersionReviewWithDiagnosticsCommand(application))
            : await new RequestOrchestrationVersionReviewWithDiagnosticsCommandValidator().ValidateAsync(new RequestOrchestrationVersionReviewWithDiagnosticsCommand(request));
        Assert.Equal(oldResult.Errors.Select(e => (e.PropertyName, e.ErrorCode, e.ErrorMessage)), newResult.Errors.Select(e => (e.PropertyName, e.ErrorCode, e.ErrorMessage)));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ReflectiveConstructionPreservesSyncIncompleteAndAsyncDefaultValidation(bool apply)
    {
        var type = apply ? typeof(ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator)
            : typeof(RequestOrchestrationVersionReviewWithDiagnosticsCommandValidator);
        var validator = Assert.IsAssignableFrom<IValidator>(Activator.CreateInstance(type));
        IValidationContext context = apply
            ? new ValidationContext<ApplyOrchestrationVersionReviewWithDiagnosticsCommand>(new(null!))
            : new ValidationContext<RequestOrchestrationVersionReviewWithDiagnosticsCommand>(new(null!));
        var incomplete = validator.Validate(context);
        Assert.Equal("Command", Assert.Single(incomplete.Errors).PropertyName);
        Assert.Equal("A review command is required.", incomplete.Errors[0].ErrorMessage);
        var request = new RequestOrchestrationVersionReviewCommand("bad-id", (OrchestrationVersionReviewOperation)999, "");
        var application = new ApplyOrchestrationVersionReviewCommand("bad-id", "", new string('v', 65), "", "", "");
        context = apply ? new ValidationContext<ApplyOrchestrationVersionReviewWithDiagnosticsCommand>(new(application))
            : new ValidationContext<RequestOrchestrationVersionReviewWithDiagnosticsCommand>(new(request));
        var result = await validator.ValidateAsync(context);
        var legacy = apply ? await new ApplyOrchestrationVersionReviewCommandValidator().ValidateAsync(application)
            : await new RequestOrchestrationVersionReviewCommandValidator().ValidateAsync(request);
        Assert.Equal(legacy.Errors.Select(error => (error.PropertyName, error.ErrorCode, error.ErrorMessage)),
            result.Errors.Select(error => (error.PropertyName, error.ErrorCode, error.ErrorMessage)));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task ActualMediatorAndApplicationCapabilityCarryDiagnosticsOrRejectBeforeHandler(bool apply, bool invalid)
    {
        var c = Fixture(apply, 0, "Orders.Valid"); Install(c.Version, 0, false);
        c.Provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(Unresolved(3));
        var services = new ServiceCollection();
        services.AddOrchestratorDesignApplication();
        Assert.Single(services, d => d.ServiceType == typeof(IRequestHandler<RequestOrchestrationVersionReviewCommand, string>));
        Assert.Single(services, d => d.ServiceType == typeof(IRequestHandler<ApplyOrchestrationVersionReviewCommand, bool>));
        Assert.Single(services, d => d.ServiceType == typeof(IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>));
        Assert.Single(services, d => d.ServiceType == typeof(IRequestHandler<ApplyOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<bool>>));
        services.AddScoped<IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>>(_ => c.Request);
        services.AddScoped<IRequestHandler<ApplyOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<bool>>>(_ => c.Apply);
        services.AddScoped<IOrchestrationVersionEditGuard>(_ => Substitute.For<IOrchestrationVersionEditGuard>());
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var service = Assert.IsAssignableFrom<IOrchestrationVersionReviewDiagnosticApplicationService>(scope.ServiceProvider.GetRequiredService<IOrchestrationVersionReviewApplicationService>());
        var command = new RequestOrchestrationVersionReviewCommand(invalid ? "bad-id" : c.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "fixture-actor");
        var applyCommand = new ApplyOrchestrationVersionReviewCommand(invalid ? "bad-id" : c.Review.Id.ToString(), "fixture-actor", "1.2.3", "fixture", "", "");
        if (invalid)
        {
            var error = apply
                ? await Assert.ThrowsAsync<ValidationException>(() => service.ApplyWithDiagnostics(applyCommand, c.Cancellation.Token))
                : await Assert.ThrowsAsync<ValidationException>(() => service.RequestWithDiagnostics(command, c.Cancellation.Token));
            Assert.Contains(error.Errors, e => e.PropertyName == (apply ? "ReviewId" : "OrchestrationVersionId"));
            await AssertNoTransactionOrWrites(c, apply);
        }
        else
        {
            if (apply)
            {
                var result = await service.ApplyWithDiagnostics(applyCommand, c.Cancellation.Token);
                Assert.True(result.Value);
                Assert.Equal("BindingLookupUnavailable", Assert.Single(result.Diagnostics).Code);
            }
            else
            {
                var result = await service.RequestWithDiagnostics(command, c.Cancellation.Token);
                Assert.Equal("BindingLookupUnavailable", Assert.Single(result.Diagnostics).Code);
            }
            await c.Unit.Received(1).ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), c.Cancellation.Token);
        }
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false, 0)] [InlineData(false, 1)] [InlineData(false, 2)] [InlineData(false, 3)] [InlineData(false, 4)]
    [InlineData(true, 0)] [InlineData(true, 1)] [InlineData(true, 2)] [InlineData(true, 3)] [InlineData(true, 4)]
    public async Task MalformedStoredTopicBlocksDiagnosticOperationBeforeWrites(bool apply, int location)
    {
        var c = Fixture(apply, location, "Orders\nInvalid");
        var error = await Assert.ThrowsAsync<ValidationException>(() => ExecuteDiagnostic(c, apply));
        Assert.Contains(error.Errors, failure => failure.PropertyName == PathFor(location) && failure.ErrorCode == "BindingControlCharacter");
        await AssertNoTransactionOrWrites(c, apply);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NullInnerCommandIsAValidationFailureWithExplicitField(bool apply)
    {
        var result = apply
            ? await new ApplyOrchestrationVersionReviewWithDiagnosticsCommandValidator().ValidateAsync(new ApplyOrchestrationVersionReviewWithDiagnosticsCommand(null!))
            : await new RequestOrchestrationVersionReviewWithDiagnosticsCommandValidator().ValidateAsync(new RequestOrchestrationVersionReviewWithDiagnosticsCommand(null!));
        Assert.Equal("Command", Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public async Task ExistingPendingReviewStopsDiagnosticRequestBeforePreparation()
    {
        var c = Fixture(false, 0, "Orders.Valid");
        c.Reviews.GetPendingForVersion(c.Version.Id, Arg.Any<CancellationToken>()).Returns(c.Review);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExecuteDiagnostic(c, false));
        await AssertNoTransactionOrWrites(c, false);
        await c.Provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
        c.Cancellation.Dispose();
    }

    [Fact]
    public void OutcomeOwnsDiagnosticsAndPreservesJsonValueAndCoverageFields()
    {
        var diagnostics = new List<global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingReferenceDiagnostic>
        { new("Field", "Code", "Message", global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingDiagnosticSeverity.Warning) };
        var result = new OrchestrationVersionReviewResult<string>("fixture-review", diagnostics, true, false);
        diagnostics.Clear();
        Assert.Single(result.Diagnostics);
        Assert.Throws<NotSupportedException>(() => ((ICollection<global::Krackend.Sagas.Orchestrations.Abstractions.Validation.BindingReferenceDiagnostic>)result.Diagnostics).Clear());
        using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result,
            new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }));
        Assert.Equal("fixture-review", json.RootElement.GetProperty("value").GetString());
        Assert.True(json.RootElement.GetProperty("snapshotPreparationPerformed").GetBoolean());
        Assert.False(json.RootElement.GetProperty("schemaLookupDiagnosticsAvailable").GetBoolean());
        Assert.Equal("Field", json.RootElement.GetProperty("diagnostics")[0].GetProperty("fieldPath").GetString());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AlreadyCancelledDiagnosticOperationDoesNotPrepareOrWrite(bool apply)
    {
        var c = Fixture(apply, 0, "Orders.Valid");
        c.Cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteDiagnostic(c, apply));
        await AssertNoTransactionOrWrites(c, apply);
        c.Cancellation.Dispose();
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task CustomRegisteredLegacyValidatorsArePreservedByDiagnosticPipeline(bool apply, bool asynchronous)
    {
        var c = Fixture(apply, 0, "Orders.Valid");
        var services = new ServiceCollection();
        services.AddOrchestratorDesignApplication();
        services.AddScoped<IRequestHandler<RequestOrchestrationVersionReviewCommand, string>>(_ => c.Request);
        services.AddScoped<IRequestHandler<ApplyOrchestrationVersionReviewCommand, bool>>(_ => c.Apply);
        services.AddScoped<IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>>(_ => c.Request);
        services.AddScoped<IRequestHandler<ApplyOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<bool>>>(_ => c.Apply);
        services.AddScoped<IOrchestrationVersionEditGuard>(_ => Substitute.For<IOrchestrationVersionEditGuard>());
        var requestPolicy = new InlineValidator<RequestOrchestrationVersionReviewCommand>();
        if (asynchronous)
            requestPolicy.RuleFor(value => value.RequestedBy).MustAsync(async (_, token) =>
            { await Task.Yield(); token.ThrowIfCancellationRequested(); return false; }).WithErrorCode("FixtureHostPolicy");
        else requestPolicy.RuleFor(value => value.RequestedBy).Must(_ => false).WithErrorCode("FixtureHostPolicy");
        services.AddSingleton<IValidator<RequestOrchestrationVersionReviewCommand>>(requestPolicy);
        var applyPolicy = new InlineValidator<ApplyOrchestrationVersionReviewCommand>();
        if (asynchronous)
            applyPolicy.RuleFor(value => value.AppliedBy).MustAsync(async (_, token) =>
            { await Task.Yield(); token.ThrowIfCancellationRequested(); return false; }).WithErrorCode("FixtureHostPolicy");
        else applyPolicy.RuleFor(value => value.AppliedBy).Must(_ => false).WithErrorCode("FixtureHostPolicy");
        services.AddSingleton<IValidator<ApplyOrchestrationVersionReviewCommand>>(applyPolicy);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var service = Assert.IsAssignableFrom<IOrchestrationVersionReviewDiagnosticApplicationService>(scope.ServiceProvider.GetRequiredService<IOrchestrationVersionReviewApplicationService>());
        var request = new RequestOrchestrationVersionReviewCommand(c.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "fixture-actor");
        var application = new ApplyOrchestrationVersionReviewCommand(c.Review.Id.ToString(), "fixture-actor", "1.2.3", "fixture", "", "");
        var diagnosticError = apply
            ? await Assert.ThrowsAsync<ValidationException>(() => service.ApplyWithDiagnostics(application, c.Cancellation.Token))
            : await Assert.ThrowsAsync<ValidationException>(() => service.RequestWithDiagnostics(request, c.Cancellation.Token));
        var legacyError = apply
            ? await Assert.ThrowsAsync<ValidationException>(() => service.Apply(application, c.Cancellation.Token))
            : await Assert.ThrowsAsync<ValidationException>(() => service.Request(request, c.Cancellation.Token));
        Assert.Contains(diagnosticError.Errors, e => e.ErrorCode == "FixtureHostPolicy" && e.PropertyName == (apply ? "AppliedBy" : "RequestedBy"));
        Assert.Equal(legacyError.Errors.Select(e => (e.PropertyName, e.ErrorCode)), diagnosticError.Errors.Select(e => (e.PropertyName, e.ErrorCode)));
        await AssertNoTransactionOrWrites(c, apply);
        c.Cancellation.Dispose();
    }

    private static async Task<OrchestrationVersionReviewResult<bool>> ExecuteDiagnostic(Context c, bool apply,
        OrchestrationVersionReviewOperation operation = OrchestrationVersionReviewOperation.Deploy)
    {
        if (apply) return await ((IRequestHandler<ApplyOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<bool>>)c.Apply).Handle(new ApplyOrchestrationVersionReviewWithDiagnosticsCommand(
            new(c.Review.Id.ToString(), "fixture-actor", "1.2.3", "fixture", "", "")), c.Cancellation.Token);
        var result = await ((IRequestHandler<RequestOrchestrationVersionReviewWithDiagnosticsCommand, OrchestrationVersionReviewResult<string>>)c.Request).Handle(new RequestOrchestrationVersionReviewWithDiagnosticsCommand(
            new(c.Version.Id.ToString(), operation, "fixture-actor")), c.Cancellation.Token);
        Assert.False(string.IsNullOrEmpty(result.Value));
        return new(true, result.Diagnostics, result.SnapshotPreparationPerformed, result.SchemaLookupDiagnosticsAvailable);
    }

    private static SchemaBinding Install(OrchestrationVersion version, int location, bool strict)
    {
        var binding = Binding(strict);
        if (location == 0) ((EventTriggerChannel)version.TriggerBindings[0].TriggerChannel).SchemaBinding = binding;
        else ((MessagingTaskConfiguration)(location switch
        {
            1 => version.StageDefinitions[0].TaskDefinitions[0].Configuration,
            2 => version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration,
            3 => version.TriggerBindings[0].CompensationDefinition.Configuration,
            _ => version.CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration
        })).SchemaBinding = binding;
        return binding;
    }

    private static SchemaContractResolutionResult Unresolved(int value) => value switch
    {
        0 => null!, 1 => new() { Status = SchemaContractResolutionStatus.Unspecified },
        2 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotConfigured, "unconfigured"),
        3 => SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.Unavailable, "unavailable"),
        4 => new() { Status = SchemaContractResolutionStatus.Resolved },
        _ => new() { Status = (SchemaContractResolutionStatus)999 }
    };

    private static void ConfigureResolution(ISchemaContractResolver provider, bool resolved) =>
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call => resolved
            ? SchemaContractResolutionResult.Resolved(new global::Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
                { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "current-provider", SchemaFormat = "json-schema", SchemaJson = "{}" })
            : Unresolved(3));
    private static SchemaBinding Binding(bool strict) => new()
    {
        ElementType = ElementType.Orchestration, ContractId = Id.New(), ContractKey = "Orders.Contract",
        ContractVersion = new SemanticVersion(1, 0, 0), RegistryProviderKey = "knowl", StrictMode = strict
    };

    private static Task Execute(Context c, bool apply) => apply
        ? c.Apply.Handle(new(c.Review.Id.ToString(), "fixture-actor", "1.2.3", "fixture", "", ""), c.Cancellation.Token)
        : c.Request.Handle(new(c.Version.Id.ToString(), OrchestrationVersionReviewOperation.Deploy, "fixture-actor"), c.Cancellation.Token);

    private static async Task AssertNoTransactionOrWrites(Context c, bool apply)
    {
        Assert.Empty(c.Order);
        Assert.Empty(c.Unit.ReceivedCalls());
        Assert.Empty(c.Artifacts.ReceivedCalls());
        await c.Versions.DidNotReceiveWithAnyArgs().Update(default!, default);
        await c.Reviews.DidNotReceiveWithAnyArgs().Create(default!, default);
        await c.Reviews.DidNotReceiveWithAnyArgs().Update(default!, default);
        Assert.Equal(apply ? OrchestrationVersionStatus.PendingDeployment : OrchestrationVersionStatus.Draft, c.Version.Status);
        Assert.Equal(OrchestrationVersionReviewApplicationStatus.Pending, c.Review.ApplicationStatus);
        Assert.Null(c.Latest());
    }

    private static Context Fixture(bool apply, int location, string topic, IOrchestrationVersionArtifactSnapshotBuilder? snapshotOverride = null, IOrchestrationSchemaBindingSnapshotResolver? schemaOverride = null)
    {
        var version = VersionWithBinding(location, topic);
        version.Id = Id.New(); version.OrchestrationDefinitionId = Id.New();
        version.Status = apply ? OrchestrationVersionStatus.PendingDeployment : OrchestrationVersionStatus.Draft;
        var review = new OrchestrationVersionReview
        {
            Id = Id.New(), OrchestrationVersionId = version.Id, Operation = OrchestrationVersionReviewOperation.Deploy,
            FromStatus = OrchestrationVersionStatus.Draft, PendingStatus = OrchestrationVersionStatus.PendingDeployment,
            TargetStatus = OrchestrationVersionStatus.Deployed, ExpectedChecksum = version.Checksum.Value, RequestedBy = "fixture-only",
            ApprovalStatus = apply ? OrchestrationVersionReviewApprovalStatus.Approved : OrchestrationVersionReviewApprovalStatus.Pending
        };
        var versions = Substitute.For<IOrchestrationVersionRepository>();
        versions.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        var reviews = Substitute.For<IOrchestrationVersionReviewRepository>();
        reviews.GetById(review.Id, Arg.Any<CancellationToken>()).Returns(review);
        reviews.GetPendingForVersion(version.Id, Arg.Any<CancellationToken>()).Returns((OrchestrationVersionReview)null!);
        var definitions = Substitute.For<IOrchestrationDefinitionRepository>();
        definitions.GetById(version.OrchestrationDefinitionId, Arg.Any<CancellationToken>()).Returns(new OrchestrationDefinition
        { Id = version.OrchestrationDefinitionId, Key = "Orders", Name = "Orders", Domain = "Orders", CreatedBy = "fixture-only" });
        var artifacts = Substitute.For<IArtifactRepository>();
        Artifact? latest = null;
        var order = new List<string>();
        artifacts.GetLatestForOrchestrationVersion(Arg.Any<Id>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => latest!);
        artifacts.Create(Arg.Any<Artifact>(), Arg.Any<CancellationToken>()).Returns(call =>
        { latest = call.Arg<Artifact>(); order.Add("artifact"); return Task.CompletedTask; });
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>()).Returns(async call =>
        { order.Add("begin"); await call.Arg<Func<CancellationToken, Task>>()(call.Arg<CancellationToken>()); order.Add("complete"); });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var provider = Substitute.For<ISchemaContractResolver>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
            SchemaContractResolutionResult.Resolved(new Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot
            { Reference = call.Arg<SchemaContractResolutionRequest>().Reference, ContentHash = "fixture-provider", SchemaFormat = "json-schema", SchemaJson = "{\"type\":\"object\"}" }));
        var snapshots = snapshotOverride ?? Builder(version, schemaOverride ?? new OrchestrationSchemaBindingSnapshotResolver(catalog));
        var policy = new OrchestrationVersionTransitionPolicy();
        var dsl = new OrchestrationArtifactDslValidationService(Substitute.For<IDslParser>(), Substitute.For<ITransformationSemanticAnalyzer>());
        var factory = new ArtifactFactory();
        var publication = new ArtifactPublicationApplicationService(new DeployedArtifactBuilder(factory), new DeprecatedArtifactBuilder(factory),
            new ArchivedArtifactBuilder(factory), new[] { new JsonArtifactValidationPolicy() }, artifacts);
        return new(version, review, versions, reviews, artifacts, unit,
            new RequestOrchestrationVersionReviewCommandHandler(versions, reviews, policy, snapshots, dsl, unit),
            new ApplyOrchestrationVersionReviewCommandHandler(reviews, versions, definitions, policy, snapshots, new OrchestrationArtifactPayloadFactory(),
                new OrchestrationLifecycleArtifactPayloadFactory(), dsl, publication, artifacts, unit), provider, order, () => latest, new(), snapshots);
    }

    private sealed record Context(OrchestrationVersion Version, OrchestrationVersionReview Review,
        IOrchestrationVersionRepository Versions, IOrchestrationVersionReviewRepository Reviews,
        IArtifactRepository Artifacts, IControlPlaneUnitOfWork Unit,
        RequestOrchestrationVersionReviewCommandHandler Request, ApplyOrchestrationVersionReviewCommandHandler Apply,
        ISchemaContractResolver Provider, List<string> Order, Func<Artifact?> Latest, CancellationTokenSource Cancellation, IOrchestrationVersionArtifactSnapshotBuilder Snapshots);

    private static OrchestrationVersionArtifactSnapshotBuilder Builder(
        OrchestrationVersion version, IOrchestrationSchemaBindingSnapshotResolver resolver)
    {
        var triggers = Substitute.For<ITriggerBindingRepository>();
        triggers.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(version.TriggerBindings);
        var variables = Substitute.For<IVariableDefinitionRepository>();
        variables.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(Array.Empty<VariableDefinition>());
        var stages = Substitute.For<IStageRepository>();
        stages.GetAll(version.Id, Arg.Any<CancellationToken>()).Returns(version.StageDefinitions);
        var tasks = Substitute.For<ITaskRepository>();
        // Each fixture stage has a distinct id, so each repository query returns only its own tasks.
        for (var index = 0; index < version.StageDefinitions.Count; index++)
        {
            var stage = version.StageDefinitions[index];
            stage.Id = Id.New();
            tasks.GetAll(stage.Id, Arg.Any<CancellationToken>()).Returns(stage.TaskDefinitions);
        }
        var groups = Substitute.For<IParallelGroupRepository>();
        groups.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ParallelGroupDefinition>());
        var branches = Substitute.For<IBranchRuleRepository>();
        branches.GetAll(Arg.Any<Id>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<BranchRuleDefinition>());
        var compensation = Substitute.For<ICompensationPlanRepository>();
        compensation.GetByVersionId(version.Id, Arg.Any<CancellationToken>()).Returns(version.CompensationPlan);
        return new(triggers, variables, stages, tasks, groups, branches, resolver,
            compensationPlanRepository: compensation);
    }

    private static string PathFor(int location) => location switch
    {
        0 => "TriggerBindings[0].TriggerChannel.Topic",
        1 => "StageDefinitions[0].TaskDefinitions[0].Configuration.Topic",
        2 => "StageDefinitions[0].TaskDefinitions[0].CompensationDefinition.Configuration.Topic",
        3 => "TriggerBindings[0].CompensationDefinition.Configuration.Topic",
        _ => "CompensationPlan.StageDefinitions[0].TaskDefinitions[0].Configuration.Topic"
    };

    private static OrchestrationVersion VersionWithBinding(int location, string topic)
    {
        var version = new OrchestrationVersion
        {
            Checksum = new Checksum("fixture"), CreatedBy = "test", Status = OrchestrationVersionStatus.Draft,
            TriggerBindings = [Trigger(location == 0 ? topic : "Orders.Created")],
            StageDefinitions = [new StageDefinition { Key = "Publish", Name = "Publish", TaskDefinitions = [CreateTask(location == 1 ? topic : "Orders.Publish")] }]
        };
        if (location == 2) version.StageDefinitions[0].TaskDefinitions[0].CompensationDefinition = Compensation(topic);
        if (location == 3) version.TriggerBindings[0].CompensationDefinition = Compensation(topic);
        if (location == 4) version.CompensationPlan = new CompensationPlanDefinition
        {
            StageDefinitions = [new CompensationStageDefinition { Key = "Undo", Name = "Undo", TaskDefinitions = [new CompensationTaskDefinition { Key = "UndoTask", Name = "UndoTask", Configuration = Messaging(topic), Kind = TaskKind.Messaging }] }]
        };
        return version;
    }

    private static TriggerBinding Trigger(string topic) => new() { Key = "Start", IsEnabled = true, TriggerType = TriggerType.Event, TriggerChannel = new EventTriggerChannel { Topic = topic } };
    private static TaskDefinition CreateTask(string topic) => new() { Key = "Send", Name = "Send", IsEnabled = true, Kind = TaskKind.Messaging, Configuration = Messaging(topic) };
    private static MessagingTaskConfiguration Messaging(string topic) => new() { Topic = topic };
    private static CompensationDefinition Compensation(string topic) => new() { CompensationTaskKind = TaskKind.Messaging, Configuration = Messaging(topic) };
}
