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
