const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const rootPath = path.resolve(__dirname, '../../../..');
const read = file => fs.readFileSync(path.join(rootPath, 'src', file), 'utf8');

function page() {
    const pending = [], notifications = [], nodes = new Map();
    let gridOptions, reloads = 0, busy = 0;
    class ElementPort {
        constructor(tag = 'div') { this.tagName = tag.toUpperCase(); this.children = []; this.dataset = {}; this.value = ''; this.hidden = false;
            this.disabled = false; this.textContent = ''; this.listeners = new Map(); this.classList = { add() {}, remove() {} }; }
        append(...children) { this.children.push(...children); }
        prepend(...children) { this.children.unshift(...children); }
        before() {}
        replaceChildren(...children) { this.children = children; }
        setAttribute() {}
        removeAttribute() {}
        querySelectorAll() { return []; }
        querySelector() { return this.walk().find(node => node.tagName === 'INPUT' && !node.disabled || node.tagName === 'BUTTON'); }
        walk() { return this.children.flatMap(child => [child, ...(child.walk?.() || [])]); }
        cloneNode() { return new ElementPort(this.tagName); }
        addEventListener(name, callback) { this.listeners.set(name, callback); }
        fire(name) { return this.listeners.get(name)?.({ preventDefault() {}, stopPropagation() {} }); }
        focus() {}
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
    const drawer = get('drawer'), body = get('body'), title = get('title'), backdrop = get('backdrop'), close = get('close');
    drawer.hidden = true; backdrop.hidden = true;
    drawer.querySelector = selector => selector === '[data-version-properties-body]' ? body
        : selector === '[data-version-properties-title]' ? title : body.querySelector(selector);
    const document = { readyState: 'loading', addEventListener() {},
        createElement: tag => new ElementPort(tag), createTextNode: text => ({ textContent: text }),
        querySelector: selector => ({ '[data-version-catalog]': root, '[data-version-catalog-properties]': drawer,
            '[data-version-catalog-properties-backdrop]': backdrop,
            '#version-catalog-token input[name="__RequestVerificationToken"]': { value: 'fixture-only' } })[selector] ?? null,
        querySelectorAll: selector => selector === '[data-close-version-catalog-properties]' ? [close] : [] };
    const window = { location: { origin: 'https://test.invalid', reload() { reloads++; } },
        OrchestratorMessages: { notify(value) { notifications.push(value); }, showBusy() { busy++; return () => { busy--; }; } },
        KrackendCatalogGrid: { mount(_, options) { gridOptions = options; return { api: { getColumnState: () => [] } }; } } };
    const context = vm.createContext({ document, window, URL, AbortController, location: { href: 'https://test.invalid/' },
        localStorage: { getItem: () => 'grid', setItem() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout, clearTimeout });
    vm.runInContext(read('Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js'), context);
    vm.runInContext(read('Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-version-properties-requests.js'), context);
    vm.runInContext(read('Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-versions.js'), context);
    return {
        pending, drawer, backdrop, body, title, close, notifications,
        open(id = 'version-one') {
            const actions = gridOptions.renderCell('actions', { id, version: '1.0', actions: [] });
            return actions.walk().find(node => node.tagName === 'BUTTON' && node.textContent === 'Properties & policies').fire('click');
        },
        respond(index, payload = { id: 'version-one', status: 'Draft', version: '1.0', versionLabel: 'Original label' }, ok = true) {
            pending[index].resolve({ ok, json: async () => payload });
        },
        save: () => body.walk().find(node => node.tagName === 'BUTTON' && node.textContent === 'Save properties').fire('click'),
        label: () => body.walk().find(node => node.tagName === 'INPUT'),
        reloads: () => reloads,
        busy: () => busy
    };
}

async function opened() {
    const ui = page(), opening = ui.open(); ui.respond(0); await opening;
    return ui;
}

test('closing during a read prevents the late response from reopening the actual editor', async () => {
    const ui = page(), opening = ui.open();
    ui.close.fire('click'); ui.respond(0); await opening;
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
