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
ignored. Clearing selection removes old feedback and validity. Closing the owned
hidden dialog invalidates requests; reopening inspects a retained file afresh.
Foreign or still-visible close notifications do not reset the active preview.

Successful HTTP and literal Boolean `isValid: true` are required. Parser/network
failures use public copy without response/parser/transport details. Server-provided
inspection messages are assigned as text. The submit event rechecks exact File
identity and completed approval, so changing the file without a change event or
altering the button's disabled flag cannot authorize that selection. An early
submit preserves the existing current preview instead of cancelling or duplicating
it. A newly discovered selection may start a fresh read-only inspection; no
mutation is automatically retried. Missing assets/configuration or cross-origin
inspection URLs leave native submission blocked.

Inspection is a UI preview. The existing server ImportDraft handler still reads
and validates the actual uploaded package before creating a fresh Draft; it
does not overwrite or deploy a version. Client preview approval cannot replace
server authorization, CSRF, package validation or persistence checks. This change
does not add native mutation idempotency/reconciliation, in-flight POST dismissal
protection, generic unsaved-file close guarding or failed-POST file restoration.
Those remain separate workflow qualification. Cancelling a preview does not undo
a previously submitted import or prove absence of a server effect.

The component, initializer, form URL attribute and script includes must ship as
one matched source/dependency candidate. Rollback restores that matched set while
retaining source/evidence, uploaded user data and any created Draft/server effects.
No schema, credential or infrastructure migration is involved. Controlled
DOM/file/transport tests and Razor compilation are not native browser, screen-reader,
deployed-host QA/UAT or human acceptance.
