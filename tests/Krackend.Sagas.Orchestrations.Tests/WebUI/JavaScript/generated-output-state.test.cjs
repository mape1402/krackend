const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const shell = path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js');

function editor(side, { helper = true } = {}) {
    const calls = [], updates = [];
    const identityField = side === 'CP' ? 'runtimeNodeId' : 'designNodeId';
    const form = { action: 'https://test.invalid/nodes?handler=WizardGenerateCredentials', method: 'post' };
    const output = { value: 'previous-synthetic-output' }, name = { textContent: 'Previous node' };
    const setup = { hidden: false }, dialog = { hidden: true, opens: 0, open() { this.hidden = false; this.opens++; } };
    let bodyValues = ['node-A'];
    let updateCallback = () => {};
    const window = {};
    const context = vm.createContext({ window, URL, location: { href: 'https://test.invalid/nodes' },
        currentNode: { dataset: { id: 'node-A', name: 'Node A' } }, setupModal: setup, generatedCredentialsModal: dialog,
        document: { getElementById: id => ({ setupGenerateCredentialsForm: form,
            generatedCredentialsJsonOutput: output, generatedCredentialsNodeName: name })[id] },
        setText: (id, value) => { name.textContent = value; }, setValue: (id, value) => { output.value = value; },
        updateCurrentNode: node => { updates.push(node); updateCallback(); } });
    for (const asset of ['orchestrator-node-wizard-requests.js', 'orchestrator-generated-output.js']) {
        if (!helper && asset === 'orchestrator-generated-output.js') continue;
        const file = path.join(shell, asset); if (fs.existsSync(file)) vm.runInContext(fs.readFileSync(file, 'utf8'), context);
    }
    const requests = new window.OrchestratorNodeWizardRequests({ readNodeId: () => context.currentNode?.dataset.id,
        createFormData: () => ({ getAll: field => field === identityField ? bodyValues : [] }), showBusy: () => () => {},
        fetch: (url, options) => new Promise((resolve, reject) => calls.push({ url, options, resolve, reject })) });
    context.wizardRequests = requests;
    context.wizardPersistence = { prepare() {} };
    context.postWizardForm = (selected, title, message) => requests.post(selected, title, message);
    const page = side === 'CP' ? 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml'
        : 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml';
    const source = fs.readFileSync(path.join(root, page), 'utf8');
    const functionName = side === 'CP' ? 'generateDesignCredentials' : 'generateRuntimeCredentials';
    const marker = source.includes('const generatedCredentialOutput =') ? 'const generatedCredentialOutput =' : `const ${functionName} =`;
    const start = source.indexOf(marker), end = source.indexOf(side === 'CP' ? 'const handleVerifyNext =' : 'const openDesignCredentialsModal =', start);
    assert.ok(start > 0 && end > start);
    vm.runInContext(source.slice(start, end) + `\nthis.generate = ${functionName};`, context);
    return { form, output, name, dialog, setup, calls, requests, updates,
        generate: () => context.generate(),
        respond(payload = { node: { id: 'node-A' }, credentialsJson: 'synthetic-generated-output' }, ok = true) {
            calls.at(-1).resolve({ ok, text: async () => JSON.stringify(payload) });
        },
        changeOwner() { context.currentNode = { dataset: { id: 'node-A', name: 'Replacement owner' } }; },
        recycleOwner() { context.currentNode.dataset.id = 'node-B'; },
        duringUpdate(callback) { updateCallback = callback; },
        fields(values) { bodyValues = values; }, invalidate() { requests.invalidate(); } };
}

