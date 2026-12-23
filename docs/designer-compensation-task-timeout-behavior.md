# Compensation task timeout behavior receipt

The client additionally requires action/wait in
designer-compensation-task-timeout-response.md and reconcile controls in
designer-compensation-task-timeout-reconcile-controls.md, plus delay in
designer-compensation-task-timeout-reconcile-delay.md. Together with activation
and group membership in designer-compensation-task-group.md and target identities
in designer-compensation-task-targets.md and messaging schema controls in
designer-compensation-task-schema-controls.md, seventeen combined
receipts are now required. The behavior/failure contract remains unchanged.

SaveCompensationTask adds timeoutBehaviorApplied with contract
compensation-task-timeout-behavior-v1. Seven members bind actual task, stage and
plan-version identities, policy presence, built timeout behavior and the actual
FailTimeoutBehaviorPolicy error code. Scalars are copied before Upsert and the
receipt is returned after its awaited completion. Existing complete input capture
prevents later caller edits from replacing the selection; repository mutation
cannot relabel the built snapshot. Builders, parsing/defaults, actor/authentication,
CSRF, draft/membership and mutation order are unchanged.

The existing builder selects Fail, Wait or Reconcile; unsupported legacy input
still falls back to Fail. The modern editor captures its selected behavior once
for both preflight and the single serialized body, requiring one of its three
declared choices when active. This does not restrict legacy server callers or
rewrite inactive controls. Disabled policy has empty behavior and null failure
code. Wait and Reconcile have null failure code; their unused raw failure text
is not acknowledged.

For Fail, the existing builder preserves nonblank failure text exactly, including
leading and trailing spaces. It substitutes TIMEOUT only for .NET whitespace-only
input. The client uses the explicit .NET whitespace set, not JavaScript trim:
NEL is whitespace, while BOM is retained as explicit text. No uppercase, Unicode
normalization or control rewrite is introduced. The set is documented in the
[.NET10 String manipulation source](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/String.Manipulation.cs).
This bounded blank check does not qualify the separate retry-code ordinal casing
consumer.

All seventeen current bounded client receipts are required. Every behavior member and
identity must match the same serialized body. A missing-behavior or mismatched
response retains draft/possible-write reconciliation without projection, close
or success. Every negative test supplies the other sixteen valid receipts. Existing
owner/context, pending, first-transport checkpoint, newer-field and all matched
projection fences and generic JSON/history behavior remain unchanged. No whole
form is marked clean.

PageModel/repository ports cover all three modes, legacy unknown/numeric fallback,
create/edit, disabled existing policy and caller/model mutation across awaits.
Independent literal failure-code vectors cover empty/space/NEL/Unicode whitespace,
preserved BOM and explicit untrimmed text. Actual callback/helper ports cover all
seven receipt members, older responses, modes, the same literal error texts,
unsupported active choices before transport, inactive raw controls and one read.

This qualifies the built mode selection and applicable failure text. It does not
execute Fail/Wait/Reconcile, qualify wait/action/reconcile retry configuration,
error matching, timers, scheduling, database durability/freshness, real HTTP,
provider/native/assistive behavior, host QA/UAT, human acceptance, transactionality,
idempotency or absence of partial effects. The timeout duration contract remains
separate and unchanged; the retry-code receipt remains server-only.

Next qualify remaining reconcile retry configuration and the deliberate retry-code client contract,
then schema/provider, membership/relations/activation/placement, trigger/forward
task fields and clean-ack/session-baseline/idle-close. Renew independent exact
complete-cohort review with immutable dependencies before adoption. Matched
server/client/helper/state/Shell/Roadmaps rollback preserves definitions, drafts,
audit, evidence and possible effects; it cannot undo writes or let this strict
client accept an older server. Published packages, hosts, schema, infrastructure
and delivery gates remain unchanged.
