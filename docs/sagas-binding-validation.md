# Binding reference validation

`Krackend.Sagas.Orchestrations.Abstractions.Validation` provides a provider-neutral contract that library implementers, including Hydra hosts, can reuse without depending on a KnOwl UI or a messaging broker implementation.

Use `IBindingReferenceValidator.Validate(BindingReferenceInput)` with a host-owned field path, the exact input value, and the result of an actual provider lookup. The validator performs no network I/O and does not normalize case, punctuation, spaces, or provider-native versions. Broker and registry naming grammars belong to their providers.

| Input / lookup outcome | Diagnostic |
| --- | --- |
| Empty reference | `BindingRequired`, error |
| Reference containing control characters | `BindingControlCharacter`, error |
| Provider confirms existence (`Found`) | No unresolved-reference diagnostic |
| Provider confirms absence (`NotFound`) | `BindingNotFound`, error |
| No lookup (`Unverified`, the default) | `BindingUnverified`, warning |
| Provider unavailable (`Unavailable`) | `BindingLookupUnavailable`, warning |
| Unsupported lookup status | `BindingResolutionInvalid`, error |

A successful lookup never bypasses malformed-input checks. A host must derive resolution from its configured provider or existing schema-registry resolver; a user assertion is not existence evidence. Reject errors and display unresolved-reference warnings before artifact activation. Do not silently discard warnings or label an unavailable lookup as verified.

```csharp
IBindingReferenceValidator validator = new BindingReferenceValidator();
var diagnostics = validator.Validate(new BindingReferenceInput(
    "Configuration.Topic",
    destination,
    providerLookupOutcome));
```

Each diagnostic carries its exact field path, stable code, severity, and an actionable message. The same contract can describe topic destinations or schema contract references. Provider adapters remain responsible for provider-specific syntax and actual existence checks.

## Current EC-132 integration boundary

Task and trigger create/update command validators now apply the portable **error** checks to messaging topics and compensation topics, retaining the diagnostic code and field path in FluentValidation failures. Existing broker-specific names such as `Orders-QA.Events_v1`, `tenant/orders/created`, `orders.*.#`, and provider names containing spaces remain accepted without modification.

`OrchestrationVersionArtifactSnapshotBuilder.Build` also applies `OrchestrationMessagingBindingValidationService` to the fully hydrated stored snapshot before schema resolution. This catches legacy records that bypassed the newer command validators. It rejects missing or control-character-containing topics on enabled event triggers, tasks, their legacy compensations, and enabled tasks in the independent compensation graph. Disabled elements and disabled parent stages are excluded. `FluentValidation.ValidationException.Errors` includes every invalid field path and stable error code; its message identifies those fields without echoing destination values. Invalid snapshots cannot continue through this builder to artifact generation. No broker-specific normalization or existence claim is added.

Schema-bound task/trigger saves use the existing `ISchemaContractResolverCatalog` and `OrchestrationSchemaBindingSnapshotResolver`. Contract/provider key format checks run before choosing a provider or reusing a cached snapshot. A configured provider's explicit `NotFound` or `Invalid` result now rejects an explicit non-strict reference with a field-specific FluentValidation failure (`BindingNotFound` or `BindingInvalid`) before the handler calls repository create/update. Trigger compensation bindings also enter this resolver. Existing strict/validation-enabled failures retain their `SchemaRegistryException` behavior, with the field included in the message. Keys are not rewritten. A successful result embeds the provider snapshot as before; the existing `RequireRemoteResolution` policy is unchanged, so calling the resolver is not a guarantee of a fresh remote lookup.

The existing optional command-response policy is preserved: the side binding generated from a command can remain absent when response validation is disabled. An unavailable or unconfigured non-strict lookup remains unresolved and is not misreported as a provider-confirmed missing reference. Request/provider cancellation is preserved. These outcomes still require warning presentation by hosts; accepting an unresolved reference is not evidence of existence.

Incomplete provider responses (null results, an unspecified or unsupported status, or a resolved result without a snapshot) follow the existing unavailable-provider policy. Strict or validation-enabled bindings reject these responses with a field-specific `SchemaRegistryException` before a create/update repository write. Optional non-strict bindings remain unresolved; they are not treated as provider-confirmed missing references or verified snapshots. Successful resolution, current-snapshot reuse and cancellation retain their existing behavior. This guard validates the provider result contract and does not perform a live provider lookup itself.

Deployment-command boundary tests also exercise the real lifecycle policy, hydrated snapshot builder, schema resolver and artifact serializer with substituted storage, schema providers and artifact publication. Malformed stored topics, provider-confirmed rejection and required incomplete responses stop before publication or a deployment-state update across forward triggers/tasks, their compensations and the independent compensation graph. Resolved controls retain provider-specific names, embedded snapshots and cancellation tokens in the serialized artifact. These tests do not publish to a runtime, qualify an external provider or establish end-to-end activation/promotion, transport delivery, publisher failure recovery or unresolved optional-reference warning behavior.

