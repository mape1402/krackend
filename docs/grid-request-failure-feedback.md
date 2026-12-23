# Catalog, History and Instances request failures

Current failed grid requests display static failure feedback even when the
rejection is named AbortError or is not an Error object. The controller checks
its own AbortSignal and current generation before changing feedback. Superseded
or disposed requests cannot replace a new search's progress or result.

The catalog, Runtime History and live Instances monitor retain their existing
empty-state distinctions, frozen snapshot/window behavior and callbacks. Error
details are not exposed to the operator. Spark/count requests are outside this
change. This adds no transport retry or mutation.

The added source regression cases run actual grid scripts against controlled
DOM/fetch/AG API ports. They do not establish installed vendor/browser, provider,
host or QA/UAT qualification.
