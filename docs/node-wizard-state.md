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

This does not yet opt the hosts into the changed Foundation dirty guard or mark
any panel clean. Current Foundation 1.4.0 lacks that API. A later matched cohort
must acknowledge exact persisted form values only when no newer edit is being
acknowledged accidentally. Control Plane basic/policy posts share hidden fields;
inspect their complete persistence scope before assuming each saves one panel.
Credentials and connection probes cannot acknowledge unrelated basic/policy
edits. Reopening a closed editor deliberately reloads its server values; this
change alone does not provide the pending discard-confirmation adoption.

Server authorization, CSRF validation and service mutation ordering remain
unchanged. DOM-port controller and transport tests establish source behavior;
actual browser, assistive technology, matched package, deployed-host QA and UAT
qualification remain separate.