Version-wide resolution now traverses enabled tasks in enabled independent compensation stages, using the same request/response/command resolution policy as forward tasks and legacy compensations. Returned snapshots are embedded in the graph before artifact serialization. Rejected or malformed references identify the stored stage/task indexes in their field paths. Disabled compensation elements and tasks under disabled forward stages do not trigger provider lookups. A null compensation plan remains supported. This qualification covers the version snapshot/resolver boundary; direct compensation-graph save paths still need their own warning/validation integration.

The task and trigger design forms now show field-linked external-reference notices beside broker topics and contract keys, including their compensation fields. Each input uses `aria-describedby` to associate the notice with its generated field id. Topic notices explicitly state that broker existence is unverified. Contract notices explain that unavailable or unconfigured lookup leaves a reference unverified and identify the key, version and provider to confirm before activation. These are static form notices, not a live provider-status result or evidence of a successful lookup; they preserve input values and provider-owned naming rules.

Dynamic provider-result warnings in UI/API responses, direct compensation-graph save integration, live provider qualification, and the entire artifact activation/promotion pipeline remain open under EC-132. Consumers must not infer that the entire feature is complete from these form notices, save/resolver checks or the artifact-format guard. The ticket's legacy allowed-orchestration-keys field also needs confirmation against the current runtime model before any old policy is reintroduced.

### Explicit schema-resolution diagnostics

`IOrchestrationSchemaBindingDiagnosticResolver` extends the existing snapshot resolver contract with `ResolveWithDiagnosticsAsync(version, cancellationToken)`. The default resolver implements both contracts. This opt-in method enriches the hydrated version as before and returns a read-only list of `BindingReferenceDiagnostic` values for that invocation. Existing resolver methods, application return types and dependency-injection registrations remain unchanged; consumers must explicitly adopt the new capability. An empty list qualifies only schema lookup outcomes in the enabled graph, not messaging destination existence, completeness of the version or artifact activation.

Optional unconfigured lookups return `BindingUnverified`; unavailable or incomplete provider responses return `BindingLookupUnavailable`. Required/strict failures and provider-confirmed invalid or missing ordinary references still throw. The existing optional command-response missing policy is retained and now produces `BindingOptionalResponseMissing` when diagnostics are requested. Warnings use safe corrective messages rather than provider-supplied text. Cached valid snapshots retain their no-lookup behavior, and cancellation is not converted into a warning.

Warning field paths retain stored trigger/stage/task indexes across forward bindings, legacy compensation bindings and independent compensation stages. Disabled parents are skipped without compacting those indexes. Diagnostics are local to the call, are not stored in schema bindings or artifact payloads, and cannot leak through a shared collector between concurrent calls. Legacy exception field paths remain compatible.

This resolver capability is a foundation for a diagnostics-aware prepared snapshot and canonical review UI/API result. Those callers still use their existing identifier/bool results; automatic warning presentation before activation is not completed by adding this interface. Actual provider qualification, live activation, the installed dependency cohort and independent QA/human acceptance remain separate gates.

### Owned artifact preparation

`IOrchestrationVersionArtifactPreparationBuilder` adds `Prepare(version, cancellationToken)` to the unchanged snapshot-builder contract. The default builder supports both capabilities. Preparation copies input metadata and repository-returned graphs before attaching children or resolving schemas, applies the existing snapshot format/schema/structural checks, and resolves schemas once. Legacy `Build` behavior and dependency-injection registrations remain unchanged.

The returned `OrchestrationVersionArtifactPreparation` owns a frozen snapshot representation and a copied read-only diagnostic list. `CreateSnapshot()` returns a fresh mutable copy; changing that copy, the original input or repository entities cannot change the prepared result. The private in-memory copy format preserves the supported Core polymorphic configurations and primitive values; it is not a storage or artifact wire format. Unsupported custom configuration types fail explicitly instead of silently losing data.

`SchemaLookupDiagnosticsAvailable` distinguishes a resolver that reports schema diagnostics from a legacy/custom resolver that only implements the old contract. For the latter, preparation invokes it once and returns `SchemaResolutionDiagnosticsUnavailable` with coverage marked false. An empty list from an incapable resolver is not treated as verified coverage. Cancellation and validation failures still propagate, and diagnostics are not persisted into bindings or artifacts.

Preparation does not provide a database-consistent transaction, perform DSL/lifecycle/authorization checks, publish artifacts or migrate current Request/Apply/UI/API consumers. Those callers still need explicit adoption, one preparation per operation, current preparation at Apply and warning presentation before activation. Direct deployment, version-clone consumers and external REST consumers require the same scope audit before the acceptance criterion can be closed.

