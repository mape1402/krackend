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

The format guard does not automatically perform provider lookups, present unresolved-reference warnings in the WebUI/API, or qualify the entire artifact activation/promotion pipeline. Those integrations remain open under EC-132; consumers must not infer that the entire feature is complete from the shared contract, command validators or artifact-format guard. The ticket's legacy allowed-orchestration-keys field also needs confirmation against the current runtime model before any old policy is reintroduced.
