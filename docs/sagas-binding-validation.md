# Binding reference validation

Krackend validates messaging destinations and schema references when saving and before building an artifact. Invalid fields fail with a stable diagnostic code and field path. Provider-specific punctuation, casing and version syntax are preserved.

`Krackend.Sagas.Orchestrations.Abstractions.Validation.IBindingReferenceValidator` is reusable by library and Hydra hosts. It performs no network I/O. Supply the actual provider lookup outcome; a user assertion is not evidence of existence.

| Outcome | Diagnostic |
| --- | --- |
| Empty input | BindingRequired error |
| Control characters | BindingControlCharacter error |
| Provider confirms existence | No unresolved-reference warning |
| Provider confirms absence | BindingNotFound error |
| No lookup | BindingUnverified warning |
| Provider unavailable | BindingLookupUnavailable warning |
| Unsupported outcome | BindingResolutionInvalid error |

Errors reject the field. Hosts must display warnings before activation. This contract can also validate external orchestration keys using the host's own field path and provider lookup. The current Control Plane policy editor selects orchestration definition IDs; its policy service loads the referenced definition before replacing the policy.

## Save and artifact boundaries

Task and trigger create/update validators check forward and compensation topics. Schema saves use the configured schema resolver. Portable contract/provider format checks run before cached-snapshot reuse or provider selection. Provider-confirmed missing or invalid explicit references fail before the repository write. Required unavailable or incomplete resolutions fail; optional unavailable references remain unresolved with a warning. Cancellation propagates.

The artifact snapshot builder checks all enabled stored topics, including legacy records and independent compensation graphs. It also resolves schema references in those graphs. Disabled elements and disabled parent stages are excluded. An absent optional persisted binding remains null; a configured malformed reference is retained and rejected. The existing optional command-response policy remains supported.

A successful cached snapshot is not a new remote lookup. `RequireRemoteResolution` retains the existing strict/validation-enabled policy.

## Review diagnostics and clients

Canonical Request and Apply operations expose the current operation's diagnostics through the optional `IOrchestrationVersionReviewDiagnosticApplicationService`. Existing scalar methods and their result values remain available. Diagnostic preparation owns its snapshot; it does not hydrate or partially resolve the repository's source object. The graph port, payload, callable authorization and DSL checks still run.

The REST responses preserve `id` or `succeeded` and add diagnostics plus coverage flags. A legacy custom service is invoked once through its scalar method with an explicit unknown-coverage warning. A failed or cancelled diagnostic operation is not retried through another path. Existing actor handling and authorization policies apply.

The built-in designer presents field failures and unverified topic notices. Lifecycle pages carry bounded, encoded operation notices through their normal redirect. Unknown coverage is visible; an empty list does not imply verification when coverage is unknown. Notices describe one operation and are not durable approval history. Actual Apply diagnostics replace earlier Request notices. The review screen does not claim unconditional preflight success.

Custom hosts should show the returned field warnings literally before activation. A diagnostic or successful operation does not create QA, UAT or human release acceptance.

## Verification

The module includes portable contract and save validation tests, stored-topic and provider-failure publication guards, schema persistence/resolution tests, Request/Apply diagnostic tests, REST boundary tests and Razor operation-notice tests. Graph deployment regressions preserve the trigger graph feature's checks.

Run the repository verification stages for complete qualification. Focused tests can select `Binding`, `OrchestrationArtifactPreparationTests`, `OrchestrationReviewDiagnosticOutcomeTests`, `LifecycleReviewDiagnostic` and the trigger graph deployment tests.

The native workflow runs all 46 Chromium fixture scenarios under `tests/Browser` for task, trigger and compensation diagnostics at desktop and mobile sizes and retains their JSON results. These scripts execute the actual designer JavaScript with intercepted HTTP and an isolated shell. Razor tests additionally exercise real handlers, redirects, antiforgery and protected TempData with substituted application services. Denied lifecycle actions retain the existing notice without executing a review operation, preserving the current authorization boundary.

A passing substituted provider or HTTP fixture does not qualify a live registry, broker, production identity provider, deployment or human UAT.
