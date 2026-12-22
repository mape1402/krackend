const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));
const routes = [
    ['stage', 'openForwardStageEditor', ['stage-A']], ['trigger', 'openForwardTriggerEditor', ['trigger-A']],
    ['task', 'openTaskEditor', ['task-A', 'stage-A']], ['group', 'openParallelGroupEditor', ['forward', 'stage-A', 'group-A']],
    ['compensation group', 'openParallelGroupEditor', ['compensation', 'stage-A', 'group-A']],
    ['compensation stage', 'openCompensationElement', ['stage', 'stage-A']],
    ['compensation task', 'openCompensationElement', ['task', 'task-A', 'stage-A']],
    ['compensation task with server-resolved owner', 'openCompensationElement', ['task', 'task-A', '']]
];

function editor({ canEdit = true, helper = true } = {}) {
    class ElementPort {
        constructor(className = '', textContent = '') { this.className = className; this.textContent = textContent; this.children = []; this.listeners = {}; this.hidden = false; this.isConnected = true; }
        append(...nodes) { for (const node of nodes) node.parentElement = this; this.children.push(...nodes); }
        replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
        get firstElementChild() { return this.children[0] || null; }
        addEventListener(name, callback) { this.listeners[name] = callback; }
        focus() { this.focused = true; }
        querySelector() { return null; }
        querySelectorAll() { return this.children.flatMap(child => [child, ...child.querySelectorAll()]); }
    }
    const drawer = new ElementPort(), body = new ElementPort(), reports = [], requests = [], builds = [], keys = [];
    drawer.hidden = true;
    const workspace = { dataset: { orchestrationId: 'orch-A', versionId: 'version-A', stagePageTemplate: '/stage/__stageId__', compensationElementUrl: '/compensation' } };
    const window = { location: { origin: 'https://test.invalid', pathname: '/designer', href: 'https://test.invalid/designer' } };
    const document = { querySelectorAll: () => [], addEventListener: (name, callback) => { if (name === 'keydown') keys.push(callback); } };
    const build = (kind, payload) => { const form = new ElementPort('form'); form.payload = payload; form.append(new ElementPort('input')); builds.push({ kind, payload }); return form; };
    const context = vm.createContext({ window, document, URL, JSON, HTMLElement: ElementPort, canEdit, workspace,
        orchestrationId: 'orch-A', versionId: 'version-A', editorDrawer: drawer, editorBody: body,
        editorBackdrop: new ElementPort(), editorTitle: new ElementPort(), editorKind: new ElementPort(), editorActions: new ElementPort(), editorStatus: new ElementPort(),
        settingsDrawer: null, runHistory() {}, closeSettings() {}, MutationObserver: class { observe() {} },
        notify: (message, tone) => reports.push({ message, tone }), el: (_, className, text) => new ElementPort(className, text),
        value: (payload, key, fallback = '') => payload?.[key] ?? payload?.[key.charAt(0).toLowerCase() + key.slice(1)] ?? fallback,
        handlerUrl: (url, handler) => { const parsed = new URL(url, window.location.origin); parsed.searchParams.set('handler', handler); return parsed.href; },
        fetch: url => new Promise((resolve, reject) => requests.push({ url: new URL(url, window.location.origin), resolve, reject, done: false })),
        createForwardStageForm: payload => build('stage', payload), createTriggerForm: payload => build('trigger', payload),
        createTaskForm: payload => build('task', payload), createParallelGroupForm: payload => build('group', payload),
        createCompensationStageForm: payload => build('compensation stage', payload), createCompensationTaskForm: payload => build('compensation task', payload) });
    vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
    if (helper) vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-load.js'), 'utf8'), context);
    vm.runInContext(source.slice(source.indexOf('const editorOperation ='), source.indexOf('const el ='))
        + '\nthis.close = closeEditor; this.loadGate = editorLoad; this.operationGate = editorOperation;', context);
    for (const [name, end] of [['openTaskEditor', 'createForwardStageForm'], ['openForwardStageEditor', 'triggerDefaults'],
        ['openForwardTriggerEditor', 'clickLegacyEditor'], ['openParallelGroupEditor', 'progressiveGate'], ['openCompensationElement', 'openCompensationEditor']]) {
        vm.runInContext(source.slice(source.indexOf(`const ${name} =`), source.indexOf(`const ${end} =`)) + `\nthis.${name} = ${name};`, context);
    }
    const keyStart = source.lastIndexOf("document.addEventListener('keydown', event => {");
    vm.runInContext(source.slice(keyStart, source.lastIndexOf('\n})();')), context);
    function respond(index, override) {
        const request = requests[index], query = request.url.searchParams, handler = query.get('handler');
        const payload = handler === 'ParallelGroups' ? [] : handler === 'StageForEdit' ? { stageId: query.get('stageId'), name: 'Stage' }
            : handler === 'TriggerForEdit' ? { TriggerId: query.get('triggerId'), Key: 'Trigger' }
            : handler === 'TaskForEdit' ? { TaskId: query.get('taskId'), StageId: 'stage-A', Name: 'Task' }
            : { id: query.get('groupId') || query.get('elementId') || '', stageId: query.get('stageId') || 'stage-A', name: 'Fixture' };
        request.done = true; request.resolve({ ok: true, json: async () => override === undefined ? payload : override });
    }
    return { drawer, body, workspace, window, requests, reports, builds, gate: context.loadGate, operation: context.operationGate, close: context.close,
        open: (route, args = route[2]) => context[route[1]](...args), respond,
        async drain(transform) { for (let pass = 0; pass < 5; pass++) { for (let index = 0; index < requests.length; index++) if (!requests[index].done) respond(index, transform?.(requests[index])); await settle(); } },
        escape() { for (const callback of keys) callback({ key: 'Escape', target: {}, preventDefault() {} }); } };
}

