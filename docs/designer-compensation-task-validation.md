# Compensation task payload validation receipt

SaveCompensationTask adds validationApplied with contract
compensation-task-validation-v1 beside its existing overview, gate and execution
receipts. The ten members bind actual task/stage/plan-version identities to the
request and response validation flags, effective DSL text and effective error
codes. The complete input is already copied before lookup. The new receipt
copies built Messaging configuration fields before Upsert and returns only after
its awaited completion, so request or repository-model mutation across awaits
cannot relabel those values. Existing builder, actor/auth/CSRF, draft/membership,
configuration, policy, relation/order and failure behavior are unchanged.

Each disabled validator has empty effective DSL/error fields and a false flag.
Enabled DSL retains exact whitespace, with null becoming empty text; an empty
enabled validator still has a validation object. Existing error-code behavior
trims nonblank text and uses TriggerValidationFailed for blank/null input, even
for task request/response validation. This source change preserves that legacy
default. It does not establish semantic DSL validity, provider/schema resolution
or successful execution of the validator. Inactive raw inputs are not rewritten
or acknowledged as clean.

The modern callback requires these four receipts plus the bounded messaging
destination receipt in designer-compensation-task-messaging.md against one
serialized request.
All ten validation members must match, including actual identities. Older
overview/gate/execution-only responses and any mismatched validation member
retain the draft and possible-write reconciliation requirement without projection,
close or success. Every negative test supplies the other required valid contracts
so they cannot mask the intended failure. The predicate does not reread newer
controls or acknowledge a whole-form baseline. Existing ownership, context,
pending, checkpoint, newer-field, strict response and projection fences remain;
generic JSON/history contracts are unchanged.

PageModel/repository ports cover independent flags across create/edit, exact DSL
and trimmed error values, null/blank semantics and request/model changes across
awaits. Actual callback/helper ports cover every member, older servers, all flag
combinations and retained blank/raw values. These service/source proofs do not
establish an independent database read, durability/freshness, actual HTTP/native
browser/assistive behavior, validation execution, host QA/UAT, human acceptance,
transactions, retries, idempotency or absence of partial effects.

Messaging/schema configuration, retry/timeout, parallel membership, relations,
activation/placement, scoped clean acknowledgement, session baselines and idle
dirty-close remain separate qualification scopes. Renew independent exact
complete-cohort review with immutable dependencies before adoption. Rollback
matches server/client/helper/state/Shell/Roadmaps and preserves definitions,
drafts, audit, evidence and possible effects; reverting cannot undo writes or
make an older server satisfy the strict client. Published packages/hosts and
delivery/acceptance gates remain unchanged.
