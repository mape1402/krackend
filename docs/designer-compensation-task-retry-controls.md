# Compensation task retry control receipt

The current callback additionally requires the separate built fixed-delay receipt
in designer-compensation-task-retry-delay.md. The scalar control contract below
is unchanged; retryable-code selection remains outside both receipts.

SaveCompensationTask adds retryApplied with contract
compensation-task-retry-controls-v1. Its eight members bind actual task/stage/
plan-version identities to policy presence, effective maximum retries, strategy
type and stop-on-nonretryable-error selection. Built scalar values are copied
before Upsert and returned only after its awaited completion. Existing complete
input capture remains unchanged, so original-request or repository-model changes
across awaits cannot relabel the receipt. Builders, actor/auth/CSRF, draft and
membership rules, mutation order and other field contracts are unchanged.

The existing builder clamps maximum retries to zero or higher and uses Fixed
for explicit compensation tasks. Disabled policy has empty strategy and null
maximum/stop values; inactive raw controls are not acknowledged as persisted or
rewritten. The modern editor denies an active undeclared strategy before
transport and compares these effective scalars with one serialized request.
Negative submitted counts retain their raw value while the receipt confirms the
existing zero normalization. Legacy server behavior remains unchanged.

This is a bounded control receipt, not a complete retry policy acknowledgement.
Delay precision and retryable-code selection/list normalization remain outside
it. They still need explicit qualification against Duration(TimeSpan) and ordered
StringComparer.OrdinalIgnoreCase parsing; raw-input echoes cannot substitute for
built-field confirmation. No retry attempt, schedule, delay, error matching or
runtime behavior is executed or verified by this receipt.

The modern callback requires those six bounded receipts plus fixed delay and every retry-control
member against its single serialized body. Older five-receipt or mismatched
responses retain draft/possible-write reconciliation without projection, close
or success. Every negative test supplies the other five valid contracts. Existing
owner/context, pending, checkpoint, newer-field, strict response and projection
fences remain; generic JSON/history behavior is unchanged. This does not clean
a whole-form baseline or acknowledge inactive raw fields.

PageModel/repository ports cover create/edit, policy and stop combinations,
removing an existing policy, nonnegative count normalization and request/model
changes across awaits. Actual callback/helper ports cover every member, older
responses, enabled/disabled selections, negative counts, unsupported active
strategy and retained inactive raw strategy. These are service/source proofs,
not independent database reads/durability/freshness, actual HTTP/provider/native
browser/assistive behavior, runtime retry execution, host QA/UAT, human acceptance,
transactionality, idempotency or absence of partial effects.

Remaining delay/code, timeout, schema/provider, membership/relations/activation/
placement and clean-ack/session-baseline/idle-close scopes need qualification.
Renew independent exact complete-cohort review with immutable dependencies before
adoption. Rollback matches server/client/helper/state/Shell/Roadmaps and preserves
definitions, drafts, audit, evidence and possible effects; reverting cannot undo
writes or make an older server satisfy the strict client. Published packages/
hosts and delivery/acceptance gates remain unchanged.
