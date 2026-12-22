const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const rootPath = path.resolve(__dirname, '../../../..');
const read = file => fs.readFileSync(path.join(rootPath, file), 'utf8');
const fixture = path.join(rootPath, 'tests/fixtures/foundation-node-wizard');
const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));

function editor(side) {
    const calls = [], prompts = [], timers = [], errors = [], nodes = new Map();
    let updated = 0, reloads = 0, parentAcks = 0;
    const document = { activeElement: null, addEventListener() {}, querySelectorAll: selector => selector === '[data-z-component-dialog]' ? [dialog] : [], getElementById: id => nodes.get(id) };
    class ElementPort {
        constructor(tag = 'div') { this.tagName = tag.toUpperCase(); this.hidden = false; this.dataset = {}; this.listeners = new Map(); this.value = ''; this.focuses = 0; }
        addEventListener(name, callback) { if (!this.listeners.has(name)) this.listeners.set(name, []); this.listeners.get(name).push(callback); }
        dispatchEvent(event) { event.target = this; for (const callback of this.listeners.get(event.type) || []) callback(event); return !event.defaultPrevented; }
        focus() { document.activeElement = this; this.focuses++; }
        contains(field) { for (let item = field; item; item = item.parentElement) if (item === this) return true; return false; }
        querySelectorAll() { return []; }
    }
    class LifecycleEvent {
        constructor(type, options) { this.type = type; Object.assign(this, options); this.defaultPrevented = false; }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
    }
    const dialog = new ElementPort(), panel = new ElementPort(), form = new ElementPort('form'), input = new ElementPort('input'), text = new ElementPort('textarea');
    const status = new ElementPort('p'), parent = new ElementPort();
    parent.hidden = false; parent.capturePersistence = () => { parentAcks++; return () => true; };
    dialog.hidden = true; dialog.id = 'credential-dialog'; panel.parentElement = dialog; form.parentElement = panel; input.parentElement = form; text.parentElement = form;
    input.type = 'hidden'; input.name = side === 'CP' ? 'Credentials.RuntimeNodeId' : 'CredentialPackage.DesignNodeId';
    text.name = side === 'CP' ? 'Credentials.CredentialsJson' : 'CredentialPackage.CredentialsJson';
    form.action = 'https://test.invalid/nodes?handler=WizardImportCredentials';
    dialog.querySelector = () => panel;
    dialog.querySelectorAll = selector => selector === '[data-z-dialog-close]' ? [] : [input, text];
    const formId = side === 'CP' ? 'runtimeNodeCredentialForm' : 'designNodeCredentialForm';
    const identityId = side === 'CP' ? 'credentialRuntimeNodeIdInput' : 'credentialDesignNodeIdInput';
    nodes.set(formId, form); nodes.set(identityId, input); nodes.set('credentialsJsonInput', text); nodes.set('credentialImportStatus', status);
    nodes.set(side === 'CP' ? 'runtimeNodeCredentialModal-title' : 'designNodeCredentialModal-title', new ElementPort());
    const node = { dataset: { id: 'node-A', name: 'Fixture node' } };
    const window = { location: { reload() { reloads++; } }, setTimeout: callback => timers.push(callback),
        OrchestratorMessages: { validateForm: () => true, confirm: options => new Promise(resolve => prompts.push({ options, resolve })) } };
    const context = vm.createContext({ window, document, HTMLElement: ElementPort, CustomEvent: LifecycleEvent, URL,
        getComputedStyle: () => ({ visibility: 'visible' }), location: { href: 'https://test.invalid/nodes' }, currentNode: node,
        credentialsModal: dialog, credentialsModalElement: dialog, setupModal: parent, setupModalElement: parent,
        setValue: (id, value) => { nodes.get(id).value = value; }, setText: (id, value) => { nodes.get(id).textContent = value; },
        showWizardError: async error => { errors.push(error.message); }, updateCurrentNode: () => { updated++; } });
    for (const file of ['zoorce-foundation-form-state.js', 'zoorce-foundation-controls.js']) {
        const source = fs.readFileSync(path.join(fixture, file), 'utf8').replace(/\r\n/g, '\n');
        assert.equal(crypto.createHash('sha256').update(source).digest('hex'), manifest.files[file]); vm.runInContext(source, context);
    }
    for (const file of ['orchestrator-node-wizard-requests.js', 'orchestrator-node-wizard-persistence.js']) vm.runInContext(read(`src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/${file}`), context);
    const requests = new window.OrchestratorNodeWizardRequests({ readNodeId: () => context.currentNode?.dataset.id, showBusy: () => () => {},
        createFormData() { const values = new Map([[input.name, input.value], [text.name, text.value]]); return { getAll: key => values.has(key) ? [values.get(key)] : [], get: key => values.get(key) }; },
        fetch(url, options) { return new Promise((resolve, reject) => calls.push({ url, options, resolve, reject })); } });
    context.wizardRequests = requests; context.wizardPersistence = { get requiresReload() { return requests.requiresReload; } };
    const file = side === 'CP' ? 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml'
        : 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml';
    const source = read(file), start = source.indexOf('let credentialOpenRevision ='), end = source.indexOf('const showWizardError', start);
    const openName = side === 'CP' ? 'openRuntimeCredentialsModal' : 'openDesignCredentialsModal';
    const opening = source.indexOf(`const ${openName} =`), openEnd = source.indexOf('};', opening) + 2;
    const submission = source.indexOf(`document.getElementById('${formId}')?.addEventListener('submit'`), submitEnd = source.indexOf('});', submission) + 3;
    assert.ok(start > 0 && end > start && opening > 0 && openEnd > opening && submission > 0 && submitEnd > submission);
    vm.runInContext(`${source.slice(start, end)}\n${source.slice(opening, openEnd)}\n${source.slice(submission, submitEnd)}\nthis.openEditor=${openName};this.adapter=credentialPersistence;`, context);
    context.openEditor();
    return { dialog, parent, text, input, status, calls, prompts, timers, errors, requests, adapter: context.adapter,
        open: () => context.openEditor(), submit: () => form.listeners.get('submit')[0]({ currentTarget: form, preventDefault() {}, stopPropagation() {} }),
        respond(...values) { const marker = values.length ? values[0] : true;
            calls.at(-1).resolve({ ok: true, text: async () => JSON.stringify({ node: { id: 'node-A' }, ...(marker === undefined ? {} : { imported: marker }) }) }); },
        select() { context.currentNode = { dataset: { id: 'node-B' } }; }, updated: () => updated, reloads: () => reloads, parentAcks: () => parentAcks };
}

