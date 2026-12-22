# Compensation task overview receipt

SaveCompensationTask adds compensation-task-overview-v1 to its successful
success/id response after awaited repository Upsert. The receipt binds the actual
task, parent stage and plan version IDs to normalized key, name, notes, the
supported Messaging kind and availability. Key/name/notes retain trimming; a
blank name uses the trimmed key. It qualifies overview fields only, not task
configuration, dispatch, error/retry/timeout policies, gates, schema/provider
resolution, parallel membership, relation activation or insertion placement.

The current modern callback also requires the separate effective condition and
transformation receipt documented in designer-compensation-task-gates.md. The
overview contract itself is unchanged; remaining configuration and policy scopes
are still separate.

After existing required-field/kind validation and before plan lookup is awaited,
the handler captures the requested stage/task IDs and editable overview values.
These captured values drive lookup and overview mutation. The receipt is then
captured from the actual record before Upsert, so original-request or repository-
model mutation across those awaits cannot relabel it. Repository failure cannot
return a success receipt; partial in-memory or persisted effects remain possible.
Existing draft, stage/task lookup, parent membership, unique-key, actor/auth/CSRF,
configuration and policy construction, relation and ordering rules remain.
Other inputs have not gained snapshot or persisted-scope qualification through
this overview contract.

The modern callback accepts its declared Messaging option before transport and
checks all nine receipt members against its one serialized request. An older
success/id response or any different member retains the draft and possible-write
reconciliation requirement without projection, close or success. It does not
reread newer controls, rewrite normalized values or mark the whole form clean.
Existing pending, owner/context, checkpoint, newer-field and projection fences
remain. Other JSON/history callers retain their existing contracts.

PageModel/repository ports cover create/edit, both availability values, text
normalization/name fallback, request/model changes across awaits and Upsert
failure. Actual callback/helper ports cover every receipt field, older servers,
normalization and unsupported kind before transport. These are service/source
proofs, not independent database reads/durability/freshness, actual HTTP/provider,
native browser/assistive, host QA/UAT or human acceptance. No transaction, retry,
idempotency or absence-of-effects guarantee is added. The remaining configuration
and relationship scopes, captured-persistence acknowledgement, session baselines
and idle dirty-close still need qualification.

Match server/client/helper/state/Shell/Roadmaps assets and the complete immutable
dependency cohort for renewed independent review before adoption. Rollback
preserves definitions, drafts, audit, evidence and possible effects; reverting
cannot undo writes. An older server cannot satisfy this strict client. Published
packages/hosts and delivery/acceptance gates remain unchanged.
