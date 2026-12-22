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

The modern custom element drawer is separate from the guarded native stage task
modal and version properties drawer. Its pending-operation ownership slice is
implemented in designer-editor-operation.md; full lifecycle work remains before
the complete cohort can be qualified:

- Forward task uses a native form constructed in createTaskForm and an async
  submit handler. Stage/trigger/group and compensation editors use editorFooter
  callbacks. Both currently close after awaiting their save/roadmap refresh.
- Async loaders for forward task/stage/trigger, parallel groups and compensation
  elements now use the read generation fence in designer-editor-load.md.
  Read-only branches retain inspection without mutation capability.
- openEditor replaces drawer content; closeEditor hides and clears it. Close
  buttons, backdrop and Escape reach that function. Existing undo callbacks also
  call it before server mutations. A guarded close must be awaited deliberately
  by such callers, not changed to async without updating their control flow.
- editorFooter callbacks report commands or null/undefined, not a uniform
  persisted-field acknowledgement. The task submit's identity-bound JSON response
  is qualified in designer-task-save-response.md. Confirmed roadmap projection results now
  use designer-projection-outcomes.md; they do not validate persisted-field scope.
  Footer response prerequisites are in designer-footer-save-responses.md and also
  do not acknowledge complete persisted-field scope.
- Forward SaveStage/SaveTrigger and task JSON outcome propagation is now
  qualified separately in designer-save-outcomes.md. Task CreateTask retains
  distinct JSON/native navigation behavior. Consumers still need exact response
  and owner validation before clean-baseline acknowledgement; HTTP 200 alone
  does not establish persistence.

The newer-field transport checkpoint is implemented in designer-newer-field-fence.md.
The remaining lifecycle must qualify shared private FormState/captured persistence,
explicit owner/context and pending-write boundaries. Newer edits must survive a
save, stale loads/results must not replace another editor, and an unconfirmed
write must not be replayed or treated as absent. Generated hidden task fields and
custom relation/chip values require deliberate persistence scope; marking only
visible fields is insufficient. No new page-wide transaction or execution lock
is inferred from the native task dialog's existing gate. Static _StageForm and
_TriggerForm partial names are not evidence that they render in this modern page.

Rollback of this feedback change removes only success delegation and its tests.
Preserve saved data, editor drafts, audit and evidence. It cannot undo operations
or supply outcome reconciliation. Shared dependency/native/assistive/host review,
QA, UAT and explicit human acceptance remain separate gates.
