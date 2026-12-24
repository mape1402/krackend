# Primary page heading ownership

The active `_OrchestratorZoorceLayout` supplies a visible, wrapping H1 from the
page's title. Razor encodes dynamic titles. The shared theme application title is
the fallback. The existing top-bar title remains navigation context.

A page that renders its own contextual H1 sets
`ViewData["OrchestratorOwnsPageHeading"] = true`. Ownership must follow the branch
that actually renders that heading. For example, restricted Runtime health owns
its availability H1; the detailed dashboard uses the shared heading. Artifact
details own their heading only when an artifact exists. Overview, review,
artifact-release, lifecycle and saga-detail pages retain their existing H1.

Keep this declaration with the owning markup. Adding a title alone does not
declare ownership, and an H2 or hidden heading must not suppress the visible H1.
The shared heading wraps long names rather than truncating them. This change
uses the current Shell/compiled Razor source; it does not upgrade Zoorce packages
or establish actual browser/assistive/deployed-host qualification.
