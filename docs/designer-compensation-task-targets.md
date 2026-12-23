# Compensation task relation target receipt

SaveCompensationTask returns relationTargetsApplied with contract
compensation-task-targets-v1. Its five members are contract, id, stageId,
versionId and targets. Each target is the built ForwardElementType name, a colon,
and the built ForwardElementId. The array includes only the saved task's rows in
their built order and is copied before awaiting repository Upsert. Request,
relation or collection mutation across awaits cannot relabel this snapshot.

The modern callback requires all seventeen bounded compensation-task receipts,
including messaging flags in designer-compensation-task-schema-controls.md and
version in designer-compensation-task-schema-version.md.
Every returned target must exactly match the same serialized relation at that
position, with the actual returned task/stage/version IDs. Matching activation
policies and counts alone cannot acknowledge a different target, type, dropped
or extra row, duplicate or changed order. Missing, older, malformed or different
responses retain draft and possible-write reload/reconciliation, without
projection, close, success or automatic retry. The client does not approximate
ULID parsing, enum normalization or case-insensitive distinct filtering.

Existing legacy construction is unchanged: it skips unparsed relation strings,
filters raw duplicates using OrdinalIgnoreCase, trims split entries and parses
enum names without case sensitivity, including numeric enum values. ParseId
retains its existing generated-ID fallback for malformed identifiers. The receipt
reports that actual generated ID; it does not echo the submitted malformed value.
The modern exact comparison consequently refuses a false acknowledgement after
such a possible write. This change neither prevents that legacy write nor
validates that a target exists in the selected orchestration/version. Domain
membership validation remains separate work. Authentication, CSRF, draft rules,
relation construction, mutation order and persistence are unchanged.

PageModel ports cover create/edit with Task/Trigger ULIDs, built order,
other-task exclusion, replacement/removal, standalone tasks, legacy parsing,
duplicate/skipped rows, generated-ID fallback and mutation across repository
awaits. Callback/helper ports cover all five members for linked/unlinked tasks,
create/edit, missing receipts, exact serialized identity after live selection
mutation, and changed type/ID/order/count/duplicates/nonarrays/nonstring rows.
The activation fixture now uses canonical ULIDs rather than synthetic GUIDs.

These are built-state receipts and controlled ports, not post-save database,
native UI, HTTP/provider/runtime, domain-membership or QA/UAT proof. Group/task
placement, code-list contracts, provider binding, remaining fields, session
baseline, dirty-close and whole-form captured clean acknowledgement remain open.
retryCodesApplied remains server-only. Renew independent review and qualification
of the complete immutable source/dependency cohort before adoption. No package,
host, infrastructure, schema, stage, human acceptance or release gate change.
Matched rollback preserves definitions, drafts, audit, evidence and possible
effects; reverting source cannot undo prior writes or accept older responses.
