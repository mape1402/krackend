using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;
using RegistrySchemaContractSnapshot = Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Default schema binding snapshot resolver used during artifact publication.
/// </summary>
public sealed class OrchestrationSchemaBindingSnapshotResolver : IOrchestrationSchemaBindingSnapshotResolver
{
    private readonly ISchemaContractResolverCatalog _resolverCatalog;

    private readonly IBackendMapLookup[] _maps;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationSchemaBindingSnapshotResolver"/> class.
    /// </summary>
    /// <param name="resolverCatalog">Schema resolver catalog.</param>
    public OrchestrationSchemaBindingSnapshotResolver(ISchemaContractResolverCatalog resolverCatalog)
        : this(resolverCatalog, []) { }

    /// <summary>Resolves linked nodes against the configured inventory during Review.</summary>
    public OrchestrationSchemaBindingSnapshotResolver(ISchemaContractResolverCatalog resolverCatalog,
        IEnumerable<IBackendMapLookup> maps)
    {
        _maps = maps.ToArray();
        ArgumentNullException.ThrowIfNull(resolverCatalog);
        _resolverCatalog = resolverCatalog;
    }

    /// <inheritdoc />
    public async Task ResolveAsync(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        foreach (var trigger in version.TriggerBindings.Where(x => x.IsEnabled))
        {
            await ResolveTriggerAsync(trigger, cancellationToken);
        }

        foreach (var stage in version.StageDefinitions)
        {
            foreach (var task in stage.TaskDefinitions.Where(x => x.IsEnabled))
            {
                await ResolveTaskAsync(task, cancellationToken);
                await ResolveCompensationAsync(task.CompensationDefinition, cancellationToken);
            }
        }

        if (version.TriggerPathGraph is not null)
            await ResolveGraphAsync(version, cancellationToken);
    }

    private async Task ResolveGraphAsync(OrchestrationVersion version, CancellationToken cancellationToken)
    {
        var graph = version.TriggerPathGraph;
        var gates = version.NormalizationGates?.ToArray();
        var switches = version.SwitchGates?.ToArray();
        var joins = graph.Joins?.ToArray();
        for (var i = 0; i < (gates?.Length ?? 0); i++)
        {
            var gate = gates[i] ?? throw new ArgumentException("Missing normalization gate.");
            gate.Validate();
            var inputs = gate.Inputs.ToArray();
            for (var k = 0; k < inputs.Length; k++)
                inputs[k] = inputs[k] with { InputSchema = await FreezeAsync(inputs[k].InputSchema, cancellationToken) };
            gates[i] = gate with { Inputs = inputs, CanonicalOutput = await FreezeAsync(gate.CanonicalOutput, cancellationToken) };
        }
        for (var i = 0; i < (switches?.Length ?? 0); i++)
        {
            var branch = switches[i] ?? throw new ArgumentException("Missing switch gate.");
            branch.Validate();
            var options = branch.Options.ToArray();
            for (var k = 0; k < options.Length; k++)
                options[k] = options[k] with { PayloadSchema = await FreezeAsync(options[k].PayloadSchema, cancellationToken) };
            switches[i] = branch with { Options = options };
        }
        for (var i = 0; i < (joins?.Length ?? 0); i++)
        {
            var join = joins[i] ?? throw new ArgumentException("Missing join.");
            joins[i] = join with { CanonicalPayload = await FreezeAsync(join.CanonicalPayload, cancellationToken) };
        }

        var entries = graph.CallableEntries?.ToArray();
        for (var i = 0; i < (entries?.Length ?? 0); i++)
        {
            var entry = entries[i] ?? throw new ArgumentException("Missing callable entry.");
            if ((entry.Request?.BackendMap is not null && entry.Request.ContractKind != SchemaContractKind.CommandRequest) ||
                (entry.Result?.BackendMap is not null && entry.Result.ContractKind != SchemaContractKind.CommandResponse))
                throw new InvalidOperationException("The linked child entry has an incorrect command role.");
            entries[i] = entry with
            {
                Request = await FreezeAsync(entry.Request, cancellationToken),
                Result = await FreezeAsync(entry.Result, cancellationToken)
            };
        }
        // Do not expose a partly resolved graph if a later binding cannot be frozen.
        version.NormalizationGates = gates;
        version.SwitchGates = switches;
        version.TriggerPathGraph = graph with { Joins = joins, CallableEntries = entries };
    }

