# Compensation task dispatch and error-choice receipt

The current modern callback additionally requires the payload validation and
messaging destination receipts in designer-compensation-task-validation.md and
designer-compensation-task-messaging.md. The execution contract below is
unchanged; validation execution and other policy scopes remain separate.

SaveCompensationTask retains its overview and gate receipts and adds
executionApplied with contract compensation-task-execution-v1. This receipt
binds the same actual task, stage and plan version IDs to the effective dispatch
type and error policy. Both input strings are captured before plan lookup; the
built enum values are captured before Upsert and returned only after its awaited
completion. Original-request or repository-model mutation across those awaits
cannot relabel them. Existing case-insensitive enum parsing and legacy defaults
(FireAndForget and Stop) remain. Actors, authorization, CSRF, draft/membership,
configuration, other policies and relation/order rules remain unchanged.

The modern callback requires overview, gate and execution receipts plus the
separate payload validation and messaging receipts against its single serialized request.
Its declared dispatch options are FireAndForget and FireAndWaitCallback;
its declared error choices are Stop and Continue. Other selections fail before
transport. Every execution receipt member must match the captured request and
actual identities; an older overview/gate-only response cannot start projection,
close or success. A possible write followed by an unconfirmed result retains
the draft and reconciliation requirement. No newer-control reread, value rewrite
or whole-form clean acknowledgement is added. Existing pending, ownership,
context, checkpoint, newer-field and projection fences remain; generic JSON/
history callers retain their contracts.

PageModel/repository ports cover create/edit, every supported choice combination,
legacy fallback and request/model changes across awaits. Actual callback/helper
ports cover every execution member, older responses, supported combinations and
unsupported choices before transport. Every negative receipt test supplies the
other valid contracts to preserve independent coverage. These are service/source
proofs, not actual dispatch/callback delivery, error-policy execution, database
durability/freshness, real HTTP/provider/native/assistive, host QA/UAT or human
acceptance. Partial effects remain possible; no transaction, retry, idempotency
or absence-of-effects guarantee is added.

Retry/timeout, configuration/request-response validation, schema/provider,
parallel membership/relationships/activation/placement, captured-persistence
acknowledgement, session baselines and idle dirty-close remain separate scopes.
Renew independent exact complete-cohort review and immutable dependency
qualification before adoption. Rollback matches server/client/helper/state/
Shell/Roadmaps and preserves definitions, drafts, audit, evidence and possible
effects; reverting cannot undo writes or make an older server satisfy this
strict client. Published packages/hosts and delivery/acceptance gates remain.