for (const route of routes) {
    test(`${route[0]} current read builds its form once after loading`, async () => {
        const ui = editor(), opening = ui.open(route); await ui.drain(); assert.equal(await opening, true);
        assert.equal(ui.builds.length, 1); assert.equal(ui.drawer.hidden, false);
    });

    test(`${route[0]} a close invalidates the read before any form initialization`, async () => {
        const ui = editor(), opening = ui.open(route); ui.close(); await ui.drain(); await opening;
        assert.equal(ui.builds.length, 0); assert.equal(ui.drawer.hidden, true);
    });

    test(`${route[0]} Escape invalidates a read even before the drawer opens`, async () => {
        const ui = editor(), opening = ui.open(route); ui.escape(); await ui.drain(); await opening;
        assert.equal(ui.builds.length, 0); assert.equal(ui.drawer.hidden, true);
    });

    test(`${route[0]} an existing visible draft prevents another read or initializer`, async () => {
        const ui = editor(), opening = ui.open(route); await ui.drain(); await opening;
        const owner = ui.body.firstElementChild, count = ui.requests.length;
        assert.equal(await ui.open(route), false); assert.equal(ui.requests.length, count);
        assert.equal(ui.body.firstElementChild, owner); assert.equal(ui.builds.length, 1);
    });

    test(`${route[0]} changed context or endpoint cannot initialize its pending response`, async () => {
        const ui = editor(), opening = ui.open(route); ui.workspace.dataset.stagePageTemplate = '/other/__stageId__';
        await ui.drain(); await opening; assert.equal(ui.builds.length, 0); assert.equal(ui.drawer.hidden, true);
    });

    test(`${route[0]} read-only inspection retains disabled controls`, async () => {
        const ui = editor({ canEdit: false }), opening = ui.open(route); await ui.drain(); assert.equal(await opening, true);
        assert.equal(ui.body.firstElementChild.children[0].disabled, true);
    });

    test(`${route[0]} a different returned record never initializes editable fields`, async () => {
        const ui = editor(), opening = ui.open(route);
        await ui.drain(request => request.url.searchParams.get('handler') === 'ParallelGroups' ? undefined
            : { id: 'wrong', stageId: 'wrong', TaskId: 'wrong', StageId: 'wrong', TriggerId: 'wrong', name: 'Private response body' });
        await opening; assert.equal(ui.builds.length, 0);
        const text = node => [node.textContent || '', ...node.children.map(text)].join(' ');
        assert.equal(text(ui.body).includes('Private response body'), false);
    });
}

