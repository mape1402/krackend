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

The properties drawer now uses a Foundation Dialog root around its existing
aside/backdrop. Header close, Cancel, backdrop, programmatic close and Escape
reuse the shared dirty guard and confirmation service; cancelled discard keeps
fields. Tab wraps inside the editor, Escape is consumed and dismissal restores
the version action toggle. No second host-specific form-state algorithm is used.

Pending writes veto the before-close event and the synchronous `canClose`
prerequisite, rechecked after an asynchronous discard decision. Starting a write
while confirmation is open therefore cannot hide it through the older decision.
Only confirmed persistence with unchanged current controls calls `markClean()`
before close/reload. Newer edits remain dirty; an uncertain outcome retains
entered fields under the same dirty-close check and requires a fresh
authoritative load before retry.

This source requires Foundation's `dialogCapabilities.synchronousCloseGuard`
contract as well as the dirty-state API. An older component is refused before
loading an editor, rather than opening an unguarded mutation form. Published
Foundation/Layout 1.4.0 has not acquired these APIs. The shared form-state asset,
changed Foundation controls/Layout include, Details markup, presenter/request
asset and version-bound server acknowledgement must travel in one qualified
source/package/image candidate. A mixed old server/new client still fails to
confirm a save and requires reconciliation; it cannot silently claim success.

Integration tests execute pinned actual Foundation source assets from Zoorce
`40901d7a78f293095f76c6e97a1f15507c417b75`; the test manifest verifies their text
hashes. They test dismissal, focus ports and request races without a sibling
checkout or a published package upgrade. Native browser, backdrop styling,
keyboard and assistive behavior still require actual-host qualification.

Rollback requires a reviewed revert of the matched client asset, script include,
presenter, Details markup and shared Foundation/Layout dependency together. Retain source/evidence and user
edits; there is no schema, infrastructure or credential migration. Client-port
and PageModel/HTTP/Razor tests do not establish deployed browser, assistive,
remote QA/UAT or human acceptance.
