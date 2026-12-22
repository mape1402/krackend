const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../../../..');
const assets = path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js');
const settle = () => new Promise(resolve => setImmediate(resolve));
const file = name => ({ name, size: 100, type: 'application/json', lastModified: 1 });

function page({ component = true, inspectUrl = '/inspect', foundation = false, fileIdentity = true, guard = true, dialogAPI = true } = {}) {
    const calls = [], prompts = [], submitFinalizers = [];
    const document = { activeElement: null, addEventListener() {},
        querySelectorAll: selector => selector === '[data-z-component-dialog]' ? [dialog] : [] };
    class ElementPort { focus() { document.activeElement = this; } }
    class LifecycleEvent {
        constructor(type, options = {}) { this.type = type; this.defaultPrevented = false; Object.assign(this, options); }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
    }
    const element = () => Object.assign(new ElementPort(), { hidden: false, disabled: false, dataset: {}, textContent: '', listeners: new Map(),
        classList: { toggle(name, value) { this[name] = value; } },
        contains(field) { for (let value = field; value; value = value.parentElement) if (value === this) return true; return false; },
        querySelectorAll() { return []; },
        addEventListener(name, callback) { if (!this.listeners.has(name)) this.listeners.set(name, []); this.listeners.get(name).push(callback); },
        dispatchEvent(event) { event.target = this; for (const callback of this.listeners.get(event.type) || []) callback(event); return !event.defaultPrevented; },
        fire(name, values = {}) { const event = { target: this, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; }, ...values };
            for (const callback of this.listeners.get(name) || []) callback(event); return event; } });
    const form = element(), dialog = element(), input = element(), message = element(), submit = element();
    const panel = element(); panel.parentElement = dialog; form.parentElement = panel; input.parentElement = form;
    input.type = 'file'; input.name = 'importPackage';
    Object.defineProperty(input, 'value', { get() { return ''; }, set(value) { if (value === '') this.files = []; } });
    dialog.hidden = true; input.files = []; form.dataset.inspectUrl = inspectUrl;
    dialog.dataset.zDialogGuardUnsaved = String(guard);
    dialog.querySelector = () => panel;
    dialog.querySelectorAll = selector => selector === '[data-z-dialog-close]' ? [] : [input];
    const nodes = { importDraftForm: form, importDraftModal: dialog, importPackage: input, importPackageInspection: message, importDraftSubmit: submit };
    class FormDataPort { constructor() { this.entries = []; } append(name, value) { this.entries.push([name, value]); } }
    const window = { location: { href: 'https://test.invalid/details', origin: 'https://test.invalid' },
        setTimeout: callback => submitFinalizers.push(callback),
        OrchestratorMessages: { confirm: options => new Promise(resolve => prompts.push({ options, resolve })) } };
    document.getElementById = id => nodes[id]; document.querySelector = () => ({ value: 'fixture-only' });
    const context = vm.createContext({ window, document, URL, AbortController, FormData: FormDataPort,
        HTMLElement: ElementPort, CustomEvent: LifecycleEvent, getComputedStyle: () => ({ visibility: 'visible' }),
        fetch(url, options) { return new Promise((resolve, reject) => calls.push({ url, options, resolve, reject })); } });
    if (foundation) {
        const fixture = path.join(root, 'tests/fixtures/foundation-file-import');
        const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
        for (const [name, hash] of Object.entries(manifest.files)) {
            const source = fs.readFileSync(path.join(fixture, name), 'utf8').replace(/\r\n/g, '\n');
            assert.equal(crypto.createHash('sha256').update(source).digest('hex'), hash);
            vm.runInContext(source, context);
        }
    } else {
        dialog.dialogCapabilities = { dirtyGuard: true, synchronousCloseGuard: true, fileSelectionIdentity: true };
        dialog.hasUnsavedChanges = () => false;
    }
    if (!fileIdentity) dialog.dialogCapabilities = { ...dialog.dialogCapabilities, fileSelectionIdentity: false };
    if (!dialogAPI) dialog.hasUnsavedChanges = undefined;
    if (component) vm.runInContext(fs.readFileSync(path.join(assets, 'orchestrator-import-inspection.js'), 'utf8'), context);
    vm.runInContext(fs.readFileSync(path.join(assets, 'orchestrator-import-draft.js'), 'utf8'), context);
    return { calls, prompts, form, dialog, input, message, submit,
        finalizeSubmit() { for (const callback of submitFinalizers.splice(0)) callback(); },
        open() { if (foundation) dialog.open(); else { dialog.hidden = false; dialog.fire('zoorce:dialog:open'); } },
        close() { dialog.hidden = true; dialog.fire('zoorce:dialog:close'); },
        pick(selected) { input.files = selected ? [selected] : []; input.fire('change'); },
        respond(index, result = { isValid: true, message: 'Valid fixture package.' }, ok = true) {
            calls[index].resolve({ ok, json: async () => result });
        },
        post() { return form.fire('submit'); }
    };
}

