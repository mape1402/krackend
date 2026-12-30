namespace Krackend.Sagas.Orchestrations.Tests.Design;

using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using NSubstitute;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;
using RegistrySchemaContractSnapshot = Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot;

public sealed class OrchestrationSchemaBindingSnapshotResolverTests
{
    [Theory]
    [InlineData(false, "valid")]
    [InlineData(true, "valid")]
    [InlineData(false, "missing")]
    [InlineData(true, "missing")]
    [InlineData(false, "wrong-version")]
    [InlineData(true, "wrong-version")]
    [InlineData(false, "wrong-role")]
    [InlineData(true, "wrong-role")]
    [InlineData(false, "unlinked")]
    [InlineData(true, "unlinked")]
    public async Task LinkedHttpRequestFreezesItsExactCommandSchemaEvenWithoutRuntimeValidation(bool compensation, string scenario)
    {
        var binding = CreateBinding("reserve", SchemaContractKind.CommandRequest, strictMode: false);
        binding.IsValidationEnabled = false;
        if (scenario == "wrong-role") binding.ContractKind = SchemaContractKind.CommandResponse;
        var entry = new BackendMapEntry(new(Guid.NewGuid(), "reserve-api", "1.0.0", "inventory"),
            new(Guid.NewGuid(), "sales", "1.0.0", "domain"), new(Guid.NewGuid(), "inventory", "1.0.0", "inventory"))
        {
            RequestCommand = new(Guid.NewGuid(), "reserve", "1.0.0", "inventory")
        };
        if (scenario != "unlinked") binding.BackendMap = new BackendMapBinding("api", entry);
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("api", "reserve-api", "1.0.0", "inventory", Arg.Any<CancellationToken>()).Returns(entry);
        var provider = Substitute.For<ISchemaContractResolver>();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => scenario == "missing"
                ? SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "Missing API request command.")
                : SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
                {
                    Reference = call.Arg<SchemaContractResolutionRequest>().Reference with
                    {
                        ContractVersion = scenario == "wrong-version" ? "2.0.0" : "1.0.0"
                    },
                    SchemaFormat = "JsonSchema", SchemaJson = "{}", ContentHash = "request"
                }));
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(catalog, [lookup]);
        var http = new HttpTaskConfiguration { BaseUrlVariableRef = "inventory-api", RelativePath = "/reserve", Method = "POST", SchemaBinding = binding };
        Task Resolve() => compensation
            ? resolver.ResolveCompensationAsync(new CompensationDefinition { Configuration = http })
            : resolver.ResolveTaskAsync(new TaskDefinition { Key = "reserve", Name = "Reserve", Configuration = http });
        if (scenario == "missing") await Assert.ThrowsAsync<SchemaRegistryException>(Resolve);
        else if (scenario is "wrong-version" or "wrong-role") await Assert.ThrowsAsync<InvalidOperationException>(Resolve);
        else await Resolve();
        if (scenario == "valid")
        {
            Assert.NotNull(binding.Snapshot);
            Assert.Equal("1.0.0", binding.Snapshot.ContractVersion);
            Assert.Equal(SchemaContractKind.CommandRequest, binding.Snapshot.ContractKind);
            Assert.Equal("request", binding.Snapshot.ContentHash);
        }
        else Assert.Null(binding.Snapshot);
        if (scenario == "unlinked") await provider.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public async Task ResolveAsync_WhenProviderResolvesSnapshot_EmbedsSnapshotInBinding()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
            {
                Reference = new SchemaContractReference
                {
                    ProviderId = "provider-001",
                    ProviderKey = "knowl",
                    ContractId = "contract-001",
                    ContractKey = "sales.sale.created",
                    ContractVersion = "1.0.0",
                    Kind = SchemaContractKind.Event
                },
                SchemaFormat = "JsonSchema",
                SchemaJson = """{"type":"object"}""",
                ContentHash = "sales.sale.created.hash",
                SourceArtifactId = "artifact-001",
                ResolvedBy = "knowl",
                ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
            }));
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        var eventChannel = (EventTriggerChannel)version.TriggerBindings[0].TriggerChannel;
        Assert.Equal("sales.sale.created.hash", eventChannel.SchemaBinding.Snapshot.ContentHash);
        Assert.Equal("JsonSchema", eventChannel.SchemaBinding.Snapshot.SchemaFormat);
        Assert.Equal("""{"type":"object"}""", eventChannel.SchemaBinding.Snapshot.SchemaJson);
        Assert.Equal("provider-001", eventChannel.SchemaBinding.Snapshot.RegistryProviderId);
        Assert.Equal("knowl", eventChannel.SchemaBinding.Snapshot.RegistryProviderKey);
        Assert.Equal("contract-001", eventChannel.SchemaBinding.Snapshot.ContractId);
        Assert.Equal("sales.sale.created", eventChannel.SchemaBinding.Snapshot.ContractKey);
        Assert.Equal("1.0.0", eventChannel.SchemaBinding.Snapshot.ContractVersion);
        Assert.Equal("artifact-001", eventChannel.SchemaBinding.Snapshot.SourceArtifactId);
        Assert.Equal("knowl", eventChannel.SchemaBinding.Snapshot.ResolvedBy);
    }

    [Fact]
    public async Task ResolveAsync_WhenBindingAlreadyHasSnapshot_DoesNotResolveAgain()
    {
        var binding = CreateBinding("sales.sale.created", SchemaContractKind.Event);
        binding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.Event,
            ContentHash = "existing.hash"
        };
        var version = CreateVersion(binding);
        var resolver = Substitute.For<ISchemaContractResolver>();
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        Assert.Equal("existing.hash", binding.Snapshot.ContentHash);
        await resolver.DidNotReceive().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "sales.sale.created"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_WhenBindingAlreadyHasMatchingSnapshotMetadata_DoesNotResolveAgain()
    {
        var binding = CreateBinding("sales.sale.created", SchemaContractKind.Event);
        binding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.Event,
            RegistryProviderKey = binding.RegistryProviderKey,
            ContractKey = binding.ContractKey,
            ContractVersion = binding.ContractVersion.ToString(),
            ContentHash = "existing.hash"
        };
        var version = CreateVersion(binding);
        version.StageDefinitions.Clear();
        var resolver = Substitute.For<ISchemaContractResolver>();
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        Assert.Equal("existing.hash", binding.Snapshot.ContentHash);
        await resolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public async Task ResolveAsync_WhenStrictBindingCannotBeResolved_ThrowsSchemaRegistryException()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event, strictMode: true));
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Failed(
                SchemaContractResolutionStatus.NotFound,
                "Contract was not found."));
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        var exception = await Assert.ThrowsAsync<SchemaRegistryException>(
            () => snapshotResolver.ResolveAsync(version));

        Assert.Contains("sales.sale.created", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveAsync_ResolvesCompensationRequestAndResponseBindings()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        var compensationRequest = CreateBinding("inventories.release.request", SchemaContractKind.CommandRequest);
        var compensationResponse = CreateBinding("inventories.release.response", SchemaContractKind.CommandResponse);
        task.CompensationDefinition = new CompensationDefinition
        {
            CompensationTaskKind = TaskKind.Messaging,
            DispatchType = TaskDispatchType.FireAndForget,
            Configuration = new MessagingTaskConfiguration
            {
                Topic = "commands.inventories.release",
                Version = new SemanticVersion(1, 0, 0),
                RequestSchemaBinding = compensationRequest,
                ResponseSchemaBinding = compensationResponse
            }
        };
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
                return SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
                {
                    Reference = reference,
                    SchemaFormat = "ButterMorph",
                    SchemaJson = """{"type":"object"}""",
                    ContentHash = $"{reference.ContractKey}.hash",
                    SourceArtifactId = $"artifact-{reference.ContractKey}",
                    ResolvedBy = "tests",
                    ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
                });
            });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        Assert.Equal("inventories.release.request.hash", compensationRequest.Snapshot!.ContentHash);
        Assert.Equal(SchemaContractKind.CommandRequest, compensationRequest.Snapshot.ContractKind);
        Assert.Equal("inventories.release.response.hash", compensationResponse.Snapshot!.ContentHash);
        Assert.Equal(SchemaContractKind.CommandResponse, compensationResponse.Snapshot.ContractKind);
        await resolver.Received().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "inventories.release.request" &&
                request.Reference.Kind == SchemaContractKind.CommandRequest),
            Arg.Any<CancellationToken>());
        await resolver.Received().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "inventories.release.response" &&
                request.Reference.Kind == SchemaContractKind.CommandResponse),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_WhenMessagingUsesCommandBinding_ExpandsRequestAndResponseSnapshotsFromSameCommand()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        var commandBinding = CreateBinding("inventories.reserve", SchemaContractKind.Command);
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "commands.inventories.reserve",
            Version = new SemanticVersion(1, 0, 0),
            SchemaBinding = commandBinding,
            HasSchemaValidation = true,
            HasResponseValidation = true
        };
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
                return SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
                {
                    Reference = reference,
                    SchemaFormat = "ButterMorph",
                    SchemaJson = """{"type":"object"}""",
                    ContentHash = $"{reference.ContractKey}.{reference.Kind}.hash",
                    SourceArtifactId = $"artifact-{reference.Kind}",
                    ResolvedBy = "tests",
                    ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
                });
            });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.NotNull(messaging.RequestSchemaBinding);
        Assert.NotNull(messaging.ResponseSchemaBinding);
        Assert.Equal(SchemaContractKind.CommandRequest, messaging.RequestSchemaBinding.ContractKind);
        Assert.Equal(SchemaContractKind.CommandResponse, messaging.ResponseSchemaBinding.ContractKind);
        Assert.Equal("inventories.reserve.CommandRequest.hash", messaging.RequestSchemaBinding.Snapshot!.ContentHash);
        Assert.Equal("inventories.reserve.CommandResponse.hash", messaging.ResponseSchemaBinding.Snapshot!.ContentHash);
        await resolver.Received().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "inventories.reserve" &&
                request.Reference.Kind == SchemaContractKind.CommandRequest),
            Arg.Any<CancellationToken>());
        await resolver.Received().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "inventories.reserve" &&
                request.Reference.Kind == SchemaContractKind.CommandResponse),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_WhenCommandRequestSnapshotAlreadyExists_PreservesStoredSideBindingSnapshot()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        version.TriggerBindings.Clear();
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        var commandBinding = CreateBinding("inventories.reserve", SchemaContractKind.Command);
        var requestBinding = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        requestBinding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            RegistryProviderId = requestBinding.RegistryProviderId.ToString(),
            RegistryProviderKey = requestBinding.RegistryProviderKey,
            ContractId = requestBinding.ContractId.ToString(),
            ContractKey = requestBinding.ContractKey,
            ContractVersion = requestBinding.ContractVersion.ToString(),
            SchemaFormat = "ButterMorph",
            SchemaJson = """{"type":"object","properties":{"sku":{"type":"string"}}}""",
            ContentHash = "stored.request.hash",
            SourceArtifactId = "stored-request-artifact",
            ResolvedBy = "knowl",
            ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
        };
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "commands.inventories.reserve",
            Version = new SemanticVersion(1, 0, 0),
            SchemaBinding = commandBinding,
            RequestSchemaBinding = requestBinding,
            HasSchemaValidation = false,
            HasResponseValidation = false
        };
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
                return SchemaContractResolutionResult.Failed(
                    SchemaContractResolutionStatus.NotFound,
                    $"{reference.Kind} was not found.");
            });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.Equal("stored.request.hash", messaging.RequestSchemaBinding.Snapshot!.ContentHash);
        Assert.Equal(SchemaContractKind.CommandRequest, messaging.RequestSchemaBinding.ContractKind);
        await resolver.DidNotReceive().ResolveAsync(
            Arg.Is<SchemaContractResolutionRequest>(request =>
                request.Reference.ContractKey == "inventories.reserve" &&
                request.Reference.Kind == SchemaContractKind.CommandRequest),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PrivateBindingHelpersCoverMismatchAndCommandSnapshotFallbacks()
    {
        var commandBinding = CreateBinding("inventories.reserve", SchemaContractKind.Command);
        commandBinding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            ContentHash = "command.request.hash"
        };
        var matchingSide = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        matchingSide.RegistryProviderKey = commandBinding.RegistryProviderKey;
        matchingSide.ContractVersion = commandBinding.ContractVersion;
        matchingSide.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            ContentHash = "stored.side.hash"
        };
        var wrongKey = CreateBinding("inventories.other", SchemaContractKind.CommandRequest);
        wrongKey.RegistryProviderKey = commandBinding.RegistryProviderKey;
        wrongKey.ContractVersion = commandBinding.ContractVersion;
        var wrongVersion = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        wrongVersion.RegistryProviderKey = commandBinding.RegistryProviderKey;
        wrongVersion.ContractVersion = new SemanticVersion(2, 0, 0);
        var wrongProvider = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        wrongProvider.RegistryProviderKey = "other";
        wrongProvider.ContractVersion = commandBinding.ContractVersion;

        var sideBinding = InvokePrivateStatic<SchemaBinding>(
            "CreateCommandSideBinding",
            commandBinding,
            wrongKey,
            SchemaContractKind.CommandRequest,
            true,
            false);
        var preservedSideBinding = InvokePrivateStatic<SchemaBinding>(
            "CreateCommandSideBinding",
            commandBinding,
            matchingSide,
            SchemaContractKind.CommandRequest,
            true,
            false);
        var commandBindingWithWrongSnapshot = CreateBinding("inventories.reserve", SchemaContractKind.Command);
        commandBindingWithWrongSnapshot.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandResponse,
            ContentHash = "command.response.hash"
        };
        var commandBindingWithoutSnapshot = CreateBinding("inventories.reserve", SchemaContractKind.Command);
        var matchingSideWithWrongSnapshot = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        matchingSideWithWrongSnapshot.RegistryProviderKey = commandBindingWithoutSnapshot.RegistryProviderKey;
        matchingSideWithWrongSnapshot.ContractVersion = commandBindingWithoutSnapshot.ContractVersion;
        matchingSideWithWrongSnapshot.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandResponse,
            ContentHash = "stored.response.hash"
        };
        var unavailableSideBinding = InvokePrivateStatic<SchemaBinding>(
            "CreateCommandSideBinding",
            commandBindingWithWrongSnapshot,
            wrongKey,
            SchemaContractKind.CommandRequest,
            true,
            false);
        var missingSnapshotSideBinding = InvokePrivateStatic<SchemaBinding>(
            "CreateCommandSideBinding",
            commandBindingWithoutSnapshot,
            wrongKey,
            SchemaContractKind.CommandRequest,
            true,
            false);
        var matchingSideWithoutCommandSnapshot = InvokePrivateStatic<SchemaBinding>(
            "CreateCommandSideBinding",
            commandBindingWithoutSnapshot,
            matchingSideWithWrongSnapshot,
            SchemaContractKind.CommandRequest,
            true,
            false);

        Assert.Equal("command.request.hash", sideBinding!.Snapshot!.ContentHash);
        Assert.Equal(matchingSide.Id, preservedSideBinding!.Id);
        Assert.Equal("stored.side.hash", preservedSideBinding.Snapshot!.ContentHash);
        Assert.Null(unavailableSideBinding!.Snapshot);
        Assert.Null(missingSnapshotSideBinding!.Snapshot);
        Assert.Null(matchingSideWithoutCommandSnapshot!.Snapshot);
        Assert.True(InvokePrivateStatic<bool>(
            "IsMatchingCommandSideBinding",
            commandBinding,
            matchingSide,
            SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>(
            "IsMatchingCommandSideBinding",
            commandBinding,
            wrongKey,
            SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>(
            "IsMatchingCommandSideBinding",
            commandBinding,
            wrongVersion,
            SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>(
            "IsMatchingCommandSideBinding",
            commandBinding,
            wrongProvider,
            SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>(
            "IsMatchingCommandSideBinding",
            commandBinding,
            null!,
            SchemaContractKind.CommandRequest));

        var currentBinding = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        currentBinding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandRequest,
            RegistryProviderKey = currentBinding.RegistryProviderKey,
            ContractKey = currentBinding.ContractKey,
            ContractVersion = currentBinding.ContractVersion.ToString(),
            ContentHash = "current.hash"
        };
        var blankHash = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        blankHash.Snapshot = new DesignSchemaContractSnapshot
        {
            ContentHash = " "
        };
        var wrongSnapshotKind = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        wrongSnapshotKind.Snapshot = new DesignSchemaContractSnapshot
        {
            ContractKind = SchemaContractKind.CommandResponse,
            RegistryProviderKey = wrongSnapshotKind.RegistryProviderKey,
            ContractKey = wrongSnapshotKind.ContractKey,
            ContractVersion = wrongSnapshotKind.ContractVersion.ToString(),
            ContentHash = "wrong-kind.hash"
        };

        Assert.True(InvokePrivateStatic<bool>("HasCurrentSnapshot", currentBinding, SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>("HasCurrentSnapshot", blankHash, SchemaContractKind.CommandRequest));
        Assert.False(InvokePrivateStatic<bool>("HasCurrentSnapshot", wrongSnapshotKind, SchemaContractKind.CommandRequest));

        var optionalBinding = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        var requiredBinding = CreateBinding("inventories.reserve", SchemaContractKind.CommandRequest);
        requiredBinding.StrictMode = true;

        Assert.True(InvokePrivateStatic<bool>("MustHaveSnapshot", requiredBinding, SchemaContractResolutionStatus.NotConfigured));
        Assert.True(InvokePrivateStatic<bool>("MustHaveSnapshot", requiredBinding, SchemaContractResolutionStatus.Invalid));
        Assert.True(InvokePrivateStatic<bool>("MustHaveSnapshot", requiredBinding, SchemaContractResolutionStatus.NotFound));
        Assert.True(InvokePrivateStatic<bool>("MustHaveSnapshot", requiredBinding, SchemaContractResolutionStatus.Unavailable));
        Assert.False(InvokePrivateStatic<bool>("MustHaveSnapshot", optionalBinding, SchemaContractResolutionStatus.NotFound));
        Assert.False(InvokePrivateStatic<bool>("MustHaveSnapshot", requiredBinding, SchemaContractResolutionStatus.Resolved));
    }

    [Fact]
    public async Task ResolveAsync_WhenCommandReplyIsMissingAndResponseValidationIsDisabled_KeepsRequestSnapshot()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var task = version.StageDefinitions[0].TaskDefinitions[0];
        task.Configuration = new MessagingTaskConfiguration
        {
            Topic = "commands.inventories.reserve",
            Version = new SemanticVersion(1, 0, 0),
            SchemaBinding = CreateBinding("inventories.reserve", SchemaContractKind.Command),
            HasSchemaValidation = true,
            HasResponseValidation = false
        };
        var resolver = Substitute.For<ISchemaContractResolver>();
        resolver
            .ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var reference = call.Arg<SchemaContractResolutionRequest>().Reference;
                return reference.Kind == SchemaContractKind.CommandResponse
                    ? SchemaContractResolutionResult.Failed(SchemaContractResolutionStatus.NotFound, "Reply artifact was not found.")
                    : SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
                    {
                        Reference = reference,
                        SchemaFormat = "ButterMorph",
                        SchemaJson = """{"type":"object"}""",
                        ContentHash = "request.hash",
                        SourceArtifactId = "request-artifact",
                        ResolvedBy = "tests",
                        ResolvedAtUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z")
                    });
            });
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        await snapshotResolver.ResolveAsync(version);

        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        Assert.Equal("request.hash", messaging.RequestSchemaBinding.Snapshot!.ContentHash);
        Assert.Null(messaging.ResponseSchemaBinding.Snapshot);
    }

    [Fact]
    public async Task ResolveAsync_AllowsOptionalBindingWithoutProviderButRejectsRequiredBindingWithoutProvider()
    {
        var optional = CreateBinding("optional.command", SchemaContractKind.CommandRequest);
        optional.RegistryProviderKey = string.Empty;
        optional.StrictMode = false;
        optional.IsValidationEnabled = false;
        var required = CreateBinding("required.command", SchemaContractKind.CommandRequest);
        required.RegistryProviderKey = string.Empty;
        required.StrictMode = false;
        required.IsValidationEnabled = true;
        var resolver = Substitute.For<ISchemaContractResolver>();
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(resolver);
        var snapshotResolver = new OrchestrationSchemaBindingSnapshotResolver(catalog);

        var optionalVersion = CreateVersion(optional);
        optionalVersion.StageDefinitions.Clear();
        var requiredVersion = CreateVersion(required);
        requiredVersion.StageDefinitions.Clear();

        await snapshotResolver.ResolveAsync(optionalVersion);

        await Assert.ThrowsAsync<SchemaRegistryException>(() => snapshotResolver.ResolveAsync(requiredVersion));
        await resolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }

    [Fact]
    public async Task SchemaContextApplicationServiceLoadsVersionAndDelegatesToBuilder()
    {
        var taskId = Id.New();
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder
            .BuildForTask(version, taskId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = "fulfillment",
                Signature = "signature-1",
                TaskKey = "inventories.reserve"
            });
        var service = new OrchestrationSchemaContextApplicationService(repository, builder);

        var context = await service.GetForTask(new GetTaskSchemaContextQuery(version.Id.ToString(), taskId.ToString()));

        Assert.Equal("inventories.reserve", context.TaskKey);
        await repository.Received(1).GetById(version.Id, Arg.Any<CancellationToken>());
        await builder.Received(1).BuildForTask(version, taskId, Arg.Any<CancellationToken>());
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForTask(null!));
    }

    [Fact]
    public async Task SchemaContextApplicationServiceDoesNotResolveSnapshotsWhenBuildingContext()
    {
        var taskId = Id.New();
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var snapshotResolver = Substitute.For<IOrchestrationSchemaBindingSnapshotResolver>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder
            .BuildForTask(version, taskId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = "fulfillment",
                Signature = "signature-1",
                TaskKey = "inventories.reserve"
            });
        var service = new OrchestrationSchemaContextApplicationService(repository, builder, snapshotResolver);

        var context = await service.GetForTask(new GetTaskSchemaContextQuery(version.Id.ToString(), taskId.ToString()));

        Assert.Equal("inventories.reserve", context.TaskKey);
        await snapshotResolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
        await snapshotResolver.DidNotReceiveWithAnyArgs().ResolveTaskAsync(default!, default);
        await snapshotResolver.DidNotReceiveWithAnyArgs().ResolveTriggerAsync(default!, default);
        await builder.Received(1).BuildForTask(version, taskId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SchemaContextApplicationServiceLoadsCompleteVersionGraphBeforeBuildingContext()
    {
        var completeVersion = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var versionShell = new OrchestrationVersion
        {
            Id = completeVersion.Id,
            OrchestrationDefinitionId = completeVersion.OrchestrationDefinitionId,
            Version = completeVersion.Version,
            Status = completeVersion.Status,
            Checksum = completeVersion.Checksum,
            CreatedBy = completeVersion.CreatedBy,
            CreatedOnUtc = completeVersion.CreatedOnUtc
        };
        var stage = completeVersion.StageDefinitions.Single();
        var task = stage.TaskDefinitions.Single();
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var stageRepository = Substitute.For<IStageRepository>();
        var triggerBindingRepository = Substitute.For<ITriggerBindingRepository>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(completeVersion.Id, Arg.Any<CancellationToken>()).Returns(versionShell);
        triggerBindingRepository.GetAll(completeVersion.Id, Arg.Any<CancellationToken>()).Returns(completeVersion.TriggerBindings);
        stageRepository.GetAll(completeVersion.Id, Arg.Any<CancellationToken>()).Returns([stage]);
        stageRepository.GetById(stage.Id, Arg.Any<CancellationToken>()).Returns(stage);
        builder
            .BuildForTask(
                Arg.Is<OrchestrationVersion>(version =>
                    version.TriggerBindings.Count == 1 &&
                    version.StageDefinitions.Count == 1 &&
                    version.StageDefinitions[0].TaskDefinitions.Count == 1),
                task.Id,
                Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = completeVersion.Id.ToString(),
                OrchestrationVersion = completeVersion.Version.ToString(),
                StageKey = stage.Key,
                Signature = "signature-1",
                TaskKey = task.Key
            });
        var service = new OrchestrationSchemaContextApplicationService(
            repository,
            builder,
            stageRepository: stageRepository,
            triggerBindingRepository: triggerBindingRepository);

        var context = await service.GetForTask(new GetTaskSchemaContextQuery(completeVersion.Id.ToString(), task.Id.ToString()));

        Assert.Equal(task.Key, context.TaskKey);
        await triggerBindingRepository.Received(1).GetAll(completeVersion.Id, Arg.Any<CancellationToken>());
        await stageRepository.Received(1).GetAll(completeVersion.Id, Arg.Any<CancellationToken>());
        await stageRepository.Received(1).GetById(stage.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SchemaContextApplicationServiceDelegatesStageAndCompensationContexts()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var stage = version.StageDefinitions.Single();
        var task = stage.TaskDefinitions.Single();
        var trigger = version.TriggerBindings.Single();
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        builder
            .BuildForStage(version, stage.Id, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = stage.Key,
                TaskKey = string.Empty,
                Signature = "stage"
            });
        builder
            .BuildForTaskCompensation(version, task.Id, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = stage.Key,
                TaskKey = task.Key,
                Signature = "task-compensation"
            });
        builder
            .BuildForTriggerCompensation(version, trigger.Id, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = string.Empty,
                TaskKey = trigger.Key,
                Signature = "trigger-compensation"
            });
        var service = new OrchestrationSchemaContextApplicationService(repository, builder);

        var stageContext = await service.GetForStage(new GetStageSchemaContextQuery(version.Id.ToString(), stage.Id.ToString()));
        var taskCompensationContext = await service.GetForTaskCompensation(
            new GetTaskCompensationSchemaContextQuery(version.Id.ToString(), task.Id.ToString()));
        var triggerCompensationContext = await service.GetForTriggerCompensation(
            new GetTriggerCompensationSchemaContextQuery(version.Id.ToString(), trigger.Id.ToString()));

        Assert.Equal("stage", stageContext.Signature);
        Assert.Equal("task-compensation", taskCompensationContext.Signature);
        Assert.Equal("trigger-compensation", triggerCompensationContext.Signature);
        await builder.Received(1).BuildForStage(version, stage.Id, Arg.Any<CancellationToken>());
        await builder.Received(1).BuildForTaskCompensation(version, task.Id, Arg.Any<CancellationToken>());
        await builder.Received(1).BuildForTriggerCompensation(version, trigger.Id, Arg.Any<CancellationToken>());
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForStage(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForTaskCompensation(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForTriggerCompensation(null!));
    }

    [Fact]
    public async Task SchemaContextApplicationServiceDelegatesIndependentCompensationPlanContexts()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var plan = new CompensationPlanDefinition
        {
            Id = Id.New(),
            OrchestrationVersionId = version.Id
        };
        var stageId = Id.New();
        var taskId = Id.New();
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var compensationPlans = Substitute.For<ICompensationPlanRepository>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        compensationPlans.GetByVersionId(version.Id, Arg.Any<CancellationToken>()).Returns(plan);
        builder.BuildForCompensationPlanTask(version, plan, taskId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = "rollback",
                TaskKey = "refund",
                Signature = "task-plan"
            });
        builder.BuildForCompensationPlanStage(version, plan, stageId, Arg.Any<CancellationToken>())
            .Returns(new OrchestrationSchemaContext
            {
                OrchestrationVersionId = version.Id.ToString(),
                OrchestrationVersion = version.Version.ToString(),
                StageKey = "rollback",
                TaskKey = string.Empty,
                Signature = "stage-plan"
            });
        var service = new OrchestrationSchemaContextApplicationService(
            repository,
            builder,
            compensationPlanRepository: compensationPlans);

        var taskContext = await service.GetForCompensationPlanTask(
            new GetCompensationPlanTaskSchemaContextQuery(version.Id.ToString(), taskId.ToString()));
        var stageContext = await service.GetForCompensationPlanStage(
            new GetCompensationPlanStageSchemaContextQuery(version.Id.ToString(), stageId.ToString()));

        Assert.Equal("task-plan", taskContext.Signature);
        Assert.Equal("stage-plan", stageContext.Signature);
        await compensationPlans.Received(2).GetByVersionId(version.Id, Arg.Any<CancellationToken>());
        await builder.Received(1).BuildForCompensationPlanTask(
            version, plan, taskId, Arg.Any<CancellationToken>());
        await builder.Received(1).BuildForCompensationPlanStage(
            version, plan, stageId, Arg.Any<CancellationToken>());
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForCompensationPlanTask(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetForCompensationPlanStage(null!));
    }

    [Fact]
    public async Task SchemaContextApplicationServiceRequiresConfiguredAndExistingCompensationPlan()
    {
        var version = CreateVersion(CreateBinding("sales.sale.created", SchemaContractKind.Event));
        var stageId = Id.New();
        var taskId = Id.New();
        var repository = Substitute.For<IOrchestrationVersionRepository>();
        var builder = Substitute.For<IOrchestrationSchemaContextBuilder>();
        repository.GetById(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        var withoutStorage = new OrchestrationSchemaContextApplicationService(repository, builder);

        await Assert.ThrowsAsync<InvalidOperationException>(() => withoutStorage.GetForCompensationPlanTask(
            new GetCompensationPlanTaskSchemaContextQuery(version.Id.ToString(), taskId.ToString())));
        await Assert.ThrowsAsync<InvalidOperationException>(() => withoutStorage.GetForCompensationPlanStage(
            new GetCompensationPlanStageSchemaContextQuery(version.Id.ToString(), stageId.ToString())));

        var compensationPlans = Substitute.For<ICompensationPlanRepository>();
        compensationPlans.GetByVersionId(version.Id, Arg.Any<CancellationToken>())
            .Returns((CompensationPlanDefinition)null!);
        var withoutPlan = new OrchestrationSchemaContextApplicationService(
            repository,
            builder,
            compensationPlanRepository: compensationPlans);

        await Assert.ThrowsAsync<InvalidOperationException>(() => withoutPlan.GetForCompensationPlanTask(
            new GetCompensationPlanTaskSchemaContextQuery(version.Id.ToString(), taskId.ToString())));
        await Assert.ThrowsAsync<InvalidOperationException>(() => withoutPlan.GetForCompensationPlanStage(
            new GetCompensationPlanStageSchemaContextQuery(version.Id.ToString(), stageId.ToString())));
        await builder.DidNotReceiveWithAnyArgs().BuildForCompensationPlanTask(default!, default!, default, default);
        await builder.DidNotReceiveWithAnyArgs().BuildForCompensationPlanStage(default!, default!, default, default);
    }

    [Fact]
    public async Task CachedTriggerSnapshotCannotBypassInventoryDriftChecks()
    {
        var binding = CreateBinding("placed", SchemaContractKind.Event);
        binding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContentHash = "cached",
            ContractKind = SchemaContractKind.Event,
            ContractKey = binding.ContractKey,
            ContractVersion = binding.ContractVersion.ToString(),
            RegistryProviderKey = binding.RegistryProviderKey
        };
        var target = new BackendMapVersion(Guid.NewGuid(), "placed", binding.ContractVersion.ToString(), "team");
        var context = new BackendMapVersion(Guid.NewGuid(), "sales", "1", "domain");
        binding.BackendMap = new BackendMapBinding("event", new BackendMapEntry(target, context, null));
        var trigger = Assert.Single(CreateVersion(binding).TriggerBindings);
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("event", target.Key, target.Version, target.OwnerTeam, Arg.Any<CancellationToken>())
            .Returns(binding.BackendMap.Entry, binding.BackendMap.Entry with { Context = context with { Id = Guid.NewGuid() } });
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(catalog, [lookup]);
        await resolver.ResolveTriggerAsync(trigger);
        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTriggerAsync(trigger));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new OrchestrationSchemaBindingSnapshotResolver(catalog).ResolveTriggerAsync(trigger));
    }

    [Theory]
    [InlineData("", "", SchemaContractKind.Unspecified, "")]
    [InlineData("Placed", "1.0.0", SchemaContractKind.Event, "snapshot")]
    [InlineData("placed", "2.0.0", SchemaContractKind.Event, "snapshot")]
    [InlineData("placed", "1.0.0", SchemaContractKind.CommandResponse, "snapshot")]
    [InlineData("placed", "1.0.0", SchemaContractKind.Event, "other")]
    public async Task LinkedTriggerRejectsStaleOrUnidentifiedSnapshot(
        string key, string version, SchemaContractKind kind, string provider)
    {
        var binding = CreateBinding("placed", SchemaContractKind.Event);
        binding.Snapshot = new DesignSchemaContractSnapshot
        {
            ContentHash = "cached", ContractKind = kind, ContractKey = key,
            ContractVersion = version, RegistryProviderKey = provider
        };
        var target = new BackendMapVersion(Guid.NewGuid(), "placed", binding.ContractVersion.ToString(), "team");
        var context = new BackendMapVersion(Guid.NewGuid(), "sales", "1", "domain");
        var entry = new BackendMapEntry(target, context, null);
        binding.BackendMap = new BackendMapBinding("event", entry);
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("event", target.Key, target.Version, target.OwnerTeam, Arg.Any<CancellationToken>()).Returns(entry);
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>(), [lookup]);
        var trigger = Assert.Single(CreateVersion(binding).TriggerBindings);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTriggerAsync(trigger));
        Assert.Contains("schema snapshot", failure.Message);
    }

    [Fact]
    public async Task LinkedTriggerDoesNotStoreAnotherVersionReturnedByProvider()
    {
        var binding = CreateBinding("placed", SchemaContractKind.Event);
        var target = new BackendMapVersion(Guid.NewGuid(), "placed", binding.ContractVersion.ToString(), "team");
        var entry = new BackendMapEntry(target, new BackendMapVersion(Guid.NewGuid(), "sales", "1", "domain"), null);
        binding.BackendMap = new BackendMapBinding("event", entry);
        var lookup = Substitute.For<IBackendMapLookup>();
        lookup.FindAsync("event", target.Key, target.Version, target.OwnerTeam, Arg.Any<CancellationToken>()).Returns(entry);
        var provider = Substitute.For<ISchemaContractResolver>();
        provider.ResolveAsync(Arg.Any<SchemaContractResolutionRequest>(), Arg.Any<CancellationToken>())
            .Returns(SchemaContractResolutionResult.Resolved(new RegistrySchemaContractSnapshot
            {
                Reference = new SchemaContractReference
                {
                    ProviderId = binding.RegistryProviderId.ToString(), ContractId = binding.ContractId.ToString(),
                    ProviderKey = binding.RegistryProviderKey, ContractKey = target.Key,
                    ContractVersion = "2.0.0", Kind = SchemaContractKind.Event
                },
                SchemaFormat = "JsonSchema", SchemaJson = "{}", ContentHash = "new",
                SourceArtifactId = "artifact", ResolvedBy = "snapshot", ResolvedAtUtc = DateTimeOffset.UtcNow
            }));
        var catalog = Substitute.For<ISchemaContractResolverCatalog>();
        catalog.GetResolver(Arg.Any<SchemaContractReference>()).Returns(provider);
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(catalog, [lookup]);
        var trigger = Assert.Single(CreateVersion(binding).TriggerBindings);
        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTriggerAsync(trigger));
        Assert.Null(binding.Snapshot);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportedCommandSidesAreRecheckedWhenPrimaryIsUnlinked(bool request)
    {
        var version = CreateVersion(CreateBinding("placed", SchemaContractKind.Event));
        var task = Assert.Single(Assert.Single(version.StageDefinitions).TaskDefinitions);
        var messaging = Assert.IsType<MessagingTaskConfiguration>(task.Configuration);
        var side = CreateBinding("reserve", request ? SchemaContractKind.CommandRequest : SchemaContractKind.CommandResponse);
        var target = new BackendMapVersion(Guid.NewGuid(), side.ContractKey, side.ContractVersion.ToString(), "inventory");
        var context = new BackendMapVersion(Guid.NewGuid(), "sales", "1", "domain");
        side.BackendMap = new BackendMapBinding("command", new BackendMapEntry(target, context, null));
        if (request) messaging.RequestSchemaBinding = side;
        else messaging.ResponseSchemaBinding = side;
        var resolver = new OrchestrationSchemaBindingSnapshotResolver(Substitute.For<ISchemaContractResolverCatalog>());
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTaskAsync(task));
        Assert.Contains("map provider", failure.Message);
    }

    private static OrchestrationVersion CreateVersion(SchemaBinding triggerBinding)
    {
        var versionId = Id.New();
        var stageId = Id.New();
        var taskId = Id.New();

        return new OrchestrationVersion
        {
            Id = versionId,
            OrchestrationDefinitionId = Id.New(),
            Version = new SemanticVersion(1, 0, 0),
            Status = OrchestrationVersionStatus.Approved,
            Checksum = new Checksum("snapshot-resolver"),
            CreatedBy = "tests",
            CreatedOnUtc = DateTime.UtcNow,
            TriggerBindings =
            [
                new TriggerBinding
                {
                    Id = Id.New(),
                    OrchestrationVersionId = versionId,
                    Key = "sale-created",
                    TriggerType = TriggerType.Event,
                    IsEnabled = true,
                    TriggerChannel = new EventTriggerChannel
                    {
                        Topic = "events.sales.sale.created",
                        Version = new SemanticVersion(1, 0, 0),
                        SchemaBinding = triggerBinding
                    }
                }
            ],
            StageDefinitions =
            [
                new StageDefinition
                {
                    Id = stageId,
                    OrchestrationVersionId = versionId,
                    Key = "fulfillment",
                    Name = "Fulfillment",
                    Order = 1,
                    TaskDefinitions =
                    [
                        new TaskDefinition
                        {
                            Id = taskId,
                            StageDefinitionId = stageId,
                            Key = "inventories.reserve",
                            Name = "Reserve inventory",
                            Order = 1,
                            Kind = TaskKind.Messaging,
                            IsEnabled = true,
                            Configuration = new MessagingTaskConfiguration
                            {
                                Topic = "commands.inventories.reserve",
                                Version = new SemanticVersion(1, 0, 0),
                                RequestSchemaBinding = CreateBinding("inventories.reserve.request", SchemaContractKind.CommandRequest),
                                ResponseSchemaBinding = CreateBinding("inventories.reserve.response", SchemaContractKind.CommandResponse)
                            }
                        }
                    ]
                }
            ]
        };
    }

    private static SchemaBinding CreateBinding(
        string contractKey,
        SchemaContractKind contractKind,
        bool strictMode = false)
        => new()
        {
            Id = Id.New(),
            ElementType = ElementType.Task,
            ElementId = Id.New(),
            ContractId = Id.New(),
            ContractKey = contractKey,
            ContractVersion = new SemanticVersion(1, 0, 0),
            RegistryProviderId = Id.New(),
            RegistryProviderKey = "snapshot",
            ContractKind = contractKind,
            StrictMode = strictMode,
            IsValidationEnabled = strictMode
        };

    private static T? InvokePrivateStatic<T>(string methodName, params object?[] args)
    {
        var method = Assert.Single(typeof(OrchestrationSchemaBindingSnapshotResolver)
            .GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(candidate => candidate.Name == methodName && candidate.GetParameters().Length == args.Length));
        return (T?)method.Invoke(null, args);
    }
}
