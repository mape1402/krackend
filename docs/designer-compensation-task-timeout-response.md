# Compensation task timeout response configuration receipt

SaveCompensationTask adds timeoutResponseApplied with contract
compensation-task-timeout-response-v1. Eight members bind actual task, stage and
plan-version identities, policy presence, built behavior, applicable response
action and actual WaitTimeoutBehaviorPolicy.WaitingTime.Value.Ticks as invariant
decimal text. Scalars are copied before Upsert and returned after its awaited
completion. Complete input capture already protects lookup. The builder, legacy
parsing/defaults, actor/authentication, CSRF, draft/membership and mutation order
are unchanged.

Wait and Reconcile expose their actual OrchestrationAction; Fail and absent
policy return null action. Only Wait exposes wait ticks. Reconcile, Fail and
absent policy return null wait ticks, leaving unused raw controls unacknowledged.
The existing builder clamps Wait to one second and uses TimeSpan.FromSeconds.
The client captures action and wait controls once, retains the existing blank
wait default of seventeen seconds, checks active Wait finite/range constraints,
and compares exact tick text with the same serialized body. Its full-digit,
fraction truncation and maximum-boundary conversion follows the separately
qualified duration contract; no raw value is rewritten or JSON tick double used.

Active Wait/Reconcile actions must be one of the declared Block or Continue
choices before transport. The explicit compensation-task selector now offers
only those supported values. Inactive action inputs remain unchanged.
Legacy unknown action strings still fall back to Block; numeric enum input
remains preserved by the unchanged server parser. The modern editor does not
silently acknowledge unsupported raw selections as a different action.

Initial server tests exposed that the previous selector's Compensate option was
not part of OrchestrationActionOnTimeout and silently built Block. The correction
removes that unsupported option from this explicit editor and denies it before
transport, preserving the existing enum and legacy server fallback. No action
mapping or new compensation policy was invented. The generic forward-task form
also now offers only Block and Continue for TimeoutAction, matching the shared
enum and stage page's TimeoutActions list. Its hidden-field binding and legacy
server parsing are unchanged. This closes that option-list inconsistency; the
forward-task captured-save and inactive/legacy-input lifecycle remain separate
qualification work.

All seventeen current bounded client receipts are required. Every new member and
identity must match. An older or mismatched response retains draft/
possible-write reconciliation without projection, close or success. Every
negative test supplies the other sixteen valid receipts, independently of the
mutated receipt. Existing owner/context, pending, first-transport checkpoint,
newer-field, strict JSON, matched projections and generic history fences remain.
No whole-form clean acknowledgement is introduced.

PageModel/repository ports cover supported actions and legacy Compensate fallback across Wait/Reconcile/Fail,
create/edit, legacy unknown/numeric actions, five independent literal precision/
boundary wait values, inactive oversized Reconcile wait, policy removal and
caller/model mutation across awaits. Actual callback/helper ports cover every
member, older responses, active actions, the same wait values plus blank default,
unsupported active wait/action before transport, unused controls and one read
per action/wait control.
The actual selector-construction source/helper port separately verifies that the
explicit editor offers only Block and Continue; callback mocks alone would not
prove that option list. This remains a controlled port, not native browser proof.

These are source/service-port proofs, not execution of Block/Continue/Compensate,
waiting, reconciliation, retry scheduling/error matching, database durability/
freshness, real HTTP/provider/native/assistive behavior, host QA/UAT, human
acceptance, transactionality, idempotency or absence of partial effects.
Reconcile retry controls are covered by designer-compensation-task-timeout-reconcile-controls.md.
Reconcile delay is covered by designer-compensation-task-timeout-reconcile-delay.md.
Code-list qualification and the retry-code client normalization contract remain
separate. Finished timeout
duration and behavior/failure receipts retain their bounded scopes.

Next qualify reconcile code configuration and deliberate retry-code consumer,
then schema/provider, membership/relation targets/placement, trigger/forward
task fields and clean-ack/session-baseline/idle-close. Renew independent exact
complete-cohort review with immutable dependencies before adoption. Matched
server/client/helper/state/Shell/Roadmaps rollback preserves definitions, drafts,
audit, evidence and possible effects. Reverting cannot undo writes or let the
strict client accept an older server. Published packages, hosts, schema,
infrastructure and delivery gates remain unchanged.
