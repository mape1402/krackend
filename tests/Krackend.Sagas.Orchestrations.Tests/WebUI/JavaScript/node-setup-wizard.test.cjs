const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../../../..');
const cases = [
    ['control plane', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml', 'runtimeNodeSetupWizard'],
    ['runtime', 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml', 'designNodeSetupWizard']
];

function setupWizard(file, wizardId, saved) {
    const source = fs.readFileSync(path.join(root, file), 'utf8');
    const start = source.indexOf('const showSetupStep = step => {');
    const end = source.indexOf('const moveSetup = direction => {', start);
    assert.ok(start >= 0 && end > start, 'wizard step handler exists');
    const steps = ['basic', 'policy', 'runtimeCredentials', 'designCredentials', 'verify'];
    const items = steps.map(id => ({ dataset: { zStepId: id } }));
    const panels = steps.map(id => ({ dataset: { setupStep: id }, classList: { toggle() {} } }));
    const back = {};
    const next = {};
    let snapshot;
    const context = {
        setupSequence: steps.slice(0, 4), setupStep: 'basic', currentNode: saved ? { dataset: { id: 'node' } } : null,
        document: {
            querySelectorAll(selector) { return selector.includes('data-z-wizard-step') ? items : panels; },
            getElementById(id) { return id === 'setupBackButton' ? back : next; }
        },
        window: { ZoorceWizards: { get(id) { assert.equal(id, wizardId); return { applySnapshot(value) { snapshot = value; } }; } } }
    };
    vm.runInNewContext(`${source.slice(start, end)}; this.showStep = showSetupStep;`, context);
    return { show: context.showStep, get snapshot() { return snapshot; }, back, next };
}

function finishWizard(file, nodeType, dirty = false) {
    const source = fs.readFileSync(path.join(root, file), 'utf8');
    const readBlock = (first, next) => {
        const start = source.indexOf(first);
        const end = source.indexOf(next, start);
        assert.ok(start >= 0 && end > start, `wizard controller block ${first} exists`);
        return source.slice(start, end);
    };
    const isRuntimeNode = nodeType === 'runtime node';
    const partial = file.replace('Index.cshtml', isRuntimeNode ? '_RuntimeNodeSetup.cshtml' : '_DesignNodeSetup.cshtml');
    const markup = fs.readFileSync(path.join(root, partial), 'utf8');
    assert.match(markup, /<form[^>]*asp-page-handler="WizardSetStatus"[^>]*id="setupStatusForm"/);
    const status = markup.match(/<input[^>]*id="setupStatusValue"[^>]*value="([^"]+)"/);
    assert.ok(status, 'the status form carries the target status');
    const statusForm = { id: 'setupStatusForm', status: status[1] };
    const node = { isConnected: true, dataset: {
        id: 'pending-node', status: 'Pending', distributionMode: 'HybridSync',
        inboundCredentialStatus: 'Active', outboundCredentialStatus: 'Active',
        endpointBaseUri: 'https://node.example.test', remoteRuntimeNodeId: 'remote-runtime-node'
    } };
    const events = [];
    let answer;
    let click;
    let onClose;
    const confirmation = new Promise(resolve => { answer = resolve; });
    const setupModal = {
        hidden: false,
        dirty,
        hasUnsavedChanges() { return this.dirty; },
        addEventListener(type, listener) { assert.equal(type, 'zoorce:dialog:close'); onClose = listener; },
        async close() { events.push('close'); this.hidden = true; onClose({ target: this }); return true; }
    };
    const context = {
        node, setupModal, setupModalElement: setupModal,
        wizardRequests: { invalidate() {} }, wizardPersistence: { requiresReload: false },
        document: {
            querySelector: () => null,
            getElementById(id) {
                if (id === 'setupStatusForm') return statusForm;
                assert.equal(id, 'setupNextButton');
                return { addEventListener(type, listener) { assert.equal(type, 'click'); click = listener; } };
            }
        },
        window: { OrchestratorMessages: { confirm(options) {
            events.push(['confirm', options.title, options.confirmText]);
            return confirmation;
        } } },
        async postWizardForm(form) {
            assert.equal(form, statusForm);
            events.push(['post', form.id, form.status]);
            return { node: { ...node.dataset, status: 'Enabled' } };
        },
        updateCurrentNode(data) { Object.assign(node.dataset, data); },
        async showWizardError(error) { events.push(['error', error.message]); }
    };
    const clickBinding = "document.getElementById('setupNextButton')?.addEventListener('click', handleNext);";
    assert.ok(source.includes(clickBinding));
    vm.runInNewContext([
        readBlock('let currentNode = null;', isRuntimeNode ? 'const sequences =' : 'const baseSequences ='),
        "currentNode = node; setupStep = 'designCredentials'; setupSequence = ['basic', 'policy', 'runtimeCredentials', 'designCredentials'];",
        isRuntimeNode
            ? readBlock('const getSelectedMode =', 'const applyCredentialVisibility =')
            : readBlock('const isDesignPushMode =', 'const wizardRequests ='),
        readBlock("setupModalElement?.addEventListener('zoorce:dialog:close'", isRuntimeNode ? 'const notify =' : 'const showWizardError ='),
        readBlock('const moveSetup =', 'const handleBasicNext ='),
        readBlock('const handleRuntimeCredentialsNext =', isRuntimeNode ? 'const generateDesignCredentials =' : 'const generateRuntimeCredentials ='),
        readBlock('const handleNext =', isRuntimeNode ? "document.addEventListener('click'" : "document.querySelectorAll('.js-open-design-node-setup')"),
        clickBinding
    ].join('\n'), context);
    return { click, answer, events, node, setupModal };
}

for (const [name, file, wizardId] of cases) {
    test(`${name}: unsaved nodes cannot navigate beyond basic data`, () => {
        const wizard = setupWizard(file, wizardId, false);
        wizard.show('basic');
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'basic').state, 'Active');
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'policy').isNavigable, false);
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'verify').state, 'Disabled');
        assert.equal(wizard.back.disabled, true);
    });

    test(`${name}: saved nodes show the active step and final action`, () => {
        const wizard = setupWizard(file, wizardId, true);
        wizard.show('designCredentials');
        assert.equal(wizard.snapshot.currentStepId, 'designCredentials');
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'basic').state, 'Completed');
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'designCredentials').state, 'Active');
        assert.equal(wizard.snapshot.steps.find(step => step.id === 'policy').isNavigable, true);
        assert.equal(wizard.next.textContent, 'Finish');
        assert.equal(wizard.back.disabled, false);
    });

    test(`${name}: unavailable steps fall back to basic data`, () => {
        const wizard = setupWizard(file, wizardId, true);
        wizard.show('verify');
        assert.equal(wizard.snapshot.currentStepId, 'basic');
        assert.equal(wizard.next.textContent, 'Next');
    });

    const nodeType = name === 'control plane' ? 'runtime node' : 'design node';
    for (const accepted of [false, true]) {
        test(`${name}: Finish ${accepted ? 'enables and closes after consent' : 'keeps the node pending and the wizard open after cancellation'}`, async () => {
            const page = finishWizard(file, nodeType);
            const finishing = page.click();
            const prompt = ['confirm', `Enable ${nodeType}?`, 'Enable'];
            assert.deepEqual(page.events, [prompt]);
            await page.click();
            assert.deepEqual(page.events, [prompt], 'repeated Finish does not queue another prompt');
            assert.equal(page.node.dataset.status, 'Pending');
            assert.equal(page.setupModal.hidden, false);

            page.answer(accepted);
            await finishing;
            assert.deepEqual(page.events, accepted ? [prompt, ['post', 'setupStatusForm', 'Enabled'], 'close'] : [prompt]);
            assert.equal(page.node.dataset.status, accepted ? 'Enabled' : 'Pending');
            assert.equal(page.setupModal.hidden, accepted);
        });
    }

    test(`${name}: Finish rejects dirty state before prompting for activation`, async () => {
        const page = finishWizard(file, nodeType, true);
        await page.click();
        assert.deepEqual(page.events, [['error', 'Save the remaining node edits before finishing the setup.']]);
        assert.equal(page.node.dataset.status, 'Pending');
        assert.equal(page.setupModal.hidden, false);
    });

    test(`${name}: Finish rechecks for edits while activation confirmation is open`, async () => {
        const page = finishWizard(file, nodeType);
        const finishing = page.click();
        page.setupModal.dirty = true;
        page.answer(true);
        await finishing;
        assert.deepEqual(page.events, [
            ['confirm', `Enable ${nodeType}?`, 'Enable'],
            ['error', 'Save the remaining node edits before finishing the setup.']
        ]);
        assert.equal(page.node.dataset.status, 'Pending');
        assert.equal(page.setupModal.hidden, false);
    });

    test(`${name}: a closed and reopened wizard cannot reuse the previous activation prompt`, async () => {
        const page = finishWizard(file, nodeType);
        const finishing = page.click();
        await page.setupModal.close();
        page.setupModal.hidden = false;
        page.answer(true);
        await finishing;
        assert.deepEqual(page.events, [['confirm', `Enable ${nodeType}?`, 'Enable'], 'close']);
        assert.equal(page.node.dataset.status, 'Pending');
        assert.equal(page.setupModal.hidden, false);
    });
}
