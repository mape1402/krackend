# Owned modern editor operations

The modern custom drawer now uses the shared explicit-DI
OrchestratorEditorOperation for both its native task submit and editorFooter
save paths. One operation retains its pending gate through transport and the
awaited literal-true roadmap refresh result. Close buttons, backdrop and Escape
cannot clear the drawer during that operation. openEditor focuses a visible
editor instead of replacing it, including when another async loader completes.
The exact content owner, attached drawer and orchestration/version context are
checked before the operation and after its awaits.

An optional captured confirmation runs inside the pending gate before transport.
It accepts literal true only while the private checkpoint and exact owner remain
current. Cancellation keeps the draft without projection or uncertainty; changed
input invalidates the old decision. Task availability uses this contract as
described in task-availability-input.md.

The gate issues a private transient permit to the owned callback. All five
editorFooter factories forward it to their JSON write; task submit uses it before
its existing FormData transport. Competing modern postJson/postForm calls are
rejected before transport while an owned save runs. The permit is neither a
credential nor authorization, and it is not serialized, stored or exposed in
feedback. Server authorization and CSRF remain authoritative.

An owned transport attempt followed by a transport/HTTP error, thrown projection
or lost owner/context retains requiresReload. Later wrapped saves and modern
JSON/FormData writes are denied until page reload and deliberate reconciliation.
Only preflight validation failures before any attempted transport permit a later
save on this page without that uncertainty flag. No automatic retry, timeout
unlock, fallback write or compensating mutation is introduced. Errors use static
copy without response/exception echo. Rendering failures cannot undo or retry a
write. Missing shared assets deny save; read-only inspection retains its disabled
controls and cannot submit. Controls used to construct payloads are not disabled
or rewritten by the gate.

The three creation-undo callbacks check the current synchronous close result
before mutation. runHistory retains a cancelled command on its original stack
without success feedback. Other history writes also pass through the competing
write check. A future asynchronous dirty-close guard must deliberately await all
such callers; these Boolean checks alone are not that future contract.

This checkpoint addresses the reproduced pending-close/foreign-editor-clear
failures. It does not implement the complete drawer lifecycle:

- It does not create/acknowledge a FormState baseline or guard an idle dirty
  close. Newer-field retention against old auto-close is now covered separately
  in designer-newer-field-fence.md; that conservative checkpoint is not a clean ack.
- Async read generations across close/reopen are now covered separately in
  designer-editor-load.md; this operation gate still owns only writes.
- Modern task FormData submit now checks exact JSON/returned identity and pinned
  request scope in designer-task-save-response.md. Actual refresh results require
  confirmed controller projection in designer-projection-outcomes.md. Footer JSON
  response contracts are in designer-footer-save-responses.md; complete persisted-field scopes remain to qualify
  before clean acknowledgement or complete success claims.
- Task availability now distinguishes explicit input from legacy omission and
  confirms the modern changed choice; see task-availability-input.md. That
  prerequisite does not acknowledge the whole form as persisted.

No page-wide/server execution lock, idempotency, cross-page retry, absent-effect,
database/provider, host QA, UAT or human acceptance proof is implied. Tests execute
the actual drawer/footer/task handlers, post wrappers, history callback and all
six view-specific footer callback paths with controlled DOM/transport/projection
ports. Actual caught refresh and controller-result ports are documented separately;
none establish durable persistence. Matched helper/host/post/permit/history rollback preserves
user drafts, data/audit/evidence and possible server effects; it cannot undo them.
