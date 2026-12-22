const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor({ canEdit = true, native = false, helper = true, preflight = { fail: false } } = {}) {
    class ElementPort {
        constructor(className = '', textContent = '') { this.className = className; this.textContent = textContent; this.children = []; this.listeners = {}; this.hidden = false; this.isConnected = true; this.disabled = false; }
        append(...nodes) { for (const node of nodes) node.parentElement = this; this.children.push(...nodes); }
        replaceChildren(...nodes) { for (const node of this.children) node.parentElement = null; this.children = []; this.append(...nodes); }
        get firstElementChild() { return this.children[0] || null; }
        addEventListener(name, callback) { this.listeners[name] = callback; }
        focus() { this.focused = true; }
        descendants() { return this.children.flatMap(child => [child, ...child.descendants()]); }
        querySelector(selector) { return this.descendants().find(child => selector.startsWith('.') && child.className.split(' ').includes(selector.slice(1))) || null; }
    }
    const drawer = new ElementPort(), body = new ElementPort(), backdrop = new ElementPort(), reports = [], requests = [], projections = [], remembered = [];
    drawer.hidden = true;
    const workspace = { dataset: { orchestrationId: 'orch-A', versionId: 'version-A' } };
    const window = { location: { origin: 'https://test.invalid', pathname: '/designer' } }, context = vm.createContext({ window, canEdit, workspace, orchestrationId: 'orch-A', versionId: 'version-A',
        editorDrawer: drawer, editorBody: body, editorBackdrop: backdrop, editorTitle: new ElementPort(), editorKind: new ElementPort(),
        editorStatus: new ElementPort(), editorActions: new ElementPort(), token: 'fixture-only', actionUrl: '/task',
        document: { querySelectorAll: () => [] }, MutationObserver: class { observe() {} },
        FormData: class { set() {} }, el: (_, className, text) => new ElementPort(className, text),
        notify: (message, tone) => reports.push({ message, tone }), remember: command => remembered.push(command),
        responseError: async () => 'private server details', syncSchemaBindings() {},
        fetch: (url, options) => new Promise((resolve, reject) => requests.push({ url, options, resolve, reject })),
        refreshRoadmap: () => new Promise((resolve, reject) => projections.push({ resolve, reject })) });
    if (helper) vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
    const drawerCode = source.slice(source.indexOf('const editorOperation ='), source.indexOf('const el ='));
    const footerCode = source.slice(source.indexOf('const editorFooter ='), source.indexOf('const createParallelGroupForm ='));
    const posts = source.slice(source.indexOf('const postJson ='), source.indexOf('const readClipboard ='));
    vm.runInContext(posts + drawerCode + footerCode + '\nthis.open = openEditor; this.close = closeEditor; this.footer = editorFooter; this.gate = editorOperation; this.json = postJson; this.post = postForm;', context);
    const form = new ElementPort('od-element-editor-form');
    if (native) {
        const footer = new ElementPort('od-element-editor-footer'), status = new ElementPort('od-item-meta'), save = new ElementPort('z-button-primary'); footer.append(status, save); form.append(footer);
        Object.assign(context, { form, status, save });
        const start = source.indexOf("form.addEventListener('submit', async event =>");
        const end = source.indexOf("window.setTimeout(() => window.OrchestratorSchemaContracts?.attachAll(form)", start);
        vm.runInContext(source.slice(start, end), context);
    } else {
        form.append(context.footer('Save', async permit => {
            if (preflight.fail) throw new Error('private validation body');
            await context.json('/save', { id: 'A' }, permit); return { label: 'edit' };
        }));
    }
    context.open('Task', 'A', form);
    return { context, form, drawer, body, workspace, requests, projections, reports, remembered, gate: context.gate,
        save: form.querySelector('.z-button-primary'), status: form.querySelector('.od-item-meta'), open: context.open, close: context.close,
        json: () => context.json('/competing', {}), post: () => context.post('/competing', {}),
        submit() { return native ? form.listeners.submit({ preventDefault() {} }) : form.querySelector('.z-button-primary').listeners.click(); },
        respond(ok = true) { requests.at(-1).resolve({ ok }); }, project() { projections.at(-1).resolve(); },
        other() { const other = new ElementPort('other'); context.open('Task', 'B', other); return other; } };
}