for (const side of ['CP', 'Runtime']) {
    test(`${side} repeated import open preserves the pasted draft`, () => {
        const ui = editor(side); ui.text.value = '{"fixture":"draft"}'; ui.open();
        assert.equal(ui.text.value, '{"fixture":"draft"}'); assert.equal(ui.calls.length, 0);
    });

    test(`${side} confirmed import closes and clears only its confidential input`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"submitted"}'; const posting = ui.submit(); ui.respond(); await posting;
        assert.equal(ui.dialog.hidden, true); assert.equal(ui.text.value, ''); assert.equal(ui.updated(), 1); assert.equal(ui.parentAcks(), 0);
    });

    test(`${side} pending import cannot close and a newer paste survives its confirmed result`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"submitted"}'; const posting = ui.submit();
        assert.equal(await ui.dialog.close(), false); ui.text.value = '{"fixture":"newer"}'; ui.respond(); await posting;
        assert.equal(ui.dialog.hidden, false); assert.equal(ui.text.value, '{"fixture":"newer"}'); assert.equal(ui.parentAcks(), 0);
        assert.match(ui.status.textContent, /Newer input is still unsaved/); assert.equal(ui.status.textContent.includes('{'), false);
    });

    test(`${side} absent import acknowledgement blocks replay and preserves the parent editor on child discard`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"retain"}'; const posting = ui.submit(); ui.respond(undefined); await posting;
        assert.equal(ui.requests.requiresReload, true); assert.equal(ui.text.value, '{"fixture":"retain"}'); assert.equal(ui.updated(), 0);
        await ui.submit(); assert.equal(ui.calls.length, 1);
        const closing = ui.dialog.close(); await Promise.resolve(); ui.prompts[0].resolve(true); await closing;
        assert.equal(ui.text.value, ''); assert.equal(ui.reloads(), 0); assert.equal(ui.parent.hidden, false);
    });

    test(`${side} cancelled import discard retains the pasted value without reload`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"retain"}'; const closing = ui.dialog.close();
        await Promise.resolve(); ui.prompts[0].resolve(false); assert.equal(await closing, false);
        assert.equal(ui.text.value, '{"fixture":"retain"}'); assert.equal(ui.reloads(), 0);
    });

    test(`${side} reconciliation reload waits for actual child close when its parent is hidden`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"retain"}'; const posting = ui.submit(); ui.respond(false); await posting;
        ui.parent.hidden = true; assert.equal(ui.reloads(), 0);
        const closing = ui.dialog.close(); await Promise.resolve(); ui.prompts[0].resolve(true); await closing;
        assert.equal(ui.reloads(), 1); assert.equal(ui.text.value, '');
    });

    test(`${side} an obsolete focus timer cannot focus a reopened credential session`, async () => {
        const ui = editor(side), oldTimer = ui.timers[0]; await ui.dialog.close(); ui.open(); oldTimer();
        assert.equal(ui.text.focuses, 0); ui.timers.at(-1)(); assert.equal(ui.text.focuses, 1);
    });

    test(`${side} a changed node cannot receive the old import response or metadata`, async () => {
        const ui = editor(side); ui.text.value = '{"fixture":"retain"}'; const posting = ui.submit(); ui.select(); ui.respond(); await posting;
        assert.equal(ui.updated(), 0); assert.equal(ui.text.value, '{"fixture":"retain"}'); assert.equal(ui.requests.requiresReload, true);
    });

    test(`${side} a close notification cannot erase a still-visible import draft`, () => {
        const ui = editor(side); ui.text.value = '{"fixture":"retain"}';
        ui.dialog.dispatchEvent({ type: 'zoorce:dialog:close' });
        assert.equal(ui.text.value, '{"fixture":"retain"}'); assert.equal(ui.reloads(), 0);
    });
}
