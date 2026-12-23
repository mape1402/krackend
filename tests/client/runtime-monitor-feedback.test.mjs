import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const shared = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js', import.meta.url), 'utf8');
const script = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.Runtime.WebUI/wwwroot/js/orchestrator-runtime-ag-grid.js', import.meta.url), 'utf8');

function createMonitor(available = true) {
    const requests = [], callbacks = [], nodes = new Map(), timers = new Map(), windowHandlers = new Map(), rowNodes = new Map();
    let timerId = 0, datasource, destroyed = false, cacheRefreshes = 0;
    const rowCounts = [];
    const element = () => ({ value: '', textContent: '', hidden: false, dataset: {}, attributes: new Map(), handlers: new Map(),
        classList: { toggle() {} }, setAttribute(key, value) { this.attributes.set(key, value); },
        addEventListener(name, callback) { this.handlers.set(name, callback); }, fire(name) { return this.handlers.get(name)?.(); }, querySelector: () => null });
    const get = selector => { if (!nodes.has(selector)) nodes.set(selector, element()); return nodes.get(selector); };
    const running = element(); running.dataset.statusGroup = 'running';
    const hour = element(); hour.dataset.runtimeScopeValue = '1';
    const root = { dataset: { source: '/instances', countsSource: '/counts', activitySource: '/activity' }, querySelector: get,
        querySelectorAll: selector => selector === '[data-status-group]' ? [running] : selector === '[data-runtime-scope-value]' ? [hour] : [] };
    const viewport = { scrollTop: 100 };
    get('#instancesGrid').querySelector = selector => selector === '.ag-body-vertical-scroll-viewport' ? viewport : null;
    const agGrid = { themeQuartz: { withParams: () => ({}) }, createGrid(host, options) {
        datasource = options.datasource;
        return { setGridOption(name, value) { if (name === 'datasource') datasource = value; },
            getRowNode: id => rowNodes.get(id), setRowCount: value => rowCounts.push(value), refreshInfiniteCache: () => cacheRefreshes++,
            isDestroyed: () => destroyed, destroy() { destroyed = true; }, sizeColumnsToFit() {}, resetRowHeights() {} };
    } };
    const window = { agGrid: available ? agGrid : null,
        KrackendInstanceInspector: { create: () => ({ close() {}, open() {}, update() {} }) },
        addEventListener: (name, callback) => windowHandlers.set(name, callback) };
    const context = vm.createContext({ window, agGrid, URL, AbortController, location: { href: 'https://test.invalid/instances' },
        document: { readyState: 'loading', documentElement: {}, addEventListener() {}, querySelector: selector => selector === '[data-runtime-catalog]' ? root : null },
        getComputedStyle: () => ({ getPropertyValue: () => '' }), MutationObserver: class { observe() {} disconnect() {} },
        fetch(url, options) {
            if (url.pathname === '/counts' || url.pathname === '/activity') return Promise.resolve({ ok: true, json: async () => ({}) });
            return new Promise((resolve, reject) => requests.push({ url, options, resolve, reject }));
        },
        setTimeout(callback, delay) { const id = ++timerId; timers.set(id, { callback, delay }); return id; }, clearTimeout: id => timers.delete(id) });
    vm.runInContext(shared, context); vm.runInContext(script, context);
    return {
        requests, callbacks, get, rowCounts, viewport,
        get cacheRefreshes() { return cacheRefreshes; }, get destroyed() { return destroyed; },
        load(startRow = 0, endRow = 25) {
            const record = { rows: null, failed: 0, total: null }; callbacks.push(record);
            return datasource.getRows({ startRow, endRow, failCallback() { record.failed++; }, successCallback(rows, total) {
                record.rows = rows; record.total = total;
                for (const row of rows) rowNodes.set(String(row.id), { data: row, setData(data) { this.data = data; } });
            } });
        },
        resolve(index, items = [], totalCount = items.length, hasMore = false) { requests[index].resolve({ ok: true, json: async () => ({ items, totalCount, hasMore }) }); },
        search(value) { get('[data-instance-search]').value = value; get('[data-instance-search]').fire('input'); },
        run(delay) { const jobs = [...timers].filter(([, job]) => job.delay === delay); for (const [id, job] of jobs) { timers.delete(id); job.callback(); } },
        live(id = 'live') { windowHandlers.get('krackend:instances-changed')({ detail: { event: {
            id: `event-${id}`, orchestrationInstanceId: id, transitionType: 'InstanceStarted', instanceStatus: 'Running',
            startedOnUtc: new Date(Date.now() + 1000).toISOString(), orchestrationDefinitionKey: 'example' } } }); },
        statusFilter: () => running.fire('click'), timeRange: () => hour.fire('click'),
        close: () => windowHandlers.get('pagehide')({ persisted: false }),
        get message() { return get('[data-runtime-grid-message]').textContent; },
        get busy() { return get('[data-runtime-grid-region]').attributes.get('aria-busy'); },
        get progress() { return get('[data-runtime-grid-loading]'); }
    };
}

test('monitor grid has initial progress and distinguishes the empty selected period', async () => {
    const page = createMonitor(); assert.equal(page.busy, 'true'); assert.equal(page.progress.hidden, false);
    const load = page.load(); page.resolve(0); await load;
    assert.equal(page.message, 'No instances in the selected period.'); assert.equal(page.progress.hidden, true);
});

