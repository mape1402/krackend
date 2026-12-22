# Modern task save response and request identity

The modern CreateTask FormData path now requires HTTP ok, parsed JSON with
literal success:true and a nonblank string id. An edit must return its exact
opening task ID; creation requires a new nonblank returned identity. Redirects
are denied at fetch and a reported redirected response is rejected. False,
missing, malformed, wrong-identity or unconfirmed responses do not start roadmap
projection, close the editor or emit success. Possible writes require reload and
reconciliation without retry or compensating mutation.

The form captures its page origin/location and stage-page configuration at
construction. Before transport, it requires the same context and the exact
declared same-origin CreateTask URL derived from that stage. One real FormData
instance is constructed and sent unchanged. Exactly one taskId, NewTask.TaskId,
NewTask.StageId and anti-forgery token must match the declared task/stage/token.
Duplicate, missing, disabled or changed identity/token controls deny before
transport. Request headers and the existing JSON handler contract remain intact.
The page/configuration context is checked again after JSON parsing, and the owned
gate rechecks attached editor/orchestration/version before projection.

The operation remains pending during response parsing and confirmed projection.
The first-transport FormState checkpoint still preserves newer field/control/File
changes, with unconfirmed effects fenced from another modern write. Refresh/token
changes after transport do not alter the already captured body or acknowledge
newer draft values. Only static local failure copy is shown; response/error bodies
and token values are not echoed, logged or stored by these guards.

This qualifies the response/request identity prerequisite. It does not acknowledge
the complete task field scope as persisted or mark a shared baseline clean. The
server's existing success/id response does not describe every applied field;
configuration, optional gates, relationship/group and compensation scopes still
need a deliberate captured-persistence contract. Footer response prerequisites are
in designer-footer-save-responses.md; session baselines and idle dirty-close
remain to qualify. Legacy native navigation
is unchanged; its redirect is not a persistence acknowledgement.

Actual-script FormData, response and pending-operation ports cover create/edit,
literal JSON/identity failures, malformed/redirected results, one-body capture,
duplicate/changed controls, declared action/context and delayed JSON/newer edits.
They are not real HTTP/provider/browser/assistive/host QA/UAT evidence. Existing
server auth, actors, draft policies, CSRF, validation and service outcomes remain
authoritative. No transaction, idempotency, freshness or absence-of-effects proof
is added. Match client/server/state/Shell/Roadmaps assets for qualification and
independent exact-cohort review before package/host adoption.

Rollback preserves task data, drafts, audit and evidence and must reconcile any
possible completed write. Restoring the older HTTP-only client would remove this
response gate; it cannot undo a save or restore a one-time effect. Published
packages/hosts and human acceptance/release gates remain unchanged.
