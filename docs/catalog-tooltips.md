# Catalog explanations on hover and keyboard focus

The actual AG Grid adapter uses the documented `ICellRendererParams.eGridCell`
from [AG Grid 36.3.0 cell components](https://www.ag-grid.com/archive/36.3.0/javascript-data-grid/component-cell-renderer/).
That element receives keyboard focus; decorating a returned child span alone
does not provide a focused-cell explanation. Each non-action renderer associates
its visible text with the cell using `data-z-tooltip-text` and a native title
fallback. Custom rendered badges/copy retain their displayed text. Action cells
delegate their individual explanations to the actual controls.

Catalog, version, Runtime artifact and Design-node action factories emit the same
contract while retaining their existing accessible names and native titles.
Recycled cell copy replaces its prior label; loading placeholders clear owned
copy with an explicit empty title, so a managed popup cannot restore a stale
native label. Values remain text rather than tooltip HTML. No backend mutation,
policy, actor, anti-forgery or package reference is changed by this wiring.

The dynamic popup requires the matched Foundation/Layout tooltip source. Shared
catalog UI annotates static view controls from their existing accessible
names, retaining explicitly authored tooltip copy and native titles. Late-added
controls use the same mutation decoration lifecycle as other catalog content.
The currently pinned 1.4.0 application packages do not gain that API automatically;
native titles remain fallback until a qualified dependency cohort is adopted.
This source does not publish or install that cohort.

`tests/browser/Run-CatalogTooltipSmoke.ps1` accepts explicit Zoorce source and a
retained AG Grid Community 36.3.0 bundle. It verifies the recorded bundle hash,
starts a new isolated headless Chromium profile (Edge by default, or an explicit
Chrome BrowserPath) and retains DOM/stderr/result evidence
with hashes of the consumed scripts, styles and fixture. The fixture executes
the complete actual catalog/grid controllers, Foundation tooltip controller,
real AG engine, Bootstrap/base/catalog styles and a synthetic paged transport.
It checks native cell/button focus, clipped text, grid/card count-owner stability
and refreshed copy. It is a source integration fixture, not a packaged host,
real backend, physical-input, assistive-technology, remote QA or UAT test.

Keep generated profiles and unsuccessful fixture evidence for review before
cleanup. Other global icon coverage, catalog variants, paging/
search failure/count semantics and the complete feature qualification remain
separate inventory work.
