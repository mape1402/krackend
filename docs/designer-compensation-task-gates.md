# Compensation task condition and transformation receipt

SaveCompensationTask retains its overview receipt and additionally returns
gateApplied with contract compensation-task-gates-v1. The receipt binds the same
task, stage and plan version IDs to the condition/transformation flags and their
effective DSL fields. Both receipts are returned only after awaited repository
Upsert. The four gate inputs are captured before plan lookup, and the built
effective fields before Upsert, so changes to the request or repository model
across those awaits cannot relabel them. Existing overview, draft, membership,
unique-key, actor/auth/CSRF, configuration, policy and relation/order rules remain.

The current modern callback additionally requires the separate dispatch/error
receipt documented in designer-compensation-task-execution.md. The overview
and condition/transformation contracts themselves remain unchanged.

Existing DSL semantics are retained. A disabled condition has empty effective
text; an enabled blank condition builds true, while a nonblank expression retains
exact whitespace. A disabled transformation has empty effective text. An enabled
blank transformation retains its flag but the existing builder produces no
transformation object, so its effective text is empty. An enabled nonblank
transformation retains exact DSL text. This receipt does not claim a nonnull
transformation object for an enabled blank field, semantic DSL validation or
execution success. Inactive raw editor values are not rewritten or marked clean.

The modern callback requires both overview and gate receipts against its one
serialized body. Every gate member must match, including the actual identities.
An older overview-only response or a different gate field retains the draft and
possible-write reconciliation requirement without projection, close or success.
The predicate does not reread newer controls, rewrite normalized values or clean
the whole form. Existing pending, owner/context, checkpoint, newer-field and
projection fences remain; generic JSON/history callers keep their contracts.

PageModel/repository ports cover independent flag combinations, blank/nonblank
DSL semantics and request/model mutation across awaits. Actual callback/helper
ports cover every gate member with a valid overview, overview failures with a
valid gate receipt, older responses and active/inactive effective values. These
are service/source-contract proofs, not independent database reads/durability/
freshness, actual HTTP/provider, native browser/assistive, host QA/UAT or human
acceptance. Partial effects remain possible; no transaction, retry, idempotency
or absence-of-effects guarantee is added.

Configuration, dispatch/error/retry/timeout policies, schema/provider resolution,
parallel membership, relationships/activation and placement remain outside these
receipts. Scoped captured-persistence acknowledgement, session baselines and idle
dirty-close still need qualification. Renew exact independent complete-cohort
review with immutable dependencies before adoption. Rollback matches server/
client/helper/state/Shell/Roadmaps assets and preserves definitions, drafts,
audit, evidence and possible effects; reverting cannot undo writes or make an
older server satisfy this strict client. Published packages/hosts and delivery/
acceptance gates remain unchanged.
