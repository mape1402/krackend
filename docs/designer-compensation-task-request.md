# Compensation task request scope across awaits

The separate request/response validation applied-field receipt is now documented
in designer-compensation-task-validation.md. The input snapshot described here
is unchanged; copying inputs does not itself qualify any applied-field scope.

The separate built topic/routing-scope/version receipt is documented in
designer-compensation-task-messaging.md; schema/provider resolution stays outside
that bounded contract.

The separate policy-presence/count/strategy/stop receipt is documented in
designer-compensation-task-retry-controls.md. Delay/error-code fields are not
qualified by that bounded receipt or by the existing complete input snapshot.

The separate built fixed-delay tick receipt is documented in
designer-compensation-task-retry-delay.md. The complete input snapshot itself
remains unchanged and does not acknowledge retryable-code selection.

SaveCompensationTask now copies its complete input object after existing
required-field/Messaging validation and before the first plan lookup await. All
57 scalar properties retain their exact submitted values; the Relations list is
copied separately because its elements are immutable strings but its selection
is mutable. A null list remains null, preserving the existing failure behavior
instead of silently substituting an empty selection. Later changes to the
original request or its list cannot change which configuration, policy or
relation selection the handler processes after lookup.

Existing explicit overview, condition/transformation and dispatch/error
snapshots and receipts remain unchanged. Their field contracts are documented
separately. This request-scope change makes no new applied-field claim for
configuration, schema/provider resolution, validation, retry/timeout, parallel
membership, relation activation or insertion placement. Capturing input is not
proof that every field was validated, applied, persisted or read back. Existing
builders, parsing/defaults, actor/auth/CSRF, draft/membership, mutation order and
Upsert outcome remain. In-memory or persisted partial effects are still possible.

PageModel/repository ports separately verify captured messaging configuration,
an independently copied relation selection and captured retry-policy inputs
when the caller changes the original request during lookup. A static inspection
checks coverage of the current 58-property DTO without adding a test that mirrors
each assignment. These are source/service-port proofs, not relationship validity,
policy execution, provider/database durability/freshness, actual HTTP/native/
assistive/host QA/UAT or human acceptance.

The client and response wire contracts are unchanged. Scoped captured-persistence
acknowledgement, session baselines, idle dirty-close and remaining applied-field
scopes still require qualification. Renew independent exact complete-cohort
review with immutable dependencies before adoption. Rollback matches the handler
and existing server/client/helper/state/Shell/Roadmaps set and preserves drafts,
definitions, audit, evidence and possible effects. Reverting cannot undo writes.
Published packages/hosts and delivery/acceptance gates remain unchanged.
