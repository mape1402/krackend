# Draft package inspection lifecycle

The draft importer separates read-only package inspection from its existing
native multipart ImportDraft POST. `OrchestratorImportInspection` receives
explicit controls, transport and cancellation dependencies. The initializer
captures the same-origin InspectImport URL from server-rendered form data and
retains the existing anti-forgery header and multipart file field.

Every selection invalidates previous approval and aborts the prior preview.
Responses must belong to the current generation, visible dialog session,
controller and exact selected File object. Older success/failure responses cannot
enable a different file or overwrite newer feedback, even if cancellation is
ignored. Clearing selection removes old feedback and validity. An owned actual
nonpending close invalidates requests and clears the discarded selection; reopening
starts without its approval. Cancelled discard preserves the selected file.
Foreign, still-visible or pending-submission close notifications cannot clear it.

Successful HTTP and literal Boolean `isValid: true` are required. Parser/network
failures use public copy without response/parser/transport details. Server-provided
inspection messages are assigned as text. The submit event rechecks exact File
identity and completed approval, so changing the file without a change event or
altering the button's disabled flag cannot authorize that selection. An early
submit preserves the existing current preview instead of cancelling or duplicating
it. A newly discovered selection may start a fresh read-only inspection; no
mutation is automatically retried. Missing assets/configuration or cross-origin
inspection URLs leave native submission blocked.

The actual import dialog opts into the shared Foundation dirty guard and shared
OrchestratorMessages confirmation. It requires the matched dirtyGuard,
synchronousCloseGuard and fileSelectionIdentity capabilities and real Dialog API.
After this verification it opts the existing compiled dialog into guarding before
the first open. Missing support disables selection/submission with public
copy instead of relying on older metadata-only comparison. Inspection success
never acknowledges persistence or marks the selected file clean. An accepted
discard clears input only after the owned dialog actually hides.

An allowed existing native submit immediately reserves a private submission gate.
Owned before-close and final canClose checks veto dismissal, including a write
starting during awaited discard. Further submits and previews are blocked; no
input is disabled or rewritten while the browser constructs its multipart body.
A following task checks that same event after delegated validators have run. If
it was cancelled, the temporary gate is released without acknowledging or clearing
the file. Otherwise the gate remains for this page instance and public status
asks the user to review versions before importing again. No timer assumes server
completion or clears an uncertain submission. The guard never resubmits.

Inspection is a UI preview. The existing server ImportDraft handler still reads
and validates the actual uploaded package before creating a fresh Draft; it
does not overwrite or deploy a version. Client preview approval cannot replace
server authorization, CSRF, package validation or persistence checks. This change
does not add server mutation idempotency, server-outcome reconciliation or failed-
POST file restoration. These remain separate workflow qualification; native
navigation/server error responses cannot prove the import had no effect. The
same-page gate is not cross-page retry protection. Cancelling a preview does not undo
a previously submitted import or prove absence of a server effect.

The component, initializer, verified dialog opt-in, form URL attribute, script
includes and Foundation state/Dialog file identity assets must ship as one matched
source/dependency candidate. Rollback restores that matched set while
retaining source/evidence, uploaded user data and any created Draft/server effects.
No schema, credential or infrastructure migration is involved. Controlled
DOM/file/transport tests and Razor compilation are not native browser, screen-reader,
deployed-host QA/UAT or human acceptance.
