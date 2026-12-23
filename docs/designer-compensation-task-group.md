# Compensation task group receipt

SaveCompensationTask returns groupApplied with contract
compensation-task-group-v1. Its six members are contract, id, stageId, versionId,
parallelGroupId and executionMode. The identifiers and group/mode values come
from the actual built task after the existing stage membership check and before
awaiting repository Upsert. Request or repository mutation across awaits cannot
relabel these copied values. Existing authentication, CSRF, draft checks, group
parsing, mutation order and persistence behavior are unchanged.

A grouped task returns its canonical ULID and Parallel; an ungrouped task
returns an empty group ID and Sequential. Creating, retaining, moving and
removing membership use the same receipt. Other tasks' membership does not
contribute. Groups absent from the selected stage retain the existing bad-request
path; this does not establish transactionality or absence of in-memory effects.

The modern compensation-task callback now requires all seventeen bounded
receipts. Group identity and mode must match the same serialized request, with
the actual returned task/stage/version IDs. It does not approximate ULID parsing
or normalize an unexpected server response. A missing, older, noncanonical or
mismatched group receipt retains the draft and possible-write reload state,
without projection, close, success or automatic retry. Changing a live context
after transport cannot substitute a different group for the captured request.

PageModel ports cover create/edit, movement from another group, removal,
unrelated-task preservation, missing/foreign-stage group rejection and captured
request/model values across repository awaits. Callback/helper ports cover each
of the six members for grouped and ungrouped requests, create/edit, older
responses, malformed values and mutation after serialization. These ports do
not prove native UI, real HTTP/provider/database/runtime behavior or QA/UAT.

This receipt acknowledges group membership and its effective execution mode.
Relation identity/order is independently acknowledged by
designer-compensation-task-targets.md. Task placement/order, target domain
membership, code-list contracts, provider binding, remaining fields and whole-form captured clean
acknowledgement remain separate work. retryCodesApplied remains server-only.
Renew independent review and qualification of the complete immutable
source/dependency cohort before adoption. No package, host, infrastructure,
schema, stage, human acceptance or release gate is changed. Matched rollback
preserves definitions, drafts, audit, evidence and possible writes; reverting
source cannot undo completed effects or permit older response servers.