for (const native of [false, true]) {
    const label = native ? 'native task' : 'shared footer';
    test(`${label} pending save prevents close and replacement through projection`, async () => {
        const ui = editor({ native }); const saving = ui.submit();
        assert.equal(ui.requests.length, 1); assert.equal(ui.close(), false); ui.other(); assert.equal(ui.body.firstElementChild, ui.form);
        ui.respond(); await settle(); assert.equal(ui.projections.length, 1); assert.equal(ui.close(), false);
        ui.other(); assert.equal(ui.body.firstElementChild, ui.form); ui.project(); await saving;
        assert.equal(ui.drawer.hidden, true); assert.equal(ui.reports.filter(item => item.tone === 'success').length, 1);
    });

    test(`${label} duplicate saves cannot submit or enable a pending save button`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); await ui.submit();
        assert.equal(ui.requests.length, 1); assert.equal(ui.save.disabled, true);
        ui.respond(); await settle(); ui.project(); await saving;
    });

    for (const mutation of ['owner', 'version', 'orchestration', 'detached']) {
        test(`${label} changed ${mutation} rejects an old completion without closing another editor`, async () => {
            const ui = editor({ native }); const saving = ui.submit();
            if (mutation === 'owner') ui.body.replaceChildren({});
            else if (mutation === 'detached') ui.drawer.isConnected = false;
            else ui.workspace.dataset[mutation === 'version' ? 'versionId' : 'orchestrationId'] = 'changed';
            ui.respond(); await saving;
            assert.equal(ui.gate.requiresReload, true); assert.equal(ui.drawer.hidden, false); assert.equal(ui.projections.length, 0);
            assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
        });
    }

    test(`${label} uncertain transport blocks retry and other JSON/FormData writes`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); ui.requests[0].reject(new Error('private transport body')); await saving;
        assert.equal(ui.gate.requiresReload, true); assert.equal(ui.save.disabled, true); await ui.submit();
        await assert.rejects(ui.json()); await assert.rejects(ui.post()); assert.equal(ui.requests.length, 1);
        assert.equal(JSON.stringify(ui.reports).includes('private transport body'), false);
    });

    test(`${label} unsuccessful HTTP response retains the editor without success or retry`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); ui.respond(false); await saving;
        assert.equal(ui.gate.requiresReload, true); assert.equal(ui.drawer.hidden, false); assert.equal(ui.projections.length, 0);
        assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
        assert.equal(ui.status.textContent.includes('private'), false);
    });

    test(`${label} a failed projection retains uncertainty instead of reporting success`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); ui.respond(); await settle();
        ui.projections[0].reject(new Error('private projection body')); await saving;
        assert.equal(ui.gate.requiresReload, true); assert.equal(ui.drawer.hidden, false);
        assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
    });

    test(`${label} competing writes are rejected before transport`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); await assert.rejects(ui.json()); await assert.rejects(ui.post());
        assert.equal(ui.requests.length, 1); ui.respond(); await settle(); ui.project(); await saving;
    });

    test(`${label} read-only inspection does not submit or change its disabled save state`, async () => {
        const ui = editor({ native, canEdit: false }); ui.save.disabled = true; await ui.submit();
        assert.equal(ui.requests.length, 0); assert.equal(ui.save.disabled, true); assert.equal(ui.drawer.hidden, false);
    });

    test(`${label} missing shared helper denies save with local static feedback`, async () => {
        const ui = editor({ native, helper: false }); await ui.submit(); assert.equal(ui.requests.length, 0);
        assert.equal(ui.status.textContent, 'Reload with matched editor components before saving.');
    });
}

test('an already visible editor cannot be replaced while idle', () => {
    const ui = editor(); ui.other(); assert.equal(ui.body.firstElementChild, ui.form);
});

