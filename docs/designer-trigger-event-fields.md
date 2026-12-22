# Forward trigger event-source receipt

SaveTrigger retains forward-trigger-overview-v1 and additionally returns
eventApplied with contract forward-trigger-event-v1. This second receipt binds
the same returned trigger and declared version IDs to the built event topic,
event version and effective DSL validation flag, text and error code. Topic is
trimmed. An empty event version retains the existing 1.0.0 default; numeric
segments lose leading zeros. Enabled validation retains exact DSL text and uses
the trimmed error code or TriggerValidationFailed when blank. Disabled validation
has empty effective text and error code. Inactive raw input values are not
acknowledged as persisted or rewritten in the editor.

After existing input validation and before lookup is awaited, the handler copies
the ten scalar channel input fields. The existing channel builder consumes that
snapshot after lookup. Effective event fields are then captured before Create or
Update is awaited, so changes to the original request or the service's mutable
channel object cannot relabel the receipt. Only the existing confirmed service
outcome returns the two receipts. Unconfirmed outcomes return neither. Existing
overview/version checks, actor/authentication/CSRF, validation, channel/schema/
compensation construction and command order remain. Channel snapshotting includes
schema input, but this receipt does not qualify the built schema binding,
provider resolution or compensation configuration.

The modern callback requires both receipts against its one serialized request
and declared URL version. Every one of the eight event receipt members must
match; an overview-only server is insufficient. Before transport, an event
version must be empty or contain three nonnegative decimal integer parts in the
existing 32-bit range. The client compares the documented default/canonical
numeric version after transport. Missing or different fields keep the draft and
possible-write reconciliation requirement without projection, close or success.
It does not reread newer controls, rewrite values or clean the whole form.
Existing pending, owner/context, checkpoint, newer-field and projection fences
remain; generic JSON/history callers retain their contracts.

PageModel/service ports cover create/edit, validation on/off, topic trimming,
version default/leading-zero normalization, exact DSL/error-code behavior and
request/channel mutation across awaits. Actual callback/helper ports cover every
event member with a valid overview, and overview failures with a valid event
receipt. They also cover older servers, inactive/active validation, normalization
and unsupported versions before transport. These are source-contract proofs,
not independent database reads/durability/freshness, actual HTTP/provider, native
browser/assistive, host QA/UAT or human acceptance. No transaction, retry,
idempotency or absence-of-effects guarantee is added.

Schema/compensation scopes, other task/relationship contracts, scoped captured-
persistence acknowledgement, session baselines and idle dirty-close remain.
Renew exact independent complete-cohort review and match immutable dependencies
before adoption. Rollback must match server/client/helper/state/Shell/Roadmaps
assets and preserve definitions, drafts, audit, evidence and possible effects.
Reverting cannot undo writes; older servers cannot satisfy this strict client.
Published packages/hosts and delivery/acceptance gates remain unchanged.
