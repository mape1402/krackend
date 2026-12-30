const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../../../..');
const cases = [
    ['Control Plane', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml', 'setupBasicName', 'setupBasicRuntimeNodeId', 'const getSelectedMode ='],
    ['Runtime', 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml', 'setupDesignNodeName', 'setupDesignNodeId', 'const applyCredentialVisibility =']
];

function editor(file, updateEnd) {
    const source = fs.readFileSync(path.join(root, file), 'utf8');
    const slice = (startMarker, endMarker) => {
        const start = source.indexOf(startMarker), end = source.indexOf(endMarker, start);
        assert.ok(start > 0 && end > start, `actual controller block ${startMarker}`);
        return source.slice(start, end);
    };
    const fields = new Map();
    const field = id => {
        if (!fields.has(id)) fields.set(id, { id, value: '', textContent: '' });
        return fields.get(id);
    };
    const radios = ['HybridSync', 'RuntimeFetchesFromDesign', 'DesignPublishesToRuntime'].map(value => ({ value, checked: false }));
    let invalidations = 0, environmentLoads = 0, advances = 0, policyMode, resolve, reloads = 0, enables = 0;
    const operations = [];
    const setupModal = { hidden: true, opens: 0, open() { this.hidden = false; this.opens++; }, close: async () => false, hasUnsavedChanges: () => false };
    const viewModal = { opens: 0, open() { this.opens++; } };
    const context = {
        setupModal, viewModal, field,
        wizardRequests: { invalidate() { invalidations++; } },
        wizardPersistence: { prepare() {}, requiresReload: false },
        setValue: (id, value) => { field(id).value = value || ''; },
        setText: (id, value) => { field(id).textContent = value || '-'; },
        loadSetupEnvironments(node) { environmentLoads++; field('setupBasicEnvironmentId').value = node?.dataset.environmentId || ''; },
        getSelectedMode: () => radios.find(input => input.checked)?.value || 'HybridSync',
        applySetupPolicy(mode) { policyMode = mode; },
        showSetupStep() {}, updateCardChrome() {}, fillReadOnlyFields() {},
        postWizardForm(form) { operations.push(form); return new Promise(yes => { resolve = yes; }); },
        moveNextOrClose: async () => { advances++; }, enablePendingNodeIfReady: async () => { enables++; return true; },
        canCheckConnectionFor: () => true, notify: async () => {},
        document: { querySelectorAll: () => radios, getElementById: field, dispatchEvent() {} },
        CustomEvent: class {}, window: { OrchestratorMessages: { validateForm: () => true }, location: { reload() { reloads++; } } }
    };
    const code = [
        'let currentNode = null;',
        slice('const updateCurrentNode = node => {', updateEnd),
        slice('const fillSetupFields = (node, initialize = true) => {', 'const applySetupPolicy ='),
        slice('const handleBasicNext = async () => {', 'const handleRuntimeCredentialsNext ='),
        slice('const validateConnection = async () => {', 'const copyGeneratedCredentials ='),
        slice('const completeSetup = async () => {', 'const moveNextOrClose ='),
        'this.api = { open: populateSetupModal, view: populateViewModal, update: updateCurrentNode, basic: handleBasicNext, policy: handlePolicyNext, probe: validateConnection, complete: completeSetup, node: () => currentNode };'
    ].join('\n');
    vm.runInNewContext(code, context);
    return {
        ...context.api, field, radios, setupModal, viewModal, operations,
        invalidations: () => invalidations, environmentLoads: () => environmentLoads,
        advances: () => advances, policyMode: () => policyMode, reloads: () => reloads, enables: () => enables,
        respond(payload) { resolve(payload); }
    };
}

function node(id = 'node-A', name = 'Server A') {
    return { dataset: { id, name, code: 'A', key: 'A', environmentId: 'environment-A', environmentName: 'Dev', distributionMode: 'HybridSync', status: 'Enabled', inboundCredentialStatusLabel: 'Active' } };
}

for (const [name, file, editableId, hiddenId, updateEnd] of cases) {
    test(`${name}: the complete inline controller parses with the rendered Boolean fixture`, () => {
        const source = fs.readFileSync(path.join(root, file), 'utf8');
        const script = [...source.matchAll(/<script>([\s\S]*?)<\/script>/g)].at(-1)[1]
            .replace(/const hasGeneratedCredentials = [^\n]+;/, 'const hasGeneratedCredentials = false;');
        assert.doesNotThrow(() => new vm.Script(script));
    });

    test(`${name}: a server refresh updates identity and summaries while retaining edited controls`, () => {
        const page = editor(file, updateEnd);
        page.open(node());
        page.field(editableId).value = 'Unsubmitted draft';
        page.field('setupBasicEnvironmentId').value = 'edited-environment';
        page.radios.forEach(input => { input.checked = input.value === 'RuntimeFetchesFromDesign'; });
        const loads = page.environmentLoads();
        page.update({ ...node().dataset, name: 'Latest server A', inboundCredentialStatusLabel: 'New credential state' });
        assert.equal(page.field(editableId).value, 'Unsubmitted draft');
        assert.equal(page.field(hiddenId).value, 'node-A');
        assert.equal(page.field('setupBasicEnvironmentId').value, 'edited-environment');
        assert.equal(page.field('setupInboundCredentialStatus').textContent, 'New credential state');
        assert.equal(page.policyMode(), 'RuntimeFetchesFromDesign');
        assert.equal(page.environmentLoads(), loads, 'refresh must not reload the environment selector');
    });

    for (const operation of ['basic', 'policy', 'probe']) {
        test(`${name}: ${operation} response preserves edits made while its request was pending`, async () => {
            const page = editor(file, updateEnd);
            page.open(node());
            const pending = page[operation]();
            assert.equal(page.operations.length, 1);
            page.field(editableId).value = 'Edited during request';
            page.radios.forEach(input => { input.checked = input.value === 'RuntimeFetchesFromDesign'; });
            page.respond({ node: node().dataset, succeeded: true, message: 'Fixture result' });
            await pending;
            assert.equal(page.field(editableId).value, 'Edited during request');
            assert.equal(page.policyMode(), 'RuntimeFetchesFromDesign');
            assert.equal(page.advances(), operation === 'probe' ? 0 : 1);
        });
    }

    test(`${name}: reopening a visible setup cannot replace its current node or draft`, () => {
        const page = editor(file, updateEnd);
        page.open(node());
        page.field(editableId).value = 'Draft A';
        page.open(node('node-B', 'Server B'));
        assert.equal(page.node().dataset.id, 'node-A');
        assert.equal(page.field(editableId).value, 'Draft A');
        assert.equal(page.invalidations(), 1);
    });

    test(`${name}: a details action cannot change the node behind a visible setup`, () => {
        const page = editor(file, updateEnd);
        page.open(node());
        page.view(node('node-B'));
        assert.equal(page.node().dataset.id, 'node-A');
        assert.equal(page.viewModal.opens, 0);
        assert.equal(page.invalidations(), 1);
    });

    test(`${name}: an explicitly reopened closed editor initializes the newly selected node`, () => {
        const page = editor(file, updateEnd);
        page.open(node());
        page.field(editableId).value = 'Old draft';
        page.setupModal.hidden = true;
        page.open(node('node-B', 'Server B'));
        assert.equal(page.node().dataset.id, 'node-B');
        assert.equal(page.field(editableId).value, 'Server B');
        assert.equal(page.invalidations(), 2);
    });

    test(`${name}: Finish waits for dismissal and cannot reload after a denied close`, async () => {
        const page = editor(file, updateEnd);
        page.open(node());
        let finish;
        let dismissRequested;
        const requested = new Promise(yes => { dismissRequested = yes; });
        page.setupModal.close = () => new Promise(yes => { finish = yes; dismissRequested(); });
        let completed = false;
        const pending = page.complete().then(() => { completed = true; });
        await requested;
        assert.equal(completed, false);
        finish(false);
        await pending;
        assert.equal(page.reloads(), 0);
    });

    test(`${name}: Finish refuses unsaved edits before enabling or closing the node`, async () => {
        const page = editor(file, updateEnd); page.open(node());
        page.setupModal.hasUnsavedChanges = () => true;
        let closeCalls = 0;
        page.setupModal.close = async () => { closeCalls++; return true; };
        await assert.rejects(page.complete(), /Save the remaining node edits/);
        assert.equal(closeCalls, 0); assert.equal(page.operations.length, 0); assert.equal(page.enables(), 0);
        assert.equal(page.setupModal.hidden, false); assert.equal(page.reloads(), 0);
    });

    for (const owned of [true, false]) {
        test(`${name}: an uncertain save reloads only after its own completed dialog close (${owned ? 'owned' : 'foreign'})`, () => {
            const source = fs.readFileSync(path.join(root, file), 'utf8');
            const start = source.indexOf("setupModalElement?.addEventListener('zoorce:dialog:close'");
            const end = source.indexOf('\n', source.indexOf('});', start));
            assert.ok(start > 0 && end > start);
            let callback, reloads = 0, invalidations = 0;
            const setupModalElement = { addEventListener(_, listener) { callback = listener; } };
            vm.runInNewContext(source.slice(start, end), { setupModalElement,
                currentNode: { isConnected: true }, activationConfirmation: null, wizardPersistence: { requiresReload: true },
                wizardRequests: { invalidate() { invalidations++; } }, window: { location: { reload() { reloads++; } } } });
            callback({ target: owned ? setupModalElement : {} });
            assert.equal(reloads, owned ? 1 : 0); assert.equal(invalidations, owned ? 1 : 0);
        });
    }
}
