# Forward stage applied-field contract

SaveStage now adds an applied object to its existing successful success/id JSON.
The forward-stage-fields-v1 contract binds the returned stage ID and version ID
to the exact normalized command field snapshot: key, name, description, enabled
state, execution-condition flag and the resulting DSL expression. Text fields
use the existing trim behavior. A configured blank condition uses the existing
true expression; a disabled condition has no expression.

The handler captures this scope before its first await and uses the same values
for create/update, availability and the receipt. An edited record must belong to
the declared version before mutation. Existing false update, blank create ID or
false availability results return their unconfirmed response without applied.
The receipt is emitted only after all required service outcomes confirm. The
existing command order, actors, authentication, CSRF and draft policies remain.

The modern forward-stage callback verifies the versioned contract, exact ID and
every applied field against its one serialized request snapshot and documented
normalization. Missing/older or different receipts cannot trigger projection,
close or success; an attempted write keeps the owned reconciliation fence. The
predicate does not read later control values or replace them. Newer input remains
protected by the existing first-transport private FormState checkpoint.

This is a bounded server/client field-scope prerequisite for forward stages.
It is not a clean captured-persistence acknowledgement, session baseline or idle
dirty-close implementation. It does not qualify other editor families, provider
durability, actual HTTP/browser/assistive/host QA, UAT or human acceptance. No
transaction, idempotency, global ownership policy, freshness or absence-of-effects
guarantee is added. A stage update can persist before availability fails, and the
receipt is a service-confirmed contract rather than an independent database read.

PageModel/service ports verify normalized create/edit, configured/disabled gates,
no receipt on failure, wrong-version denial and a captured scope surviving an
await. Actual callback/helper ports reject each mismatched receipt field and an
older server while accepting the declared normalization. These are source proofs
bound to the complete candidate; matched server/client/dependency qualification
and renewed independent review remain required.

Rollback must match the response-producing handler and strict consuming callback.
An older server without applied cannot satisfy this client. Preserve stage data,
drafts, audit and evidence and reconcile possible writes; reverting code cannot
undo them. Published packages/hosts and acceptance/release gates remain unchanged.
