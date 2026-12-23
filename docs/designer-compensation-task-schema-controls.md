# Compensation task messaging schema control receipt

SaveCompensationTask returns schemaControlsApplied with contract
compensation-task-schema-controls-v1. Eight members bind actual task, stage and
plan-version IDs, HasSchemaValidation, binding presence, binding validation
enabled and strict mode. Values come from the built MessagingTaskConfiguration
and its actual SchemaBinding before awaiting repository Upsert. Request, model
or binding mutation across awaits cannot relabel the copied controls.

Binding presence retains existing server behavior: validation enabled OR a
contract key containing a .NET non-whitespace character. A binding can exist
while validation is disabled. An absent binding returns null validation/strict
controls rather than acknowledging unused raw selections. Existing legacy
validation-enabled/empty-key behavior is unchanged and does not establish a
valid contract. This receipt does not validate contract key/version, provider
selection, generated IDs, default provider key or registry/domain membership.

The client now requires all eighteen bounded compensation-task receipts. It
compares every schema control and scope to the same serialized request. The
presence predicate uses the existing explicit .NET whitespace set already used
for timeout-failure blank handling: NEL is whitespace, BOM is not. This is a
presence check, not JavaScript trim/case normalization or an OrdinalIgnoreCase
code-list implementation. Live control/selection changes after transport cannot
substitute new values for the captured body.

Missing, older, malformed or mismatched schema controls retain the draft and
possible-write reload/reconciliation state without projection, close, success or
automatic retry. Unused strict selections remain untouched. Existing parser,
binding construction, validation activation, authentication, CSRF, draft guards
and mutation order are unchanged; no new preflight or schema resolution occurs.

PageModel ports cover create/edit, binding removal, validation versus binding
presence, inactive strict values, legacy empty keys, NEL/BOM and mutation of
request/model/binding across awaits. Callback/helper ports isolate all eight
members for present/absent bindings with seventeen other valid receipts, exercise
create/edit and those presence combinations, one-time strict capture, old
responses and live changes after serialization. These controlled ports do not
prove real schema validation, provider/database/native UI, HTTP, QA/UAT or
whole-form captured clean acknowledgement.

Schema version is independently acknowledged in designer-compensation-task-schema-version.md.
The key is independently acknowledged in designer-compensation-task-schema-key.md.
Provider binding, generated contract identity, placement/order, code-list ordinal
semantics, remaining fields, session baseline and idle dirty-close remain open.
retryCodesApplied remains server-only. In particular, existing provider-ID
construction calls ParseId even for empty input, retaining generated-ID fallback;
do not infer provider selection or hardcode the configured provider key from
this boolean receipt. Renew independent exact complete-cohort/dependency review
before adoption. No package/host publication, infrastructure/schema, stage,
human acceptance or release-gate change. Matched rollback preserves definitions,
drafts, audit, evidence and possible writes; source revert cannot undo effects
or permit older response servers.