test('a hidden or empty import session cannot inspect or submit a package', () => {
    const ui = page(); ui.pick(file('hidden.json'));
    assert.equal(ui.calls.length, 0); assert.equal(ui.post().defaultPrevented, true);
    ui.pick(null); ui.open(); assert.equal(ui.calls.length, 0); assert.equal(ui.submit.disabled, true);
});

test('positive inspection of the exact selected file permits its existing native submit', async () => {
    const ui = page(), selected = file('selected.json'); ui.open(); ui.pick(selected); ui.respond(0); await settle();
    assert.equal(ui.submit.disabled, false); assert.equal(ui.post().defaultPrevented, false);
    assert.equal(ui.calls[0].url, 'https://test.invalid/inspect'); assert.equal(ui.calls[0].options.method, 'POST');
    assert.equal(ui.calls[0].options.credentials, 'same-origin'); assert.equal(ui.calls[0].options.headers.RequestVerificationToken, 'fixture-only');
    assert.equal(ui.calls[0].options.body.entries[0][0], 'importPackage'); assert.equal(ui.calls[0].options.body.entries[0][1], selected);
});

test('an older valid response cannot enable a newer selected file while its inspection is pending', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.pick(file('B.json'));
    assert.equal(ui.calls[0].options.signal.aborted, true); ui.respond(0); await settle();
    assert.equal(ui.submit.disabled, true); assert.equal(ui.message.textContent, 'Checking package…');
    ui.respond(1); await settle(); assert.equal(ui.submit.disabled, false);
});

test('a stale failure cannot replace the newer successful inspection', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.pick(file('B.json'));
    ui.respond(1, { isValid: true, message: 'Current result.' }); await settle();
    ui.calls[0].reject(new Error('obsolete-private-canary')); await settle();
    assert.equal(ui.submit.disabled, false); assert.equal(ui.message.textContent, 'Current result.');
});

test('clearing the selection invalidates a late positive result and clears old error styling', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.pick(null); ui.respond(0); await settle();
    assert.equal(ui.submit.disabled, true); assert.equal(ui.message.textContent, ''); assert.equal(ui.message.classList['od-import-invalid'], false);
});

test('an owned actual close aborts inspection and prevents late hidden updates', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.close();
    assert.equal(ui.calls[0].options.signal.aborted, true); ui.respond(0); await settle();
    assert.equal(ui.submit.disabled, true); assert.equal(ui.message.textContent, '');
});

test('an actual nonpending close clears the discarded selection and reopening cannot reuse its approval', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.respond(0); await settle(); ui.close(); ui.open();
    assert.equal(ui.input.files.length, 0); assert.equal(ui.calls.length, 1);
    assert.equal(ui.submit.disabled, true); assert.equal(ui.post().defaultPrevented, true);
});

test('failed HTTP cannot confirm a positive-looking response body', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.respond(0, { isValid: true }, false); await settle();
    assert.equal(ui.submit.disabled, true); assert.match(ui.message.textContent, /could not be inspected/);
});

for (const result of [null, { isValid: 'true' }, { isValid: 1 }, { isValid: {} }]) {
    test(`an invalid inspection shape cannot enable submit: ${JSON.stringify(result)}`, async () => {
        const ui = page(); ui.open(); ui.pick(file('A.json')); ui.respond(0, result); await settle();
        assert.equal(ui.submit.disabled, true); assert.equal(ui.post().defaultPrevented, true);
    });
}

test('malformed JSON reports public failure copy without parser or response details', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json'));
    ui.calls[0].resolve({ ok: true, json: async () => { throw new Error('private-response-canary'); } }); await settle();
    assert.equal(ui.submit.disabled, true); assert.equal(ui.message.textContent.includes('canary'), false);
});

test('a changed File object cannot consume approval even when name and metadata are identical', async () => {
    const ui = page(); ui.open(); ui.pick(file('same.json')); ui.respond(0); await settle();
    ui.input.files = [file('same.json')];
    assert.equal(ui.post().defaultPrevented, true); assert.equal(ui.submit.disabled, true);
});

test('changing button disabled state alone cannot authorize an uninspected package', () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.submit.disabled = false;
    assert.equal(ui.post().defaultPrevented, true); assert.equal(ui.calls[0].options.signal.aborted, false);
    assert.equal(ui.calls.length, 1);
});

test('an early native submit waits for the current inspection without cancelling or duplicating it', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); assert.equal(ui.post().defaultPrevented, true);
    assert.equal(ui.calls.length, 1); ui.respond(0); await settle();
    assert.equal(ui.submit.disabled, false); assert.equal(ui.post().defaultPrevented, false);
});

test('foreign lifecycle events and visible close notifications preserve the owned request', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json'));
    ui.dialog.fire('zoorce:dialog:close', { target: {} }); ui.dialog.fire('zoorce:dialog:close');
    assert.equal(ui.calls[0].options.signal.aborted, false); ui.respond(0); await settle(); assert.equal(ui.submit.disabled, false);
});

test('multiple files cannot start a preview or submit under a one-package contract', () => {
    const ui = page(); ui.open(); ui.input.files = [file('A.json'), file('B.json')]; ui.input.fire('change');
    assert.equal(ui.calls.length, 0); assert.equal(ui.post().defaultPrevented, true);
});

