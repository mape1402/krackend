# Compensation stage editable-field receipt

SaveCompensationStage returns compensation-stage-fields-v1 after awaited
repository Upsert. The receipt binds the actual stage and plan version IDs to
the editable key, name, description, availability and execution-condition fields.
Keys and descriptions are trimmed. A blank name uses the trimmed key; otherwise
the name is trimmed. An enabled blank condition becomes true; a nonblank DSL
expression retains its existing exact text. A disabled condition has empty text.
The top-level success/id result remains compatible with existing callers.

The handler copies every scalar request field before its first await, then
captures the applied editable fields before Upsert. Changes to the original
request or the repository's in-memory model cannot relabel that snapshot. Upsert
failure cannot return a success receipt. This describes a service-confirmed
scope, not an independent database read, durability or freshness guarantee.
Existing draft, stage lookup, unique-key, actor, authorization, CSRF, placement
and ordering rules remain in force; partial in-memory or persisted effects remain
possible on failure.

The modern compensation-stage callback compares every receipt field against its
one serialized request. An older server without the contract, or any different
field, leaves the possible-write reconciliation state without projection, close
or success. Existing pending, owner/page/configuration, newer-field and explicit
projection checks remain. Validation does not reread newer controls, rewrite
values or mark a whole-form baseline clean. Forward-stage linkage, insertion
placement and ordering are outside this editable-field receipt. Other stage/task,
configuration and relationship contracts remain separately qualified.

PageModel/repository ports cover create/edit, name fallback, enabled/disabled
conditions, blank/nonblank DSL, cross-await snapshots and Upsert failure. Actual
callback/helper ports cover every receipt field and older responses. They are
source proofs, not real HTTP/provider, native browser/assistive, host QA/UAT or
human acceptance. Scoped clean acknowledgement, session baselines and idle
dirty-close remain pending. No transaction, retry, idempotency or absence-of-
effects guarantee is added.

Match handler/client/state/Shell/Roadmaps assets and renew independent complete-
cohort qualification before adoption. Rollback preserves definitions, drafts,
audit, evidence and possible effects; reverting cannot undo writes. An older
server cannot satisfy this strict client. Published packages/hosts and existing
acceptance/release gates remain unchanged.
