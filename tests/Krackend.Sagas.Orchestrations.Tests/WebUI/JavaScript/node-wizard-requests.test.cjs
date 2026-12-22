const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../../../..');
const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-node-wizard-requests.js'), 'utf8');

function deferred() {
    let resolve, reject;
    const promise = new Promise((yes, no) => { resolve = yes; reject = no; });
    return { promise, resolve, reject };
}

function client(nodeId = 'node-A') {
    const window = {};
    vm.runInNewContext(source, { window });
    const response = deferred();
    const calls = [];
    let hidden = 0;
    const requests = new window.OrchestratorNodeWizardRequests({
        fetch(url, options) { calls.push({ url, options }); return response.promise; },
        createFormData(form) { return { ...form.values }; },
        readNodeId() { return nodeId; },
        showBusy() { return () => { hidden++; }; }
    });
    return {
        requests, response, calls, form: { action: '/wizard', values: { id: nodeId, name: 'saved input', __RequestVerificationToken: 'fixture' } },
        hidden: () => hidden,
        selectNode(value) { nodeId = value; },
        succeed(payload = { node: { id: nodeId || 'created-A' } }, ok = true) { response.resolve({ ok, text: async () => JSON.stringify(payload) }); }
    };
}

test('a wizard posts once with captured form data and the existing AJAX contract', async () => {
    const page = client();
    const pending = page.requests.post(page.form, 'Saving', 'Please wait');
    page.form.values.name = 'newer unsaved input';
    page.succeed();
    const payload = await pending;
    assert.equal(payload.node.id, 'node-A');
    assert.equal(page.calls.length, 1);
    assert.equal(page.calls[0].options.method, 'POST');
    assert.equal(page.calls[0].options.headers['X-Requested-With'], 'XMLHttpRequest');
    assert.equal(page.calls[0].options.body.name, 'saved input');
    assert.equal(page.calls[0].options.body.__RequestVerificationToken, 'fixture');
    assert.equal(page.hidden(), 1);
});

test('overlapping mutations are rejected before another fetch or busy overlay', async () => {
    const page = client();
    const pending = page.requests.post(page.form);
    await assert.rejects(page.requests.post(page.form), /Wait for the current node operation/);
    assert.equal(page.calls.length, 1);
    page.succeed();
    await pending;
    assert.equal(page.hidden(), 1);
});

for (const failure of [false, true]) {
    test(`an invalidated editor ignores a late ${failure ? 'network failure' : 'response'} without replay`, async () => {
        const page = client();
        const pending = page.requests.post(page.form);
        page.requests.invalidate();
        if (failure) page.response.reject(new Error('network fixture'));
        else page.succeed({ node: { id: 'node-A' }, credentialsJson: 'synthetic-confidential-canary' });
        await assert.rejects(pending, error => error.name === 'StaleWizardResponseError' && !error.message.includes('canary'));
        assert.equal(page.calls.length, 1);
        assert.equal(page.hidden(), 1);
    });
}

for (const [name, payload] of [
    ['missing node', {}], ['blank ID', { node: { id: ' ' } }], ['different node', { node: { id: 'node-B' } }]
]) {
    test(`successful HTTP with ${name} cannot advance the wizard`, async () => {
        const page = client();
        const pending = page.requests.post(page.form);
        page.succeed(payload);
        await assert.rejects(pending, /did not confirm the expected node/);
        assert.equal(page.calls.length, 1);
        assert.equal(page.hidden(), 1);
    });
}

test('creation accepts a newly confirmed nonblank node ID', async () => {
    const page = client(null);
    const pending = page.requests.post(page.form);
    page.succeed();
    assert.equal((await pending).node.id, 'created-A');
});

test('an HTTP rejection preserves the service message without retrying', async () => {
    const page = client();
    const pending = page.requests.post(page.form);
    page.succeed({ message: 'Permission denied.' }, false);
    await assert.rejects(pending, /Permission denied/);
    assert.equal(page.calls.length, 1);
    assert.equal(page.hidden(), 1);
});

test('an invalid response cannot leak its body into the error message', async () => {
    const page = client();
    const pending = page.requests.post(page.form);
    page.response.resolve({ ok: true, text: async () => '<html>synthetic-private-canary</html>' });
    await assert.rejects(pending, error => error.message.includes('invalid response') && !error.message.includes('canary'));
    assert.equal(page.hidden(), 1);
});

test('an ambiguous network failure is not retried and releases the local request guard', async () => {
    const page = client();
    const pending = page.requests.post(page.form);
    page.response.reject(new Error('network fixture'));
    await assert.rejects(pending, /network fixture/);
    assert.equal(page.calls.length, 1);
    await assert.rejects(page.requests.post(page.form), /network fixture/);
    assert.equal(page.calls.length, 2, 'only an explicit second call sends again');
    assert.equal(page.hidden(), 2);
});

test('a missing form has no transport or feedback effects', async () => {
    const page = client();
    await assert.rejects(page.requests.post(null), /not available/);
    assert.equal(page.calls.length, 0);
    assert.equal(page.hidden(), 0);
});

test('persistence capture receives the single actual posted body and confirms only its matching response', async () => {
    const page = client(); let captured, confirmations = 0;
    const pending = page.requests.post(page.form, '', '', body => {
        captured = body; return payload => { confirmations++; return payload.node.id === 'node-A'; };
    });
    assert.equal(page.requests.pending, true); assert.equal(captured, page.calls[0].options.body);
    assert.equal(confirmations, 0); page.succeed(); await pending;
    assert.equal(confirmations, 1); assert.equal(page.requests.pending, false);
});

test('a rejected persistence validator cannot turn successful HTTP into a confirmed wizard operation', async () => {
    const page = client(); const pending = page.requests.post(page.form, '', '', () => () => false);
    page.succeed(); await assert.rejects(pending, /persisted node fields were not confirmed/);
    assert.equal(page.calls.length, 1); assert.equal(page.requests.pending, false);
});

test('a capture rejection prevents transport and releases the pending guard', async () => {
    const page = client();
    await assert.rejects(page.requests.post(page.form, '', '', () => { throw new Error('Invalid scope.'); }), /Invalid scope/);
    assert.equal(page.calls.length, 0); assert.equal(page.requests.pending, false);
});

test('changing the form destination during capture cannot redirect its posted fields', async () => {
    const page = client();
    const pending = page.requests.post(page.form, '', '', () => {
        page.form.action = 'https://other.invalid/wizard'; return () => true;
    });
    assert.equal(page.calls[0].url, '/wizard'); page.succeed(); await pending;
});

test('a node identity change without explicit invalidation still rejects the previous response', async () => {
    const page = client(), pending = page.requests.post(page.form);
    page.selectNode('node-B'); page.succeed({ node: { id: 'node-A' } });
    await assert.rejects(pending, error => error.name === 'StaleWizardResponseError');
    assert.equal(page.calls.length, 1);
});

test('a declared reconciliation gate survives UI invalidation and blocks another transport', async () => {
    const page = client(); page.requests.requireReload(); page.requests.invalidate();
    assert.equal(page.requests.requiresReload, true);
    await assert.rejects(page.requests.post(page.form), /Reload this page/);
    assert.equal(page.calls.length, 0);
});
