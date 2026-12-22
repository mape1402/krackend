# Generated output copy feedback

Both actual CP Runtime-node and Runtime Design-node generated-output dialogs use
the shared Shell `OrchestratorCopyFeedback`. Its controls, browser services,
identity reader and timer functions are explicit dependencies. A user copy action
reads only the currently displayed string. Browser Clipboard API resolution or
literal `true` from the legacy copy command is required before showing Copied.
Failures use static local live-region feedback and do not forward clipboard
exceptions or output into global notifications, logs, storage or events. The
legacy path restores the prior textarea selection and focus.

Completion feedback binds the exact displayed text, owner object, primitive node
ID, visible dialog and session generation. Late completion cannot label a newer
session or changed output as copied. Foreign or visible close notifications do
not reset the owned session. Feedback timers are cancelled and generation-fenced;
an older timer cannot overwrite newer success. A hidden or empty output cannot
start a copy. Missing shared assets disable the action and retain manual-copy text.
Server-rendered output remains usable before a node object is selected.

Only one clipboard operation may be pending per controller. Closing/reopening
invalidates feedback but retains the operation gate until that write settles,
preventing an older unresolved operation from overlapping a new copy. The browser
write cannot be cancelled or undone by closing a dialog. Suppressed feedback or
a false return does not prove that the clipboard was unchanged. The return value
means current-session feedback was applied, not server persistence, credential
delivery, import, remote consumption or acceptance. No automatic copy is added.

Displayed output is never cleared, refilled or marked persisted by this helper.
Existing generation/import authorization, mutation order, policies and request
coordination remain unchanged. The helper does not rotate/revoke/create secrets,
clear the system clipboard or establish remote safe-receiver readiness.

Both host initializers/partials and the shared Shell asset must ship as a matched
candidate. Rollback restores that matched set while retaining source/evidence and
any browser clipboard or server effects; it cannot undo a completed copy. Tests
execute the actual helper and both page bindings with synthetic strings and
controlled clipboard/dialog/timer ports. They do not touch the real clipboard or
qualify native browser permissions, assistive announcements, deployed hosts or UAT.
