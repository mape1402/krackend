# Task availability input and confirmation

The modern task editor already submits NewTask.IsEnabled. CreateTask now applies
an explicit true or false in its existing create/update command. The public input
property remains a Boolean with a true default; a private nullable backing value
distinguishes omission from an explicit choice. An omitted edit preserves the
current task's availability; an omitted create retains the existing true default.
The legacy native task form still omits this field and keeps those semantics.
Invalid Boolean binding leaves ModelState invalid and cannot reach a mutation.
The choice is part of the existing task command, not a second availability write.

When the modern form's availability differs from its opening value, the owned
editor gate holds pending state while the shared confirmation asks to save the
task as available or unavailable. It captures a matched private FormState
checkpoint before the prompt and accepts only literal true with the same owner,
context, controls and values. Cancellation keeps the draft, performs no transport
or projection, and restores save eligibility. Changes during confirmation reject
the old decision before transport. Unchanged availability needs no extra prompt.
The existing first-transport checkpoint still preserves edits made during the
subsequent save/projection; possible writes retain reconciliation requirements.

The confirmation is a client interaction, not server authorization. Existing
authentication, actors, CSRF, validation, draft policies, service outcomes and
command ordering remain in force. Direct callers still use the server contract.
MVC binder/service-double and actual-script controlled DOM tests do not establish
real HTTP persistence, provider behavior, native browser/assistive or host QA/UAT.
No full-form persistence acknowledgement is introduced: exact save JSON/identity/
persisted-field scopes, session baselines and idle dirty
close remain separate qualification work. No automatic retry, compensating write,
transaction, idempotency or absence-of-effects guarantee is added.

The subsequent explicit projection result contract is documented separately in
designer-projection-outcomes.md and does not establish full-form persistence.

Rollback must match the input handler and modern confirmation/gate, retain user
drafts, task state, audit and evidence, and reconcile writes already performed.
Reverting to the older handler would ignore explicit modern availability again;
it cannot undo an availability change. Published packages/hosts and delivery gates
remain unchanged until a complete immutable candidate is independently qualified.
