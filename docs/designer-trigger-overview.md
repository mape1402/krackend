# Forward trigger overview receipt

The modern SaveTrigger response adds forward-trigger-overview-v1 to the existing
success/id result. It binds the returned trigger ID and declared version ID to
the command's key, trigger type, description and enabled state. The key retains
its existing trim after validation. Description retains its exact text, including
whitespace; null still becomes empty. This overview scope does not include event
topic/version, schema binding, validation or compensation configuration.

The modern callback now additionally requires the separate event-source/DSL
receipt in designer-trigger-event-fields.md. The overview contract itself is
unchanged; schema and compensation scopes remain separate.

The handler captures overview values and the requested trigger ID after existing
validation and before lookup is awaited. Edits require the returned record's
version to match the declared version before any update. The captured values
drive the command and receipt; changing the original input while lookup is
awaited cannot relabel them. The edited ID is captured before Update is awaited,
so later mutation of the lookup model cannot relabel the result. False Update
and blank Create results retain their unconfirmed response without applied.
Existing channel/compensation builders, actors, authentication, CSRF, validation
and mutation ordering remain. Those other configuration fields do not acquire
snapshot or persisted-scope qualification through this receipt.

The modern trigger callback accepts only its declared Event option before
transport. It requires all seven overview receipt members against its one
serialized body and the version in its own constructed request URL. Missing or
different receipts cannot start projection, close or success; a possible write
retains the draft and reconciliation requirement. Validation does not reread
later controls, rewrite values or mark the whole form clean. Existing owner,
pending, page/configuration, checkpoint, newer-field and projection fences remain.
Other JSON/history callers retain their existing contracts.

PageModel/service ports cover create/edit, both availability values, exact
description text, request/model mutation across awaits, wrong-version denial and
no receipt on unconfirmed service outcomes. Actual callback/helper ports cover
every receipt member, older servers, unsupported type preflight and description
whitespace. These are source proofs, not independent database reads, real HTTP/
provider durability or freshness, native browser/assistive or host QA/UAT proof.
They do not establish human acceptance, transactionality, idempotency or absence
of effects. Scoped captured-persistence acknowledgement, session baselines and
idle dirty-close remain pending along with the other trigger field scopes.

Match server/client/helper/state/Shell/Roadmaps assets and the complete immutable
dependency set for renewed independent qualification before adoption. Rollback
preserves definitions, drafts, audit, evidence and possible effects; reverting
cannot undo a write. An older server cannot satisfy this strict client. Published
packages/hosts and existing delivery and acceptance gates remain unchanged.
