const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.resolve(__dirname,
    '../../../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-backend-map.js'), 'utf8');

function setup(fetch) {
    const events = {};
    const result = { replaceChildren(...nodes) { this.textContent = nodes.map(n => n.textContent).join(' '); } };
    const form = {
        action: 'https://host/prefix/Details?handler=BackendMap',
        elements: { kind: { value: 'event' }, key: { value: 'a & b' }, version: { value: '2' }, ownerTeam: { value: 'orders' } },
        addEventListener(name, fn) { events[name] = fn; },
        querySelector: () => result
    };
    vm.runInNewContext(source, { URL, fetch, document: { querySelector: () => form, createElement: () => ({}) } });
    return { form, result, clear: events.input, submit: () => events.submit({ preventDefault() {} }) };
}
const target = { id: 'id', key: 'a & b', version: '2', ownerTeam: 'orders' };
const context = { ...target, key: 'sales' };
const ok = entry => ({ ok: true, json: async () => entry });

test('preserves handler, encoded key and explicit context-only ownership', async () => {
    const page = setup(async url => {
        assert.equal(url.searchParams.get('handler'), 'BackendMap');
        assert.equal(url.searchParams.get('key'), target.key);
        return ok({ target, context, service: null });
    });
    await page.submit();
    assert.match(page.result.textContent, /sales.*Owned directly/);
    page.clear();
    assert.equal(page.result.textContent, '');
});

test('an old lookup cannot replace a newer ownership conflict', async () => {
    let resolve, count = 0;
    const page = setup(() => ++count === 1 ? new Promise(r => { resolve = r; }) : { status: 409 });
    const first = page.submit();
    await page.submit();
    resolve(ok({ target, context, service: null }));
    await first;
    assert.match(page.result.textContent, /ambiguous/);
});

test('rejects mismatched versions and API operations without a service', async () => {
    for (const entry of [{ target: { ...target, version: '1' }, context, service: target }, { target, context, service: null }]) {
        const page = setup(() => ok(entry));
        page.form.elements.kind.value = 'api';
        await page.submit();
        assert.match(page.result.textContent, /unavailable/);
    }
});

function editor(fetch, kind = 'command') {
    function element() {
        return {
            children: [], events: {}, value: '',
            append(...items) { this.children.push(...items); },
            addEventListener(name, handler) { this.events[name] = handler; },
            dispatchEvent() {}, setAttribute() {}
        };
    }
    const form = Object.assign(element(), { action: 'https://host/?handler=BackendMap', querySelector: element });
    const env = { URL, fetch, Event, document: { querySelector: () => form, createElement: element } };
    vm.runInNewContext(source, env);
    const grid = element(), key = element(), version = element();
    key.value = target.key;
    version.value = target.version;
    const writes = [];
    env.OrchestrationBackendMap.attach(grid, kind, key, version, '', value => writes.push(value));
    const controls = grid.children[0].children;
    controls.at(-4).children[0].value = target.ownerTeam;
    return { controls, writes, key, link: controls.at(-3).events.click, remove: controls.at(-2).events.click };
}

test('node editor stores the exact selection and unlinks explicitly', async () => {
    const entry = { target, context, service: null };
    const page = editor(async () => ok(entry));
    await page.link();
    assert.deepEqual(JSON.parse(page.writes[0]), { kind: 'command', entry });
    page.remove();
    assert.equal(page.writes[1], '');
});

test('changing a node while lookup is pending never writes the earlier identity', async () => {
    let complete;
    const page = editor(() => new Promise(resolve => { complete = resolve; }));
    const pending = page.link();
    page.key.value = 'new';
    page.key.events.input();
    complete(ok({ target, context, service: null }));
    await pending;
    assert.deepEqual(page.writes, []);
});

test('HTTP node requires an explicit matching request command', async () => {
    const api = { ...target, key: 'create', version: '3' };
    const entry = { target: api, context, service: target };
    const page = editor(async () => ok(entry), 'api');
    page.controls[0].children[0].value = api.key;
    page.controls[1].children[0].value = api.version;
    await page.link();
    entry.requestCommand = { ...target, version: '4' };
    await page.link();
    assert.deepEqual(page.writes, []);
    entry.requestCommand = target;
    await page.link();
    assert.deepEqual(JSON.parse(page.writes[0]), { kind: 'api', entry });
});
