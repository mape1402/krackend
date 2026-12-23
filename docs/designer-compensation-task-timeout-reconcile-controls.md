# Compensation task reconcile retry controls receipt

SaveCompensationTask returns timeoutReconcileApplied with contract
compensation-task-timeout-reconcile-controls-v1. Eight members bind the actual
task, stage and plan-version IDs, built reconcile-policy presence, retry count,
strategy type and stop-on-non-retryable setting. The handler copies scalars from
the built retry policy before awaiting Upsert; later request or model mutation
does not rewrite the response. Existing request capture and server mutation,
authentication, CSRF, draft and membership rules remain unchanged.

Only a built Reconcile retry policy acknowledges these controls. Wait, Fail or
no timeout policy returns false presence, null count/stop and empty strategy.
The existing builder clamps negative retry counts to zero, builds Fixed and
sets stop-on-non-retryable to false for this editor. Those policies are unchanged;
the stop flag is an effective invariant, not an editable control in this form.

The callback captures count and strategy once before transport. Active Reconcile
requires an integer representable by the server int32 field and the sole Fixed
choice. It compares the built clamped count and effective settings against the
same serialized body. Inactive strategy remains unacknowledged and is not
rewritten. Client-side checks do not replace server authorization or validation.

All fourteen current bounded client receipts are required. A missing, older or
mismatched response keeps the draft and possible-write reload/reconciliation
state without projection, close, success or automatic retry. Tests supply the
other thirteen valid receipts when isolating each new mismatch. Existing context,
owner, strict JSON, pending, newer-field and projection/history fences remain.

PageModel/repository ports cover create/edit, zero/negative/int32-maximum counts,
inactive modes and mutation across awaits. Callback/helper ports cover every
member in active and inactive scope, older responses, literal count boundaries,
invalid count/strategy before transport, inactive strategy and single capture.
These are controlled source/service ports, not actual reconcile scheduling,
error matching, HTTP/provider/database/native/assistive behavior or QA/UAT proof.

Reconcile delay is covered by designer-compensation-task-timeout-reconcile-delay.md.
Reconcile error-code acknowledgement and the deliberate retry-code client
normalization contract remain separate. This receipt does not
complete the designer's captured clean acknowledgement, session baseline or
dirty-close lifecycle. Qualify the exact complete source/dependency cohort with
independent review before adoption. No package publication, host deployment,
infrastructure change, human acceptance or transactionality claim is introduced.
Matched rollback preserves saved definitions, drafts, audit and evidence; source
rollback cannot undo writes or let this strict client accept an older response.
