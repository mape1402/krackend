# Keeping node wizard edits across server responses

The Control Plane Runtime-node and Runtime Design-node wizards initialize
editable fields when a closed editor is explicitly opened. Subsequent server
responses refresh node metadata, hidden identities and credential summaries
without refilling editable basic data, environment selection or policy radios.
Edits made in another panel or while saving therefore remain available. Current
server identity fields used by later posts continue to update. A visible setup
is focused instead of replacing its node or draft with another setup/details
action.

`OrchestratorNodeWizardRequests` is a shared component with explicit fetch,
FormData creation, node identity and busy-feedback dependencies. Its `post`
method sends one POST using the existing AJAX/anti-forgery contract. A second
overlapping post is rejected before transport. Successful HTTP is insufficient:
the response must contain a nonblank node ID matching the existing node, or a
new confirmed identity when creating it. Invalid response bodies are not copied
into error messages. There is no automatic retry after a transport failure.

Closing or changing editors calls `invalidate`. Late success and failure results
cannot advance/repopulate the replacement editor or open a stale error dialog.
Invalidation does not cancel, roll back or prove absence of a server mutation;
refresh server state before deciding whether to retry an ambiguous operation.
The same request remains locally pending until its transport completes.

Finish awaits the dialog's dismissal result. Reload for a newly created detached
card belongs to the actual setup-close event, covering every dismissal route and
avoiding reload after a rejected close. The event is scoped to its own root.

The setup wizard source now opts into the shared Foundation dirty guard after
checking actual captured-persistence, synchronous-close and ignored-helper
capabilities. Current published Foundation 1.4.0 lacks this contract; setting an
option cannot upgrade it. Pending operations veto both before-close and final
post-confirmation dismissal. Existing shared confirmation, focus and Escape
handling are reused; no host-specific dirty algorithm is introduced.

The read-only node view's Edit basic action now enters this same guarded setup
on its Basic step. It preflights the matched components before closing the view,
awaits a literal true dismissal and retains the selected node identity across
that wait. Cancelled/unconfirmed close or a changed selection opens no editor.
This removes a user-facing route around the shared persistence and dirty-state
contract. The legacy compact form/partial and server handlers remain for
compatibility; this routing change does not qualify their native POST validation
or response behavior. Saving Basic does not automatically finish or enable the
node; the existing later steps and Finish gates remain authoritative.

`OrchestratorNodeWizardPersistence` declares contracts for the exact Basic and
Policy form elements and handlers. The request coordinator constructs one actual
FormData body, passes that same object to capture immediately before transport
and requires a synchronous true response validator. Before transport the adapter
checks submitted node identity, unique string fields and attached scope.
The declared same-origin form destination is pinned at adapter construction and
rechecked before posting, as well as its handler. After
the existing HTTP/node-identity checks, it requires every declared authoritative
node property to match the submitted value after the server's trim normalization.
Missing/mistyped/mismatched fields or an explicit non-true success cannot confirm
the save. Only then does it acknowledge the captured baseline; newer edits and
other panels remain dirty.
Finish refuses remaining dirty state before issuing the enable operation or
requesting dismissal. Cancelling a close never rolls back a prior server effect;
this gate prevents beginning Finish's side effect with unpersisted editor data.

Control Plane Basic and Policy both call WizardUpsert, which persists all hidden
and visible Input fields. Basic may acknowledge the corresponding visible policy
only when its submitted hidden mode matches that selection. Policy acknowledges
its radios, never unsent visible Basic edits merely because the form contains
last-server hidden Basic values. Runtime Basic and Policy have separate fields
and acknowledgement scope. The Control Plane environment-option search is an
explicit nonpersisted helper excluded from dirty tracking. Credentials, status
operations and probes do not acknowledge unrelated Basic or Policy fields.

Once a declared save was submitted, an unconfirmed outcome retains fields and
requires a page reload before another wizard operation. There is no replay or
claim the server made no change. Only a completed owned dialog close triggers
that reconciliation reload; cancelling discard preserves the editor. A new open
cannot reuse the stale card after an uncertain save. Failures before transport
do not establish uncertainty. Unrelated operations retain the coordinator's
existing behavior while reconciliation is not required and cannot mark
configuration fields clean. The reload gate belongs to the shared request
coordinator, survives UI invalidation and blocks every subsequent node POST
after any declared unconfirmed save.

The credential-import dialog also uses this shared guard and a separate exact
form contract. Its success response contains `imported: true` only after the
existing import service completes; node identity must still match. No package
contents are returned by that acknowledgement. A client paired with an older
server lacking the marker fails unconfirmed and cannot replay the import.

Import capture acknowledges only the credential textarea. It never cleans
Basic/Policy fields. An already visible import dialog is focused without clearing
the pasted draft. Pending imports veto dismissal; a confirmed import with newer
input keeps that input open and dirty with submitted-values-only status. A normal
confirmed clean close or accepted discard clears the confidential input only
after actual dismissal. Failed/unconfirmed results retain it. Status and errors
use public static copy without response bodies or package values.

Closing the child import after uncertainty does not reload a visible parent
setup and discard its unsaved edits. The parent retains its own dirty-close
confirmation and owns the eventual reconciliation reload. When the parent is
hidden, the child's actual close may reconcile. Focus timers are bound to the
same open revision, selected element and primitive node identity; old sessions
cannot focus a reopened import. Request completion also rechecks current node
identity even if a caller missed explicit invalidation.

The import marker, request/coordinator assets and both host controllers must
ship together. This contract does not establish external-agent confidential
handling, remote consumption, credential rotation or user acceptance. Tests use
synthetic package text and controlled transport; no real token is created or
delivered by the test suite.

These assets, both host controllers/markup and matched Foundation/Layout must
travel in one qualified immutable dependency/image candidate. No local project
reference or installed package upgrade is implied by source edits. Portable tests
pin actual Foundation source `86c6c14aefe2960e116a4b8b0ab168c59a4c6568`, not the
published 1.4.0 package. They execute actual per-host contract factories, adapters
and state service through controlled ports; no real mutation or credential is
created by these tests. Reverting requires the matched client/dependency set and
preservation of data, uncertain server effects, edits and evidence.

Server authorization, CSRF validation and service mutation ordering remain
unchanged. DOM-port controller and transport tests establish source behavior;
actual browser, assistive technology, matched package, deployed-host QA and UAT
qualification remain separate.
