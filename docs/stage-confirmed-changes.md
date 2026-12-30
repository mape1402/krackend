# Confirmed stage state and group changes

The actual stage page now routes parallel-group removal and task enable/disable
through shared Shell `OrchestratorConfirmedChange` and the existing shared
confirmation/notification UI. Literal true confirmation is required before any
POST. The target group ID/name/child identities or task ID/card/committed checkbox
state must still match after confirmation and response. One selected change stays
pending through confirmation, transport and UI application; duplicates cannot
start another request. Task checkboxes retain committed visual state until success.

Only literal success:true may apply UI state and show the shared success toast.
Group removal keeps tasks in the stage and retains the existing delete, DOM move,
then reorder sequence. Ordering now reports its literal success to this operation;
a failed follow-up cannot produce a full-success toast. This is not a transaction.
Unconfirmed transport/HTTP/result/context/application/order outcomes retain
possible effects, block further confirmed changes and first-controller postJson
calls, and show static reload-required feedback. There is no automatic retry,
rollback or inference of no server effect. Native task forms and other controllers
are separate consumers; this gate is not a page-wide or server execution lock.

Read-only checks, request bodies, CSRF token, endpoints, authorization and backend
mutation order remain unchanged. A cancelled/stale preflight has no mutation and
does not establish persistence or acceptance. Missing confirmation support fails
closed. Feedback errors cannot undo a confirmed operation or cause a retry.

Tests execute the actual handler slices and shared component with controlled
DOM/confirmation/transport/order ports. They are not browser/assistive/HTTP/host
QA or human acceptance. The shared asset, both handler bindings, postJson gate and
ordering-result handling must ship together. Rollback retains source/evidence and
possible task/group/order effects; restoring code does not reverse an operation.
