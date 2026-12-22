# Version properties editor request lifecycle

The catalog loads version properties on demand. One explicitly constructed
`OrchestratorVersionPropertiesRequests` coordinates that editor using injected
fetch, cancellation and orchestration identity. Its asset must load before
`orchestrator-versions.js`; the Details Razor page includes that order.

A load requires the requested version identity in the authoritative response.
Another load cannot replace a pending or visible editor. Closing a pending read
aborts it and invalidates its result; even a transport that ignores cancellation
cannot later reopen the drawer or publish its obsolete error. Model values still
render as text and form values, and server authorization remains authoritative.

Save captures the submitted values before transport. The coordinator binds them
to the loaded draft and current orchestration, prevents overlapping writes and
keeps the drawer open until the write settles. Closing does not cancel or undo a
write. The server returns HTTP 409 when its update service reports false, and a
successful response includes `success: true` and the same `versionId`. The client
requires that exact acknowledgement before treating the write as confirmed.

HTTP rejection, invalid/mismatched acknowledgement or network failure leaves
entered values visible and blocks another write from that session. The user must
close and reopen to load authoritative state before retrying. No automatic replay
or claim that an unsuccessful response means no server effect is made. Error
copy does not echo raw response bodies or transport/parser details.

If controls change during a confirmed save, the drawer retains the newer edits
and explains that only submitted values were saved. It does not reload the page
or acknowledge those newer edits as persisted. A confirmed save with unchanged
controls closes normally and reloads the catalog. Existing CSRF headers, draft
validation and server policy/actor behavior remain in place.

This is request/persistence acknowledgement handling. The custom properties
drawer still needs shared unsaved-close guarding, focus/Escape qualification and
matched Foundation API adoption; no generic `markClean` or full dirty guard is
claimed here. Published Foundation/Layout 1.4.0 has not acquired the newer APIs.
The new client asset and version-bound acknowledgement must travel in one
qualified source/package/image candidate. A mixed old server/new client fails to
confirm the save and requires reconciliation; it cannot silently claim success.

Rollback requires a reviewed revert of the matched client asset, script include,
presenter and server acknowledgement together. Retain source/evidence and user
edits; there is no schema, infrastructure or credential migration. Client-port
and PageModel/HTTP/Razor tests do not establish deployed browser, assistive,
remote QA/UAT or human acceptance.
