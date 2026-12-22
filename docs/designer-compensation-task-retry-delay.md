# Compensation task fixed retry delay receipt

SaveCompensationTask adds retryDelayApplied with contract
compensation-task-retry-delay-v1. Six members bind actual task/stage/plan-version
identities and policy presence to the built fixed delay's exact TimeSpan ticks.
Ticks are invariant decimal text, avoiding precision loss from a JSON number
above JavaScript's safe-integer range. The existing complete input capture stays
unchanged; built ticks are copied before Upsert and returned after its awaited
completion. Request/model changes across awaits cannot relabel that snapshot.
Builders, other receipts, actor/auth/CSRF, draft/membership and mutation order stay
unchanged. No runtime retry is performed by this handler.

The existing builder clamps negative seconds to zero and calls Duration's
TimeSpan.FromSeconds(double). The [.NET10 implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/TimeSpan.cs)
scales seconds to ticks, truncates fractional ticks and returns MaxValue at its
upper double boundary. The client matches that conversion, including the exact
maximum-tick special case. It formats an already-truncated integer with toFixed(0),
preserving full integer digits even where Number.toString would choose a shorter
round-trip representation. The serializer does not carry ticks as a double.

Modern active delay must be finite and within the supported TimeSpan range
before transport. The seconds control is captured once and remains the raw
serialized numeric input; no normalization is written back into the control.
Disabled policy has null ticks and does not acknowledge an inactive raw delay,
including an oversized finite value. These checks do not alter the server builder
or create a page-wide numeric validation policy. Requalify this bounded port if
the runtime's duration conversion changes.

The callback requires all seven bounded receipts and every delay member against
one serialized body. Older six-receipt or mismatched responses retain draft/
possible-write reconciliation without projection, close or success. Every
negative test supplies the other six valid contracts. Existing owner/context,
pending, checkpoint, newer-field, strict response and projection fences remain;
generic JSON/history contracts are unchanged. No whole-form clean baseline is
acknowledged.

PageModel/repository and actual callback/helper ports cover negative clamp,
sub-tick/truncated fractional delays, ordinary fractional seconds, full tick
digits above the safe-integer range and the maximum duration, with independent
expected values. They cover disabled policy, request/model mutation across awaits,
all six receipt members, older responses and unsupported active delays before
transport. These are service/source proofs, not actual scheduling/sleep/retry,
independent database durability/freshness, real HTTP/provider/native/assistive,
host QA/UAT, human acceptance, transactionality, idempotency or absence of partial
effects.

Retryable-code normalization/selection, timeout, schema/provider, membership/
relations/activation/placement and clean-ack/session-baseline/idle-close remain
separate scopes. Renew independent exact complete-cohort review with immutable
dependencies before adoption. Rollback matches server/client/helper/state/Shell/
Roadmaps and preserves definitions, drafts, audit, evidence and possible effects;
reverting cannot undo writes or make an older server satisfy the strict client.
Published packages/hosts and delivery/acceptance gates remain unchanged.
