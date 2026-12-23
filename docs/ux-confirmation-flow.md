# Confirming catalog mutations

The shared OrchestratorMessages form adapter owns confirmation for forms with
`data-confirm="true"`. Catalog actions supply the action and selected item name
before requesting submission. Domain, team and orchestration availability and
Control Plane/Runtime node status changes use this path. Metadata/node deletion
keeps its existing preservation explanation. Connection probes keep their
existing separate behavior.

Version catalog deployment, deprecation, archive and abandon requests now use
the same adapter with the selected version name and existing action/identity
fields. Open review and export retain their existing behavior. Runtime artifact
standup and rollback actions also bind the selected version and artifact ID to
the existing busy POST forms. The shared adapter still checks its private
approval snapshot before native resubmission, including when a reused form's
selected artifact changes while confirmation is open.

Confirmation focuses Cancel first, traps Tab between its two actions, accepts
Escape as cancellation and restores the previous connected focus target. Display
copy is encoded by the existing message renderer. A success toast cannot accept
or replace a pending confirmation.

One form has at most one pending confirmation. An approval is bound to its
destination, method, target, encoding, prompt, submitter and current control
identities/values, including hidden target IDs and anti-forgery fields. Its
snapshot stays in private transient memory. Changing a reused hidden form while
the prompt is open invalidates that approval; it does not submit the new item or
queue a second automatic operation. Retry explicitly to confirm the new action.
Removed forms/submitters and disabled submitters cannot consume an approval.

The adapter preserves the original submitter on native `requestSubmit`, checks
the binding again in the resubmitted event, then consumes approval once. Failure
does not retain a ready flag. Already-prevented submission events retain their
own handler's behavior. Server authorization, anti-forgery, validation and
mutation ordering remain authoritative and are unchanged by this client code.

The separate Foundation dirty-dialog source is not adopted by these changes.
Current published Foundation 1.4.0 does not expose its new guard API. Actual node
wizard updates now retain editable values and policy choices across per-step
responses, updating server metadata and hidden identities separately. The shared
request coordinator rejects overlapping posts and stale editor responses. See
`node-wizard-state.md` for the remaining persisted-step acknowledgement and
matched Foundation integration boundaries.

The source tests execute the complete shared message script, actual published
Layout 1.4.0 toast integration and extracted actual catalog action controllers in
DOM ports. They establish source behavior, not actual browser, screen-reader,
deployed-host QA, UAT or acceptance.

The lifecycle-action regression tests first reproduced six missing confirmation
bindings. The final source suite passes 241 JavaScript cases, including eight
new version/artifact action cases. These exercise the actual action factories
and retained shared-adapter contracts through DOM ports; no deployment,
deprecation, archive, abandon, standup or rollback request reaches a real host.
Reverting these action attributes restores the previous confirmation behavior
and does not undo any server mutation. The node wizard adopts the paired Foundation dirty guard and confirmed-panel
acknowledgement documented in node-wizard-state.md. Unrelated designer field
receipt/provider expansion is outside EC-116.
