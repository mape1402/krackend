const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../../../..');
const base = 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDesign/Pages/OrchestrationStages/';
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor({ canEdit = true, support = true, serverPayload = null } = {}) {
    const nodes = new Map(), requests = [], messages = [], prompts = [], timers = [];
    const document = { activeElement: null, getElementById: id => nodes.get(id) || null,
        querySelectorAll: selector => selector === '[data-z-component-dialog]' ? [dialog]
            : selector === '.js-open-task-modal' ? buttons : [], addEventListener() {} };
    class ElementPort {
        constructor(id) { this.id = id; this.value = ''; this.type = 'text'; this.hidden = false;
            this.isConnected = true; this.dataset = {}; this.attributes = new Map(); this.listeners = new Map();
            this.classList = { toggle() {} }; this.textContent = ''; }
        addEventListener(type, callback) { if (!this.listeners.has(type)) this.listeners.set(type, []); this.listeners.get(type).push(callback); }
        dispatchEvent(event) { event.target = this; for (const callback of this.listeners.get(event.type) || []) callback(event); return !event.defaultPrevented; }
        async click() { for (const callback of this.listeners.get('click') || []) await callback({ target: this }); }
        focus() { document.activeElement = this; }
        contains(node) { for (; node; node = node.parentElement) if (node === this) return true; return false; }
        querySelectorAll() { return []; }
        getAttribute(name) { return this.attributes.get(name) ?? null; }
        hasAttribute(name) { return this.attributes.has(name); }
        setAttribute(name, value) { this.attributes.set(name, value); }
        toggleAttribute(name, value) { if (value) this.attributes.set(name, ''); else this.attributes.delete(name); }
    }
    class EventPort {
        constructor(type, options = {}) { this.type = type; this.cancelable = true; this.defaultPrevented = false; Object.assign(this, options); }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
    }
    const add = id => { const node = new ElementPort(id); nodes.set(id, node); return node; };
    const dialog = add('newTaskModal'), panel = add('panel'), form = add('taskForm'), fields = [];
    dialog.hidden = true; panel.parentElement = dialog; form.parentElement = panel;
    form.action = 'https://test.invalid/stage?handler=CreateTask'; form.method = 'post';
    const partial = fs.readFileSync(path.join(root, base + '_TaskForm.cshtml'), 'utf8');
    for (const match of partial.matchAll(/<(input|textarea|select)\b([^>]*)>/g)) {
        const property = /asp-for="([^"]+)"/.exec(match[2])?.[1];
        const name = /\bname="([^"]+)"/.exec(match[2])?.[1] || property;
        if (!name) continue;
        const id = /\bid="([^"]+)"/.exec(match[2])?.[1] || name.replaceAll('.', '_');
        const field = add(id); field.name = name; field.parentElement = form;
        field.type = /\btype="([^"]+)"/.exec(match[2])?.[1] || 'text';
        if (match[2].includes('data-z-form-state-track-hidden')) field.setAttribute('data-z-form-state-track-hidden', '');
        fields.push(field);
    }
    for (const [name, value] of [['orchestrationId', 'orchestration-A'], ['versionId', 'version-A'], ['NewTask.StageId', 'stage-A']]) fields.find(field => field.name === name).value = value;
    form.querySelector = selector => fields.find(field => selector === `[name="${field.name}"]`) || null;
    dialog.querySelector = selector => selector === 'form' ? form : panel;
    dialog.querySelectorAll = selector => selector === '[data-z-dialog-close]' ? [] : fields;
    add('newTaskModal-title'); add('taskModalSubmitButton'); add('task-general-tab'); const dial = add('task-actions-dial');
    const buttons = ['task-A', 'task-B'].map(id => { const button = new ElementPort(id);
        button.setAttribute('data-task-mode', 'edit'); button.setAttribute('data-task-id', id); return button; });
    const window = { location: { pathname: '/stage' }, setTimeout: callback => timers.push(callback), __odServerEditTaskPayload: serverPayload,
        OrchestratorMessages: { confirm: options => new Promise(resolve => prompts.push({ options, resolve })), notify: options => messages.push(options) } };
    const context = vm.createContext({ window, document, URL, location: { href: 'https://test.invalid/stage' },
        HTMLElement: ElementPort, CustomEvent: EventPort, Event: EventPort,
        getComputedStyle: () => ({ visibility: 'visible' }), orchestrationStageCanEdit: canEdit,
        fetch: url => new Promise((resolve, reject) => requests.push({ url, resolve, reject })) });
    const fixture = path.join(root, 'tests/fixtures/foundation-native-forms');
    const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
    for (const [file, hash] of Object.entries(manifest.files)) {
        const source = fs.readFileSync(path.join(fixture, file), 'utf8').replace(/\r\n/g, '\n');
        assert.equal(crypto.createHash('sha256').update(source).digest('hex'), hash); vm.runInContext(source, context);
    }
    if (!support) dialog.dialogCapabilities = { ...dialog.dialogCapabilities, trackedHiddenFields: false };
    vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-native-form-dialog.js'), 'utf8'), context);
    const page = fs.readFileSync(path.join(root, base + 'Details.cshtml'), 'utf8');
    const readonly = page.slice(page.indexOf('function setStageModalReadOnly('), page.indexOf('(() => {', page.indexOf('function setStageModalReadOnly(')));
    const start = page.lastIndexOf('(() => {', page.indexOf("const modalTitle = document.getElementById('newTaskModal-title')"));
    const end = page.indexOf('\n})();', start) + '\n})();'.length;
    vm.runInContext(readonly + page.slice(start, end), context);
    const payload = id => ({ TaskId: id, StageId: 'stage-A', Name: `Name ${id}` });
    return { dialog, form, fields, nodes, buttons, requests, prompts, messages,
        create() { dial.dispatchEvent(new EventPort('zoorce:speed-dial:select', { detail: { value: 'add-task' } })); },
        edit(index = 0) { return buttons[index].click(); }, payload,
        respond(index = 0, body = payload('task-A'), ok = true) { requests[index].resolve({ ok, json: async () => body }); },
        post() { const event = new EventPort('submit'); form.dispatchEvent(event); return event; },
        finalize() { for (const callback of timers.splice(0)) callback(); } };
}