test('search immediately invalidates an older block and retains replacement progress', async () => {
    const page = createMonitor(); const old = page.load(); page.search('latest');
    assert.equal(page.requests[0].options.signal.aborted, true); assert.equal(page.message, 'Searching…');
    page.run(300); const current = page.load(); page.resolve(0, [{ id: 'old' }]); await old;
    assert.equal(page.callbacks[0].rows, null); assert.equal(page.progress.hidden, false);
    page.resolve(1); await current; assert.equal(page.message, 'No instances match these filters.');
});

test('snapshot page requests keep their frozen time boundary and ordering', async () => {
    const page = createMonitor();
    const first = page.load(); const boundary = page.requests[0].url.searchParams.get('startedBefore');
    page.resolve(0, Array.from({ length: 25 }, (_, id) => ({ id: `old-${id}` })), 50, true); await first;
    const next = page.load(25, 50);
    assert.equal(page.requests[1].url.searchParams.get('startedBefore'), boundary);
    assert.equal(page.requests[1].url.searchParams.get('page'), '2');
    page.resolve(1, Array.from({ length: 25 }, (_, id) => ({ id: `old-${id + 25}` })), 50); await next;
    assert.equal(page.callbacks[1].rows[0].id, 'old-25'); assert.equal(page.callbacks[1].total, 50);
});

test('cached snapshot blocks do not refetch or leave progress running', async () => {
    const page = createMonitor(); const first = page.load(0, 1); page.resolve(0, [{ id: 'old' }]); await first;
    await page.load(0, 1);
    assert.equal(page.requests.length, 1); assert.equal(page.callbacks[1].rows[0].id, 'old'); assert.equal(page.busy, 'false');
});

test('a live append preserves snapshot ordering, total and scroll offset', async () => {
    const page = createMonitor(); const initial = page.load(0, 1); page.resolve(0, [{ id: 'old' }]); await initial;
    page.live(); page.run(120);
    assert.deepEqual(page.rowCounts, [2]); assert.equal(page.viewport.scrollTop, 145); assert.equal(page.progress.hidden, false);
    await page.load(0, 2);
    assert.deepEqual(Array.from(page.callbacks[1].rows, row => row.id), ['live', 'old']);
    assert.equal(page.callbacks[1].total, 2); assert.equal(page.requests.length, 1); assert.equal(page.busy, 'false');
    page.live(); page.run(120); assert.equal(page.cacheRefreshes, 1);
});

test('a live append during the initial snapshot is reloaded instead of showing false empty rows', async () => {
    const page = createMonitor(); const initial = page.load(0, 1);
    page.live(); page.run(120); page.resolve(0); await initial;
    assert.equal(page.callbacks[0].rows, null); assert.equal(page.callbacks[0].failed, 1); assert.equal(page.cacheRefreshes, 1);
    assert.equal(page.progress.hidden, false);
    await page.load(0, 1);
    assert.equal(page.callbacks[1].rows[0].id, 'live'); assert.equal(page.callbacks[1].total, 1); assert.equal(page.message, '');
});

test('status and time filters retain their query contract', async () => {
    const page = createMonitor(); page.statusFilter(); page.timeRange();
    const load = page.load(); const query = page.requests[0].url.searchParams;
    assert.equal(query.get('statusGroup'), 'running');
    assert.equal(new Date(query.get('startedBefore')) - new Date(query.get('startedFrom')), 3600000);
    page.resolve(0); await load; assert.equal(page.message, 'No instances match these filters.');
});

test('late stale failures do not overwrite a newer successful query', async () => {
    const page = createMonitor(); const old = page.load(); page.search('latest'); page.run(300);
    const current = page.load(); page.resolve(1); await current;
    page.requests[0].reject(new Error('old network failure')); await old;
    assert.equal(page.message, 'No instances match these filters.'); assert.equal(page.progress.hidden, true);
});

test('failed monitor blocks expose one error and stop progress', async () => {
    const page = createMonitor(); const load = page.load(); page.requests[0].reject(new Error('offline')); await load;
    assert.equal(page.message, 'Unable to load instances. Try refreshing again.'); assert.equal(page.busy, 'false');
    assert.equal(page.get('[data-runtime-loaded-copy]').textContent, '');
});

for (const reason of [Object.assign(new Error('timeout'), { name: 'AbortError' }), null, 'offline']) {
    test(`current monitor failures stay visible for ${String(reason)}`, async () => {
        const page = createMonitor(); const load = page.load();
        page.requests[0].reject(reason); await load;
        assert.equal(page.message, 'Unable to load instances. Try refreshing again.');
        assert.equal(page.busy, 'false'); assert.equal(page.progress.hidden, true);
        assert.equal(page.callbacks[0].failed, 1);
    });
}

test('disposed monitor ignores late snapshot responses and callbacks', async () => {
    const page = createMonitor(); const load = page.load(); page.close(); page.resolve(0); await load;
    assert.equal(page.destroyed, true); assert.equal(page.callbacks[0].rows, null); assert.equal(page.callbacks[0].failed, 0);
});

test('missing monitor engine stops the indicator and reports initialization failure', () => {
    const page = createMonitor(false);
    assert.equal(page.message, 'The instance grid could not load.'); assert.equal(page.progress.hidden, true); assert.equal(page.busy, 'false');
});
