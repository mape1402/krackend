const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const source = fs.readFileSync(path.resolve(__dirname,
    '../../../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-version-properties-requests.js'), 'utf8');

function client() {
    const window = {}, calls = [];
    vm.runInNewContext(source, { window });
    const requests = new window.OrchestratorVersionPropertiesRequests({ orchestrationId: 'orchestration-one',
        createAbortController: () => new AbortController(),
        fetch(url, options) {
            let resolve, reject;
            const result = new Promise((yes, no) => { resolve = yes; reject = no; });
            calls.push({ url, options, resolve, reject });
            return result;
        } });
    return { requests, calls,
        respond(index, payload, ok = true) { calls[index].resolve({ ok, json: async () => payload }); },
        async open(id = 'version-one', status = 'Draft') {
            const pending = requests.load(id, '/properties');
            this.respond(calls.length - 1, { id, status });
            return pending;
        },
        save(payload = {}) { return requests.save('version-one', '/save', {
            orchestrationId: 'orchestration-one', versionId: 'version-one', versionLabel: 'Submitted label', ...payload
        }, { RequestVerificationToken: 'fixture-only' }); }
    };
}

test('authoritative load retains the expected version and outbound read contract', async () => {
    const page = client();
    const item = await page.open();
    assert.equal(item.id, 'version-one');
    assert.equal(page.requests.ready, true);
    assert.equal(page.calls[0].options.credentials, 'same-origin');
    assert.equal(page.calls[0].options.cache, 'no-store');
    assert.equal(page.calls[0].options.signal.aborted, false);
});

test('a second open cannot overlap an in-flight load', async () => {
    const page = client(), pending = page.requests.load('version-one', '/properties');
    assert.equal(await page.requests.load('version-two', '/properties'), null);
    assert.equal(page.calls.length, 1);
    page.respond(0, { id: 'version-one', status: 'Draft' }); await pending;
});

test('a ready editor cannot be replaced by another open', async () => {
    const page = client(); await page.open();
    assert.equal(await page.requests.load('version-two', '/properties'), null);
    assert.equal(page.calls.length, 1);
});

for (const failure of [false, true]) {
    test(`a closed read cannot ${failure ? 'publish an old error' : 'reopen over a newer editor'}`, async () => {
        const page = client(), old = page.requests.load('version-one', '/properties');
        assert.equal(page.requests.close(), true);
        assert.equal(page.calls[0].options.signal.aborted, true);
        await page.open('version-two');
        if (failure) page.calls[0].reject(new Error('obsolete transport detail'));
        else page.respond(0, { id: 'version-one', status: 'Draft' });
        assert.equal(await old, null);
        assert.equal(page.requests.ready, true);
    });
}

for (const payload of [{}, { id: 'version-other', message: 'untrusted detail' }]) {
    test(`a load without the expected identity is rejected: ${JSON.stringify(payload)}`, async () => {
        const page = client(), pending = page.requests.load('version-one', '/properties');
        page.respond(0, payload);
        await assert.rejects(pending, error => /expected version/.test(error.message) && !error.message.includes('untrusted'));
        assert.equal(page.requests.ready, false);
    });
}

test('a denied read reports fixed copy rather than its response body', async () => {
    const page = client(), pending = page.requests.load('version-one', '/properties');
    page.respond(0, { message: 'untrusted detail' }, false);
    await assert.rejects(pending, /expected version properties could not be loaded/);
});

test('invalid read JSON cannot create a ready editor', async () => {
    const page = client(), pending = page.requests.load('version-one', '/properties');
    page.calls[0].resolve({ ok: true, json: async () => { throw new Error('untrusted parser detail'); } });
    await assert.rejects(pending, error => /expected version/.test(error.message) && !error.message.includes('parser detail'));
    assert.equal(page.requests.ready, false);
});

test('a read-only authoritative version cannot be submitted', async () => {
    const page = client(); await page.open('version-one', 'Deployed');
    await assert.rejects(page.save(), /reload the version editor/);
    assert.equal(page.calls.length, 1);
});

test('a write captures submitted values and requires the matching acknowledgement', async () => {
    const page = client(); await page.open();
    const values = { orchestrationId: 'orchestration-one', versionId: 'version-one', versionLabel: 'Submitted label' };
    const saving = page.requests.save('version-one', '/save', values, { RequestVerificationToken: 'fixture-only' });
    values.versionLabel = 'Newer edit';
    assert.equal(JSON.parse(page.calls[1].options.body).versionLabel, 'Submitted label');
    assert.equal(page.calls[1].options.headers.RequestVerificationToken, 'fixture-only');
    assert.equal(page.calls[1].options.headers['Content-Type'], 'application/json');
    page.respond(1, { success: true, versionId: 'version-one' });
    assert.equal(await saving, true);
    assert.equal(page.requests.ready, true);
});

test('a pending write blocks close, replacement and duplicate submissions', async () => {
    const page = client(); await page.open();
    const saving = page.save();
    assert.equal(page.requests.close(), false);
    assert.equal(await page.requests.load('version-two', '/properties'), null);
    await assert.rejects(page.save(), /reload the version editor/);
    assert.equal(page.calls.length, 2);
    page.respond(1, { success: true, versionId: 'version-one' }); await saving;
    assert.equal(page.requests.close(), true);
});

for (const acknowledgement of [{ success: false, versionId: 'version-one' }, { success: true }, { success: true, versionId: 'other' }]) {
    test(`an unconfirmed acknowledgement blocks replay: ${JSON.stringify(acknowledgement)}`, async () => {
        const page = client(); await page.open();
        const saving = page.save(); page.respond(1, acknowledgement);
        await assert.rejects(saving, /save could not be confirmed/);
        await assert.rejects(page.save(), /reload the version editor/);
        assert.equal(page.calls.length, 2);
        assert.equal(page.requests.ready, false);
    });
}

test('an ambiguous network failure requires authoritative reload before another write', async () => {
    const page = client(); await page.open();
    const saving = page.save(); page.calls[1].reject(new Error('transport detail'));
    await assert.rejects(saving, error => /reload this version/.test(error.message) && !error.message.includes('transport detail'));
    assert.equal(page.requests.ready, false);
    assert.equal(page.requests.close(), true);
    await page.open();
    assert.equal(page.requests.ready, true);
    assert.equal(page.calls.length, 3);
});

for (const failure of ['HTTP rejection', 'invalid JSON']) {
    test(`${failure} cannot confirm a write or permit replay`, async () => {
        const page = client(); await page.open();
        const saving = page.save();
        page.calls[1].resolve({ ok: failure !== 'HTTP rejection', json: async () => { throw new Error('untrusted response detail'); } });
        await assert.rejects(saving, error => /save could not be confirmed/.test(error.message) && !error.message.includes('untrusted'));
        await assert.rejects(page.save(), /reload the version editor/);
        assert.equal(page.calls.length, 2);
    });
}

for (const payload of [{ versionId: 'other' }, { orchestrationId: 'other' }]) {
    test(`cross-editor write scope is rejected before transport: ${JSON.stringify(payload)}`, async () => {
        const page = client(); await page.open();
        await assert.rejects(page.save(payload), /reload the version editor/);
        assert.equal(page.calls.length, 1);
    });
}

test('an empty version identity is rejected before a read', async () => {
    const page = client();
    await assert.rejects(page.requests.load(' ', '/properties'), /version identity/);
    assert.equal(page.calls.length, 0);
});
