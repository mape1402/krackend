# Compensation task reconcile retry delay receipt

SaveCompensationTask returns timeoutReconcileDelayApplied with contract
compensation-task-timeout-reconcile-delay-v1. Six members bind actual task,
stage and plan-version IDs, built reconcile-policy presence and the actual fixed
strategy delay ticks as invariant decimal text. Scalars are copied before
awaiting Upsert. Caller/model mutation cannot substitute a later duration.
The builder, captured request, lookup/authentication, CSRF, draft/membership
checks and write ordering remain unchanged.

Only a built Reconcile retry policy acknowledges delay. Fail, Wait or no timeout
policy returns false presence and null ticks. The existing builder clamps a
negative delay to zero and uses TimeSpan.FromSeconds. The client captures delay
once, retains blank-to-zero behavior and checks finite/range only for active
Reconcile. It compares exact tick text against that same serialized request.
Conversion follows the already qualified fixed-delay/timeout contracts: clamp,
multiply double seconds by ten million, truncate fractional ticks, emit full
decimal digits and map the representable upper boundary to long.MaxValue text.
No JSON numeric tick value, raw-input rewrite or policy change is introduced.

All fourteen current bounded client receipts are required. Older or mismatched
results preserve drafts and possible-write reload/reconciliation without
projection, close, success or automatic retry. Every member is tested in active
and inactive scope with the other thirteen valid receipts. Prior control, mode,
action/wait, pending/context/owner, newer-field and projection/history fences stay.
This is not whole-form clean acknowledgement or proof that no write occurred.

PageModel/repository ports test independent literal zero/negative/subtick,
fractional/large/max-boundary ticks, create/edit, inactive modes and mutation
across awaits. Actual callback/helper ports test the same values plus blank,
invalid active values before transport, unused oversized delay and single capture.
These controlled ports do not establish runtime retry scheduling, HTTP/provider,
database durability, native/assistive behavior, QA/UAT or human acceptance.

Reconcile code-list and ordinary retry-code client normalization remain separate.
Qualify the exact complete source/dependency cohort with independent review
before adoption. No package publication, deployment, schema/infrastructure or
release gate changes. Matched rollback preserves definitions, drafts, audit,
evidence and possible effects; source rollback cannot undo completed writes or
allow this strict client to accept an older server response.