test('the latest hidden-drawer intent wins and an older response stays invalid after close', async () => {
    const ui = editor(), older = ui.open(routes[1]), newer = ui.open(routes[1], ['trigger-B']);
    ui.respond(1); await newer; assert.equal(ui.builds[0].payload.TriggerId, 'trigger-B'); ui.close();
    ui.respond(0); await older; assert.equal(ui.builds.length, 1); assert.equal(ui.drawer.hidden, true);
});

test('an obsolete read rejection is silent and does not replace the newer editor', async () => {
    const ui = editor(), older = ui.open(routes[1]), newer = ui.open(routes[1], ['trigger-B']);
    ui.respond(1); await newer; ui.requests[0].reject(new Error('private obsolete body')); await older;
    assert.equal(ui.reports.length, 0); assert.equal(ui.builds.length, 1);
});

test('an unmatched editable helper denies reads while a legacy read-only host remains inspectable', async () => {
    const editable = editor({ helper: false }); assert.equal(await editable.open(routes[1]), false); assert.equal(editable.requests.length, 0);
    const readonly = editor({ helper: false, canEdit: false }), opening = readonly.open(routes[1]); await readonly.drain();
    assert.equal(await opening, true); assert.equal(readonly.builds.length, 1);
});

for (const mutation of ['version', 'orchestration', 'location', 'detached']) {
    test(`changed ${mutation} rejects a pending read before creating form controls`, async () => {
        const ui = editor(), opening = ui.open(routes[1]);
        if (mutation === 'location') ui.window.location.pathname = '/other';
        else if (mutation === 'detached') ui.drawer.isConnected = false;
        else ui.workspace.dataset[mutation === 'version' ? 'versionId' : 'orchestrationId'] = 'changed';
        await ui.drain(); await opening; assert.equal(ui.builds.length, 0); assert.equal(ui.drawer.hidden, true);
    });
}

test('an older read completion cannot release the newer pending read', async () => {
    const ui = editor(), older = ui.open(routes[1]), newer = ui.open(routes[1], ['trigger-B']);
    ui.respond(0); await older; assert.equal(ui.gate.pending, true); assert.equal(ui.builds.length, 0);
    ui.respond(1); await newer; assert.equal(ui.gate.pending, false); assert.equal(ui.builds[0].payload.TriggerId, 'trigger-B');
});

test('a create intent supersedes a task read without issuing its obsolete second GET', async () => {
    const ui = editor(), older = ui.open(routes[2]);
    assert.equal(await ui.open(routes[0], ['']), true); assert.equal(ui.builds[0].kind, 'stage'); ui.close();
    ui.respond(0); await older; assert.equal(ui.requests.length, 1); assert.equal(ui.builds.length, 1); assert.equal(ui.drawer.hidden, true);
});

test('a failed current read uses static feedback and permits a later explicit read', async () => {
    const ui = editor(), opening = ui.open(routes[1]); ui.requests[0].reject(new Error('Private transport details')); await opening;
    assert.equal(ui.gate.pending, false); assert.equal(ui.reports.length, 1);
    assert.equal(JSON.stringify(ui.reports).includes('Private transport details'), false);
    assert.equal(await ui.open(routes[0], ['']), true);
});

test('a compensation task without an explicit parent still requires a nonblank returned owner', async () => {
    const ui = editor(), opening = ui.open(routes[7]); ui.respond(0, { id: 'task-A', stageId: '' }); await opening;
    assert.equal(ui.builds.length, 0);
});
