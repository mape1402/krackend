# Forward parallel group applied-field contract

UpdateParallelGroup retains its top-level Boolean success response and adds an
applied receipt only after a confirmed update. The forward-group-fields-v1
contract binds the actual group ID and parent stage to the command's normalized
name, join policy and maximum-agent limit. Names retain the existing trim and
128-character limit; nonpositive agent limits retain their existing null result.
Request values are captured before lookup and the normalized command/receipt
snapshot is retained across the update await.

A supplied stage ID must match the record's actual parent before mutation. An
omitted stage ID retains legacy caller compatibility. The receipt always names
the actual parent from the record; it does not assert version membership or a
broader authorization guarantee. False update results still return success:false
without applied. Existing authentication, actors, CSRF, draft/service policy and
mutation ordering remain authoritative and unchanged.

The modern forward group editor requires its supported WaitAll choice and checks
every receipt field against its one serialized request and documented name/limit
normalization. An older Boolean-only response cannot satisfy that field contract.
Wrong/missing receipts keep the owned possible-write reconciliation state without
projection, close or success. The predicate does not read later widget values,
rewrite them or mark a shared baseline clean. Existing pending, newer-field,
page/owner/configuration and literal-projection fences remain in place.

PageModel/service ports cover normalized limits and names, captured command
values across await, legacy omitted parent, explicit wrong-parent denial and no
receipt on false update. Actual callback/helper ports check all receipt fields,
old server rejection, normalization and unsupported join choice. These source
proofs are not independent database readback, provider durability, actual HTTP,
browser/assistive/host QA, UAT or human acceptance evidence.

Other editor field scopes, clean captured-persistence acknowledgements, session
baselines and idle dirty-close remain to qualify. No transaction, idempotency,
freshness or absence-of-effects guarantee is added. Match client/server/state/
Shell/Roadmaps assets and renew independent complete-cohort review before adoption.
Rollback preserves saved definitions, drafts, audit, evidence and possible writes;
reverting code cannot undo them. The old server cannot satisfy this strict client.
Published packages/hosts and human acceptance/release gates remain unchanged.
