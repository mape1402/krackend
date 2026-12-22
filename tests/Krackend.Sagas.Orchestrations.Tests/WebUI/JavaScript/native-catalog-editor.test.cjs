const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../../../..');
const base = 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/';
const cases = [
    { name: 'Domain', page: 'OrchestratorDesign/Pages/Domains/Index.cshtml', partial: 'OrchestratorDesign/Pages/Domains/_DomainForm.cshtml', modal: 'domainModal', form: 'domainForm', field: 'domainDisplayNameInput', id: 'domainIdInput' },
    { name: 'Team', page: 'OrchestratorSecurity/Pages/Teams/Index.cshtml', partial: 'OrchestratorSecurity/Pages/Teams/_TeamForm.cshtml', modal: 'teamModal', form: 'teamForm', field: 'teamDisplayNameInput', id: 'teamIdInput' },
    { name: 'Orchestration', page: 'OrchestratorDesign/Pages/Orchestrations/Index.cshtml', partial: 'OrchestratorDesign/Pages/Orchestrations/_OrchestrationForm.cshtml', modal: 'createOrchestrationModal', form: 'orchestrationForm', field: 'orchestrationModalName', id: 'orchestrationModalOrchestrationId' }
];
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor(spec, { helperAvailable = true, hiddenSupport = true } = {}) {
    const nodes = new Map(), documentHandlers = new Map(), prompts = [], messages = [], timers = [];
    const document = { activeElement: null, getElementById: id => nodes.get(id) || null,
        querySelectorAll: selector => selector === '[data-z-component-dialog]' ? [dialog]
            : selector === '.od-chip-editor[data-chip-editor-for]' && chipEditor ? [chipEditor] : [],
        createElement: () => new ElementPort('created'),
        addEventListener(type, handler) { if (!documentHandlers.has(type)) documentHandlers.set(type, []); documentHandlers.get(type).push(handler); } };
    class ElementPort {
        constructor(id) { this.id = id; this.value = ''; this.type = 'text'; this.hidden = false; this.dataset = {}; this.listeners = new Map(); this.attributes = new Map(); this.textContent = ''; this.children = []; }
        addEventListener(type, handler) { if (!this.listeners.has(type)) this.listeners.set(type, []); this.listeners.get(type).push(handler); }
        dispatchEvent(event) { event.target = this; for (const handler of this.listeners.get(event.type) || []) handler(event); return !event.defaultPrevented; }
        focus() { document.activeElement = this; }
        contains(field) { for (let value = field; value; value = value.parentElement) if (value === this) return true; return false; }
        querySelectorAll() { return []; }
        getAttribute(name) { return this.attributes.get(name) ?? null; }
        hasAttribute(name) { return this.attributes.has(name); }
        setAttribute(name, value) { this.attributes.set(name, value); }
        appendChild(child) { this.children.push(child); return child; }
        set innerHTML(value) { this.children = []; }
    }
    class EventPort {
        constructor(type, options = {}) { this.type = type; this.cancelable = true; this.defaultPrevented = false; Object.assign(this, options); }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
    }
    const add = id => { const node = new ElementPort(id); nodes.set(id, node); return node; };
    const dialog = add(spec.modal), panel = add('panel'), form = add(spec.form), fields = [];
    dialog.hidden = true; dialog.dataset.zDialogGuardUnsaved = 'false'; panel.parentElement = dialog; form.parentElement = panel;
    form.action = 'https://test.invalid/catalog?handler=Upsert'; form.method = 'post';
    const partial = fs.readFileSync(path.join(root, base + spec.partial), 'utf8');
    for (const match of partial.matchAll(/<(input|textarea|select)\b([^>]*)>/g)) {
        const id = /\bid="([^"]+)"/.exec(match[2])?.[1]; if (!id) continue;
        const field = add(id); field.name = /asp-for="([^"]+)"/.exec(match[2])?.[1] || id;
        field.type = /\btype="([^"]+)"/.exec(match[2])?.[1] || 'text'; field.parentElement = form;
        if (match[2].includes('data-z-form-state-track-hidden')) field.attributes.set('data-z-form-state-track-hidden', '');
        fields.push(field);
    }
    dialog.querySelector = () => panel;
    dialog.querySelectorAll = selector => selector === '[data-z-dialog-close]' ? [] : fields;
    let chipEditor = null;
    if (spec.name === 'Orchestration') {
        chipEditor = new ElementPort('chips'); const list = new ElementPort('chip-list');
        chipEditor.attributes.set('data-chip-editor-for', 'orchestrationModalTagsHidden');
        chipEditor.querySelector = selector => selector === '.od-chip-list' ? list : nodes.get('orchestrationTagsInput');
    }
    add(spec.modal + '-title'); add(spec.name === 'Orchestration' ? 'orchestrationModalSubmitButton' : spec.name.toLowerCase() + 'ModalSubmitButton');
    if (spec.name === 'Orchestration') add('createOrchestrationButton');
    const window = { setTimeout: callback => timers.push(callback), OrchestratorMessages: {
        confirm: options => new Promise(resolve => prompts.push({ options, resolve })), notify: options => messages.push(options) } };
    const context = vm.createContext({ window, document, URL, location: { href: 'https://test.invalid/catalog' },
        HTMLElement: ElementPort, CustomEvent: EventPort, Event: EventPort, getComputedStyle: () => ({ visibility: 'visible' }) });
    const fixture = path.join(root, 'tests/fixtures/foundation-native-forms');
    const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
    for (const [name, hash] of Object.entries(manifest.files)) {
        const source = fs.readFileSync(path.join(fixture, name), 'utf8').replace(/\r\n/g, '\n');
        assert.equal(crypto.createHash('sha256').update(source).digest('hex'), hash); vm.runInContext(source, context);
    }
    if (!hiddenSupport) dialog.dialogCapabilities = { ...dialog.dialogCapabilities, trackedHiddenFields: false };
    const helper = path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-native-form-dialog.js');
    if (helperAvailable && fs.existsSync(helper)) vm.runInContext(fs.readFileSync(helper, 'utf8'), context);
    const page = fs.readFileSync(path.join(root, base + spec.page), 'utf8');
    let script = [...page.matchAll(/<script>([\s\S]*?)<\/script>/g)][0][1];
    if (spec.name === 'Team') script = script.slice(0, script.indexOf('const loadMembers =')) + '})();';
    if (spec.name === 'Orchestration') {
        const prefix = script.slice(script.indexOf('const modalElement ='), script.indexOf('function normalize('));
        const initialize = script.slice(script.indexOf('function openCreateMode('), script.indexOf('if (createButton)'));
        const chips = script.slice(script.indexOf('function initializeChipEditors('), script.indexOf('function openCreateMode('));
        script = '(() => {\n' + prefix + "function normalize(value) { return (value || '').trim(); }\n" + initialize
            + chips + '\ninitializeChipEditors(); this.openCreate = openCreateMode; this.openEdit = openEditMode;\n})();';
    }
    vm.runInContext(script, context);
    const opener = new ElementPort('opener');
    const card = id => ({ getAttribute(name) { return ({ 'data-mode': 'edit', 'data-id': id, 'data-key': 'key-' + id,
        'data-display-name': 'Name ' + id, 'data-description': 'Description ' + id, 'data-orchestration-id': id,
        'data-orchestration-key': 'key-' + id, 'data-orchestration-name': 'Name ' + id })[name] || ''; }, closest() { return this; } });
    return { dialog, form, nodes, fields, prompts, messages, timers,
        open(id = 'A') { if (spec.name === 'Orchestration') context.openEdit(card(id), opener);
            else for (const handler of documentHandlers.get('click') || []) handler({ target: card(id), preventDefault() {} }); },
        create() { if (spec.name === 'Orchestration') context.openCreate(opener);
            else for (const handler of documentHandlers.get('click') || []) handler({ target: { getAttribute: () => 'create', closest() { return this; } }, preventDefault() {} }); },
        post(cancelled = false) { const event = new EventPort('submit'); if (cancelled) event.preventDefault(); form.dispatchEvent(event); return event; },
        addTag(value) { const input = nodes.get('orchestrationTagsInput'); input.value = value; input.dispatchEvent(new EventPort('keydown', { key: 'Enter' })); },
        finalize() { for (const callback of timers.splice(0)) callback(); } };
}

