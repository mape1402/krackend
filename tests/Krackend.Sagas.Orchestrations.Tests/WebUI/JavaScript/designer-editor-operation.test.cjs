const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../../../..');
const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor({ canEdit = true, native = false, helper = true, stateAvailable = true, stateCapabilities = true, taskId = 'task-A', initialAvailability = 'true', preflight = { fail: false } } = {}) {
    class ElementPort {
        constructor(className = '', textContent = '') { this.className = className; this.textContent = textContent; this.children = []; this.listeners = {}; this.hidden = false; this.isConnected = true; this.disabled = false;
            this.tagName = 'DIV'; this.type = ''; this.value = ''; this.attributes = new Map(); }
        append(...nodes) { for (const node of nodes) node.parentElement = this; this.children.push(...nodes); }
        replaceChildren(...nodes) { for (const node of this.children) node.parentElement = null; this.children = []; this.append(...nodes); }
        get firstElementChild() { return this.children[0] || null; }
        get options() { return this.children.filter(child => child.tagName === 'OPTION'); }
        addEventListener(name, callback) { this.listeners[name] = callback; }
        focus() { this.focused = true; }
        descendants() { return this.children.flatMap(child => [child, ...child.descendants()]); }
        querySelector(selector) { return this.descendants().find(child => selector.startsWith('.') && child.className.split(' ').includes(selector.slice(1))) || null; }
        querySelectorAll() { return this.descendants().filter(child => ['INPUT', 'SELECT', 'TEXTAREA'].includes(child.tagName) || child.isContentEditable); }
        setAttribute(name, value) { this.attributes.set(name, value); }
        hasAttribute(name) { return this.attributes.has(name); }
    }
    const drawer = new ElementPort(), body = new ElementPort(), backdrop = new ElementPort(), reports = [], requests = [], projections = [], remembered = [], confirmations = [];
    drawer.hidden = true;
    const workspace = { dataset: { orchestrationId: 'orch-A', versionId: 'version-A', stagePageTemplate: '/stage/__stageId__' } };
    const capturedBodies = [];
    const window = { location: { origin: 'https://test.invalid', pathname: '/designer', href: 'https://test.invalid/designer' } }, context = vm.createContext({ window, URL, canEdit, workspace, orchestrationId: 'orch-A', versionId: 'version-A',
        editorDrawer: drawer, editorBody: body, editorBackdrop: backdrop, editorTitle: new ElementPort(), editorKind: new ElementPort(),
        editorStatus: new ElementPort(), editorActions: new ElementPort(), token: 'fixture-only', actionUrl: '/stage/stage-A?handler=CreateTask', stageId: 'stage-A',
        document: { querySelectorAll: () => [], createElement: tag => { const node = new ElementPort(); node.tagName = tag.toUpperCase(); return node; },
            createTextNode: text => new ElementPort('', text) }, MutationObserver: class { observe() {} },
        HTMLElement: ElementPort, FormData: class {
            constructor(form) { this.entries = form ? form.querySelectorAll().filter(node => node.name && !node.disabled).map(node => [node.name, String(node.value)]) : []; capturedBodies.push(this); }
            set(name, value) { this.entries = this.entries.filter(entry => entry[0] !== name); this.entries.push([name, value]); }
            getAll(name) { return this.entries.filter(entry => entry[0] === name).map(entry => entry[1]); }
        }, el: (tag, className, text) => { const node = new ElementPort(className, text); node.tagName = tag.toUpperCase(); return node; },
        notify: (message, tone) => reports.push({ message, tone }), remember: command => remembered.push(command),
        confirmAction: (...args) => new Promise((resolve, reject) => confirmations.push({ args, resolve, reject })),
        responseError: async () => 'private server details', syncSchemaBindings() {},
        fetch: (url, options) => new Promise((resolve, reject) => requests.push({ url, options, resolve, reject })),
        refreshRoadmap: () => new Promise((resolve, reject) => projections.push({ resolve, reject })) });
    if (stateAvailable) {
        const fixture = path.join(root, 'tests/fixtures/foundation-editor-state');
        const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8'));
        for (const [file, hash] of Object.entries(manifest.files)) {
            const state = fs.readFileSync(path.join(fixture, file), 'utf8').replace(/\r\n/g, '\n');
            assert.equal(crypto.createHash('sha256').update(state).digest('hex'), hash); vm.runInContext(state, context);
        }
        if (!stateCapabilities) window.ZoorceFormState = class extends window.ZoorceFormState { get capabilities() { return { ...super.capabilities, trackedHiddenFields: false }; } };
    }
    if (helper) vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
    const drawerCode = source.slice(source.indexOf('const editorOperation ='), source.indexOf('const el ='));
    const footerCode = source.slice(source.indexOf('const editorFooter ='), source.indexOf('const createParallelGroupForm ='));
    const posts = source.slice(source.indexOf('const postJson ='), source.indexOf('const readClipboard ='));
    vm.runInContext(posts + drawerCode + footerCode + '\nthis.open = openEditor; this.close = closeEditor; this.footer = editorFooter; this.gate = editorOperation; this.json = postJson; this.post = postForm;', context);
    vm.runInContext(source.slice(source.indexOf('const value ='), source.indexOf('const nodeData ='))
        + source.slice(source.indexOf('const input ='), source.indexOf('const select ='))
        + source.slice(source.indexOf('const select ='), source.indexOf('const bind ='))
        + source.slice(source.indexOf('const chipEditor ='), source.indexOf('const policyEditor ='))
        + '\nthis.createChips = chipEditor;', context);
    const defaultsStart = source.indexOf('const taskDefaults ='), defaultsEnd = source.indexOf('\n    };', defaultsStart) + '\n    };'.length;
    const taskStart = source.indexOf('const createTaskForm ='), taskBody = source.indexOf('{', taskStart) + 1;
    vm.runInContext(source.slice(defaultsStart, defaultsEnd) + '\nthis.actualTaskFields = payload => { const stageId = "stage-A";'
        + source.slice(taskBody, source.indexOf('const generalPanel =', taskBody)) + '\nreturn { form, hidden, anti, source, saveScope: typeof saveScope === "undefined" ? null : saveScope }; };', context);
    const relationsStart = source.indexOf('const relationEditor ='), relationsEnd = source.indexOf('const activation =', relationsStart);
    Object.assign(context, { relationCatalog: new Map([['Stage:A', 'First'], ['Task:B', 'Second']]), selectedRelations: new Set(['Stage:A']) });
    vm.runInContext('this.actualRelations = () => { ' + source.slice(relationsStart, relationsEnd) + '\nreturn relationEditor; };', context);
    const form = new ElementPort('od-element-editor-form');
    const field = new ElementPort('draft'); field.tagName = 'INPUT'; field.type = 'text'; field.name = 'draft'; field.value = 'Opening';
    const hidden = new ElementPort('hidden'); hidden.tagName = 'INPUT'; hidden.type = 'hidden'; hidden.name = 'persisted'; hidden.value = 'Opening'; hidden.setAttribute('data-z-form-state-track-hidden', '');
    form.append(field, hidden);
    if (native) {
        const footer = new ElementPort('od-element-editor-footer'), status = new ElementPort('od-item-meta'), save = new ElementPort('z-button-primary'); footer.append(status, save); form.append(footer);
        const fields = context.actualTaskFields({ TaskId: taskId, IsEnabled: initialAvailability });
        form.append(...fields.form.children);
        Object.assign(context, { form, status, save, hidden: fields.hidden, source: fields.source, saveScope: fields.saveScope });
        const start = source.indexOf("form.addEventListener('submit', async event =>");
        const end = source.indexOf("window.setTimeout(() => window.OrchestratorSchemaContracts?.attachAll(form)", start);
        vm.runInContext(source.slice(start, end), context);
    } else {
        form.append(context.footer('Save', async permit => {
            if (preflight.fail) throw new Error('private validation body');
            preflight.normalize?.(field, hidden);
            await context.json('/save', { id: 'A' }, permit); return { label: 'edit' };
        }));
    }
    context.open('Task', 'A', form);
    return { context, form, field, hidden, drawer, body, workspace, requests, projections, reports, remembered, confirmations, capturedBodies, gate: context.gate,
        save: form.querySelector('.z-button-primary'), status: form.querySelector('.od-item-meta'), open: context.open, close: context.close,
        json: () => context.json('/competing', {}), post: () => context.post('/competing', {}),
        submit() { return native ? form.listeners.submit({ preventDefault() {} }) : form.querySelector('.z-button-primary').listeners.click(); },
        respond(ok = true, payload = { success: true, id: taskId || 'created-A' }, overrides = {}) { requests.at(-1).resolve({ ok, redirected: false, json: async () => payload, ...overrides }); }, project(result = true) { projections.at(-1).resolve(result); },
        other() { const other = new ElementPort('other'); context.open('Task', 'B', other); return other; } };
}

