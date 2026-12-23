# Review decisions and confirmed feedback

The active Control Plane Reviews/Details page uses the shared
OrchestratorMessages native-form confirmation for Approve and nondeployment
Apply. The prompt identifies the lifecycle operation and orchestration. Existing
Reject, Abort and Deploy dialogs already require an explicit decision and retain
their reason/configuration fields without an additional confirmation prompt.

The shared adapter captures the form destination, submitter and actual controls,
including review ID, return URL and anti-forgery token, in private memory. Only
literal confirmation and an unchanged capture permit one native resubmission.
Cancel, Escape, changed controls or a disconnected form do not authorize that
submission. Busy feedback starts on the confirmed resubmission. Confirmation
does not grant server authorization or guarantee that a later POST succeeds.

All four server decision handlers use the existing shared redirect-feedback
extension only when the awaited review service returns true. False results keep
the existing redirect without a success message; exceptions keep the existing
page/error behavior without queuing success. The toast describes the review
update, not deployment, QA, UAT, publication or human acceptance. Authenticated
actors, validation, service commands and mutation order remain unchanged.

This native confirmation does not provide server idempotency, cross-page retry
protection or outcome reconciliation after a lost response. Do not infer absent
server effects from a missing toast, cancelled later navigation or transport
failure. No automatic resubmission is introduced after an uncertain POST.

PageModel tests exercise true/false outcomes for each action and retain actor,
validation, redirect and exception coverage. Shared JavaScript tests exercise
actual confirmation/submitter/control fences and accessible keyboard behavior
through DOM ports. These are not actual browser/native navigation, assistive,
host, QA, UAT or acceptance evidence.

Rollback removes the two new form confirmation configurations and the conditional
feedback call together with their tests/documentation. Preserve review decisions,
audit data, artifacts and evidence already produced. Reverting UI code cannot
undo any server decision or recover an uncertain response. Matched immutable
frontend/dependency qualification and renewed independent review remain required.
