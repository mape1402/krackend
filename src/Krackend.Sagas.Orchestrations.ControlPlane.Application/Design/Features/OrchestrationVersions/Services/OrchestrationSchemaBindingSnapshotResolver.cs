using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using FluentValidation;
using FluentValidation.Results;
using Krackend.Sagas.Orchestrations.Abstractions.Validation;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.TriggerChannels;
using Krackend.Sagas.Orchestrations.SchemaRegistry;
using DesignSchemaContractSnapshot = Krackend.Sagas.Orchestrations.ControlPlane.Design.Core.SchemaContractSnapshot;
using RegistrySchemaContractSnapshot = Krackend.Sagas.Orchestrations.SchemaRegistry.SchemaContractSnapshot;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;

/// <summary>
/// Default schema binding snapshot resolver used during artifact publication.
/// </summary>
public sealed class OrchestrationSchemaBindingSnapshotResolver : IOrchestrationSchemaBindingDiagnosticResolver
{
    private readonly ISchemaContractResolverCatalog _resolverCatalog;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrchestrationSchemaBindingSnapshotResolver"/> class.
    /// </summary>
    /// <param name="resolverCatalog">Schema resolver catalog.</param>
    public OrchestrationSchemaBindingSnapshotResolver(ISchemaContractResolverCatalog resolverCatalog)
    {
        ArgumentNullException.ThrowIfNull(resolverCatalog);
        _resolverCatalog = resolverCatalog;
    }

