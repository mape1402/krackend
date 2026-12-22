const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const assets = path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js');
const settle = () => new Promise(resolve => setImmediate(resolve));
const file = name => ({ name, size: 100, type: 'application/json', lastModified: 1 });

function page({ component = true, inspectUrl = '/inspect' } = {}) {
    const calls = [];
    const element = () => ({ hidden: false, disabled: false, dataset: {}, textContent: '', listeners: new Map(),
        classList: { toggle(name, value) { this[name] = value; } },
        addEventListener(name, callback) { this.listeners.set(name, callback); },
        fire(name, values = {}) { const event = { target: this, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; }, ...values };
            this.listeners.get(name)?.(event); return event; } });
    const form = element(), dialog = element(), input = element(), message = element(), submit = element();
    dialog.hidden = true; input.files = []; form.dataset.inspectUrl = inspectUrl;
    const nodes = { importDraftForm: form, importDraftModal: dialog, importPackage: input, importPackageInspection: message, importDraftSubmit: submit };
    class FormDataPort { constructor() { this.entries = []; } append(name, value) { this.entries.push([name, value]); } }
    const window = { location: { href: 'https://test.invalid/details', origin: 'https://test.invalid' } };
    const context = vm.createContext({ window, URL, AbortController, FormData: FormDataPort,
        document: { getElementById: id => nodes[id], querySelector: () => ({ value: 'fixture-only' }) },
        fetch(url, options) { return new Promise((resolve, reject) => calls.push({ url, options, resolve, reject })); } });
    if (component) vm.runInContext(fs.readFileSync(path.join(assets, 'orchestrator-import-inspection.js'), 'utf8'), context);
    vm.runInContext(fs.readFileSync(path.join(assets, 'orchestrator-import-draft.js'), 'utf8'), context);
    return { calls, form, dialog, input, message, submit,
        open() { dialog.hidden = false; dialog.fire('zoorce:dialog:open'); },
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

test('reopening re-inspects a retained file instead of reusing old-session approval', async () => {
    const ui = page(); ui.open(); ui.pick(file('A.json')); ui.respond(0); await settle(); ui.close(); ui.open();
    assert.equal(ui.calls.length, 2); assert.equal(ui.submit.disabled, true); assert.equal(ui.post().defaultPrevented, true);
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

for (const options of [{ component: false }, { inspectUrl: '' }, { inspectUrl: 'https://other.invalid/inspect' }]) {
    test(`missing or cross-origin inspection configuration fails before transport: ${JSON.stringify(options)}`, () => {
        const ui = page(options); ui.open(); ui.pick(file('A.json'));
        assert.equal(ui.calls.length, 0); assert.equal(ui.submit.disabled, true); assert.equal(ui.post().defaultPrevented, true);
    });
}
