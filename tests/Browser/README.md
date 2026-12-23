# Compensation binding diagnostics browser regression

These tests execute the original designer JavaScript entry point in Chromium using a fixture shell and intercepted HTTP responses. They exercise actual DOM events, save requests, accessible field messages, literal-text rendering, error-to-warning cleanup, repeated saves of newly created tasks and generic error handling at desktop/mobile viewports. They do not start the complete application or query brokers/schema providers.

From the repository root, with Python 3.12 and Node available:

```sh
python -m pip install -r tests/Browser/requirements.txt
python -m playwright install chromium
node --check src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js
python tests/Browser/compensation-binding-diagnostics.py --script src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js --output artifacts/browser/compensation-binding-diagnostics.json
```

Use `--executable /path/to/chromium` to select an existing Chromium installation. The fixture intercepts every request; no HTTP server or external database is needed. The JSON report records each scenario and the process exits nonzero on a failure. To demonstrate the regression, pass the preceding designer file to `--script`; the same assertions must fail while the generic-error controls remain valid.

## Trigger save diagnostics

The trigger suite exercises the original forward-trigger editor and its save-response contract, including field errors, warning persistence, returned identity on creation, cleanup and literal messages, plus the real keyboard undo/redo handlers across successive saves. It also rejects a draft with400 or500, saves a corrected draft and verifies that undo restores the last successful state while redo restores the corrected state. Failed attempts must neither create history nor become undo snapshots. The fixture toolbar only reflects history availability; keyboard actions invoke the production handlers.

```sh
python tests/Browser/trigger-binding-diagnostics.py --script src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js --output artifacts/browser/trigger-binding-diagnostics.json
```

The same optional `--executable` flag selects an existing Chromium. Trigger and compensation suites use isolated shell/HTTP fixtures; neither proves broker/schema-provider existence or full application integration.

## Task AJAX and multipart diagnostics

The task suite drives the original form submission and parses real multipart FormData. It covers field errors, successful-save warnings, repeated updates of a newly created identity, stale-message cleanup and generic failures. Successful HTTP responses containing HTML or lacking the expected save identity must remain unconfirmed and block further submits until reload.

```sh
python tests/Browser/task-binding-diagnostics.py --script src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js --output artifacts/browser/task-binding-diagnostics.json
```

Use the same optional `--executable` argument for a system Chromium. The shell and HTTP responses are intercepted fixtures; this is not full application, authentication, database or provider qualification.