test('another task action cannot overwrite a visible native draft', async () => {
    const ui = editor(); const first = ui.edit(); ui.respond(); await first;
    ui.nodes.get('NewTask_Name').value = 'Unsaved draft';
    const second = ui.edit(1); if (ui.requests.length > 1) ui.respond(1, ui.payload('task-B')); await second;
    assert.equal(ui.nodes.get('NewTask_Name').value, 'Unsaved draft');
    assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, 'task-A');
});

test('a task response from a different stage cannot initialize the native editor', async () => {
    const ui = editor(); const opening = ui.edit(); ui.respond(0, { ...ui.payload('task-A'), StageId: 'other-stage' }); await opening;
    assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, '');
});

test('create cannot reset the existing task draft', async () => {
    const ui = editor(); const opening = ui.edit(); ui.respond(); await opening;
    ui.nodes.get('NewTask_Name').value = 'Unsaved'; ui.create();
    assert.equal(ui.nodes.get('NewTask_Name').value, 'Unsaved'); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, 'task-A');
});

test('discard cancellation retains the native task and its hidden configuration', async () => {
    const ui = editor(); ui.create(); ui.nodes.get('retryErrorCodesHidden').value = 'NEW_CODE';
    assert.equal(ui.dialog.hasUnsavedChanges(), true);
    const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(false);
    assert.equal(await closing, false); assert.equal(ui.nodes.get('retryErrorCodesHidden').value, 'NEW_CODE');
});

test('a newer hidden task policy cannot reuse an older discard approval', async () => {
    const ui = editor(); ui.create(); ui.nodes.get('retryErrorCodesHidden').value = 'FIRST';
    const closing = ui.dialog.close(); await settle(); ui.nodes.get('retryErrorCodesHidden').value = 'SECOND'; ui.prompts[0].resolve(true);
    assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false);
});

test('an accepted task discard permits a fresh later context', async () => {
    const ui = editor(); ui.create(); ui.nodes.get('NewTask_Name').value = 'Unsaved';
    const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(true); assert.equal(await closing, true);
    const opening = ui.edit(1); ui.respond(0, ui.payload('task-B')); await opening;
    assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, 'task-B'); assert.equal(ui.dialog.hasUnsavedChanges(), false);
});

test('one read reserves the editor through payload application and rejects overlapping intents', async () => {
    const ui = editor(); const first = ui.edit(); await ui.edit(1); ui.create();
    assert.equal(ui.requests.length, 1); assert.equal(ui.dialog.hidden, true);
    ui.respond(); await first; assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, 'task-A');
});

for (const mutation of ['button-id', 'button-mode', 'removed-button', 'stage', 'version', 'orchestration', 'destination']) {
    test(`changed ${mutation} rejects the pending task read before initialization`, async () => {
        const ui = editor(); const opening = ui.edit();
        if (mutation === 'button-id') ui.buttons[0].setAttribute('data-task-id', 'task-B');
        else if (mutation === 'button-mode') ui.buttons[0].setAttribute('data-task-mode', 'create');
        else if (mutation === 'removed-button') ui.buttons[0].isConnected = false;
        else if (mutation === 'destination') ui.form.action = 'https://other.invalid/?handler=CreateTask';
        else ui.form.querySelector(`[name="${({ stage: 'NewTask.StageId', version: 'versionId', orchestration: 'orchestrationId' })[mutation]}"]`).value = 'changed';
        ui.respond(); await opening; assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, '');
    });
}

