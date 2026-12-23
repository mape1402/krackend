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

The trigger suite exercises the original forward-trigger editor and its save-response contract, including field errors, warning persistence, returned identity on creation, cleanup and literal messages, plus the real keyboard undo/redo handlers across successive saves. The fixture toolbar only reflects history availability; keyboard actions invoke the production handlers.

```sh
python tests/Browser/trigger-binding-diagnostics.py --script src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js --output artifacts/browser/trigger-binding-diagnostics.json
```

The same optional `--executable` flag selects an existing Chromium. Trigger and compensation suites use isolated shell/HTTP fixtures; neither proves broker/schema-provider existence or full application integration.