for (const spec of cases) {
    test(`${spec.name} another edit action cannot overwrite a visible unsaved draft`, () => {
        const ui = editor(spec); ui.open('A'); ui.nodes.get(spec.field).value = 'Unsaved draft'; ui.open('B');
        assert.equal(ui.nodes.get(spec.field).value, 'Unsaved draft'); assert.equal(ui.nodes.get(spec.id).value, 'A');
    });

    test(`${spec.name} create cannot reset a visible edited record`, () => {
        const ui = editor(spec); ui.open('A'); ui.nodes.get(spec.field).value = 'Unsaved draft'; ui.create();
        assert.equal(ui.nodes.get(spec.field).value, 'Unsaved draft'); assert.equal(ui.nodes.get(spec.id).value, 'A');
    });

    test(`${spec.name} cancelled shared discard preserves the current draft`, async () => {
        const ui = editor(spec); ui.open(); ui.nodes.get(spec.field).value = 'Unsaved draft';
        const closing = ui.dialog.close(); await settle(); assert.equal(ui.prompts.length, 1); ui.prompts[0].resolve(false);
        assert.equal(await closing, false); assert.equal(ui.nodes.get(spec.field).value, 'Unsaved draft');
    });

    test(`${spec.name} a new target initializes only after accepted actual dismissal`, async () => {
        const ui = editor(spec); ui.open('A'); ui.nodes.get(spec.field).value = 'Unsaved draft';
        const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(true); assert.equal(await closing, true);
        ui.open('B'); assert.equal(ui.nodes.get(spec.id).value, 'B'); assert.equal(ui.nodes.get(spec.field).value, 'Name B');
    });

    test(`${spec.name} persisted hidden identity changes participate in dirty state`, async () => {
        const ui = editor(spec); ui.open('A'); ui.nodes.get(spec.id).value = 'changed';
        assert.equal(ui.dialog.hasUnsavedChanges(), true);
        const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(false); assert.equal(await closing, false);
    });

    test(`${spec.name} a newer hidden selection invalidates the old discard decision`, async () => {
        const ui = editor(spec); ui.open(); ui.nodes.get(spec.field).value = 'Unsaved draft';
        const closing = ui.dialog.close(); await settle(); ui.nodes.get(spec.id).value = 'newer'; ui.prompts[0].resolve(true);
        assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false);
    });

    test(`${spec.name} an allowed native submit blocks close, duplicate submit and reinitialization`, async () => {
        const ui = editor(spec); ui.open('A'); assert.equal(ui.post().defaultPrevented, false); ui.finalize();
        assert.equal(await ui.dialog.close(), false); assert.equal(ui.post().defaultPrevented, true);
        ui.open('B'); assert.equal(ui.nodes.get(spec.id).value, 'A'); assert.equal(ui.dialog.canClose(), false);
    });

    test(`${spec.name} delegated cancellation releases only the temporary native gate`, async () => {
        const ui = editor(spec); ui.open(); ui.nodes.get(spec.field).value = 'Unsaved draft';
        const event = ui.post(); event.preventDefault(); ui.finalize();
        assert.equal(ui.dialog.canClose(), true); assert.equal(ui.dialog.hasUnsavedChanges(), true);
        const closing = ui.dialog.close(); await settle(); ui.prompts[0].resolve(false); assert.equal(await closing, false);
    });

    test(`${spec.name} a submit starting during discard prevents the final close`, async () => {
        const ui = editor(spec); ui.open(); ui.nodes.get(spec.field).value = 'Unsaved draft';
        const closing = ui.dialog.close(); await settle(); assert.equal(ui.post().defaultPrevented, false);
        ui.prompts[0].resolve(true); assert.equal(await closing, false); assert.equal(ui.dialog.hidden, false);
    });

    for (const options of [{ helperAvailable: false }, { hiddenSupport: false }]) {
        test(`${spec.name} unmatched components reject opening before initialization: ${JSON.stringify(options)}`, () => {
            const ui = editor(spec, options); ui.open('A'); assert.equal(ui.dialog.hidden, true);
            assert.equal(ui.nodes.get(spec.id).value, ''); assert.equal(ui.messages.length, 1);
        });
    }

    test(`${spec.name} changing the native destination fails before initialization`, () => {
        const ui = editor(spec); ui.form.action = 'https://other.invalid/?handler=Upsert'; ui.open();
        assert.equal(ui.dialog.hidden, true); assert.equal(ui.nodes.get(spec.field).value, '');
        assert.equal(ui.messages[0].message.includes('other.invalid'), false);
    });

    test(`${spec.name} an already cancelled submit cannot reserve the native gate`, () => {
        const ui = editor(spec); ui.open(); ui.post(true); ui.finalize(); assert.equal(ui.dialog.canClose(), true);
    });
}

test('actual orchestration chip commit tracks its hidden value after the visible input clears', () => {
    const ui = editor(cases[2]); ui.open(); assert.equal(ui.dialog.hasUnsavedChanges(), false); ui.addTag('new-tag');
    assert.equal(ui.nodes.get('orchestrationTagsInput').value, '');
    assert.equal(ui.nodes.get('orchestrationModalTagsHidden').value, 'new-tag'); assert.equal(ui.dialog.hasUnsavedChanges(), true);
    assert.equal(ui.nodes.get('orchestrationModalUpdatedBy').hasAttribute('data-z-form-state-track-hidden'), false);
});

test('an orchestration hidden-field refresh cannot reenter initialization before opening finishes', () => {
    const ui = editor(cases[2]); const hidden = ui.nodes.get('orchestrationModalTagsHidden');
    hidden.addEventListener('change', () => ui.open('B')); ui.open('A');
    assert.equal(ui.nodes.get(cases[2].id).value, 'A'); assert.equal(ui.dialog.hidden, false);
});
