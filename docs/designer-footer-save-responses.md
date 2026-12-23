# Modern editor footer JSON responses

The messaging schema control receipt in designer-compensation-task-schema-controls.md
brings the combined current client requirement to sixteen, including targets in
designer-compensation-task-targets.md and group membership in
designer-compensation-task-group.md and activation in
designer-compensation-task-activation.md and delay in
designer-compensation-task-timeout-reconcile-delay.md, controls in
designer-compensation-task-timeout-reconcile-controls.md and action/wait in
designer-compensation-task-timeout-response.md. Reconcile codes remain separate.

Compensation tasks additionally require the timeout mode/applicable failure-code
receipt in designer-compensation-task-timeout-behavior.md. That receipt remains
required alongside the response configuration receipt above.

Compensation tasks additionally require the bounded timeout-presence/tick receipt
in designer-compensation-task-timeout-duration.md as part of that combined
requirement. Reconcile code configuration and the
independent server-only retry-code receipt remain separate scopes.

Compensation tasks also require the request/response payload validation receipt
documented in designer-compensation-task-validation.md, alongside the unchanged
overview, gate and execution receipts. Its scope does not establish semantic
validation execution or whole-form clean acknowledgement.

Their bounded messaging destination receipt is documented in
designer-compensation-task-messaging.md. It additionally confirms built topic,
nullable routing scope and semantic version, without qualifying schema/provider
resolution or actual message dispatch. This receipt remains required.

The additional bounded retry controls are documented in
designer-compensation-task-retry-controls.md. This receipt remains required;
retry delay/error-code selection and runtime retry execution remain separate.

The fixed-delay tick receipt is documented in
designer-compensation-task-retry-delay.md. This receipt remains required;
error-code selection and actual retry scheduling/execution remain separate.

The five footer factories (six forward/compensation paths) now use a dedicated
postEditorJson response gate. It sends one serialized JSON body to a same-origin
endpoint with the existing anti-forgery header and rejects redirects. HTTP ok and
parsed literal success:true are required. Responses that declare identity must
also return a nonblank string id; an edit must match its exact opening record ID.
No response or exception text is copied into owned-save feedback.

| Path | Existing response contract |
| --- | --- |
| Forward stage and trigger | success:true plus nonblank id, exact id for edits |
| Forward parallel group update | success:true plus the applied-field receipt below; no top-level id |
| Compensation stage, task and group | success:true plus nonblank id, exact id for edits |

Forward stages additionally require the normalized, version-bound applied-field
receipt documented in designer-forward-stage-fields.md. Other families retain the
response prerequisites above without acquiring that field-scope qualification.

The forward group's top-level Boolean result remains compatible with older
callers. Its added actual-record field receipt and strict modern consumer are in
designer-forward-group-fields.md; an older Boolean-only server cannot satisfy
that client. Compensation handlers
already await repository Upsert before returning success; this client change
does not qualify repository persistence or turn that contract into a transaction.

Compensation groups additionally use designer-compensation-group-fields.md for
their editable-field receipt. That does not qualify placement/topology or the
other compensation editor families.

Compensation stages additionally require the editable-field receipt documented
in designer-compensation-stage-fields.md. Placement, linkage and ordering remain
outside that receipt; it is not a whole-form clean acknowledgement.

Forward triggers additionally require designer-trigger-overview.md. Its receipt
qualifies the overview fields only; event source/schema/validation/compensation
configuration and whole-form clean acknowledgement remain separate work.

The additional event-source/DSL receipt is documented in
designer-trigger-event-fields.md. Both trigger receipts are required by the
current client; schema and compensation configuration remain separate scopes.

Compensation tasks require the bounded overview receipt documented in
designer-compensation-task-overview.md. Configuration, policies, relationships
and placement remain separate scopes; the receipt does not clean the whole form.

The separate compensation-task condition/transformation receipt is documented
in designer-compensation-task-gates.md. Both task receipts are required; retry/
timeout and the other configuration/relationship scopes remain unqualified.

Compensation-task dispatch/error choices additionally require
designer-compensation-task-execution.md. These three bounded task receipts and
the payload validation and messaging receipts above are required; none represents
complete configuration or runtime delivery proof.

The compensation-task handler's complete input snapshot across repository awaits
is documented in designer-compensation-task-request.md. It adds no new response
receipt or whole-form acknowledgement for the remaining field scopes.

Each footer captures page origin/location and its endpoint configuration when
constructed. Changes before its callback deny transport; changes while the save
is awaited prevent the old result from starting projection. Existing attached
owner/orchestration/version checks, first-transport FormState checkpoint, pending
gate and literal-true projection remain in force. A possible write followed by
false/missing/malformed/wrong-ID/redirected responses retains the draft and
reload/reconciliation state, without close, success toast, history acknowledgement,
retry or compensating write. Preflight failures before transport retain deliberate
save eligibility. Other JSON callers and existing history undo/redo methods keep
their prior contracts; this helper is not a page-wide persistence policy.

Actual callback/helper/owned-gate ports exercise all six paths and their existing
response shapes. They cover negative JSON/HTTP/redirect/parse/identity results,
successful edit/create, same-origin denial, serialized requests and footer context
changes before/after transport. Controlled ports do not establish real HTTP,
provider, browser/assistive or host QA/UAT behavior.

This is a response prerequisite, not a complete persisted-field acknowledgement.
Configuration, optional gates, normalized fields, relationship/group/compensation
scopes and server applied-field outcomes still require a deliberate contract
before clean captured persistence. Session baselines and idle dirty-close remain.
Existing server authentication, actors, CSRF, draft policies, service outcomes and
mutation ordering are unchanged. No freshness, idempotency, transactionality or
absence-of-effects guarantee is added.

Match host/helper/state/server/Shell/Roadmaps assets for complete independent
qualification before adoption. Rollback preserves drafts, saved definitions,
audit, evidence and possible effects; restoring HTTP-only callbacks cannot undo
completed writes. Published packages/hosts and human acceptance/release gates
are unchanged by this source checkpoint.
