# Generated output response ownership

Both actual node setup pages use shared Shell `OrchestratorGeneratedOutput` for
their existing credential-generation request. The helper receives the exact form,
identity field, shared request coordinator, setup/output dialogs, display controls,
owner reader and metadata updater through explicit dependencies. It verifies
matched coordinator support, visible setup, a saved primitive node ID and the
pinned same-origin POST/WizardGenerateCredentials URL before transport. Visible
generated output must be closed before another package can replace it.

The coordinator creates one real FormData. Exactly one string identity matching
the captured node is required before starting the request. A response must retain
that owner object, primitive ID, visible setup and still-hidden output dialog,
plus the coordinator's node-response/revision checks. Only a nonblank string
credentialsJson and any explicit success:true can reach the display. The string
is opaque and displayed without trimming or parsing; this is not credential or
cryptographic validation. Metadata is updated only after this projection passes.
No Basic/Policy/credential-input baseline is acknowledged, refilled or cleared.
The operation gate remains active through metadata refresh and presentation,
after the shared transport coordinator releases its network gate. Synchronous
refresh callbacks cannot reenter generation. Ownership is checked again after
the updater returns so an event handler changing the editor cannot receive the
old package display.

After a generation may have started, a failed transport/HTTP/parse/identity/output
or presentation check marks the shared coordinator as requiring authoritative
reload. All subsequent node POSTs stay blocked, including after invalidation.
Public failure copy omits response/exception/output details; stale-owner results
retain the existing silent stale-result classification. A preflight failure before
transport does not assert an ambiguous server effect or mark unrelated state saved.
No automatic regeneration, rollback, revocation or rotation is performed. A
failed UI result does not establish absence of a possible server-side generation.

Server generation, policy/authorization/CSRF checks, package contents and awaited
service/mutation order are unchanged. Tests use synthetic response strings and
fake transport; no real token is generated, read, logged, imported or delivered.
The existing server-rendered legacy output and copy helper remain separate paths.
This source does not prove native browser, assistive, installed-host or remote
confidential receiver readiness, QA/UAT or human acceptance.

The shared helper/coordinator/setup guard and both page bindings must ship in a
matched immutable dependency candidate. Rollback retains source/evidence, existing
displayed output and possible server effects. Restoring code cannot undo or recover
an already generated one-time package. Investigate actual server/node state before
any deliberate retry; the helper never attempts to reconcile an outcome by replay.
