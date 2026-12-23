import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const shared = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js', import.meta.url), 'utf8');
const script = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.Runtime.WebUI/wwwroot/js/orchestrator-runtime-history-ag-grid.js', import.meta.url), 'utf8');

function createHistory(available = true) {
    const pending = [], callbacks = [], nodes = new Map(), timers = new Map(), windowHandlers = new Map();
    let nextTimer = 0, datasource, resets = 0, destroyed = false;
    const element = () => ({ value: '', textContent: '', hidden: false, attributes: new Map(), handlers: new Map(),
        setAttribute(key, value) { this.attributes.set(key, value); }, removeAttribute(key) { this.attributes.delete(key); },
        addEventListener(name, callback) { this.handlers.set(name, callback); },
        fire(name) { return this.handlers.get(name)?.({ preventDefault() {} }); } });
    const get = selector => { if (!nodes.has(selector)) nodes.set(selector, element()); return nodes.get(selector); };
    get('[data-history-from]').value = '2026-12-01';
    const root = { ...element(), dataset: { source: '/instances', defaultFrom: '2026-12-01' }, querySelector: get };
    const agGrid = { themeQuartz: { withParams: () => ({}) }, createGrid(host, options) {
        datasource = options.datasource;
        return { setGridOption(name, value) { if (name === 'datasource') { datasource = value; resets++; } }, destroy() { destroyed = true; } };
    } };
    const window = { agGrid: available ? agGrid : null, KrackendInstanceInspector: { create: () => ({ close() {}, open() {} }) },
        addEventListener: (name, callback) => windowHandlers.set(name, callback) };
    const context = vm.createContext({ window, agGrid, URL, AbortController,
        location: { href: 'https://test.invalid/history' }, getComputedStyle: () => ({ getPropertyValue: () => '' }),
        document: { readyState: 'loading', documentElement: {}, querySelector: selector => selector === '[data-instance-history]' ? root : null, addEventListener() {} },
        MutationObserver: class { observe() {} disconnect() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout(callback) { const id = ++nextTimer; timers.set(id, callback); return id; }, clearTimeout: id => timers.delete(id) });
    vm.runInContext(shared, context); vm.runInContext(script, context);
    return {
        pending, callbacks, root, get,
        get resets() { return resets; }, get destroyed() { return destroyed; },
        load(startRow = 0) {
            const record = { rows: null, failed: 0 }; callbacks.push(record);
            return datasource.getRows({ startRow, successCallback(rows) { record.rows = rows; }, failCallback() { record.failed++; } });
        },
        resolve(index, items = [], hasMore = false) { pending[index].resolve({ ok: true, json: async () => ({ items, hasMore }) }); },
        search(value) { get('[data-history-search]').value = value; get('[data-history-search]').fire('input'); },
        debounce() { const jobs = [...timers.values()]; timers.clear(); jobs.forEach(job => job()); },
        submit: () => get('[data-history-filters]').fire('submit'),
        close: () => windowHandlers.get('pagehide')({ persisted: false }),
        get message() { return get('[data-history-message]').textContent; },
        get busy() { return root.attributes.get('aria-busy'); },
        get progress() { return get('[data-history-loading]'); }
    };
}

test('history shows progress until it can identify an empty selected period', async () => {
    const page = createHistory();
    assert.equal(page.busy, 'true'); assert.equal(page.progress.hidden, false);
    const load = page.load(); page.resolve(0); await load;
    assert.equal(page.message, 'No instances in the selected period.');
    assert.equal(page.busy, 'false'); assert.equal(page.progress.hidden, true);
});

test('history search immediately fences stale responses during debounce', async () => {
    const page = createHistory();
    const old = page.load(); page.search('latest');
    assert.equal(page.pending[0].options.signal.aborted, true);
    assert.equal(page.message, 'Searching…');
    page.resolve(0, [{ id: 'old' }]); await old;
    assert.equal(page.callbacks[0].rows, null);
    assert.equal(page.progress.hidden, false);
    page.debounce(); const current = page.load(); page.resolve(1); await current;
    assert.equal(page.message, 'No instances match these filters.');
});

test('history retains version completeness notes with filtered empty feedback', async () => {
    const page = createHistory();
    page.get('[data-history-version]').value = '2.0'; page.submit();
    const load = page.load();
    assert.equal(page.pending[0].url.searchParams.get('orchestrationVersion'), '2.0');
    page.resolve(0); await load;
    assert.equal(page.message, 'No instances match these filters. Instances without a recorded version cannot match the version filter.');
});

test('invalid date range does not replace the active datasource', () => {
    const page = createHistory();
    page.get('[data-history-from]').value = '2026-12-10'; page.get('[data-history-through]').value = '2026-12-01';
    page.submit();
    assert.equal(page.resets, 0);
    assert.equal(page.get('[data-history-error]').hidden, false);
    assert.equal(page.get('[data-history-from]').attributes.get('aria-invalid'), 'true');
});

test('the last supported date does not overflow the exclusive end boundary', async () => {
    const page = createHistory(); page.get('[data-history-through]').value = '9999-12-31'; page.submit();
    const load = page.load();
    assert.equal(page.pending[0].url.searchParams.has('startedBefore'), false);
    page.resolve(0); await load;
});

test('an empty last block does not claim already loaded history is empty', async () => {
    const page = createHistory();
    const first = page.load(); page.resolve(0, [{ id: 'one' }], true); await first;
    const last = page.load(25); page.resolve(1); await last;
    assert.equal(page.message, ''); assert.equal(page.progress.hidden, true);
});

test('history errors clear progress without claiming an empty result', async () => {
    const page = createHistory(); const load = page.load();
    page.pending[0].reject(new Error('offline')); await load;
    assert.equal(page.message, 'Unable to load history. Try applying the filters again.');
    assert.equal(page.progress.hidden, true); assert.equal(page.busy, 'false');
});

for (const reason of [Object.assign(new Error('timeout'), { name: 'AbortError' }), null, 'offline']) {
    test(`current history failures stay visible for ${String(reason)}`, async () => {
        const page = createHistory(); const load = page.load();
        page.pending[0].reject(reason); await load;
        assert.equal(page.message, 'Unable to load history. Try applying the filters again.');
        assert.equal(page.progress.hidden, true); assert.equal(page.busy, 'false');
        assert.equal(page.callbacks[0].failed, 1);
    });
}

test('current pending blocks keep progress visible after another block settles', async () => {
    const page = createHistory(); const first = page.load(); const second = page.load(25);
    page.resolve(0, [{ id: 'one' }]); await first;
    assert.equal(page.progress.hidden, false); assert.equal(page.busy, 'true');
    page.resolve(1, [{ id: 'two' }]); await second;
    assert.equal(page.progress.hidden, true);
});

test('disposed history ignores late responses without invoking destroyed callbacks', async () => {
    const page = createHistory(); const load = page.load(); page.close(); page.resolve(0); await load;
    assert.equal(page.destroyed, true); assert.equal(page.callbacks[0].rows, null); assert.equal(page.callbacks[0].failed, 0);
});

test('missing history engine reports initialization failure and stops progress', () => {
    const page = createHistory(false);
    assert.equal(page.message, 'The history grid could not load.');
    assert.equal(page.progress.hidden, true); assert.equal(page.busy, 'false');
});
