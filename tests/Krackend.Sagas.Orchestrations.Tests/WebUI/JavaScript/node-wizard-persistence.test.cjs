const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../../../..');
const fixture = path.join(root, 'tests/fixtures/foundation-node-wizard');
const manifest = JSON.parse(fs.readFileSync(path.join(fixture, 'source-manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

function editor(side = 'CP', creating = false) {
    const fields = [], forms = new Map(), calls = [], listeners = new Map();
    let captures = 0, bodyCaptures = 0;
    const nodeId = creating ? '' : 'node-A';
    const make = (form, name, value, type = 'text', checked = false) => {
        const field = { name, value, type, checked, parentElement: form, contains: other => other === field,
            hasAttribute: attribute => field.ignored && attribute === 'data-z-form-state-ignore' };
        fields.push(field); return field;
    };
    const form = (id, handler) => {
        const item = { id, action: `https://test.invalid/nodes?handler=${handler}`, contains: field => field.parentElement === item,
            querySelectorAll: () => fields.filter(field => field.parentElement === item && field.name) };
        forms.set(id, item); return item;
    };
    const basic = form('setupBasicForm', 'WizardUpsert'), policy = form('setupPolicyForm', side === 'CP' ? 'WizardUpsert' : 'WizardPolicy');
    for (const item of [basic, policy]) make(item, side === 'CP' ? 'Input.RuntimeNodeId' : item === basic ? 'Input.DesignNodeId' : 'Policy.DesignNodeId', nodeId, 'hidden');
    make(basic, 'Input.Name', 'Original name'); make(basic, side === 'CP' ? 'Input.Code' : 'Input.Key', 'Code'); make(basic, 'Input.Description', 'Original description');
    if (side === 'CP') {
        make(basic, 'Input.EnvironmentId', 'environment-A', 'select-one'); make(basic, 'Input.DistributionMode', 'HybridSync', 'hidden'); make(basic, 'Input.EndpointBaseUri', '', 'hidden');
        for (const [name, value] of [['Name', 'Original name'], ['Code', 'Code'], ['Description', 'Original description'], ['EnvironmentId', 'environment-A'], ['EndpointBaseUri', '']]) make(policy, `Input.${name}`, value, 'hidden');
    }
    for (const mode of ['HybridSync', 'RuntimeFetchesFromDesign', 'DesignPublishesToRuntime']) make(policy, side === 'CP' ? 'Input.DistributionMode' : 'Policy.DistributionMode', mode, 'radio', mode === 'HybridSync');
    const helper = make(basic, '', '', 'search'); helper.ignored = true;
    const window = { OrchestratorMessages: { confirm: () => false } };
    const stateSource = fs.readFileSync(path.join(fixture, 'zoorce-foundation-form-state.js'), 'utf8').replace(/\r\n/g, '\n');
    assert.equal(crypto.createHash('sha256').update(stateSource).digest('hex'), manifest.files['zoorce-foundation-form-state.js']);
    const dialog = { hidden: false, dataset: {}, dialogCapabilities: { capturedPersistence: true, synchronousCloseGuard: true, ignoredFormHelpers: true },
        contains: scope => fields.includes(scope) || [...forms.values()].includes(scope), querySelectorAll: () => fields,
        addEventListener: (name, callback) => listeners.set(name, callback) };
    const context = vm.createContext({ window, URL, setupModal: dialog, currentNode: creating ? null : { dataset: { id: nodeId } },
        location: { href: 'https://test.invalid/nodes' }, document: { getElementById: id => forms.get(id) },
        wizardRequests: null, showBusy: () => () => {} });
    vm.runInContext(stateSource, context);
    const state = new window.ZoorceFormState({ root: dialog, isElement: candidate => dialog.contains(candidate) });
    state.markClean();
    dialog.hasUnsavedChanges = () => state.hasUnsavedChanges();
    dialog.capturePersistence = scopes => { captures++; return state.capturePersistence(scopes); };
    vm.runInContext(read('src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-node-wizard-requests.js'), context);
    vm.runInContext(read('src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-node-wizard-persistence.js'), context);
    const requests = new window.OrchestratorNodeWizardRequests({ readNodeId: () => nodeId, showBusy: () => () => {},
        createFormData(item) {
            bodyCaptures++;
            const entries = fields.filter(field => field.parentElement === item && field.name && (field.type !== 'radio' || field.checked)).map(field => [field.name, field.value]);
            return { getAll: name => entries.filter(([key]) => key === name).map(([, value]) => value), get: name => entries.find(([key]) => key === name)?.[1], entries };
        },
        fetch(url, options) { return new Promise((resolve, reject) => calls.push({ url, options, resolve, reject })); }
    });
    context.wizardRequests = requests;
    const file = side === 'CP' ? 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml'
        : 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml';
    const source = read(file), start = source.indexOf('const editableFormFields ='), end = source.indexOf('const postWizardForm =', start);
    assert.ok(start > 0 && end > start);
    vm.runInContext(`${source.slice(start, end)}; this.persistence = wizardPersistence;`, context);
    const persistence = context.persistence; persistence.prepare();
    return { side, fields, basic, policy, helper, calls, requests, persistence, state, dialog, listeners,
        field: (name, item = basic) => fields.find(field => field.name === name && field.parentElement === item),
        captures: () => captures, bodyCaptures: () => bodyCaptures,
        post: (item = basic) => persistence.post(item, 'Saving', 'Please wait'),
        respond(change = {}, ok = true, extra = {}) {
            const call = calls.at(-1), node = Object.fromEntries(call.options.body.entries.map(([name, value]) => {
                const key = name.split('.').at(-1); return [['DesignNodeId', 'RuntimeNodeId'].includes(key) ? 'id' : key[0].toLowerCase() + key.slice(1), value.trim()];
            }));
            node.id ||= 'created-A'; Object.assign(node, change);
            call.resolve({ ok, text: async () => JSON.stringify({ node, ...extra }) });
        }
    };
}

for (const side of ['CP', 'Runtime']) {
    test(`${side} actual basic contract acknowledges submitted state while retaining later edits`, async () => {
        const ui = editor(side); ui.field('Input.Name').value = 'Submitted name';
        const posting = ui.post(); ui.field('Input.Name').value = 'Newer name';
        ui.respond(); await posting;
        assert.equal(ui.bodyCaptures(), 1); assert.equal(ui.captures(), 1); assert.equal(ui.state.hasUnsavedChanges(), true);
        ui.field('Input.Name').value = 'Submitted name'; assert.equal(ui.state.hasUnsavedChanges(), false);
    });

    test(`${side} policy save cannot acknowledge unsent visible basic fields`, async () => {
        const ui = editor(side); ui.field('Input.Name').value = 'Unsent basic';
        const posting = ui.post(ui.policy); ui.respond(); await posting;
        assert.equal(ui.state.hasUnsavedChanges(), true);
        ui.field('Input.Name').value = 'Original name'; assert.equal(ui.state.hasUnsavedChanges(), false);
    });

    test(`${side} mismatched authoritative field blocks replay and leaves the scope dirty`, async () => {
        const ui = editor(side); ui.field('Input.Name').value = 'Submitted';
        const posting = ui.post(); ui.respond({ name: 'Different server state' });
        await assert.rejects(posting, /could not be confirmed/);
        assert.equal(ui.state.hasUnsavedChanges(), true); assert.equal(ui.persistence.requiresReload, true);
        await assert.rejects(ui.post(), /Reload this page/); assert.equal(ui.calls.length, 1);
    });

    test(`${side} submitted identity mismatch is rejected before transport`, async () => {
        const ui = editor(side); ui.field(side === 'CP' ? 'Input.RuntimeNodeId' : 'Input.DesignNodeId').value = 'node-B';
        await assert.rejects(ui.post(), /expected node/); assert.equal(ui.calls.length, 0);
        assert.equal(ui.persistence.requiresReload, false);
    });

    test(`${side} pending request vetoes before-close and the final close gate`, async () => {
        const ui = editor(side), posting = ui.post(); let prevented = false;
        ui.listeners.get('zoorce:dialog:before-close')({ target: ui.dialog, preventDefault() { prevented = true; } });
        assert.equal(prevented, true); assert.equal(ui.dialog.canClose(), false);
        ui.respond(); await posting; assert.equal(ui.dialog.canClose(), true);
    });

    test(`${side} pending wizard does not cancel another dialog's close event`, async () => {
        const ui = editor(side), posting = ui.post(); let prevented = false;
        ui.listeners.get('zoorce:dialog:before-close')({ target: {}, preventDefault() { prevented = true; } });
        assert.equal(prevented, false); ui.respond(); await posting;
    });

    test(`${side} creation accepts only its newly returned identity after exact field confirmation`, async () => {
        const ui = editor(side, true), posting = ui.post(); ui.respond();
        assert.equal((await posting).node.id, 'created-A'); assert.equal(ui.state.hasUnsavedChanges(), false);
    });
}

test('CP basic save also acknowledges the current policy only when its hidden submitted mode matches', async () => {
    const ui = editor(); ui.field('Input.DistributionMode').value = 'RuntimeFetchesFromDesign';
    ui.fields.filter(field => field.type === 'radio').forEach(field => { field.checked = field.value === 'RuntimeFetchesFromDesign'; });
    const posting = ui.post(); ui.respond(); await posting; assert.equal(ui.state.hasUnsavedChanges(), false);
});

test('CP a stale hidden policy cannot acknowledge a different visible radio selection', async () => {
    const ui = editor(); ui.fields.filter(field => field.type === 'radio').forEach(field => { field.checked = field.value === 'RuntimeFetchesFromDesign'; });
    const posting = ui.post(); ui.respond(); await posting; assert.equal(ui.state.hasUnsavedChanges(), true);
});

test('Runtime basic save does not acknowledge an unsent policy choice', async () => {
    const ui = editor('Runtime'); ui.fields.filter(field => field.type === 'radio').forEach(field => { field.checked = field.value === 'RuntimeFetchesFromDesign'; });
    const posting = ui.post(); ui.respond(); await posting; assert.equal(ui.state.hasUnsavedChanges(), true);
});

test('nonpersisted environment search text stays outside the shared dirty baseline', () => {
    const ui = editor(); ui.helper.value = 'New query'; assert.equal(ui.state.hasUnsavedChanges(), false);
});

test('an ambiguous save failure blocks another operation without resending or erasing fields', async () => {
    const ui = editor(); ui.field('Input.Name').value = 'Keep me'; const posting = ui.post();
    ui.calls[0].reject(new Error('private-network-canary'));
    await assert.rejects(posting, error => /Reload this page/.test(error.message) && !error.message.includes('canary'));
    assert.equal(ui.field('Input.Name').value, 'Keep me'); assert.equal(ui.requests.pending, false);
    await assert.rejects(ui.post(ui.policy), /Reload this page/); assert.equal(ui.calls.length, 1);
});

test('a wrong handler or absent Foundation capability rejects a save before transport', async () => {
    const ui = editor(); ui.basic.action = '/nodes?handler=Delete'; await assert.rejects(ui.post(), /expected node editor/);
    ui.basic.action = '/nodes?handler=WizardUpsert'; ui.dialog.dialogCapabilities.ignoredFormHelpers = false;
    await assert.rejects(ui.post(), /editor is not ready/); assert.equal(ui.calls.length, 0);
});

test('unrelated probe or credential operations never acknowledge Basic or Policy state', async () => {
    const ui = editor(); ui.field('Input.Name').value = 'Unsaved'; const other = { action: '/nodes?handler=WizardValidateConnection' };
    const posting = ui.persistence.post(other); ui.calls[0].resolve({ ok: true, text: async () => JSON.stringify({ node: { id: 'node-A' } }) });
    await posting; assert.equal(ui.captures(), 0); assert.equal(ui.state.hasUnsavedChanges(), true);
});

for (const [name, change, extra] of [['missing field', { name: undefined }, {}], ['mistyped field', { name: 5 }, {}], ['explicit rejection', {}, { success: false }]]) {
    test(`${name} in an HTTP 200 result cannot acknowledge a declared save`, async () => {
        const ui = editor(); ui.field('Input.Name').value = 'Submitted';
        const posting = ui.post(); ui.respond(change, true, extra);
        await assert.rejects(posting, /could not be confirmed/);
        assert.equal(ui.state.hasUnsavedChanges(), true); assert.equal(ui.persistence.requiresReload, true);
    });
}

for (const action of ['https://other.invalid/nodes?handler=WizardUpsert', 'https://test.invalid/other?handler=WizardUpsert']) {
    test(`changing the declared form destination is rejected before transport: ${action}`, async () => {
        const ui = editor(); ui.basic.action = action;
        await assert.rejects(ui.post(), /expected node editor/); assert.equal(ui.calls.length, 0);
    });
}
