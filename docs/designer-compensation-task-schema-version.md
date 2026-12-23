# Compensation task schema contract version receipt

SaveCompensationTask returns schemaVersionApplied with contract
compensation-task-schema-version-v1. Six members bind actual task/stage/plan-version
IDs, actual binding presence and the built SemanticVersion string. The values
are copied from the actual binding before awaiting repository Upsert. Request,
model or binding mutation across awaits cannot relabel the captured version.
An absent binding returns null version, leaving unused raw selection unacknowledged.

The client now requires all eighteen bounded compensation-task receipts. It
captures schema validation/key/version once for the serialized body after existing
schema-state synchronization. If that body will produce a binding under the
existing validation-OR-.NET-nonblank-key rule, an empty version uses 1.0.0 and a
nonempty version must contain exactly three ASCII nonnegative integer parts,
each at most 2147483647. Leading zeroes are accepted and normalized only in the
comparison. Invalid active versions are rejected before transport and retain
deliberate save eligibility. Inactive raw versions are preserved without parsing
or acknowledgement. The source input is not rewritten.

Returned binding presence, every scope member and the effective version must
match the same serialized request. A missing, older, malformed or mismatched
receipt retains draft and possible-write reload/reconciliation, without
projection, close, success or automatic retry. Live controls changed after
serialization cannot substitute another version for the captured request.

Legacy server parsing remains unchanged: whitespace/invalid/wrong-count/overflow
falls back to 1.0.0; split removes empty entries and trims parts; signed Int32
parts are parsed and negative parts clamp to zero. The modern active control
accepts the bounded subset above; it does not emulate those legacy expansions.
No server binding construction, activation, normalization, parser, authorization,
CSRF, draft check or mutation-order change.

PageModel ports cover create/edit, ordinary/leading-zero/empty/max versions,
legacy invalid/empty-part/signed/trimmed/overflow values, absent or removed
bindings and request/model/binding mutation across awaits. Callback/helper ports
isolate every six-member mismatch with seventeen other valid receipts, create/edit,
empty/leading-zero/max values, invalid active preflight, unused raw versions,
single version capture and live mutation after serialization. Both fixture ports
now use the declared 1.0.0 schema-version default so owned-permit checks reach
their intended write boundary. No production behavior was changed to suit a test.

This qualifies the schema version only. The independent contract-key receipt is
documented in designer-compensation-task-schema-key.md. Provider selection/default
key/generated IDs, registry/domain membership and actual schema validation remain
unqualified. retryCodesApplied remains server-only; placement/order, code-list
ordinal semantics, remaining fields, session baseline, dirty-close and whole-form
captured clean acknowledgement remain open. Controlled ports are not native UI,
HTTP/provider/database/runtime or QA/UAT proof. Renew independent exact complete-
cohort/dependency review before adoption. No publication, host, infrastructure,
schema, stage, human acceptance or release-gate change. Matched rollback preserves
definitions, drafts, audit, evidence and possible writes; source revert cannot
undo prior effects or permit older response servers.
