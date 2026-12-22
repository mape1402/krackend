# Forward designer save outcomes

The active forward stage and trigger JSON save handlers now require confirmed
service results before returning success. A create must return a nonblank ID.
An update must return true. Stage availability must then return true as well;
an unconfirmed stage create/update stops before the availability command. An
unconfirmed result returns HTTP 409 with success:false and static reload/reconcile
instructions. Existing successful command parameters and ordering are retained.

Forward-stage normalized applied-field receipts and edited-version binding are
documented in designer-forward-stage-fields.md. No unconfirmed response contains
that receipt, and it is not an independent database read or clean form ack.

The task CreateTask handler has separate JSON and native navigation contracts.
JSON validation returns HTTP 400/success:false without rendering a successful
HTML response; a missing edited task returns HTTP 404/success:false. An update
must return true and creation must supply a nonblank ID before JSON success/id.
Otherwise HTTP 409/success:false reports an unconfirmed outcome. Existing native
validation-page and redirect behavior is retained. A native redirect by itself
does not establish that a mutation succeeded. Actors, authorization, CSRF,
configuration construction and service implementation contracts are unchanged.

These handlers do not add transactions, server idempotency, automatic retry or
rollback. A stage update can persist before its availability command fails; a
create returning an unconfirmed ID or a service returning false does not prove
that no effect occurred. Reload and reconcile before a deliberate retry. Do not
perform compensating writes merely to produce a success response. Exceptions
and cancellation retain the existing framework behavior; no fallback mutation is
introduced. Database/provider/host behavior needs separate qualification.

Explicit task availability now participates in the existing create/update command;
omitted native edits preserve current state and omitted creates default to true.
See task-availability-input.md for presence-aware binding and modern confirmation.

Consumers must validate HTTP status, literal JSON success:true, matching
nonblank returned identity and the exact current owner/request/persistence scope.
HTTP 200 or roadmap refresh completion alone cannot acknowledge a draft. The
modern custom drawer's pending/dirty/newer-editor/uncertainty lifecycle remains
separate work in designer-feedback-lifecycle.md. The server response correction
does not fix that lifecycle or authorize cross-page/native retries.

Modern task FormData response/request identity qualification is now documented in
designer-task-save-response.md. That gate is not a complete field persistence ack.

PageModel tests cover false update/availability, blank create identities, JSON
validation/missing records, positive task identities and existing native behavior.
Controlled service doubles are not actual HTTP, database persistence, browser,
assistive, QA, UAT or acceptance evidence. Matched server/client qualification
and renewed independent review remain required. Rollback retains commands already
executed, persisted definitions/configuration, audit, user edits and evidence;
reverting error contracts cannot undo or reconcile possible server effects.
