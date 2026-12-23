# Compensation task schema contract key receipt

SaveCompensationTask returns schemaKeyApplied/compensation-task-schema-key-v1.
Six members identify actual task, stage and plan version, actual binding presence
and the built ContractKey. The snapshot precedes Upsert, so later request or
binding mutation cannot relabel it. An absent binding returns null key, including
removal of a previously configured binding. A validation-enabled binding may
have an empty key under the unchanged legacy construction rules.

The modern compensation-task callback requires all eighteen bounded receipts.
Key/presence/scope must match the same serialized request. Comparison removes
only the 25 .NET whitespace characters from the beginning and end of an active
binding key: U+0009..000D,0020,0085,00A0,1680,2000..200A,2028,2029,202F,205F,3000.
It preserves case, interior whitespace, BOM, U+180E, zero-width space and other
characters. JavaScript trim or Unicode case folding would change this contract.
The original control and serialized raw input are preserved. With no binding,
the unused raw key is not acknowledged as an effective contract key.

An older, absent, malformed or mismatched response retains draft and possible-
write reload/reconciliation without projection, close, success or automatic retry.
Post-serialization control mutation cannot replace the original request key.
Schema synchronization and the existing single key capture remain unchanged.

PageModel cases cover create/edit, .NET trimming, NEL, preserved BOM/U+180E/zero-
width space/case/Unicode/interior whitespace, active empty key, absent/removal
binding and request/binding mutation across awaits. Callback ports compare each
of six members with seventeen other valid receipts, current create/edit keys,
an older response, exact case, one capture and live mutation after serialization.

This is a bounded string receipt. It does not qualify provider selection, the
configured provider key, generated provider/contract IDs, registry membership,
actual schema validation, domain validity or the whole-form clean acknowledgement.
The existing provider-ID constructor still generates an ID for empty/invalid
input; this receipt does not hide or change that behavior. Server construction,
parsers, authorization, CSRF, draft guards and mutation order remain unchanged.
retryCodesApplied remains server-only; provider binding, placement/order, code-
list OrdinalIgnoreCase semantics, remaining fields, session baseline and idle
dirty-close remain open. These controlled ports are not native UI, HTTP,
provider/database/runtime or QA/UAT evidence.

Renew independent exact complete-source/dependency review before adoption. No
package/host publication, infrastructure/schema, stage, human acceptance or
release-gate change. Matched rollback preserves definitions, drafts, audit,
evidence and possible writes; source revert cannot undo effects or authorize
an older response server.
