const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');
const crypto = require('node:crypto');

const rootPath = path.resolve(__dirname, '../../../..');
const read = file => fs.readFileSync(path.join(rootPath, 'src', file), 'utf8');
const foundationRoot = path.join(rootPath, 'tests/fixtures/foundation-version-drawer');
const foundationManifest = JSON.parse(fs.readFileSync(path.join(foundationRoot, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
const readFoundation = file => {
    const source = fs.readFileSync(path.join(foundationRoot, file), 'utf8').replace(/\r\n/g, '\n');
    assert.equal(crypto.createHash('sha256').update(source).digest('hex'), foundationManifest.files[file]);
    return source;
};

function page({ guardAvailable = true } = {}) {
    const pending = [], notifications = [], confirmations = [], nodes = new Map();
    let gridOptions, reloads = 0, busy = 0, opener;
    class ElementPort {
        constructor(tag = 'div') { this.tagName = tag.toUpperCase(); this.children = []; this.dataset = {}; this.value = ''; this.hidden = false;
            this.disabled = false; this.textContent = ''; this.listeners = new Map(); this.classList = { add() {}, remove() {} }; }
        append(...children) { this.children.push(...children); children.forEach(child => { child.parentElement = this; }); }
        prepend(...children) { this.children.unshift(...children); }
        before() {}
        replaceChildren(...children) { this.children.forEach(child => { child.parentElement = null; }); this.children = []; this.append(...children); }
        setAttribute() {}
        removeAttribute() {}
        querySelectorAll(selector) {
            if (selector === 'input,select,textarea,[contenteditable="true"]') return this.walk().filter(node => ['INPUT', 'TEXTAREA', 'SELECT'].includes(node.tagName));
            return this.walk().filter(node => ['INPUT', 'TEXTAREA', 'BUTTON'].includes(node.tagName) && !node.disabled);
        }
        querySelector() { return this.walk().find(node => node.tagName === 'INPUT' && !node.disabled || node.tagName === 'BUTTON'); }
        walk() { return this.children.flatMap(child => [child, ...(child.walk?.() || [])]); }
        cloneNode() { return new ElementPort(this.tagName); }
        addEventListener(name, callback) { this.listeners.set(name, callback); }
        fire(name, values = {}) { return this.listeners.get(name)?.({ target: this, preventDefault() {}, stopPropagation() {}, ...values }); }
        dispatchEvent(event) { this.listeners.get(event.type)?.(event); return !event.defaultPrevented; }
        contains(node) { return this === node || this.walk().includes(node); }
        closest() { return null; }
        getClientRects() { return this.hidden ? [] : [{}]; }
        focus() { document.activeElement = this; }
        get tabIndex() { return 0; }
        get childElementCount() { return this.children.length; }
    }
    const get = selector => {
        if (!nodes.has(selector)) nodes.set(selector, new ElementPort());
        return nodes.get(selector);
    };
    const root = new ElementPort(); root.dataset = { orchestrationId: 'orchestration-one', propertiesUrl: '/save',
        versionPropertiesUrl: '/properties', source: '/catalog', roadmapUrl: '/roadmap/__versionId__' };
    root.querySelector = get;
    const grid = get('[data-krackend-grid]'); grid.querySelector = get;
    const drawer = get('dialog'), panel = get('drawer'), body = get('body'), title = get('title'), backdrop = get('backdrop'), close = get('close');
    drawer.hidden = true; close.tagName = 'BUTTON';
    drawer.id = 'catalog-version-properties-dialog'; drawer.dataset.zDialogGuardUnsaved = 'true';
    drawer.append(panel, backdrop); panel.append(close, body);
    drawer.querySelector = () => panel;
    drawer.querySelectorAll = selector => selector === '[data-z-dialog-close]' ? [close, backdrop]
        : panel.querySelectorAll(selector);
    panel.querySelector = selector => selector === '[data-version-properties-body]' ? body
        : selector === '[data-version-properties-title]' ? title : body.querySelector(selector);
    const document = { readyState: 'loading', addEventListener() {},
        createElement: tag => new ElementPort(tag), createTextNode: text => ({ textContent: text }),
        querySelector: selector => ({ '[data-version-catalog]': root, '[data-version-catalog-properties]': panel,
            '[data-version-catalog-properties-dialog]': drawer,
            '[data-version-catalog-properties-backdrop]': backdrop,
            '#version-catalog-token input[name="__RequestVerificationToken"]': { value: 'fixture-only' } })[selector] ?? null,
        querySelectorAll: selector => selector === '[data-z-component-dialog]' ? [drawer] : [] };
    const window = { location: { origin: 'https://test.invalid', reload() { reloads++; } },
        OrchestratorMessages: { notify(value) { notifications.push(value); }, showBusy() { busy++; return () => { busy--; }; },
            confirm(options) { return new Promise((resolve, reject) => confirmations.push({ options, resolve, reject })); } },
        KrackendCatalogGrid: { mount(_, options) { gridOptions = options; return { api: { getColumnState: () => [] } }; } } };
    class LifecycleEvent {
        constructor(type, options) { this.type = type; Object.assign(this, options); this.defaultPrevented = false; }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
    }
    const context = vm.createContext({ document, window, URL, AbortController, HTMLElement: ElementPort,
        CustomEvent: LifecycleEvent, getComputedStyle: () => ({ visibility: 'visible' }), location: { href: 'https://test.invalid/' },
        localStorage: { getItem: () => 'grid', setItem() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout, clearTimeout });
    vm.runInContext(readFoundation('zoorce-foundation-form-state.js'), context);
    vm.runInContext(readFoundation('zoorce-foundation-controls.js'), context);
    if (!guardAvailable) delete drawer.dialogCapabilities;
    vm.runInContext(read('Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js'), context);
    vm.runInContext(read('Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-version-properties-requests.js'), context);
    vm.runInContext(read('Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-versions.js'), context);
    return {
        pending, drawer, backdrop, body, title, close, notifications, confirmations, document,
        open(id = 'version-one') {
            const actions = gridOptions.renderCell('actions', { id, version: '1.0', actions: [] });
            opener = actions.walk().find(node => node.title === 'Version actions');
            return actions.walk().find(node => node.tagName === 'BUTTON' && node.textContent === 'Properties & policies').fire('click');
        },
        respond(index, payload = { id: 'version-one', status: 'Draft', version: '1.0', versionLabel: 'Original label' }, ok = true) {
            pending[index].resolve({ ok, json: async () => payload });
        },
        save: () => body.walk().find(node => node.tagName === 'BUTTON' && node.textContent === 'Save properties').fire('click'),
        label: () => body.walk().find(node => node.tagName === 'INPUT'),
        reloads: () => reloads,
        busy: () => busy,
        opener: () => opener
    };
}

async function opened() {
    const ui = page(), opening = ui.open(); ui.respond(0); await opening;
    return ui;
}

test('a completed close lifecycle invalidates a pending read before its late response', async () => {
    const ui = page(), opening = ui.open();
    ui.drawer.dispatchEvent({ type: 'zoorce:dialog:close' }); ui.respond(0); await opening;
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.body.childElementCount, 0);
    assert.equal(ui.busy(), 0);
});

test('another open preserves the active editor and unsaved fields', async () => {
    const ui = await opened(); ui.label().value = 'Unsaved edits';
    await ui.open('version-two');
    assert.equal(ui.pending.length, 1);
    assert.equal(ui.label().value, 'Unsaved edits');
    assert.equal(ui.body.childElementCount, 1);
});

test('the actual save keeps the drawer visible while its write is pending', async () => {
    const ui = await opened(), saving = ui.save();
    ui.close.fire('click');
    assert.equal(ui.drawer.hidden, false);
    assert.equal(ui.body.childElementCount, 1);
    ui.respond(1, { success: true, versionId: 'version-one' }); await saving;
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.reloads(), 1);
});

test('newer in-flight edits survive a confirmed save without page reload', async () => {
    const ui = await opened(), saving = ui.save();
    ui.label().value = 'Newer unsaved edit';
    ui.respond(1, { success: true, versionId: 'version-one' }); await saving;
    assert.equal(ui.drawer.hidden, false);
    assert.equal(ui.label().value, 'Newer unsaved edit');
    assert.equal(ui.reloads(), 0);
    assert.ok(ui.body.walk().some(node => node.textContent === 'Submitted values were saved. Newer edits are still unsaved.'));
});

test('a false save acknowledgement leaves the editor and entered values intact', async () => {
    const ui = await opened(); ui.label().value = 'Keep this edit';
    const saving = ui.save(); ui.respond(1, { success: false, versionId: 'version-one' }); await saving;
    assert.equal(ui.drawer.hidden, false);
    assert.equal(ui.label().value, 'Keep this edit');
    assert.equal(ui.reloads(), 0);
    await ui.save();
    assert.equal(ui.pending.length, 2);
});

test('a mismatched read never renders an editor for another version', async () => {
    const ui = page(), opening = ui.open();
    ui.respond(0, { id: 'version-two', status: 'Draft', version: 'wrong' }); await opening;
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.body.childElementCount, 0);
    assert.equal(ui.notifications.length, 1);
    assert.match(ui.notifications[0].message, /expected version/);
});

for (const route of ['programmatic', 'button', 'cancel', 'backdrop', 'escape']) {
    for (const accepted of [false, true]) {
        test(`${route} dismissal ${accepted ? 'discards only after confirmation' : 'retains unsaved version fields'}`, async () => {
            const ui = await opened(); ui.label().value = 'Unsaved draft'; ui.label().focus();
            const editingFocus = ui.document.activeElement;
            if (route === 'button') ui.close.fire('click');
            if (route === 'cancel') ui.body.walk().find(node => node.tagName === 'BUTTON' && node.textContent === 'Cancel').fire('click');
            if (route === 'backdrop') ui.backdrop.fire('click');
            if (route === 'escape') {
                let prevented = false, stopped = false;
                ui.drawer.fire('keydown', { key: 'Escape', preventDefault() { prevented = true; }, stopPropagation() { stopped = true; } });
                assert.equal(prevented, true); assert.equal(stopped, true);
            }
            const closing = ui.drawer.close();
            await Promise.resolve();
            assert.equal(ui.confirmations.length, 1);
            assert.equal(ui.pending.length, 1);
            ui.confirmations[0].resolve(accepted);
            assert.equal(await closing, accepted);
            assert.equal(ui.drawer.hidden, accepted);
            if (!accepted) assert.equal(ui.label().value, 'Unsaved draft');
            else assert.equal(ui.body.childElementCount, 0);
            assert.equal(ui.document.activeElement, accepted ? ui.opener() : editingFocus);
        });
    }
}

test('a later edit invalidates an outstanding discard acceptance', async () => {
    const ui = await opened(); ui.label().value = 'First edit';
    const closing = ui.drawer.close(); await Promise.resolve();
    ui.label().value = 'Newer edit'; ui.confirmations[0].resolve(true);
    assert.equal(await closing, false);
    assert.equal(ui.label().value, 'Newer edit');
    assert.equal(ui.drawer.hidden, false);
});

test('a write started during discard confirmation cannot be hidden by the old acceptance', async () => {
    const ui = await opened(); ui.label().value = 'Submitted edit';
    const closing = ui.drawer.close(); await Promise.resolve();
    const saving = ui.save();
    ui.confirmations[0].resolve(true);
    assert.equal(await closing, false);
    assert.equal(ui.drawer.hidden, false);
    assert.equal(ui.body.childElementCount, 1);
    ui.respond(1, { success: true, versionId: 'version-one' }); await saving;
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.reloads(), 1);
});