    private async Task<SchemaBindingArtifact> FreezeAsync(SchemaBindingArtifact binding, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (binding is null) throw new ArgumentException("Missing graph schema binding.");
        if (binding.BackendMap is { } link)
            await link.ValidateAsync(_maps, GraphInventoryEdit.InventoryKind(binding.ContractKind), binding.ContractKey,
                binding.ContractVersion.ToString(), cancellationToken);
        if (binding.Snapshot is null)
        {
            var draft = new SchemaBinding
            {
                BackendMap = binding.BackendMap, Id = binding.Id, ElementId = binding.ElementId, ElementType = binding.ElementType,
                ContractId = binding.ContractId, ContractKey = binding.ContractKey, ContractVersion = binding.ContractVersion,
                ContractKind = binding.ContractKind, RegistryProviderId = binding.RegistryProviderId,
                RegistryProviderKey = binding.RegistryProviderKey, StrictMode = true, IsValidationEnabled = true
            };
            await ResolveBindingAsync(draft, binding.ContractKind, cancellationToken);
            binding = binding with { Snapshot = OrchestrationArtifactPayloadFactory.MapSchemaBinding(draft, true).Snapshot };
        }
        var snapshot = binding.Snapshot;
        if (!NormalizationGateArtifact.HasIdentity(snapshot) ||
            (binding.BackendMap is not null && (snapshot.ContractKind != binding.ContractKind || snapshot.ContractKey != binding.ContractKey)) ||
            !string.Equals(snapshot.ContractKey, binding.ContractKey, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(snapshot.RegistryProviderKey, binding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) ||
            snapshot.ContractVersion != binding.ContractVersion.ToString())
            throw new SchemaRegistryException($"Graph binding {binding.Id} requires a current snapshot of {binding.ContractKey} {binding.ContractVersion}.");
        return binding;
    }

    /// <inheritdoc />
    public async Task ResolveTriggerAsync(
        TriggerBinding trigger,
        CancellationToken cancellationToken = default)
    {
        if (trigger.TriggerChannel is EventTriggerChannel eventChannel)
        {
            await ValidateMapAsync(eventChannel.SchemaBinding, "event", cancellationToken);
            await ResolveBindingAsync(
                eventChannel.SchemaBinding,
                SchemaContractKind.Event,
                cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task ResolveTaskAsync(
        TaskDefinition task,
        CancellationToken cancellationToken = default)
    {
        if (task.Configuration is HttpTaskConfiguration http)
        {
            await ResolveHttpAsync(http, cancellationToken);
            return;
        }

        if (task.Configuration is not MessagingTaskConfiguration messaging)
        {
            return;
        }

        await ValidateMessagingMapAsync(messaging, cancellationToken);
        if (IsCommandReference(messaging.SchemaBinding))
        {
            await ResolveCommandReferenceAsync(messaging, cancellationToken);
            return;
        }

        await ResolveBindingAsync(
            messaging.RequestSchemaBinding ?? messaging.SchemaBinding,
            SchemaContractKind.CommandRequest,
            cancellationToken);
        await ResolveBindingAsync(
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task ResolveCompensationAsync(
        CompensationDefinition compensation,
        CancellationToken cancellationToken = default)
    {
        if (compensation?.Configuration is HttpTaskConfiguration http)
        {
            await ResolveHttpAsync(http, cancellationToken);
            return;
        }

        if (compensation?.Configuration is not MessagingTaskConfiguration messaging)
        {
            return;
        }

        await ValidateMessagingMapAsync(messaging, cancellationToken);
        if (IsCommandReference(messaging.SchemaBinding))
        {
            await ResolveCommandReferenceAsync(messaging, cancellationToken);
            return;
        }

        await ResolveBindingAsync(
            messaging.RequestSchemaBinding ?? messaging.SchemaBinding,
            SchemaContractKind.CommandRequest,
            cancellationToken);
        await ResolveBindingAsync(
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            cancellationToken);
    }

    private async Task ResolveHttpAsync(HttpTaskConfiguration http, CancellationToken cancellationToken)
    {
        await ValidateMapAsync(http.SchemaBinding, "api", cancellationToken);
        var binding = http.SchemaBinding;
        if (binding?.BackendMap is null) return;
        if (binding.ContractKind != SchemaContractKind.CommandRequest)
            throw new InvalidOperationException("A linked API operation requires a command request contract.");
        await ResolveBindingAsync(binding, SchemaContractKind.CommandRequest, cancellationToken);
        if (binding.Snapshot is null)
            throw new SchemaRegistryException("The linked API request contract could not be resolved.");
    }

    private async Task ValidateMessagingMapAsync(MessagingTaskConfiguration messaging, CancellationToken cancellationToken)
    {
        var primary = messaging.SchemaBinding;
        await ValidateMapAsync(primary, "command", cancellationToken);
        foreach (var side in new[] { messaging.RequestSchemaBinding, messaging.ResponseSchemaBinding })
        {
            if (side?.BackendMap is null) continue;
            if (IsCommandReference(primary) && primary.BackendMap != side.BackendMap)
                throw new InvalidOperationException("The command and its payload have inconsistent inventory links.");
            if (primary is not null && side.BackendMap == primary.BackendMap && side.ContractKey == primary.ContractKey &&
                side.ContractVersion.ToString() == primary.ContractVersion.ToString()) continue;
            await ValidateMapAsync(side, "command", cancellationToken);
        }
    }

    private Task ValidateMapAsync(SchemaBinding binding, string kind, CancellationToken cancellationToken)
        => binding?.BackendMap is { } map
            ? map.ValidateAsync(_maps, kind, binding.ContractKey, binding.ContractVersion.ToString(), cancellationToken)
            : Task.CompletedTask;

    private async Task ResolveCommandReferenceAsync(
        MessagingTaskConfiguration messaging,
        CancellationToken cancellationToken)
    {
        var commandBinding = messaging.SchemaBinding;
        messaging.RequestSchemaBinding = CreateCommandSideBinding(
            commandBinding,
            messaging.RequestSchemaBinding,
            SchemaContractKind.CommandRequest,
            commandBinding.IsValidationEnabled || messaging.HasRequestValidation || messaging.HasSchemaValidation,
            commandBinding.StrictMode);
        messaging.ResponseSchemaBinding = CreateCommandSideBinding(
            commandBinding,
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            messaging.HasResponseValidation,
            messaging.HasResponseValidation && commandBinding.StrictMode);

        await ResolveBindingAsync(
            messaging.RequestSchemaBinding,
            SchemaContractKind.CommandRequest,
            cancellationToken);
        await ResolveBindingAsync(
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            cancellationToken);
    }

    private async Task ResolveBindingAsync(
        SchemaBinding binding,
        SchemaContractKind contractKind,
        CancellationToken cancellationToken)
    {
        if (binding is null)
        {
            return;
        }

        var effectiveKind = contractKind == SchemaContractKind.Unspecified ? binding.ContractKind : contractKind;
        ValidateLinkedSnapshot(binding, binding.Snapshot, effectiveKind);
        if (HasCurrentSnapshot(binding, effectiveKind))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(binding.RegistryProviderKey))
        {
            if (binding.StrictMode || binding.IsValidationEnabled)
            {
                throw new SchemaRegistryException(
                    $"Schema contract '{binding.ContractKey}' v{binding.ContractVersion} does not define a schema registry provider key.");
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(binding.ContractKey))
        {
            return;
        }

        var reference = new SchemaContractReference
        {
            ProviderId = binding.RegistryProviderId.ToString(),
            ProviderKey = binding.RegistryProviderKey,
            ContractId = binding.ContractId.ToString(),
            ContractKey = binding.ContractKey,
            ContractVersion = binding.ContractVersion.ToString(),
            Kind = effectiveKind,
            StrictMode = binding.StrictMode,
            IsValidationEnabled = binding.IsValidationEnabled
        };
        var resolver = _resolverCatalog.GetResolver(reference);
        var result = await resolver.ResolveAsync(
            new SchemaContractResolutionRequest
            {
                Reference = reference,
                RequireRemoteResolution = binding.StrictMode || binding.IsValidationEnabled
            },
            cancellationToken);

        if (result is null)
        {
            return;
        }

        if (result.Status == SchemaContractResolutionStatus.Resolved && result.Snapshot is not null)
        {
            var resolved = MapSnapshot(result.Snapshot);
            ValidateLinkedSnapshot(binding, resolved, effectiveKind);
            binding.Snapshot = resolved;
            return;
        }

        if (MustHaveSnapshot(binding, result.Status))
        {
            throw new SchemaRegistryException(
                $"Schema contract '{binding.ContractKey}' v{binding.ContractVersion} could not be resolved: {result.Message}");
        }
    }

    private static bool IsCommandReference(SchemaBinding binding)
        => binding is not null &&
            binding.ContractKind == SchemaContractKind.Command &&
            !string.IsNullOrWhiteSpace(binding.ContractKey);

    private static SchemaBinding CreateCommandSideBinding(
        SchemaBinding commandBinding,
        SchemaBinding existingSideBinding,
        SchemaContractKind contractKind,
        bool isValidationEnabled,
        bool strictMode)
    {
        var source = IsMatchingCommandSideBinding(commandBinding, existingSideBinding, contractKind)
            ? existingSideBinding
            : commandBinding;

        return new()
        {
            Id = source.Id,
            ElementType = source.ElementType,
            ElementId = source.ElementId,
            ContractId = source.ContractId,
            BackendMap = commandBinding.BackendMap,
            ContractKey = source.ContractKey,
            ContractVersion = source.ContractVersion,
            RegistryProviderId = source.RegistryProviderId,
            RegistryProviderKey = source.RegistryProviderKey,
            ContractKind = contractKind,
            StrictMode = strictMode,
            IsValidationEnabled = isValidationEnabled,
            Snapshot = GetSnapshot(source, contractKind) ?? GetSnapshot(commandBinding, contractKind)
        };
    }

    private static DesignSchemaContractSnapshot GetSnapshot(
        SchemaBinding binding,
        SchemaContractKind contractKind)
    {
        var snapshot = binding.Snapshot;
        return snapshot is not null && snapshot.ContractKind == contractKind
            ? snapshot
            : null;
    }

    private static bool IsMatchingCommandSideBinding(
        SchemaBinding commandBinding,
        SchemaBinding existingSideBinding,
        SchemaContractKind contractKind)
    {
        if (existingSideBinding is null ||
            existingSideBinding.ContractKind != contractKind)
        {
            return false;
        }

        return string.Equals(existingSideBinding.ContractKey, commandBinding.ContractKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(existingSideBinding.ContractVersion.ToString(), commandBinding.ContractVersion.ToString(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(existingSideBinding.RegistryProviderKey, commandBinding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase);
    }

    // Legacy hash-only snapshots cannot establish the identity of a pinned inventory contract.
    private static void ValidateLinkedSnapshot(
        SchemaBinding binding,
        DesignSchemaContractSnapshot snapshot,
        SchemaContractKind expectedKind)
    {
        if (binding?.BackendMap is null || snapshot is null) return;

        if (snapshot.ContractKind != expectedKind ||
            !string.Equals(snapshot.ContractKey, binding.ContractKey, StringComparison.Ordinal) ||
            !string.Equals(snapshot.ContractVersion, binding.ContractVersion.ToString(), StringComparison.Ordinal) ||
            !string.Equals(snapshot.RegistryProviderKey, binding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(snapshot.ContentHash))
            throw new InvalidOperationException("The schema snapshot does not match the linked contract. Refresh the schema before Review.");
    }

    private static bool HasCurrentSnapshot(SchemaBinding binding, SchemaContractKind contractKind)
    {
        var snapshot = binding.Snapshot;
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.ContentHash))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(snapshot.RegistryProviderKey) &&
            string.IsNullOrWhiteSpace(snapshot.ContractKey) &&
            string.IsNullOrWhiteSpace(snapshot.ContractVersion))
        {
            return true;
        }

        return snapshot.ContractKind == contractKind &&
            string.Equals(snapshot.RegistryProviderKey, binding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(snapshot.ContractKey, binding.ContractKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(snapshot.ContractVersion, binding.ContractVersion.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool MustHaveSnapshot(
        SchemaBinding binding,
        SchemaContractResolutionStatus status)
        => (status is SchemaContractResolutionStatus.NotConfigured or SchemaContractResolutionStatus.Invalid or SchemaContractResolutionStatus.NotFound or SchemaContractResolutionStatus.Unavailable) &&
            (binding.StrictMode || binding.IsValidationEnabled);

    private static DesignSchemaContractSnapshot MapSnapshot(RegistrySchemaContractSnapshot snapshot)
        => new()
        {
            ContractKind = snapshot.Reference.Kind,
            RegistryProviderId = snapshot.Reference.ProviderId,
            RegistryProviderKey = snapshot.Reference.ProviderKey,
            ContractId = snapshot.Reference.ContractId,
            ContractKey = snapshot.Reference.ContractKey,
            ContractVersion = snapshot.Reference.ContractVersion,
            SchemaFormat = snapshot.SchemaFormat,
            SchemaJson = snapshot.SchemaJson,
            ContentHash = snapshot.ContentHash,
            SourceArtifactId = snapshot.SourceArtifactId,
            ResolvedBy = snapshot.ResolvedBy,
            ResolvedAtUtc = snapshot.ResolvedAtUtc
        };
}