test('a preflight validation error permits a deliberate later save without marking a possible write', async () => {
    const preflight = { fail: true }, ui = editor({ preflight }); await ui.submit();
    assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false); assert.equal(ui.save.disabled, false);
    assert.equal(ui.status.textContent.includes('private'), false);
    preflight.fail = false; const saving = ui.submit(); ui.respond(); await settle(); ui.project(); await saving;
    assert.equal(ui.drawer.hidden, true);
});

test('actual undo guard retains its stack and performs no mutation while a drawer save owns the page', async () => {
    const ui = editor(); const saving = ui.submit(); let removed = 0;
    const undo = /undo: (async \(\) => \{ if \(!closeEditor\(\)\) return false; await remove\(\); await refreshRoadmap\(view\); \})/.exec(source)?.[1];
    assert.ok(undo);
    Object.assign(ui.context, { remove: async () => { removed++; }, view: 'forward', undoStack: [], redoStack: [],
        replayingHistory: false, syncHistoryButtons() {} });
    vm.runInContext('undoStack.push({ label: "created task", undo: ' + undo + ', redo: async () => {} });\n'
        + source.slice(source.indexOf('const runHistory ='), source.indexOf('const openSettings ='))
        + '\nthis.history = runHistory;', ui.context);
    await ui.context.history('undo');
    assert.equal(removed, 0); assert.equal(ui.context.undoStack.length, 1); assert.equal(ui.context.redoStack.length, 0);
    assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
    ui.respond(); await settle(); ui.project(); await saving;
});

for (const [factory, terminator, view] of [
    ['createForwardStageForm', '}));', 'forward'],
    ['createTriggerForm', '}));', 'forward'],
    ['createParallelGroupForm', '}, view));', 'forward'],
    ['createParallelGroupForm', '}, view));', 'compensation'],
    ['createCompensationStageForm', "}, 'compensation'));", 'compensation'],
    ['createCompensationTaskForm', "}, 'compensation'));", 'compensation']
]) {
    test(`actual ${factory}/${view} callback carries its owned write permit`, async () => {
        const start = source.indexOf('async permit =>', source.indexOf(`const ${factory} =`));
        const end = source.indexOf('\n        ' + terminator, start);
        assert.ok(start >= 0 && end > start);
        const callback = source.slice(start, end) + '\n}';
        const values = {};
        for (const match of callback.matchAll(/\b(\w+)\.(?:value|checked|state)\b/g)) values[match[1]] = { value: '1', checked: false, state: { value: false } };
        for (const match of callback.matchAll(/\b(\w+)\.value\(\)/g)) values[match[1]].value = () => 'CODE';
        let writes = 0, gate;
        const owner = {}, window = { location: { origin: 'https://test.invalid' } };
        const context = vm.createContext({ ...values, window, URL, Number, stageId: 'stage-A', taskId: 'task-A', groupId: 'group-A',
            orchestrationId: 'orch-A', versionId: 'version-A', parallelGroupId: '', view, payload: {},
            model: { TriggerId: 'trigger-A' }, originalModel: {}, selectedRelations: new Set(['stage-B']),
            value: (payload, key, fallback) => payload[key] ?? fallback,
            workspace: { dataset: { saveStageUrl: '/stage', saveTriggerUrl: '/trigger', saveCompensationStageUrl: '/compensation-stage',
                saveCompensationTaskUrl: '/compensation-task', saveCompensationGroupUrl: '/compensation-group', stagePageTemplate: '/stage/__stageId__' } },
            handlerUrl: (url, handler) => `${url}?handler=${handler}`, syncSchemaBindings() {}, refreshRoadmap: async () => {},
            postJson: async (_, __, permit) => { gate.beforeWrite(permit); writes++; } });
        vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
        gate = new window.OrchestratorEditorOperation({ canWrite: () => true, isCurrent: current => current === owner, report() {} });
        vm.runInContext('this.saveCallback = ' + callback + ';', context);
        const result = await gate.run({ owner, operation: context.saveCallback, project: async () => {} });
        assert.ok(result); assert.equal(writes, 1); assert.equal(gate.requiresReload, false);
    });
}
