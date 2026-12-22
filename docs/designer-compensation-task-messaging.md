# Compensation task messaging destination receipt

The current callback additionally requires the bounded retry control receipt in
designer-compensation-task-retry-controls.md. The messaging contract below is
unchanged, and delay/error-code selection remains outside those retry controls.

SaveCompensationTask adds messagingApplied with contract
compensation-task-messaging-v1 beside its existing overview, gate, execution and
payload validation receipts. Seven members bind actual task/stage/plan-version
identities to the built Messaging topic, routing scope and semantic version.
Existing complete input capture occurs before lookup; these effective values
are copied before Upsert and returned after its awaited completion. Original
request or repository-model mutation across awaits cannot relabel the receipt.
Builders, actor/auth/CSRF, draft/membership, other configuration/policies,
relations/order and failure behavior remain unchanged.

The existing builder trims topic and nonblank routing scope; blank scope becomes
null and leaves provider-specific default routing unresolved. Semantic version
is the existing built numeric value, so leading zeros disappear. Legacy server
parsing/defaults remain: blank or unparsable input falls back to1.0.0 and parsed
negative segments clamp to zero. This receipt does not confirm a specific
provider, subscription, exchange, schema binding, runtime destination or delivery.

The modern editor accepts an empty version or three nonnegative decimal integer
parts within the existing32-bit range before transport. It compares the default
or canonical numeric version, trimmed topic and exact nullable routing scope
against its single serialized request. All six bounded receipts are required,
and every messaging member must match. Older four-receipt servers or mismatches retain
draft/possible-write reconciliation without projection, close or success.
Every negative receipt test supplies the other four valid contracts. The client
does not reread newer controls, rewrite normalized fields or clean a whole-form
baseline. Existing pending, owner/context, checkpoint, newer-field, strict
response and projection fences remain; generic JSON/history contracts stay intact.

PageModel/repository ports cover create/edit, whitespace/leading-zero
normalization, legacy version/default/null-scope rules and request/model mutation
across awaits. Actual callback/helper ports cover all seven members, older
responses, normalized/default/max-range versions, retained raw input and rejected
unsupported versions before transport. These service/source proofs do not
establish independent database reads/durability/freshness, actual HTTP/provider
or message dispatch, native browser/assistive behavior, host QA/UAT, human
acceptance, transactionality, retries, idempotency or absence of partial effects.

Schema/provider configuration, retry/timeout, parallel membership, relations,
activation/placement, scoped clean acknowledgement, session baselines and idle
dirty-close remain separate qualification scopes. Renew independent exact
complete-cohort review with immutable dependencies before adoption. Rollback
matches server/client/helper/state/Shell/Roadmaps and preserves definitions,
drafts, audit, evidence and possible effects; reverting cannot undo writes or
make an older server satisfy the strict client. Published packages/hosts and
delivery/acceptance gates remain unchanged.
