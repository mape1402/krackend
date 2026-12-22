# Compensation group editable-field receipt

SaveCompensationParallelGroup now returns an applied receipt after its awaited
repository Upsert. The compensation-group-fields-v1 contract binds actual group,
parent stage and plan version IDs to the normalized editable name, join policy
and maximum-agent limit. The existing success/id response remains present.
Compensation names retain their trim behavior without the forward group's
128-character limit. A null limit remains optional; nonpositive limits retain
their existing server rejection.

The handler copies the request's scalar scope before its first await and captures
the applied editable-field snapshot before Upsert. Later mutation of the original
request or the repository's in-memory model cannot relabel that receipt. The
receipt describes the submitted service scope, not an independent read of the
database after Upsert. A repository exception retains its existing failure path
and cannot return a success receipt. Existing plan/stage/group lookup, draft
policy, actors, authorization, CSRF, placement and mutation order remain in force.

The modern compensation-group callback requires its supported WaitAll option,
and an optional agent limit must be a positive whole number before transport.
It checks the versioned receipt and every editable field against its one
serialized request. Missing/older or different receipts retain the possible-write
reconciliation state without projection, close or success. The existing pending,
owner/page/configuration, newer-field and projection fences remain. Receipt
validation does not reread or rewrite newer controls or mark a baseline clean.

The receipt does not qualify forward-link/insertion placement or other topology
changes, compensation stages/tasks/relations, or other editor families. Those
contracts remain separate. PageModel/repository ports cover create/edit, optional
limits, snapshot identity across awaits and Upsert failure. Actual callback/helper
ports cover every receipt field, older servers, long normalized names and invalid
client limits/join choices. These are source proofs, not actual HTTP/provider,
browser/assistive/host QA/UAT, human acceptance or durable persistence evidence.

Scoped clean acknowledgement, session baselines and idle dirty-close still need
qualification. No transaction, retry, idempotency, freshness or absence-of-effects
guarantee is added. Match handler/client/state/Shell/Roadmaps assets and renew
independent complete-cohort review before adoption. Rollback preserves definitions,
drafts, audit, evidence and possible effects; reverting cannot undo them. An older
server cannot satisfy this strict client. Published packages/hosts and acceptance
and release gates remain unchanged.
