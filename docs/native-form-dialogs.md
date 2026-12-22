# Native catalog editor dialog lifecycle

Domain, Team and orchestration create/edit use one explicit-DI Shell
`OrchestratorNativeFormDialog`. The adapter verifies the actual form, pinned
same-origin POST destination with a pinned declared handler (Upsert by default), confirmation API and matched Foundation
dirtyGuard/synchronousCloseGuard/trackedHiddenFields capabilities before any
initializer writes to the controls. Unsupported components report public copy
without opening or resetting the editor. Existing C# dialog options are unchanged;
verified JavaScript opts the component into its shared guard.

An already visible editor receives focus without running another initializer.
An initialization gate spans the synchronous callback and actual dialog open,
including nested change/open handlers. Another create/edit action cannot overwrite
its draft or context. Async initializers are unsupported. `loadAndOpen` instead
reserves one asynchronous read before running a synchronous initializer; the
caller's explicit current-scope predicate must return literal true before the
read and before/after initialization. Read failures release only that reservation
with static feedback. They do not acknowledge persistence. Actual initialization
still supplies the existing fields/readOnly state; it does not change model binding,
authorization, actors, CSRF or server mutation order. Orchestration server-validation
reopen uses the same guarded path while retaining server-rendered field values.

Marked record IDs and orchestration DomainId/OwnerTeamId/Tags participate in shared
private baselines. Actual chip commits therefore stay dirty after clearing the
visible entry box. Actor metadata and anti-forgery tokens remain unmarked. Shared
discard cancellation preserves the draft; accepted actual close permits a later
initializer. There is no per-host dirty-state algorithm or save acknowledgement.

An allowed existing native submit reserves a private same-page gate immediately.
Owned before-close and final canClose veto dismissal, including a submit starting
during discard. Duplicate submits and initialization stay blocked. A following
task releases the gate only if that same submit event was cancelled by delegated
validation; otherwise it remains for this page instance. Controls are not disabled
or rewritten during multipart/body construction. There is no automatic retry,
server-success inference, timeout unlock or cleanup of uncertain user data.

This is not server idempotency, cross-page retry protection or server-outcome
reconciliation. Closing/navigation/cancellation cannot prove absence or undo of
a server effect. A server-validation reopen retains the rendered values as its
opening baseline; it does not reconstruct prior persisted values or establish
dirty state for untouched values returned by a failed native POST. That outcome/
retry behavior needs separate qualification. Team membership and modern trigger/stage/task/review editors remain
separate consumers. The shared helper, actual bindings/hidden markers and matched
Foundation state/Dialog assets must ship in one immutable candidate. Rollback
retains source/evidence/user edits and possible server effects. Controlled tests
are not actual native submission/navigation, browser/assistive/host QA or UAT.

The stage Details native task dialog now uses this adapter with its existing
CreateTask handler, which already handles create/edit on the server. Create,
editable GET initialization and server-validation reopen share the guarded path.
Visible drafts are focused without reset or another fetch. One pending read
reserves initialization; later create/edit intents cannot replace its context.
The editable read binds the button identity/mode and exact attached orchestration,
version and stage fields. Returned TaskId and StageId must match. Context,
destination and capability checks run again before initialization, and scope is
rechecked after synchronous field-change callbacks before opening.

Declared hidden task identity/context/configuration/chip backing fields opt into
shared tracking; generated anti-forgery fields are not marked. Accepted native
submission uses the existing same-page pending/delegated cancellation/final-close
contract. Read-only inspection retains its existing component requirements and
its prevented-submit behavior. ButterMorph subeditors, parallel-group AJAX
dialogs and the modern designer drawer remain separate consumers. This change
does not establish a page-wide write lock, native outcome reconciliation or
cross-page retry policy. Server-validation payloads remain an opening baseline,
not reconstructed original values. Matched rollback includes the helper's new
read API, task binding and hidden markers, retaining all task/data/audit/evidence
and possible server effects.
