# Confirming roadmap projection outcomes

Owned editor operations now require literal true from their awaited projection.
A fulfilled callback returning false or undefined cannot close the draft or show
success. After a possible write, an unconfirmed projection preserves the editor
and reload/reconciliation state. No write is retried or compensated.

The actual refreshRoadmap queue returns true only after the requested panel and
every present forward/compensation controller confirm projection. Missing paired
roots, controllers, relations, requested panels, or older controllers returning
undefined fail closed. Optional compensation remains supported when both current
and returned fragments omit that view. A failed refresh returns false with static
feedback; it no longer converts a caught error into apparent save success. The
queue remains usable for a later explicit refresh, without automatic read retries.

The read binds the attached workspace, exact roadmap set, orchestration/version
and current location across its awaits. The returned workspace must match those
record identities. Changed context or wrong returned ownership denies application.
Relations must be an array and paired roots are checked before calling controllers.
The Roadmaps refreshFrom contract requires an array of nonblank distinct node IDs
and a viewport/canvas before replacing the current projection. It returns literal
true only after its synchronous node, viewport, counts, bindings and selection
work completes. Missing old asset support cannot silently count as success.

Projection is not transactional. A controller or subsequent step may fail after
part of the DOM/node state changed. The false outcome and owned uncertainty gate
require reconciliation; they do not prove unchanged UI or absence of server effects.
This minimal fragment validation does not establish every graph/field relationship,
server freshness, durable persistence or rendering correctness. Deferred focus is
not part of the persistence contract. Read-only and other callers may ignore the
Boolean outcome while retaining static failure feedback; they gain no save ack.

Actual-script controlled ports exercise the queue, controller fragments, context
changes, failed/legacy results and the joined caught-error/owned-operation path.
They are not real HTTP/browser/assistive/provider or host QA/UAT evidence. Task
save response JSON/identity is now qualified separately in
designer-task-save-response.md. Complete persisted-field scopes remain to
qualify, as do captured-persistence clean acknowledgements, session baselines and
idle dirty-close. Matching server, host, Shell and Roadmaps assets and independent
complete-cohort review are required before adoption.

Rollback must match host queue, Roadmaps result and Shell gate together, preserving
drafts, definitions, audit, evidence and possible effects. An older undefined-result
controller remains unqualified with this gate. Reverting code cannot undo a server
write or a partial DOM projection. Published packages/hosts and delivery gates
are unchanged by this source checkpoint.