for (const options of [{ component: false }, { inspectUrl: '' }, { inspectUrl: 'https://other.invalid/inspect' }, { fileIdentity: false }, { dialogAPI: false }]) {
    test(`missing or cross-origin inspection configuration fails before transport: ${JSON.stringify(options)}`, () => {
        const ui = page(options); ui.open(); ui.pick(file('A.json'));
        assert.equal(ui.calls.length, 0); assert.equal(ui.submit.disabled, true); assert.equal(ui.post().defaultPrevented, true);
    });
}

test('actual shared discard cancellation preserves the selected package', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected);
    const closing = ui.dialog.close(); await settle();
    assert.equal(ui.prompts.length, 1); ui.prompts[0].resolve(false);
    assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false); assert.equal(ui.input.files[0], selected);
});

test('actual accepted discard clears only after the owned dialog hides', async () => {
    const ui = page({ foundation: true }); ui.open(); ui.pick(file('selected.json'));
    const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(true);
    assert.equal(await closing, true); assert.equal(ui.input.files.length, 0); assert.equal(ui.submit.disabled, true);
    assert.equal(ui.calls[0].options.signal.aborted, true);
});

test('metadata-equal replacement during shared discard remains open and selected', async () => {
    const ui = page({ foundation: true }); ui.open(); ui.pick(file('selected.json'));
    const closing = ui.dialog.close(); await settle(); const newer = file('selected.json'); ui.pick(newer);
    ui.prompts[0].resolve(true); assert.equal(await closing, false);
    assert.equal(ui.dialog.hidden, false); assert.equal(ui.input.files[0], newer);
});

test('an allowed native import blocks duplicate submission and every owned close without clearing its file', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected); ui.respond(0); await settle();
    assert.equal(ui.post().defaultPrevented, false);
    ui.finalizeSubmit();
    assert.equal(ui.dialog.canClose(), false); assert.equal(await ui.dialog.close(), false);
    assert.equal(ui.post().defaultPrevented, true); assert.equal(ui.prompts.length, 0);
    ui.dialog.fire('zoorce:dialog:close'); ui.dialog.fire('zoorce:dialog:open');
    assert.equal(ui.input.files[0], selected); assert.equal(ui.dialog.hasUnsavedChanges(), true);
    assert.match(ui.message.textContent, /submission is in progress/);
});

test('a delegated validator cancelling the native submit releases the temporary close gate without acknowledging the file', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected); ui.respond(0); await settle();
    const event = ui.post(); event.preventDefault(); ui.finalizeSubmit(); await settle();
    assert.equal(ui.dialog.canClose(), true); assert.equal(ui.dialog.hasUnsavedChanges(), true);
    assert.equal(ui.input.files[0], selected); assert.equal(ui.post().defaultPrevented, false);
});

test('a submission starting during shared discard confirmation vetoes its final close', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected); ui.respond(0); await settle();
    const closing = ui.dialog.close(); await settle(); assert.equal(ui.prompts.length, 1);
    assert.equal(ui.post().defaultPrevented, false); ui.prompts[0].resolve(true);
    assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false); assert.equal(ui.input.files[0], selected);
});

test('file changes after an allowed native submission cannot launch another preview or mutation', async () => {
    const ui = page({ foundation: true }); ui.open(); ui.pick(file('selected.json')); ui.respond(0); await settle(); ui.post();
    const newer = file('newer.json'); ui.pick(newer); await settle();
    assert.equal(ui.calls.length, 1); assert.equal(ui.post().defaultPrevented, true);
    assert.equal(await ui.dialog.close(), false); assert.equal(ui.input.files[0], newer);
});

test('an already cancelled submit cannot reserve the native mutation gate', async () => {
    const ui = page(); ui.open(); ui.pick(file('selected.json')); ui.respond(0); await settle();
    ui.form.fire('submit', { defaultPrevented: true }); await settle(); assert.equal(ui.dialog.canClose(), true);
    assert.equal(ui.post().defaultPrevented, false);
});

test('a pending native import ignores even an owned hidden-close notification without erasing its selection', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected); ui.respond(0); await settle();
    ui.post(); ui.dialog.hidden = true; ui.dialog.fire('zoorce:dialog:close');
    assert.equal(ui.input.files[0], selected); assert.equal(ui.dialog.canClose(), false);
});

test('a foreign close cannot clear an idle selected file', async () => {
    const ui = page({ foundation: true }), selected = file('selected.json'); ui.open(); ui.pick(selected);
    ui.dialog.hidden = true; ui.dialog.fire('zoorce:dialog:close', { target: {} });
    assert.equal(ui.input.files[0], selected); assert.equal(ui.calls[0].options.signal.aborted, false);
});

test('verified shared capabilities opt the existing compiled dialog into guarding before its first open', async () => {
    const ui = page({ foundation: true, guard: false });
    assert.equal(ui.dialog.dataset.zDialogGuardUnsaved, 'true');
    ui.open(); ui.pick(file('selected.json')); const closing = ui.dialog.close(); await settle();
    assert.equal(ui.prompts.length, 1); ui.prompts[0].resolve(false); assert.equal(await closing, false);
});
