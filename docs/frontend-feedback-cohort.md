# EC-114 and EC-116 frontend source cohort

The local EC-116 branch deliberately incorporates EC-114 consumer source
`3c685dea537aa282fb18c0b78b1d13f9e0577087` into EC-116
`a2a33f0809dfddf2189dedf516c59f74b0d33887`. Original feature/review refs remain
unchanged. This is feature-source assembly, not main integration, package
publication, independent approval or a qualified deployed candidate.

The merge retains shared catalog/card loading feedback, task-creation progress,
history loading and live-monitor snapshot/append guards from EC-114. It also
retains EC-116 mutation confirmations, persisted metadata feedback, generation
fences, actual AG-cell/action tooltip ownership and static view hints, alongside
the existing EC-112/113/115 source guards.

Two conflicts were resolved by preserving both behaviors: shared catalog UI
exports `createFeedback` while retaining static control decoration, and catalog
failure feedback is gated by both current generation and current request. When a
hidden card refresh aborts pending work, it finishes shared feedback as well as
invalidating the request so the cloned progress indicator cannot remain pending.

Combined qualification runs actual client scripts through existing DOM, AG API
and transport ports. Tooltip renderer fixtures now provide a DOM element root
with attributes, as required by the assembled loading adapter; production loading
behavior was not removed to satisfy an incomplete fixture. The existing refresh
test also checks that hidden pending feedback is finished. Original EC-114 tests
are retained, including history date boundaries, monitor cache/live ordering,
search races, cancellation and disposal.

The actual AG 36.3 source browser fixture checks the assembled catalog controllers
and styles against the shared Zoorce tooltip controller with synthetic paged
transport. It does not execute a deployed Razor application, real backend,
physical input or assistive technology, and does not prove all catalog variants.

Zoorce source already incorporates EC-114 reusable feedback plus EC-116 changes.
Published Foundation/Layout 1.4.0 references have not been upgraded here. Shared
dirty guarding and exact persisted-step acknowledgements still need adoption and
qualification. Runtime artifact and design-node card loaders now reuse the same
feedback API: visible progress, distinct unfiltered empty/search-no-match/error
copy, immediate search invalidation, stale success/failure fences and one empty
message owner. Counts show a numeric zero rather than duplicating empty copy.
An empty later page retains already loaded cards. Client-port cases execute both
artifact group/version modes and design nodes; this is not native browser proof
for those Runtime screens. Broader view-switch/count/paging behavior and remaining
destructive/editor paths still require audit.

The shared loaded-count helper retains separate grid and card snapshots behind
one existing count element. All four catalog controllers update their own view's
snapshot even while hidden; selecting a view restores its latest count. Search,
refresh and reset clear the affected snapshot immediately, leaving an unknown
pending count blank until a current result arrives. Empty-result explanations
remain owned by the feedback status. This fixes a card count remaining visible
after returning to an already loaded grid without another response.

Full-script regression cases cover Control Plane catalogs and versions, Runtime
artifact groups and versions, and design nodes, including hidden updates and
invalidation. The native AG fixture uses 25 loaded grid rows versus 30 loaded
cards and checks restoration on return. It still uses synthetic transport/input
and does not qualify all real backend, sort/cache, host or assistive behavior.

The pinned AG 36.3 infinite model owns fetching a new ordered cache when sorting
changes. The adapter now invalidates its own count/request generation on that
event, aborts prior requests and clears a pending search timer. It leaves the
vendor's normal datasource reload in control. This prevents previous-order IDs
from inflating the new loaded count and late ordered responses from changing
current feedback. No explicit cache purge or second datasource reset is added.
The native fixture sorts actual synthetic transport results, verifies the new
first row and descending request, and checks 25 loaded rows out of 30 after sort.

References: [AG 36.3 infinite sorting](https://www.ag-grid.com/archive/36.3.0/javascript-data-grid/infinite-scrolling/#sorting--filtering)
and [sortChanged event](https://www.ag-grid.com/archive/36.3.0/javascript-data-grid/grid-events/#reference-sortChanged).

An immutable source/dependency/package/image cohort, renewed independent review,
host qualification, QA, separate UAT and explicit human acceptance remain gates.
Do not infer these from local merge tests or historical component reviews.
No schema, infrastructure, peer credential or host configuration changes belong
to this assembly. To undo the local merge after it is committed, use a reviewed
merge revert relative to parent 1; retain original branches, user HTML and evidence.
