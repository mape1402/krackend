# Modern editor read ownership

The shared explicit-DI OrchestratorEditorLoad fences asynchronous reads for the
active modern custom drawer. Forward task, stage and trigger, forward/compensation
parallel group, and compensation stage/task entry points all use it. The latest
intent may supersede an older read while the drawer is hidden. A visible draft
is focused without another read or initializer. An owned write prevents a read
from starting or presenting through the existing pending-operation gate.

Each request keeps a private generation and Boolean current-context predicate.
Close and Escape invalidate outstanding generations, including Escape while the
drawer is still hidden. A stale completion cannot open the closed drawer, build
controls, replace another editor, report an obsolete failure or clear a newer
read's pending state. This is a local page fence; invalidation does not cancel
network transport or prove that the server did no work.

The current predicate binds attached drawer, orchestration/version, origin/path
and the pinned stage-page/compensation read endpoint configuration. Read callbacks
return a synchronous presentation function. Controls and their schema attachment
callbacks are constructed only after the generation and scope are checked. Task
and forward-stage multistep reads check currency before an obsolete follow-up GET.
There is no automatic read retry; a failed current request uses static feedback
and a later explicit request may try again. Private response/exception text is
not copied into these read errors or unavailable placeholders.

Returned task ID/stage, stageId, trigger ID and parallel-group ID must match their
requested records. Compensation group and explicitly requested task owners must
match their stage. Compensation task activation can supply no parent stage; that
existing route accepts the requested matching task with its nonblank server-resolved
owner. A wrong record can only produce static unavailable feedback, never editable
fields for that response. This does not establish server authorization, schema
completeness, database freshness or successful persistence.

Missing shared loader denies editable reads. Legacy read-only inspection retains
its prior component requirements and disabled controls; that compatibility path
does not acquire the new generation guarantee without the helper. Save authority,
CSRF, mutation order, pending-write uncertainty and server contracts are unchanged.

Tests execute the actual five loader functions, common drawer/close/Escape binding
and shared helper through controlled DOM, read responses and form factories. They
cover all eight view/owner entry variants, stale completion, latest intent, context
changes, deferred construction, identity errors, read-only compatibility and static
errors. Form factories are controlled ports; this is not actual browser navigation,
full form/schema integration, assistive, host QA, UAT or acceptance evidence.

Matched rollback removes loader/host/script binding/invalidation together and
preserves user drafts, source, data/audit/evidence and possible server effects.
No baseline acknowledgement, idle dirty-close protection, newer-field save fence,
JSON save qualification or availability fix is added. Those remaining contracts
are recorded in designer-editor-operation.md and designer-feedback-lifecycle.md.
