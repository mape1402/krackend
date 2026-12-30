// Run after restore, with Playwright available through NODE_PATH. Uses real published
// Foundation assets and production controller entry points; server ports are controlled.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const crypto = require('node:crypto');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const cache = process.env.NUGET_PACKAGES || path.join(os.homedir(), '.nuget/packages');
const receipt = JSON.parse(fs.readFileSync(path.join(root, 'docs/dependencies/ec116-zoorce.json'), 'utf8'));
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const block = (source, first, next) => {
    const start = source.indexOf(first), end = source.indexOf(next, start);
    assert.ok(start >= 0 && end > start, `Missing production controller block: ${first}`);
    return source.slice(start, end);
};
const cases = [
    ['Control Plane', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml', 'runtimeNodeId'],
    ['Runtime', 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml', 'designNodeId']
];

(async () => {
    const browser = await chromium.launch({ headless: true });
    const results = [];
    try {
        for (const legacy of process.argv.includes('--legacy-control') ? [true, false] : [false]) {
            const version = legacy ? '1.4.0' : receipt.internalVersion;
            const packageDirectory = path.join(cache, 'zoorce.web.ui.foundation', version);
            if (!legacy) {
                const archive = fs.readFileSync(path.join(packageDirectory, `zoorce.web.ui.foundation.${version}.nupkg`));
                assert.equal(crypto.createHash('sha256').update(archive).digest('hex'), receipt.packages.find(p => p.id === 'Zoorce.Web.UI.Foundation').sha256);
            }
            for (const [name, file, identity] of cases) {
                const page = await browser.newPage();
                await page.setContent(`<div id="node" data-id="node-A" data-name="Original" data-status="Pending"></div>
                    <div id="setup" data-z-component-dialog hidden><div data-z-dialog-focus tabindex="-1">
                    <form id="basic"><input id="name" name="Input.Name" value="Original"></form>
                    <form id="setupStatusForm" action="https://test.invalid/nodes?handler=WizardSetStatus">
                    <input type="hidden" name="${identity}" value="node-A"><input type="hidden" name="status" value="Enabled"></form>
                    <button data-z-dialog-close>Close</button></div></div>`);
                for (const asset of ['zoorce-foundation-form-state.js', 'zoorce-foundation-controls.js']) {
                    const assetPath = path.join(packageDirectory, 'staticwebassets/js', asset);
                    if (asset === 'zoorce-foundation-controls.js' || fs.existsSync(assetPath)) await page.addScriptTag({ path: assetPath });
                }
                for (const file of ['orchestrator-node-wizard-requests.js', 'orchestrator-node-wizard-persistence.js'])
                    await page.addScriptTag({ content: read('src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/' + file) });
                const source = read(file);
                await page.addScriptTag({ content: `(() => {
                    let currentNode = null, activationConfirmation = null;
                    const setupModal = document.getElementById('setup');
                    const calls = [], prompts = [], errors = [];
                    let accepted = false;
                    window.OrchestratorMessages = { confirm: async options => { prompts.push(options); return accepted; } };
                    const wizardRequests = new window.OrchestratorNodeWizardRequests({
                        readNodeId: () => currentNode?.dataset.id, createFormData: form => new FormData(form), showBusy: () => () => {},
                        fetch: async (url, options) => { calls.push(Object.fromEntries(options.body));
                            return { ok: true, text: async () => JSON.stringify({ node: { id: 'node-A', status: 'Enabled' } }) }; }
                    });
                    const wizardPersistence = new window.OrchestratorNodeWizardPersistence({ dialog: setupModal, requests: wizardRequests,
                        readNodeId: () => currentNode?.dataset.id, confirmDiscard: options => window.OrchestratorMessages.confirm(options),
                        baseUrl: 'https://test.invalid/nodes', contracts: [] });
                    const fillSetupFields = node => { document.getElementById('name').value = node.dataset.name; };
                    const showSetupStep = () => {}, showWizardError = error => errors.push(error.message);
                    const isCurrentNodeConfigured = () => true;
                    const postWizardForm = (...args) => wizardPersistence.post(...args);
                    const updateCurrentNode = node => Object.assign(currentNode.dataset, node);
                    ${block(source, 'const populateSetupModal = node => {', 'const applySetupPolicy =')}
                    ${block(source, 'const enablePendingNodeIfReady = async () => {', 'const moveNextOrClose =')}
                    window.smoke = { open: () => populateSetupModal(document.getElementById('node')), finish: completeSetup,
                        close: () => setupModal.close(), accept: value => { accepted = value; },
                        state: () => ({ hidden: setupModal.hidden, dirty: setupModal.hasUnsavedChanges?.(), calls, prompts, errors }) };
                })();` });
                await page.evaluate(() => window.smoke.open());
                let state = await page.evaluate(() => window.smoke.state());
                if (legacy) {
                    assert.equal(state.hidden, true);
                    assert.match(state.errors[0], /editor is not ready/);
                } else {
                    assert.equal(state.hidden, false);
                    assert.deepEqual(state.errors, []);
                    await page.locator('#name').fill('Draft');
                    assert.equal(await page.evaluate(() => window.smoke.close()), false);
                    state = await page.evaluate(() => window.smoke.state());
                    assert.equal(state.dirty, true); assert.equal(state.hidden, false);
                    await page.evaluate(() => window.smoke.accept(true));
                    assert.equal(await page.evaluate(() => window.smoke.close()), true);
                    await page.evaluate(() => { window.smoke.open(); window.smoke.accept(false); });
                    await page.evaluate(() => window.smoke.finish());
                    state = await page.evaluate(() => window.smoke.state());
                    assert.equal(state.hidden, false); assert.equal(state.calls.length, 0);
                    await page.evaluate(() => window.smoke.accept(true));
                    await page.evaluate(() => window.smoke.finish());
                    state = await page.evaluate(() => window.smoke.state());
                    assert.equal(state.hidden, true); assert.equal(state.calls.length, 1);
                    assert.equal(state.calls[0][identity], 'node-A'); assert.equal(state.calls[0].status, 'Enabled');
                    assert.equal(state.prompts.filter(p => p.confirmText === 'Enable').length, 2);
                }
                results.push({ entryPoint: name, version, legacyRejected: legacy, matchedOpenDirtyDiscardAndConsentPassed: !legacy });
                await page.close();
            }
        }
        console.log(JSON.stringify({ browser: await browser.version(), sourceSha: receipt.sourceSha, publicationRun: receipt.runId,
            scope: 'Real package/browser and production controller contract; controlled fields/configuration/transport, not installed-host QA', results }, null, 2));
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