for (const change of ['location', 'template']) {
    for (const phase of ['before', 'after']) {
        test(`shared footer ${change} changed ${phase} transport cannot complete an old save`, async () => {
            const ui = editor();
            const mutate = () => { if (change === 'location') ui.context.window.location.href += '#changed'; else ui.workspace.dataset.stagePageTemplate = '/other/__stageId__'; };
            if (phase === 'before') mutate();
            const saving = ui.submit();
            if (phase === 'after') { mutate(); ui.respond(); }
            await saving;
            assert.equal(ui.requests.length, phase === 'after' ? 1 : 0); assert.equal(ui.projections.length, 0);
            assert.equal(ui.gate.requiresReload, phase === 'after'); assert.equal(ui.drawer.hidden, false);
        });
    }
}

for (const payload of [{ success: false, id: 'task-A' }, { success: 'true', id: 'task-A' }, { success: true },
    { success: true, id: ' ' }, { success: true, id: 42 }, { success: true, id: 'other-task' }, null]) {
    test(`task save rejects unconfirmed response ${JSON.stringify(payload)} without refresh or close`, async () => {
        const ui = editor({ native: true }); const saving = ui.submit(); ui.respond(true, payload); await settle();
        if (ui.projections.length) ui.project(); await saving;
        assert.equal(ui.projections.length, 0); assert.equal(ui.drawer.hidden, false); assert.equal(ui.gate.requiresReload, true);
        assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
    });
}