Populated-repository preparation tests cover variable values and flags, metadata descriptors with schema/hash/timestamps, forward parallel groups and branch rules, and independent compensation groups and branches. They verify value preservation, distinct nested aliases, mutation of returned copies, fresh preparation after repository changes, earlier-result stability and isolation of nested mutations during a failed preparation. Repositories and custom resolver failure paths are substituted; these checks qualify model ownership for those populated categories, not database transactions, DSL execution, UI/API adoption or independent QA acceptance.

### Canonical lifecycle operation results

The default lifecycle application service now supports the additive `IOrchestrationVersionReviewDiagnosticApplicationService` capability. Consumers can discover it through their existing `IOrchestrationVersionReviewApplicationService` instance and call `RequestWithDiagnostics` or `ApplyWithDiagnostics`. The existing scalar methods and commands retain their signatures and behavior; custom application-service implementations are not silently replaced. New typed mediator commands preserve all registered legacy validators, including host-added rules, and flat validation field paths.

`OrchestrationVersionReviewResult<T>` contains the review identifier/application value, copied read-only diagnostics, `SnapshotPreparationPerformed` and `SchemaLookupDiagnosticsAvailable`. Deployment operations use one owned preparation when the builder supports it. A legacy/custom builder is invoked once and returns `SnapshotPreparationDiagnosticsUnavailable` with both flags false; its legacy mutation semantics are not relabeled owned preparation. A prepared builder with a legacy schema resolver preserves the separate unknown-schema-coverage warning. Non-deployment operations do not prepare a deployment snapshot and return false coverage flags without claiming schema verification.

Request and Apply share their guarded operation logic with the legacy commands. Apply prepares current repository/provider data rather than reusing an earlier Request result; existing valid-snapshot caching policy remains. Duplicate-request, approval/application-state, checksum, lifecycle, version uniqueness, cancellation and transaction boundaries remain in force. The flags and successful operation values do not establish destination existence, human approval, database atomicity or runtime deployment.

`AddOrchestratorDesignApplication` explicitly registers the two diagnostic command interfaces because the current mediator scanner selects one handler interface per implementation. Diagnostic dispatch uses explicit interfaces to preserve source compatibility of existing target-typed `Handle(new(...), token)` calls. Registering only the assembly through `AddPelican` is insufficient for the new command registrations.

Both diagnostic validators expose a real public parameterless constructor for reflective consumers and a separate constructor that accepts all registered legacy validators for DI, including asynchronous host rules. Missing inner commands are rejected by a synchronous guard; the asynchronous delegate runs only when an inner command exists. The unchanged all-public-validator incomplete-request coverage check therefore retains its synchronous construction/validation contract without excluding validators. Non-null diagnostic commands use `ValidateAsync` through the existing mediator pipeline, preserving cancellation and every standard/host validation failure. A successful reflection/coverage check does not replace those asynchronous pipeline tests.

The REST Request and Apply routes now use the diagnostic capability through the host's existing service instance. UI adoption remains pending in both Request entry points and the Apply view/redirect flow; returning a library/API result does not itself complete visible warning presentation before activation. Direct deployment/version-clone and full runtime/provider/cohort/auth/QA/human qualification remain separate boundaries.

### Lifecycle REST diagnostic responses

`POST /design/versions/{versionId}/reviews` retains HTTP 201 and its `id` property. `POST /design/reviews/{reviewId}/apply` retains HTTP 200 and its `succeeded` property, including a custom service's false result. Both responses additionally expose `diagnostics`, `snapshotPreparationPerformed` and `schemaLookupDiagnosticsAvailable`. Diagnostic entries retain their field paths, stable codes, messages and severity under the host's existing JSON configuration. These properties describe the current operation only; an empty diagnostic list with unknown coverage is not reference verification or approval.

Each route makes exactly one call: `RequestWithDiagnostics`/`ApplyWithDiagnostics` for a capable service, or the existing scalar method for a custom legacy service. The legacy path adds a `ReviewDiagnosticsUnavailable` warning and false coverage flags. It never replaces the host's implementation, performs a second transition, or retries a failed diagnostic call through the scalar path. Existing global/granular route policies, actor precedence, route identifiers, request metadata and exception propagation remain unchanged. Clients should show field warnings literally before activation; the API does not create an approval, QA or human-acceptance decision.

Loopback HTTP tests exercise the actual mapped endpoints with substituted application services and synthetic per-request principals. They cover response compatibility and coverage combinations, diagnostic fields, single invocation, custom-service semantics, actor precedence, global/write/release policy rejection, failures/cancellation and host/port cleanup. These checks do not qualify the production identity provider, database transaction atomicity, full host/cohort integration, UI warning rendering or live provider/runtime activation.
