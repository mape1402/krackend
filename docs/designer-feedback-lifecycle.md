# Modern designer feedback and editor boundaries

The active OrchestrationVersions/Details page loads orchestration-designer.js.
Its success notifications now use the existing OrchestratorMessages adapter and
published Zoorce Layout success toast. No second local success notification is
created when the adapter is available. Legacy hosts without that adapter retain
their visible local feedback. Warning/error behavior is unchanged. Notification
rendering failures cannot reject a completed save, repeat a write or echo private
exception details. A toast displays the caller's reported outcome; it does not
independently establish persistence, QA, UAT or acceptance.

Integration tests execute the actual designer notification function, complete
shared message script and resolved published Layout 1.4.0 API. They verify encoded
nonblocking feedback, focus preservation, legacy fallback and failure isolation.
These controlled DOM ports do not establish browser/assistive/host qualification.

The EC-116 change is limited to the shared success-feedback pattern. It does not
expand designer save protocols, field receipts, provider semantics or persistence
verification. Node wizard dismissal is handled by the shared dialog/form guard.

Rollback of this feedback change removes only success delegation and its tests.
Preserve saved data, editor drafts, audit and evidence. It cannot undo operations
or supply outcome reconciliation. Shared dependency/native/assistive/host review,
QA, UAT and explicit human acceptance remain separate gates.
