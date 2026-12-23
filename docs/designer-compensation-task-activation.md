# Compensation task relation activation receipt

SaveCompensationTask returns activationApplied with contract
compensation-task-activation-v1. Seven members bind the actual task, stage and
plan-version IDs, relation presence/count and a copied array of effective
activation-policy names. Only relations owned by the saved task contribute.
Values come from the built plan after relation updates and before awaiting
Upsert; later request, policy or collection mutation cannot relabel the receipt.
Authentication, CSRF, draft/membership checks, relation construction, enum parsing
and mutation order remain unchanged.

Activation belongs to each relation. A standalone task returns false presence,
zero count and an empty policy array; its unused raw activation selection is not
acknowledged. The callback captures the selected relation collection and policy
once, before transport. When relations are selected, only AnyCompleted and
AllCompleted are accepted. It matches actual count and every effective policy
against the same serialized request. Empty relations leave the unused selection
unchanged. Legacy server case-insensitive parsing, unknown-to-AnyCompleted
fallback and numeric enum behavior remain; the modern active control rejects
unsupported selections before a possible write.

Group membership is independently acknowledged in designer-compensation-task-group.md;
target identities/order are acknowledged in designer-compensation-task-targets.md.
All eighteen current bounded client receipts are required. Older or mismatched
responses retain drafts and possible-write reload/reconciliation without
projection, close, success or automatic retry. Every activation member is tested
independently with the other seventeen valid receipts. Policy arrays must be arrays
with the exact count and matching values; a mixed row cannot be silently accepted.
Existing pending/context/owner, strict JSON, newer-field and projection/history
fences remain. This is not whole-form captured clean acknowledgement.

PageModel/repository ports cover create/edit, both declared policies, legacy
case/fallback/numeric inputs, standalone creation, removal of existing relations,
isolation from another task and request/model/collection mutation across awaits.
Callback/helper ports cover both policies, unsupported active input before
transport, unused selection, one-time collection/policy capture, missing receipts
and inconsistent arrays. The default compensation-task callback fixture now
matches an empty initial relation list rather than an unparsed target string.

This receipt qualifies activation controls and relation count, not target domain
membership or placement. Target identity/order and group membership have their
separate receipts above. These controlled ports do not prove activation
execution, real HTTP/provider/database/native/assistive behavior, QA/UAT, human
acceptance, transactionality or absence of partial effects. Reconcile and ordinary
retry-code client contracts, other remaining fields, session baseline and dirty
close remain open. Renew independent exact complete-cohort/dependency review
before adoption. No publication, deployment, schema/infrastructure or release
gate change. Matched rollback preserves definitions, drafts, audit, evidence and
possible effects; source rollback cannot undo writes or permit older responses.