    /// <inheritdoc />
    public Task ResolveAsync(OrchestrationVersion version, CancellationToken cancellationToken = default)
        => ResolveVersionAsync(version, null, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<BindingReferenceDiagnostic>> ResolveWithDiagnosticsAsync(
        OrchestrationVersion version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new List<BindingReferenceDiagnostic>();
        await ResolveVersionAsync(version, diagnostics, cancellationToken);
        return diagnostics.AsReadOnly();
    }

    private async Task ResolveVersionAsync(
        OrchestrationVersion version,
        List<BindingReferenceDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        for (var triggerIndex = 0; triggerIndex < version.TriggerBindings.Count; triggerIndex++)
        {
            var trigger = version.TriggerBindings[triggerIndex];
            if (trigger.IsEnabled)
            {
                await ResolveTriggerCoreAsync(trigger, $"TriggerBindings[{triggerIndex}].", diagnostics, cancellationToken);
            }
        }

        for (var stageIndex = 0; stageIndex < version.StageDefinitions.Count; stageIndex++)
        {
            var stage = version.StageDefinitions[stageIndex];
            if (!stage.IsEnabled) continue;
            for (var taskIndex = 0; taskIndex < stage.TaskDefinitions.Count; taskIndex++)
            {
                var task = stage.TaskDefinitions[taskIndex];
                if (!task.IsEnabled) continue;
                var prefix = $"StageDefinitions[{stageIndex}].TaskDefinitions[{taskIndex}].";
                await ResolveTaskCoreAsync(task, prefix, diagnostics, cancellationToken);
                await ResolveCompensationCoreAsync(task.CompensationDefinition, prefix, diagnostics, cancellationToken);
            }
        }

        var compensationStages = version.CompensationPlan?.StageDefinitions;
        for (var stageIndex = 0; stageIndex < (compensationStages?.Count ?? 0); stageIndex++)
        {
            var stage = compensationStages[stageIndex];
            if (!stage.IsEnabled) continue;
            var tasks = stage.TaskDefinitions ?? [];
            for (var taskIndex = 0; taskIndex < tasks.Count; taskIndex++)
            {
                var task = tasks[taskIndex];
                if (task.IsEnabled && task.Configuration is MessagingTaskConfiguration messaging)
                {
                    await ResolveMessagingAsync(messaging,
                        $"CompensationPlan.StageDefinitions[{stageIndex}].TaskDefinitions[{taskIndex}].Configuration",
                        cancellationToken, diagnostics);
                }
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
        if (binding.Snapshot is null)
        {
            var draft = new SchemaBinding
            {
                Id = binding.Id, ElementId = binding.ElementId, ElementType = binding.ElementType,
                ContractId = binding.ContractId, ContractKey = binding.ContractKey, ContractVersion = binding.ContractVersion,
                ContractKind = binding.ContractKind, RegistryProviderId = binding.RegistryProviderId,
                RegistryProviderKey = binding.RegistryProviderKey, StrictMode = true, IsValidationEnabled = true
            };
            await ResolveBindingAsync(draft, binding.ContractKind, $"TriggerPathGraph.Bindings[{binding.Id}]", cancellationToken);
            binding = binding with { Snapshot = OrchestrationArtifactPayloadFactory.MapSchemaBinding(draft, true).Snapshot };
        }
        var snapshot = binding.Snapshot;
        if (!NormalizationGateArtifact.HasIdentity(snapshot) ||
            !string.Equals(snapshot.ContractKey, binding.ContractKey, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(snapshot.RegistryProviderKey, binding.RegistryProviderKey, StringComparison.OrdinalIgnoreCase) ||
            snapshot.ContractVersion != binding.ContractVersion.ToString())
            throw new SchemaRegistryException($"Graph binding {binding.Id} requires a current snapshot of {binding.ContractKey} {binding.ContractVersion}.");
        return binding;
    }

    /// <inheritdoc />
    public Task ResolveTriggerAsync(TriggerBinding trigger, CancellationToken cancellationToken = default)
        => ResolveTriggerCoreAsync(trigger, string.Empty, null, cancellationToken);

    private async Task ResolveTriggerCoreAsync(TriggerBinding trigger, string prefix,
        List<BindingReferenceDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (trigger.TriggerChannel is EventTriggerChannel eventChannel)
        {
            await ResolveBindingAsync(eventChannel.SchemaBinding, SchemaContractKind.Event,
                "TriggerChannel.SchemaBinding", cancellationToken,
                diagnostics: diagnostics, diagnosticPrefix: prefix);
        }
        await ResolveCompensationCoreAsync(trigger.CompensationDefinition, prefix, diagnostics, cancellationToken);
    }

    /// <inheritdoc />
    public Task ResolveTaskAsync(TaskDefinition task, CancellationToken cancellationToken = default)
        => ResolveTaskCoreAsync(task, string.Empty, null, cancellationToken);

    private async Task ResolveTaskCoreAsync(TaskDefinition task, string prefix,
        List<BindingReferenceDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (task.Configuration is MessagingTaskConfiguration messaging)
        {
            await ResolveMessagingAsync(messaging, "Configuration", cancellationToken, diagnostics, prefix);
        }
    }

    /// <inheritdoc />
    public Task ResolveCompensationAsync(CompensationDefinition compensation, CancellationToken cancellationToken = default)
        => ResolveCompensationCoreAsync(compensation, string.Empty, null, cancellationToken);

    private async Task ResolveCompensationCoreAsync(CompensationDefinition compensation, string prefix,
        List<BindingReferenceDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (compensation?.Configuration is MessagingTaskConfiguration messaging)
        {
            await ResolveMessagingAsync(messaging, "CompensationDefinition.Configuration", cancellationToken, diagnostics, prefix);
        }
    }

    private async Task ResolveMessagingAsync(
        MessagingTaskConfiguration messaging,
        string fieldPath,
        CancellationToken cancellationToken,
        List<BindingReferenceDiagnostic> diagnostics = null,
        string diagnosticPrefix = "")
    {
        if (IsCommandReference(messaging.SchemaBinding))
        {
            await ResolveCommandReferenceAsync(messaging, fieldPath, cancellationToken, diagnostics, diagnosticPrefix);
            return;
        }

        var requestField = messaging.RequestSchemaBinding is not null ? "RequestSchemaBinding" : "SchemaBinding";
        await ResolveBindingAsync(
            messaging.RequestSchemaBinding ?? messaging.SchemaBinding,
            SchemaContractKind.CommandRequest,
            $"{fieldPath}.{requestField}",
            cancellationToken, diagnostics: diagnostics, diagnosticPrefix: diagnosticPrefix);
        await ResolveBindingAsync(
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            $"{fieldPath}.ResponseSchemaBinding",
            cancellationToken, diagnostics: diagnostics, diagnosticPrefix: diagnosticPrefix);
    }

    private async Task ResolveCommandReferenceAsync(
        MessagingTaskConfiguration messaging,
        string fieldPath,
        CancellationToken cancellationToken,
        List<BindingReferenceDiagnostic> diagnostics,
        string diagnosticPrefix)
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
            $"{fieldPath}.RequestSchemaBinding",
            cancellationToken, diagnostics: diagnostics, diagnosticPrefix: diagnosticPrefix);
        await ResolveBindingAsync(
            messaging.ResponseSchemaBinding,
            SchemaContractKind.CommandResponse,
            $"{fieldPath}.ResponseSchemaBinding",
            cancellationToken,
            allowMissing: !messaging.HasResponseValidation,
            diagnostics: diagnostics, diagnosticPrefix: diagnosticPrefix);
    }

    private async Task ResolveBindingAsync(
        SchemaBinding binding,
        SchemaContractKind contractKind,
        string fieldPath,
        CancellationToken cancellationToken,
        bool allowMissing = false,
        List<BindingReferenceDiagnostic> diagnostics = null,
        string diagnosticPrefix = "")
    {
        if (binding is null)
        {
            return;
        }

        ValidateReferenceFormat(binding, fieldPath);
        var effectiveKind = contractKind == SchemaContractKind.Unspecified ? binding.ContractKind : contractKind;
        if (HasCurrentSnapshot(binding, effectiveKind))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(binding.RegistryProviderKey))
        {
            if (binding.StrictMode || binding.IsValidationEnabled)
            {
                throw new SchemaRegistryException(
                    $"{fieldPath}.RegistryProviderKey: Schema contract '{binding.ContractKey}' v{binding.ContractVersion} does not define a schema registry provider key.");
            }

            AddWarning(diagnostics, binding, diagnosticPrefix + fieldPath, BindingReferenceResolution.Unverified);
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

        if (result is null ||
            !Enum.IsDefined(result.Status) ||
            result.Status == SchemaContractResolutionStatus.Unspecified ||
            (result.Status == SchemaContractResolutionStatus.Resolved && result.Snapshot is null))
        {
            result = SchemaContractResolutionResult.Failed(
                SchemaContractResolutionStatus.Unavailable,
                "The configured registry returned an incomplete resolution result. Retry the lookup before saving or publishing this binding.");
        }

        if (result.Status == SchemaContractResolutionStatus.Resolved && result.Snapshot is not null)
        {
            binding.Snapshot = MapSnapshot(result.Snapshot);
            return;
        }

        if (MustHaveSnapshot(binding, result.Status))
        {
            throw new SchemaRegistryException(
                $"{fieldPath}.ContractKey: Schema contract '{binding.ContractKey}' v{binding.ContractVersion} could not be resolved: {result.Message}");
        }

        // A provider-confirmed rejection is different from an unavailable or unconfigured lookup.
        // Preserve the existing optional command-response policy when response validation is disabled.
        if (result.Status == SchemaContractResolutionStatus.Invalid ||
            (result.Status == SchemaContractResolutionStatus.NotFound && !allowMissing))
        {
            var code = result.Status == SchemaContractResolutionStatus.NotFound ? "BindingNotFound" : "BindingInvalid";
            var message = result.Status == SchemaContractResolutionStatus.NotFound
                ? "The configured registry could not find this contract reference. Check its key, version, kind and provider."
                : "The configured registry rejected this contract reference. Check its key, version, kind and provider.";
            throw new ValidationException([new ValidationFailure($"{fieldPath}.ContractKey", message) { ErrorCode = code }]);
        }

        if (result.Status == SchemaContractResolutionStatus.NotFound && allowMissing)
        {
            diagnostics?.Add(new(diagnosticPrefix + fieldPath + ".ContractKey", "BindingOptionalResponseMissing",
                "The optional response contract was not found. Confirm its key, version and provider before enabling response validation.",
                BindingDiagnosticSeverity.Warning));
        }
        else
        {
            AddWarning(diagnostics, binding, diagnosticPrefix + fieldPath,
                result.Status == SchemaContractResolutionStatus.Unavailable
                    ? BindingReferenceResolution.Unavailable : BindingReferenceResolution.Unverified);
        }
    }

    private static void AddWarning(List<BindingReferenceDiagnostic> diagnostics, SchemaBinding binding,
        string fieldPath, BindingReferenceResolution resolution)
    {
        if (diagnostics is not null)
        {
            diagnostics.AddRange(new BindingReferenceValidator().Validate(
                new(fieldPath + ".ContractKey", binding.ContractKey, resolution)));
        }
    }

    private static void ValidateReferenceFormat(SchemaBinding binding, string fieldPath)
    {
        var validator = new BindingReferenceValidator();
        var diagnostics = new List<BindingReferenceDiagnostic>(validator.Validate(new($"{fieldPath}.ContractKey", binding.ContractKey)));
        if (!string.IsNullOrWhiteSpace(binding.RegistryProviderKey) || binding.RegistryProviderKey?.Any(char.IsControl) == true)
        {
            diagnostics.AddRange(validator.Validate(new($"{fieldPath}.RegistryProviderKey", binding.RegistryProviderKey)));
        }

        var failures = diagnostics.Where(value => value.Severity == BindingDiagnosticSeverity.Error)
            .Select(value => new ValidationFailure(value.FieldPath, value.Message) { ErrorCode = value.Code }).ToArray();
        if (failures.Length != 0)
        {
            throw new ValidationException(failures);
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