test('confirmed unchanged persistence closes without a second discard prompt', async () => {
    const ui = await opened(); ui.label().value = 'Persist this';
    const saving = ui.save(); ui.respond(1, { success: true, versionId: 'version-one' }); await saving;
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.confirmations.length, 0);
    assert.equal(ui.reloads(), 1);
    assert.equal(ui.document.activeElement, ui.opener());
});

test('uncertain writes retain fields through cancelled discard and reload authoritative state after accepted close', async () => {
    const ui = await opened(); ui.label().value = 'Unconfirmed edit';
    const saving = ui.save(); ui.respond(1, { success: false, versionId: 'version-one' }); await saving;
    let closing = ui.drawer.close(); await Promise.resolve(); ui.confirmations[0].resolve(false);
    assert.equal(await closing, false); await ui.save(); assert.equal(ui.pending.length, 2);
    closing = ui.drawer.close(); await Promise.resolve(); ui.confirmations[1].resolve(true);
    assert.equal(await closing, true);
    const reopening = ui.open(); ui.respond(2, { id: 'version-one', status: 'Draft', versionLabel: 'Authoritative saved label' }); await reopening;
    assert.equal(ui.label().value, 'Authoritative saved label');
    assert.equal(ui.reloads(), 0);
});

test('Foundation tab navigation wraps within the actual version editor controls', async () => {
    const ui = await opened();
    const last = ui.body.walk().find(node => node.textContent === 'Save properties');
    last.focus(); ui.drawer.fire('keydown', { key: 'Tab' });
    assert.equal(ui.document.activeElement, ui.close);
    ui.drawer.fire('keydown', { key: 'Tab', shiftKey: true });
    assert.equal(ui.document.activeElement, last);
});

test('an unmatched Foundation source refuses to open or load an unguarded editor', async () => {
    const ui = page({ guardAvailable: false }); await ui.open();
    assert.equal(ui.pending.length, 0);
    assert.equal(ui.drawer.hidden, true);
    assert.equal(ui.notifications.length, 1);
    assert.match(ui.notifications[0].message, /matched Foundation/);
});