for (const side of ['CP', 'Runtime']) {
    test(`${side} missing generated output cannot open or erase the previous displayed package`, async () => {
        const ui = editor(side); const generating = ui.generate(); ui.respond({ node: { id: 'node-A' } });
        await assert.rejects(generating, /could not be confirmed/);
        assert.equal(ui.output.value, 'previous-synthetic-output'); assert.equal(ui.dialog.opens, 0);
        assert.equal(ui.requests.requiresReload, true);
    });

    test(`${side} an uncertain generation blocks replay without exposing transport errors`, async () => {
        const ui = editor(side); const generating = ui.generate(); ui.calls[0].reject(new Error('private-generation-canary'));
        await assert.rejects(generating, error => !error.message.includes('canary') && /could not be confirmed/.test(error.message));
        assert.equal(ui.requests.requiresReload, true); await assert.rejects(ui.generate()); assert.equal(ui.calls.length, 1);
    });

    test(`${side} a complete current result displays exact output and updates only the returned node`, async () => {
        const ui = editor(side); const generating = ui.generate();
        ui.respond({ node: { id: 'node-A' }, credentialsJson: '  synthetic-generated-output  ' }); await generating;
        assert.equal(ui.output.value, '  synthetic-generated-output  '); assert.equal(ui.name.textContent, 'Node A');
        assert.equal(ui.dialog.opens, 1); assert.equal(ui.requests.requiresReload, false);
        assert.equal(ui.updates.length, 1); assert.equal(ui.updates[0].id, 'node-A');
    });

    for (const credentialsJson of ['', '  ', null, 1, {}]) {
        test(`${side} invalid generated output is unconfirmed: ${JSON.stringify(credentialsJson)}`, async () => {
            const ui = editor(side); const generating = ui.generate(); ui.respond({ node: { id: 'node-A' }, credentialsJson });
            await assert.rejects(generating, /could not be confirmed/);
            assert.equal(ui.requests.requiresReload, true); assert.equal(ui.dialog.opens, 0);
            assert.equal(ui.output.value, 'previous-synthetic-output'); assert.equal(ui.updates.length, 0);
        });
    }

    for (const change of ['changeOwner', 'recycleOwner', 'invalidate']) {
        test(`${side} ${change} cannot receive generated output or replay the request`, async () => {
            const ui = editor(side); const generating = ui.generate(); ui[change](); ui.respond();
            await assert.rejects(generating, /could not be confirmed/);
            assert.equal(ui.output.value, 'previous-synthetic-output'); assert.equal(ui.dialog.opens, 0);
            assert.equal(ui.requests.requiresReload, true); ui.invalidate(); await assert.rejects(ui.generate()); assert.equal(ui.calls.length, 1);
        });
    }

    test(`${side} closing setup during generation fences its result even without explicit invalidation`, async () => {
        const ui = editor(side); const generating = ui.generate(); ui.setup.hidden = true; ui.respond();
        await assert.rejects(generating, /could not be confirmed/); assert.equal(ui.requests.requiresReload, true);
        assert.equal(ui.dialog.opens, 0); assert.equal(ui.updates.length, 0);
    });

    test(`${side} opening older output during a request prevents replacement by the arriving result`, async () => {
        const ui = editor(side); const generating = ui.generate(); ui.dialog.open(); ui.respond();
        await assert.rejects(generating, /could not be confirmed/);
        assert.equal(ui.output.value, 'previous-synthetic-output'); assert.equal(ui.dialog.opens, 1);
    });

    test(`${side} already visible output must be closed before another generation starts`, async () => {
        const ui = editor(side); ui.dialog.open(); await assert.rejects(ui.generate(), /Close the generated output/);
        assert.equal(ui.calls.length, 0); assert.equal(ui.requests.requiresReload, false);
    });

    test(`${side} overlapping generation cannot issue a second request or invalidate the first`, async () => {
        const ui = editor(side); const generating = ui.generate(); await assert.rejects(ui.generate(), /Wait/);
        assert.equal(ui.calls.length, 1); assert.equal(ui.requests.requiresReload, false); ui.respond(); await generating;
        assert.equal(ui.dialog.opens, 1);
    });

    for (const values of [['node-B'], ['node-A', 'node-A'], [1]]) {
        test(`${side} invalid submitted node identity fails before transport: ${JSON.stringify(values)}`, async () => {
            const ui = editor(side); ui.fields(values); await assert.rejects(ui.generate(), /expected node/);
            assert.equal(ui.calls.length, 0); assert.equal(ui.requests.requiresReload, false);
        });
    }

    for (const action of ['https://other.invalid/nodes?handler=WizardGenerateCredentials', 'https://test.invalid/nodes?handler=Other']) {
        test(`${side} a changed generation destination fails before transport: ${action}`, async () => {
            const ui = editor(side); ui.form.action = action; await assert.rejects(ui.generate(), /expected generation form/);
            assert.equal(ui.calls.length, 0); assert.equal(ui.requests.requiresReload, false);
        });
    }

    test(`${side} a failed HTTP response cannot confirm valid-looking generated output`, async () => {
        const ui = editor(side); const generating = ui.generate();
        ui.respond({ node: { id: 'node-A' }, credentialsJson: 'synthetic-value', message: 'private-response-canary' }, false);
        await assert.rejects(generating, error => /could not be confirmed/.test(error.message) && !error.message.includes('canary'));
        assert.equal(ui.requests.requiresReload, true); assert.equal(ui.dialog.opens, 0);
    });

    test(`${side} a different projected node cannot receive output`, async () => {
        const ui = editor(side); const generating = ui.generate(); ui.respond({ node: { id: 'node-B' }, credentialsJson: 'synthetic-value' });
        await assert.rejects(generating, /could not be confirmed/); assert.equal(ui.requests.requiresReload, true);
        assert.equal(ui.updates.length, 0); assert.equal(ui.dialog.opens, 0);
    });

    test(`${side} unavailable shared generation assets fail before any request`, () => {
        const ui = editor(side, { helper: false }); assert.throws(() => ui.generate(), /unavailable/);
        assert.equal(ui.calls.length, 0); assert.equal(ui.output.value, 'previous-synthetic-output');
    });

    test(`${side} metadata refresh callbacks cannot reenter generation before presentation finishes`, async () => {
        const ui = editor(side); let retry;
        ui.duringUpdate(() => { retry = ui.generate(); retry.catch(() => {}); });
        const generating = ui.generate(); ui.respond(); await generating;
        assert.equal(ui.calls.length, 1); await assert.rejects(retry, /Wait/);
        assert.equal(ui.dialog.opens, 1);
    });

    test(`${side} metadata refresh changing the owner fences presentation of the generated package`, async () => {
        const ui = editor(side); ui.duringUpdate(() => ui.changeOwner());
        const generating = ui.generate(); ui.respond(); await assert.rejects(generating, /could not be confirmed/);
        assert.equal(ui.dialog.opens, 0); assert.equal(ui.output.value, 'previous-synthetic-output');
        assert.equal(ui.requests.requiresReload, true);
    });
}
