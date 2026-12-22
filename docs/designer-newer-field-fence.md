# Retaining newer fields after an editor save

Owned modern editor operations now take a shared private FormState checkpoint at
their first transport boundary, after synchronous payload preparation and before
fetch. They verify the direct state's checkpoints, trackedHiddenFields and
fileSelectionIdentity capability flags. Missing or unmatched state assets deny
the write before transport. This source requires the matched Foundation contract;
class presence on an older asset cannot provide it.

After transport and the existing awaited refresh callback, the gate checks both
current owner/context and the unchanged checkpoint. Later visible/hidden values,
selection/File identities or replaced controls prevent the old success path from
closing the editor. The newer controls/values stay in place, no success toast is
shown, and the possible write retains reload/reconciliation state. Another wrapped
save or modern JSON/FormData write is blocked. This conservative gate does not
automatically replay newer input or assume the earlier save failed or had no
effect. Keep the editor's newer values while reconciling before a deliberate reload.

Declared NewTask payload fields and taskId opt into hidden tracking; anti-forgery
tokens remain excluded. Chip and compensation-relation editors maintain marked,
unnamed hidden state mirrors so their changes remain observable even after the
visible entry clears. Mirrors have no submitted field name and do not alter the
existing request builders. Values stay in the current DOM/private checkpoint;
no storage, events, logs or network payload is added by the tracker. The gate
releases its checkpoint references after the bounded operation.

The test fixture foundation-editor-state pins the exact Foundation source and
normalized hash in source-manifest.json. Older native/file/wizard fixtures are
unchanged. Actual state/helper/task-handler/footer ports cover visible/hidden and
projection-time edits, emitted task fields versus token refresh, real chip/relation
removal, replacement/File identity, matched capability rejection and normalization
before transport. They do not establish actual HTTP, browser, schema, provider,
assistive, host QA, UAT or human acceptance behavior.

No baseline is marked clean or captured persistence acknowledged by this change.
It does not yet guard an idle dirty close or validate all save JSON/returned IDs.
Confirmed refresh outcomes are in designer-projection-outcomes.md. Task availability's explicit and
omitted input semantics plus captured confirmation are in task-availability-input.md;
they do not establish a whole-form persistence acknowledgement.
Unchanged-state successful auto-close retains its existing outcome limitations.
Matched state/helper/host/mirror rollback preserves drafts, definitions/configuration,
audit, evidence and possible effects. It cannot undo writes or recover/replay an
unconfirmed request. Package publication/adoption and independent complete-cohort
review remain separate gates.