test('a different returned task cannot initialize the captured request', async () => {
    const ui = editor(); const opening = ui.edit(); ui.respond(0, ui.payload('task-B')); await opening;
    assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, '');
});

test('a failed read releases only the read reservation and uses static feedback', async () => {
    const ui = editor(); const opening = ui.edit(); ui.requests[0].reject(new Error('private transport body')); await opening;
    assert.equal(ui.dialog.hidden, true); assert.equal(JSON.stringify(ui.messages).includes('private transport body'), false);
    ui.create(); assert.equal(ui.dialog.hidden, false);
});

test('an unsuccessful task read cannot initialize or acknowledge the form', async () => {
    const ui = editor(); const opening = ui.edit(); ui.respond(0, ui.payload('task-A'), false); await opening;
    assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, '');
    ui.create(); assert.equal(ui.dialog.hidden, false);
});

test('a visible editor opened elsewhere while the read waits is never overwritten', async () => {
    const ui = editor(); const opening = ui.edit(); ui.dialog.open(); ui.nodes.get('NewTask_Name').value = 'Newer visible edit';
    ui.respond(); await opening;
    assert.equal(ui.nodes.get('NewTask_Name').value, 'Newer visible edit'); assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, '');
});

test('a native submit cannot run while asynchronous task initialization is reserved', async () => {
    const ui = editor(); const opening = ui.edit(); assert.equal(ui.post().defaultPrevented, true);
    ui.respond(); await opening; assert.equal(ui.post().defaultPrevented, false);
});

test('a scope change during payload events is rechecked before opening', async () => {
    const ui = editor(); ui.nodes.get('NewTask_Name').addEventListener('change', () => ui.buttons[0].setAttribute('data-task-id', 'task-B'));
    const opening = ui.edit(); ui.respond(); await opening; assert.equal(ui.dialog.hidden, true);
});

test('missing matched capabilities deny editable reads and initialization', async () => {
    const ui = editor({ support: false }); await ui.edit(); ui.create();
    assert.equal(ui.requests.length, 0); assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get('NewTask_Name').value, '');
});

test('an allowed native task submit blocks close, another submit and another task read', async () => {
    const ui = editor(); ui.create(); assert.equal(ui.post().defaultPrevented, false); ui.finalize();
    assert.equal(await ui.dialog.close(), false); assert.equal(ui.post().defaultPrevented, true); await ui.edit();
    assert.equal(ui.requests.length, 0); assert.equal(ui.dialog.canClose(), false);
});

test('delegated native cancellation releases the pending gate without acknowledging the task draft', async () => {
    const ui = editor(); ui.create(); ui.nodes.get('NewTask_Name').value = 'Unsaved'; const event = ui.post(); event.preventDefault(); ui.finalize();
    assert.equal(ui.dialog.canClose(), true); assert.equal(ui.dialog.hasUnsavedChanges(), true);
});

test('a task submit starting during discard vetoes its final close', async () => {
    const ui = editor(); ui.create(); ui.nodes.get('NewTask_Name').value = 'Unsaved';
    const closing = ui.dialog.close(); await settle(); assert.equal(ui.post().defaultPrevented, false); ui.prompts[0].resolve(true);
    assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false);
});

test('payload change events cannot reenter task initialization before opening completes', async () => {
    const ui = editor(); ui.nodes.get('NewTask_Name').addEventListener('change', () => ui.create());
    const opening = ui.edit(); ui.respond(); await opening;
    assert.equal(ui.nodes.get('taskModalTaskIdRaw').value, 'task-A'); assert.equal(ui.nodes.get('NewTask_Name').value, 'Name task-A');
});

test('server validation reopen uses the guard and retains the rendered task payload as opening baseline', () => {
    const ui = editor({ serverPayload: { TaskId: 'task-A', StageId: 'stage-A', Name: 'Retained server draft' } });
    assert.equal(ui.dialog.hidden, false); assert.equal(ui.nodes.get('NewTask_Name').value, 'Retained server draft');
    assert.equal(ui.dialog.hasUnsavedChanges(), false);
});

test('read-only task inspection keeps its existing component support and cannot submit', async () => {
    const ui = editor({ canEdit: false, support: false }); const opening = ui.edit(); ui.respond(); await opening;
    assert.equal(ui.dialog.hidden, false); assert.equal(ui.nodes.get('newTaskModal-title').textContent, 'Task configuration');
    assert.equal(ui.post().defaultPrevented, true); assert.equal(ui.nodes.get('taskModalSubmitButton').disabled, true);
});
