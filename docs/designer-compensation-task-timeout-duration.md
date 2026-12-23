# Compensation task timeout duration receipt

The current client also requires the independent mode/applicable failure-code
receipt in designer-compensation-task-timeout-behavior.md and the action/wait
receipt in designer-compensation-task-timeout-response.md, plus reconcile controls
in designer-compensation-task-timeout-reconcile-controls.md and delay in
designer-compensation-task-timeout-reconcile-delay.md. Activation and group
membership have separate receipts, including designer-compensation-task-group.md.
Target identity/order is acknowledged in designer-compensation-task-targets.md;
messaging flags are in designer-compensation-task-schema-controls.md. The combined
requirement is seventeen; the duration contract below is unchanged.

SaveCompensationTask returns timeoutApplied with contract
compensation-task-timeout-duration-v1. Its six members bind actual task, stage
and plan-version identities and built policy presence to actual Timeout.Value.Ticks
as invariant decimal text. The handler copies these scalars before Upsert and
returns the receipt after its awaited completion. Original-request changes during
lookup or repository-model changes during Upsert cannot relabel that snapshot.
The complete existing request capture and other receipts stay unchanged.

The existing timeout builder clamps seconds to at least one, then uses
TimeSpan.FromSeconds(double). The client captures the timeout control once,
preserves its existing blank default of thirty seconds, and compares the receipt
with that single serialized body. The tick conversion follows the separately
qualified fixed-delay contract: scale by10000000, truncate fractional ticks,
format full integer digits with toFixed(0), and special-case the maximum double
boundary to9223372036854775807. It does not pass ticks through a JSON double.
An active duration must be finite and in range before transport; no raw control
value is rewritten. Disabled policy returns null ticks and does not acknowledge
inactive raw timeout fields, including an oversized finite value.

All seventeen current bounded client receipts are required. Every duration member and
identity must match. A missing-duration or mismatched response retains the
draft and possible-write reconciliation state without projection, close or
success. Each negative test supplies the other sixteen valid receipts. Existing
owner/context, pending, first-transport checkpoint, newer-field and all matched
projection fences remain; no whole-form baseline is acknowledged.

PageModel and actual callback/helper ports exercise independent literal expected
values for minimum clamp, fractional ticks, full digits above the safe-integer
range and the maximum. Separate cases cover removing an existing policy,
caller/model mutation across awaits, every receipt member, an older response,
active unsupported values before transport, the blank default and one control
read. These are source/service-port proofs, not a running timer, elapsed-time
measurement, timeout behavior execution, database durability/freshness, real HTTP,
provider/native/assistive behavior, host QA/UAT, human acceptance, transactionality,
idempotency or absence of partial effects.

This receipt qualifies only policy presence and duration. Fail/Wait/Reconcile
selection, failure code, wait/action and reconcile retry fields remain separate.
The retry-code server snapshot at7d2a1ff4 remains independent: its client
normalization/receipt gate is still unfinished. That work needs deliberate .NET
whitespace/ordinal Unicode interoperability; ordinary JavaScript trim/full
uppercase is insufficient. Advancing this independently qualified duration scope
does not imply that the retry-code client gate passed.

Remaining schema/provider, membership/relations/activation/placement, trigger/
forward-task fields and clean-ack/session-baseline/idle-close scopes still require
qualification. Renew independent exact complete-cohort review with immutable
dependencies before adoption. Rollback matches server/client/helper/state/Shell/
Roadmaps; reverting cannot undo writes or let the strict client accept an older
server. Preserve definitions, drafts, audit, evidence and possible effects.
Published packages, hosts, schema, infrastructure and delivery gates stay unchanged.
