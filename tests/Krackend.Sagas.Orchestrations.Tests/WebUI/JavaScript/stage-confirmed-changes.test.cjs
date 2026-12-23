const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const pagePath = 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDesign/Pages/OrchestrationStages/Details.cshtml';
const source = fs.readFileSync(path.join(root, pagePath), 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor({ canEdit = true, confirmationAvailable = true } = {}) {
    const calls = [], prompts = [], messages = [], order = [];
    const classes = () => ({ toggle(name, value) { this[name] = value; } });
    const task = { id: 'task-A', getAttribute: () => 'task-A' };
    const group = { id: 'group-A', isConnected: true, tasks: [task],
        getAttribute(name) { return name === 'data-group-id' ? this.id : ''; },
        querySelector: () => ({ textContent: 'Fixture group' }), querySelectorAll() { return this.tasks; },
        remove() { this.isConnected = false; } };
    const card = { classList: classes(), isConnected: true };
    const removeButton = { disabled: false, isConnected: true, closest: () => group };
    const toggle = { id: 'task-A', checked: false, disabled: false, isConnected: true,
        getAttribute() { return this.id; }, closest() { return card; } };
    const pipeline = { children: [], contains(node) { return node === group ? group.isConnected : node === toggle || node === card; },
        querySelector() { return null; }, appendChild(node) { this.children.push(node); } };
    let reorderResult = true;
    const window = { location: { pathname: '/stage' }, OrchestratorMessages: {
        confirm: options => new Promise(resolve => prompts.push({ options, resolve })), notify: options => messages.push(options) } };
    const context = vm.createContext({ window, pipeline, canEdit, Array, currentTask: task,
        postJson: (handler, body) => new Promise((resolve, reject) => calls.push({ handler, body, resolve, reject })),
        persistOrder: async () => { order.push(true); return reorderResult; }, updateGroupEmptyStates() {} });
    const helperPath = path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-confirmed-change.js');
    if (fs.existsSync(helperPath)) vm.runInContext(fs.readFileSync(helperPath, 'utf8'), context);
    context.confirmedStageChanges = typeof window.OrchestratorConfirmedChange === 'function'
        ? new window.OrchestratorConfirmedChange({ confirm: confirmationAvailable ? options => window.OrchestratorMessages.confirm(options) : null,
            notify: options => window.OrchestratorMessages.notify(options) }) : null;
    const removeStart = source.indexOf("const removeButton = event.target.closest('.js-remove-group');");
    const changeStart = source.indexOf("pipeline.addEventListener('change', async event =>", removeStart);
    const removeEnd = source.lastIndexOf('});', changeStart);
    const changeBody = source.indexOf('{', changeStart) + 1;
    const changeEnd = source.indexOf("window.addEventListener('message'", changeBody);
    const changeClose = source.lastIndexOf('});', changeEnd);
    const removeCode = source.slice(removeStart, removeEnd).replaceAll('@Model.StageId', 'stage-A');
    const changeCode = source.slice(changeBody, changeClose);
    vm.runInContext(`this.remove = async event => { ${removeCode} }; this.change = async event => { ${changeCode} };`, context);
    const event = target => ({ target: { closest: selector => selector === '.js-remove-group' ? target === removeButton ? removeButton : null
        : selector === '.js-task-enabled-toggle' ? target === toggle ? toggle : null : null }, preventDefault() {} });
    const postStart = source.indexOf('async function postJson(handler, payload)');
    const postEnd = source.indexOf('async function openTaskExecutionConditionModal', postStart);
    context.antiForgeryToken = 'fixture-only';
    context.fetch = (url, options) => { calls.push({ handler: 'native-fetch', url, options }); return Promise.resolve({ ok: true, json: async () => ({ success: true }) }); };
    vm.runInContext('this.nativePost = ' + source.slice(postStart, postEnd).replace('async function postJson', 'async function'), context);
    return { group, card, removeButton, toggle, pipeline, calls, prompts, messages, order,
        controller: context.confirmedStageChanges, remove: () => context.remove(event(removeButton)), change: () => context.change(event(toggle)),
        nativePost: () => context.nativePost('ReorderTasks', {}),
        reorder(result) { reorderResult = result; },
        respond(result = { success: true }) { calls.at(-1).resolve(result); } };
}

test('parallel group removal waits for an explicit shared confirmation', async () => {
    const ui = editor(); const removing = ui.remove();
    assert.equal(ui.calls.length, 0); assert.equal(ui.prompts.length, 1);
    ui.prompts[0].resolve(false); await removing; assert.equal(ui.group.isConnected, true);
});

test('task state changes wait for shared confirmation and retain the committed visual state', async () => {
    const ui = editor(); const changing = ui.change();
    assert.equal(ui.calls.length, 0); assert.equal(ui.prompts.length, 1); assert.equal(ui.toggle.checked, true);
    ui.prompts[0].resolve(false); await changing; assert.equal(ui.toggle.checked, true);
});

test('literal confirmation and successful removal retain tasks and persist order once before success feedback', async () => {
    const ui = editor(); const removing = ui.remove(); ui.prompts[0].resolve(true); await settle();
    assert.equal(ui.calls.length, 1); assert.equal(ui.calls[0].handler, 'DeleteParallelGroup');
    assert.equal(ui.calls[0].body.groupId, 'group-A'); ui.respond(); await removing;
    assert.equal(ui.group.isConnected, false); assert.equal(ui.pipeline.children.length, 1); assert.equal(ui.order.length, 1);
    assert.equal(ui.messages.filter(message => message.type === 'success').length, 1);
});

for (const requested of [false, true]) {
    test(`task ${requested ? 'enable' : 'disable'} applies only after literal server success`, async () => {
        const ui = editor(); ui.toggle.checked = requested; const changing = ui.change();
        assert.equal(ui.toggle.checked, !requested); assert.equal(ui.toggle.disabled, true);
        assert.equal(ui.prompts[0].options.confirmText, requested ? 'Enable' : 'Disable');
        ui.prompts[0].resolve(true); await settle(); assert.equal(ui.calls[0].body.isEnabled, requested);
        ui.respond(); await changing; assert.equal(ui.toggle.checked, requested); assert.equal(ui.toggle.disabled, false);
        assert.equal(ui.card.classList['od-task-disabled'], !requested);
        assert.equal(ui.messages.at(-1).type, 'success');
    });
}

for (const change of ['id', 'tasks', 'detach']) {
    test(`changed group ${change} invalidates pending confirmation before transport`, async () => {
        const ui = editor(); const removing = ui.remove();
        if (change === 'id') ui.group.id = 'group-B';
        else if (change === 'tasks') ui.group.tasks = [];
        else ui.group.isConnected = false;
        ui.prompts[0].resolve(true); await removing;
        assert.equal(ui.calls.length, 0); assert.equal(ui.controller.requiresReload, false);
    });
}

test('a recycled task identity cannot consume an older state confirmation', async () => {
    const ui = editor(); const changing = ui.change(); ui.toggle.id = 'task-B'; ui.prompts[0].resolve(true); await changing;
    assert.equal(ui.calls.length, 0); assert.equal(ui.messages.some(message => message.type === 'success'), false);
});

test('duplicate actions cannot start another confirmation or mutation while one is pending', async () => {
    const ui = editor(); const removing = ui.remove(); await ui.remove(); await ui.change();
    assert.equal(ui.prompts.length, 1); assert.equal(ui.calls.length, 0);
    ui.prompts[0].resolve(true); await settle(); await ui.remove(); assert.equal(ui.calls.length, 1);
    ui.respond(); await removing; assert.equal(ui.order.length, 1);
});

test('truthy non-Boolean confirmation does not authorize a mutation', async () => {
    const ui = editor(); const removing = ui.remove(); ui.prompts[0].resolve('true'); await removing;
    assert.equal(ui.calls.length, 0); assert.equal(ui.removeButton.disabled, false);
});

for (const result of [null, { success: false }, { success: 'true' }]) {
    test(`unconfirmed stage result blocks retry and leaves the committed visual state: ${JSON.stringify(result)}`, async () => {
        const ui = editor(); const changing = ui.change(); ui.prompts[0].resolve(true); await settle(); ui.respond(result); await changing;
        assert.equal(ui.controller.requiresReload, true); assert.equal(ui.toggle.checked, true); assert.equal(ui.toggle.disabled, false);
        assert.equal(ui.messages.some(message => message.type === 'success'), false);
        await ui.remove(); assert.equal(ui.calls.length, 1); await ui.nativePost(); assert.equal(ui.calls.length, 1);
    });
}

test('transport failure reports static copy without leaking the exception or replaying', async () => {
    const ui = editor(); const removing = ui.remove(); ui.prompts[0].resolve(true); await settle();
    ui.calls[0].reject(new Error('private-stage-canary')); await removing;
    assert.equal(ui.controller.requiresReload, true); assert.equal(ui.group.isConnected, true);
    assert.equal(JSON.stringify(ui.messages).includes('canary'), false); await ui.remove(); assert.equal(ui.calls.length, 1);
});

test('a changed task after transport cannot receive stale visual success', async () => {
    const ui = editor(); const changing = ui.change(); ui.prompts[0].resolve(true); await settle(); ui.toggle.id = 'task-B';
    ui.respond(); await changing; assert.equal(ui.controller.requiresReload, true);
    assert.equal(ui.messages.some(message => message.type === 'success'), false);
});

test('failed follow-up ordering retains possible removal effects and requires reconciliation', async () => {
    const ui = editor(); ui.reorder(false); const removing = ui.remove(); ui.prompts[0].resolve(true); await settle(); ui.respond(); await removing;
    assert.equal(ui.group.isConnected, false); assert.equal(ui.order.length, 1); assert.equal(ui.controller.requiresReload, true);
    assert.equal(ui.messages.some(message => message.type === 'success'), false); await ui.nativePost(); assert.equal(ui.calls.length, 1);
});

test('missing confirmation UI fails closed without setting mutation uncertainty', async () => {
    const ui = editor({ confirmationAvailable: false }); await ui.remove();
    assert.equal(ui.calls.length, 0); assert.equal(ui.controller.requiresReload, false);
    assert.equal(ui.messages.at(-1).type, 'error'); assert.equal(ui.removeButton.disabled, false);
});

test('read-only stage handlers cannot request confirmation or mutation', async () => {
    const ui = editor({ canEdit: false }); await ui.remove(); await ui.change();
    assert.equal(ui.prompts.length, 0); assert.equal(ui.calls.length, 0);
});