for (const outcome of ['redirect', 'json-failure']) {
    test(`task save ${outcome} keeps an uncertain draft`, async () => {
        const ui = editor({ native: true }); const saving = ui.submit();
        ui.respond(true, { success: true, id: 'task-A' }, outcome === 'redirect' ? { redirected: true } : { json: async () => { throw new Error('private response'); } });
        await settle(); if (ui.projections.length) ui.project(); await saving;
        assert.equal(ui.gate.requiresReload, true); assert.equal(ui.projections.length, 0);
    });
}

for (const taskId of ['task-A', '']) {
    test(`task ${taskId ? 'edit' : 'create'} sends its one captured FormData and confirms identity`, async () => {
        const ui = editor({ native: true, taskId }); const saving = ui.submit();
        assert.equal(ui.capturedBodies.length, 1); assert.equal(ui.requests[0].options.body, ui.capturedBodies[0]);
        assert.equal(ui.requests[0].options.redirect, 'error');
        ui.respond(); await settle(); ui.project(); await saving; assert.equal(ui.drawer.hidden, true);
    });
}

for (const identity of ['taskId', 'NewTask.TaskId', 'NewTask.StageId', '__RequestVerificationToken']) {
    test(`duplicate task ${identity} denies transport`, async () => {
        const ui = editor({ native: true }), duplicate = new ui.field.constructor();
        Object.assign(duplicate, { tagName: 'INPUT', type: 'hidden', name: identity, value: 'conflicting' }); ui.form.append(duplicate);
        const saving = ui.submit(); if (ui.requests.length) { ui.respond(); await settle(); ui.project(); } await saving;
        assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const change of ['location', 'template']) {
    test(`changed task save ${change} denies transport`, async () => {
        const ui = editor({ native: true });
        if (change === 'location') ui.context.window.location.href += '#changed'; else ui.workspace.dataset.stagePageTemplate = '/other/__stageId__';
        const saving = ui.submit(); if (ui.requests.length) { ui.respond(); await settle(); ui.project(); } await saving;
        assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const name of ['taskId', 'NewTask.TaskId', 'NewTask.StageId']) {
    test(`a different declared task ${name} cannot select another record`, async () => {
        const ui = editor({ native: true }); ui.form.querySelectorAll().find(node => node.name === name).value = 'other';
        await ui.submit(); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const action of ['https://other.invalid/stage/stage-A?handler=CreateTask', '/stage/stage-A?handler=DeleteTask', '/stage/other?handler=CreateTask']) {
    test(`an undeclared task save action denies transport: ${action}`, async () => {
        const ui = editor({ native: true }); ui.context.actionUrl = action;
        await ui.submit(); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const change of ['location', 'template']) {
    test(`task save ${change} changed after transport keeps uncertainty without projection`, async () => {
        const ui = editor({ native: true }); const saving = ui.submit();
        if (change === 'location') ui.context.window.location.href += '#changed'; else ui.workspace.dataset.stagePageTemplate = '/other/__stageId__';
        ui.respond(); await saving; assert.equal(ui.projections.length, 0); assert.equal(ui.gate.requiresReload, true);
    });
}

test('task response parsing stays pending and preserves newer fields through projection', async () => {
    const ui = editor({ native: true }); let finish;
    const saving = ui.submit(); ui.respond(true, null, { json: () => new Promise(resolve => { finish = resolve; }) });
    await settle(); assert.equal(ui.close(), false); assert.equal(ui.projections.length, 0);
    ui.field.value = 'Newer'; finish({ success: true, id: 'task-A' }); await settle(); ui.project(); await saving;
    assert.equal(ui.drawer.hidden, false); assert.equal(ui.field.value, 'Newer'); assert.equal(ui.gate.requiresReload, true);
});

for (const initialAvailability of ['true', 'false']) {
    test(`task availability ${initialAvailability} change waits for literal confirmation before transport`, async () => {
        const ui = editor({ native: true, initialAvailability });
        ui.context.hidden.IsEnabled.value = initialAvailability === 'true' ? 'false' : 'true';
        const saving = ui.submit(); await settle();
        assert.equal(ui.confirmations.length, 1); assert.equal(ui.requests.length, 0); assert.equal(ui.close(), false);
        await ui.submit(); assert.equal(ui.confirmations.length, 1);
        ui.confirmations[0].resolve(true); await settle(); assert.equal(ui.requests.length, 1);
        ui.respond(); await settle(); ui.project(); await saving;
        assert.equal(ui.drawer.hidden, true);
    });
}

for (const decision of [false, 1, undefined]) {
    test(`task availability confirmation ${decision} causes no transport or refresh`, async () => {
        const ui = editor({ native: true }); ui.context.hidden.IsEnabled.value = 'false';
        const saving = ui.submit(); await settle(); assert.equal(ui.requests.length, 0);
        ui.confirmations[0].resolve(decision); await saving;
        assert.equal(ui.requests.length, 0); assert.equal(ui.projections.length, 0); assert.equal(ui.drawer.hidden, false);
        assert.equal(ui.gate.requiresReload, false); assert.equal(ui.save.disabled, false);
        assert.equal(ui.status.textContent, 'Save cancelled. Your changes remain in the editor.');
    });
}

for (const change of ['field', 'availability', 'version']) {
    test(`task availability confirmation cannot authorize a newer ${change}`, async () => {
        const ui = editor({ native: true }); ui.context.hidden.IsEnabled.value = 'false';
        const saving = ui.submit(); await settle();
        if (change === 'field') ui.field.value = 'Newer';
        else if (change === 'availability') ui.context.hidden.IsEnabled.value = 'true';
        else ui.workspace.dataset.versionId = 'different';
        assert.equal(ui.confirmations.length, 1); ui.confirmations[0].resolve(true); await saving;
        assert.equal(ui.requests.length, 0); assert.equal(ui.projections.length, 0); assert.equal(ui.drawer.hidden, false);
        assert.equal(ui.gate.requiresReload, false);
    });
}

test('unavailable availability confirmation cannot reach transport or leak its error', async () => {
    const ui = editor({ native: true }); ui.context.hidden.IsEnabled.value = 'false'; const saving = ui.submit(); await settle();
    assert.equal(ui.confirmations.length, 1); ui.confirmations[0].reject(new Error('private confirmation data')); await saving;
    assert.equal(ui.requests.length, 0); assert.equal(ui.status.textContent, 'Review the editor fields before saving.');
});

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

    for (const kind of ['visible', 'hidden']) {
        test(`${label} newer ${kind} edits remain open after the older save`, async () => {
            const ui = editor({ native }); const saving = ui.submit();
            (kind === 'visible' ? ui.field : ui.hidden).value = 'Newer unsaved edit';
            ui.respond(); await settle(); ui.project(); await saving;
            assert.equal(ui.drawer.hidden, false); assert.equal(ui.body.firstElementChild, ui.form);
            assert.equal((kind === 'visible' ? ui.field : ui.hidden).value, 'Newer unsaved edit');
            assert.equal(ui.gate.requiresReload, true); assert.equal(ui.save.disabled, true); await ui.submit(); assert.equal(ui.requests.length, 1);
        });
    }

    test(`${label} newer edits during projection are retained without a success toast`, async () => {
        const ui = editor({ native }); const saving = ui.submit(); ui.respond(); await settle(); ui.field.value = 'Newer projection edit'; ui.project(); await saving;
        assert.equal(ui.drawer.hidden, false); assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
    });

    for (const options of [{ stateAvailable: false }, { stateCapabilities: false }]) {
        test(`${label} unmatched state contract denies transport: ${JSON.stringify(options)}`, async () => {
            const ui = editor({ native, ...options }); await ui.submit(); assert.equal(ui.requests.length, 0);
            assert.equal(ui.status.textContent, 'Reload with matched state components before saving.');
            assert.equal(ui.gate.requiresReload, false);
        });
    }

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

    for (const result of [false, undefined]) {
        test(`${label} a fulfilled unconfirmed projection ${result} cannot close the editor`, async () => {
            const ui = editor({ native }); const saving = ui.submit(); ui.respond(); await settle();
            ui.projections[0].resolve(result); await saving;
            assert.equal(ui.gate.requiresReload, true); assert.equal(ui.drawer.hidden, false); assert.equal(ui.save.disabled, true);
            assert.equal(ui.reports.filter(item => item.tone === 'success').length, 0);
        });
    }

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

test('synchronous normalization is captured at transport rather than mistaken for a newer edit', async () => {
    const ui = editor({ preflight: { normalize: field => { field.value = 'Normalized before transport'; } } });
    const saving = ui.submit(); ui.respond(); await settle(); ui.project(); await saving;
    assert.equal(ui.drawer.hidden, true); assert.equal(ui.gate.requiresReload, false);
});

test('actual emitted task hidden configuration participates in the direct checkpoint', async () => {
    const ui = editor({ native: true }), fields = { hidden: ui.context.hidden };
    fields.hidden.RetryableErrorCodes.value = 'OLD';
    const saving = ui.submit(); fields.hidden.RetryableErrorCodes.value = 'NEW';
    ui.respond(); await settle(); ui.project(); await saving;
    assert.equal(ui.drawer.hidden, false); assert.equal(fields.hidden.RetryableErrorCodes.value, 'NEW');
});

test('actual emitted anti-forgery refresh is excluded from draft checkpoint comparison', async () => {
    const ui = editor({ native: true }), anti = ui.form.querySelectorAll().find(node => node.name === '__RequestVerificationToken');
    const saving = ui.submit(); anti.value = 'fixture-refresh';
    ui.respond(); await settle(); ui.project(); await saving; assert.equal(ui.drawer.hidden, true);
});

test('actual chip removal retains its newer hidden state even with an empty entry box', async () => {
    const ui = editor(), chips = ui.context.createChips('OLD'); ui.form.append(chips.element);
    const saving = ui.submit(); chips.element.descendants().find(node => node.className === 'od-chip-remove').listeners.click();
    ui.respond(); await settle(); ui.project(); await saving;
    assert.equal(ui.drawer.hidden, false); assert.equal(chips.value(), '');
});

test('actual compensation relation removal participates in the private checkpoint', async () => {
    const ui = editor(), relations = ui.context.actualRelations(); ui.form.append(relations);
    const saving = ui.submit(); relations.descendants().find(node => node.className === 'od-chip-remove').listeners.click();
    ui.respond(); await settle(); ui.project(); await saving; assert.equal(ui.drawer.hidden, false);
});

test('a replaced control with the same value is still a newer editor state', async () => {
    const ui = editor(); const saving = ui.submit(), replacement = new ui.field.constructor();
    Object.assign(replacement, { tagName: 'INPUT', type: 'text', name: ui.field.name, value: ui.field.value });
    ui.form.children = ui.form.children.filter(node => node !== ui.field); ui.form.append(replacement);
    ui.respond(); await settle(); ui.project(); await saving; assert.equal(ui.drawer.hidden, false);
});

test('a different selected File object remains newer without reading file metadata', async () => {
    const ui = editor(); ui.field.type = 'file'; ui.field.files = [{}]; const saving = ui.submit(); ui.field.files = [{}];
    ui.respond(); await settle(); ui.project(); await saving; assert.equal(ui.drawer.hidden, false);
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
        if (values.joinPolicy) values.joinPolicy.value = 'WaitAll';
        if (values.triggerType) values.triggerType.value = 'Event';
        if (values.taskKind) values.taskKind.value = 'Messaging';
        if (factory === 'createCompensationTaskForm') { values.dispatch.value = 'FireAndForget'; values.onError.value = 'Stop'; values.version.value = '1.0.0'; values.messagingContractVersion.value = '1.0.0'; values.activation.value = 'AnyCompleted'; }
        if (factory === 'createTriggerForm') values.version.value = '1.0.0';
        let writes = 0, gate;
        const owner = {}, window = { location: { origin: 'https://test.invalid' } };
        const context = vm.createContext({ ...values, window, URL, Number, stageId: 'stage-A', taskId: 'task-A', groupId: 'group-A',
            orchestrationId: 'orch-A', versionId: 'version-A', parallelGroupId: '', view, payload: {},
            model: { TriggerId: 'trigger-A' }, originalModel: {}, selectedRelations: new Set(['stage-B']),
            value: (payload, key, fallback) => payload[key] ?? fallback,
            workspace: { dataset: { saveStageUrl: '/stage', saveTriggerUrl: '/trigger', saveCompensationStageUrl: '/compensation-stage',
                saveCompensationTaskUrl: '/compensation-task', saveCompensationGroupUrl: '/compensation-group', stagePageTemplate: '/stage/__stageId__' } },
            handlerUrl: (url, handler) => `${url}?handler=${handler}`, syncSchemaBindings() {}, refreshRoadmap: async () => {},
            postJson: async (_, __, permit) => { gate.beforeWrite(permit); writes++; },
            postEditorJson: async (_, __, permit) => { gate.beforeWrite(permit); writes++; } });
        vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
        gate = new window.OrchestratorEditorOperation({ canWrite: () => true, isCurrent: current => current === owner,
            createCheckpoint: () => () => true, report() {} });
        vm.runInContext('this.saveCallback = ' + callback + ';', context);
        const result = await gate.run({ owner, operation: context.saveCallback, project: async () => true });
        assert.ok(result); assert.equal(writes, 1); assert.equal(gate.requiresReload, false);
    });
}
