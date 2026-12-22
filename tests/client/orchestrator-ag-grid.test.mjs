import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const script = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-ag-grid.js', import.meta.url), 'utf8');

function createGrid(configuration = {}, available = true) {
    const pending = [], callbacks = [], timers = new Map(), handlers = new Map(), attributes = new Map(), counts = [];
    let timerId = 0, datasource, gridOptions, destroyed = false, resets = 0, datasourceResets = 0;
    const status = { textContent: '' }, progress = { hidden: false };
    const search = { value: '', addEventListener(name, callback) { handlers.set(name, callback); } };
    const config = { binding: { source: '/catalog' }, columns: [], ...configuration };
    const nodes = { '[data-grid-host]': {}, '[data-grid-search]': search, '[data-grid-state]': status, '[data-grid-loading]': progress,
        '[data-krackend-grid-config]': { textContent: JSON.stringify(config) } };
    const root = { querySelector: selector => nodes[selector] ?? null, addEventListener() {},
        setAttribute: (key, value) => attributes.set(key, value) };
    const agGrid = { themeQuartz: { withParams: () => ({}) }, createGrid(host, options) {
        gridOptions = options;
        datasource = options.datasource;
        return { setGridOption(name, value) { if (name === 'datasource') { datasource = value; datasourceResets++; } }, destroy() { destroyed = true; } };
    } };
    const window = { agGrid: available ? agGrid : null, addEventListener(name, callback) { handlers.set(name, callback); } };
    vm.runInNewContext(script, {
        window, agGrid, URL, AbortController, location: { href: 'https://test.invalid/' },
        document: { documentElement: {}, addEventListener() {} },
        getComputedStyle: () => ({ getPropertyValue: () => '' }),
        MutationObserver: class { observe() {} disconnect() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout(callback) { const id = ++timerId; timers.set(id, callback); return id; },
        clearTimeout: id => timers.delete(id)
    });
    const controller = window.KrackendCatalogGrid.mount(root, { onReset() { resets++; }, onLoaded(_, count) { counts.push(count); } });
    return {
        status, progress, attributes, pending, callbacks, counts,
        load(startRow = 0, sortModel = []) {
            const record = { rows: null, failed: 0 };
            callbacks.push(record);
            return datasource.getRows({ startRow, sortModel, successCallback(rows) { record.rows = rows; }, failCallback() { record.failed++; } });
        },
        resolve(index, items = [], totalCount = items.length) { pending[index].resolve({ ok: true, json: async () => ({ items, totalCount }) }); },
        search(value) { search.value = value; handlers.get('input')(); },
        sort() { gridOptions.onSortChanged?.(); },
        debounce() { const jobs = [...timers.values()]; timers.clear(); jobs.forEach(job => job()); },
        refresh: () => controller.refresh(),
        hide: () => handlers.get('pagehide')({ persisted: false }),
        get destroyed() { return destroyed; },
        get resets() { return resets; },
        get datasourceResets() { return datasourceResets; }
    };
}

test('first block has visible progress until the real empty result arrives', async () => {
    const grid = createGrid();
    assert.equal(grid.status.textContent, 'Loading records…');
    assert.equal(grid.attributes.get('aria-busy'), 'true');
    const load = grid.load();
    grid.resolve(0);
    await load;
    assert.equal(grid.progress.hidden, true);
    assert.equal(grid.status.textContent, 'No records yet.');
    assert.equal(grid.attributes.get('aria-busy'), 'false');
});

test('search feedback starts before debounce and distinguishes an unmatched query', async () => {
    const grid = createGrid();
    grid.search('absent');
    assert.equal(grid.resets, 1, 'Count invalidation is synchronous with search invalidation');
    assert.equal(grid.pending.length, 0);
    assert.equal(grid.status.textContent, 'Searching…');
    grid.debounce();
    const load = grid.load();
    assert.equal(grid.pending[0].url.searchParams.get('search'), 'absent');
    grid.resolve(0);
    await load;
    assert.equal(grid.status.textContent, 'No matching records. Try another search.');
});

test('typing immediately fences the previous block even when fetch ignores abort', async () => {
    const grid = createGrid();
    const old = grid.load();
    grid.search('latest');
    assert.equal(grid.pending[0].options.signal.aborted, true);
    grid.resolve(0, [{ id: 'old' }]);
    await old;
    assert.equal(grid.callbacks[0].rows, null);
    assert.equal(grid.callbacks[0].failed, 1);
    assert.equal(grid.progress.hidden, false);
    assert.equal(grid.status.textContent, 'Searching…');
});

test('an old completion cannot clear progress for the replacement block', async () => {
    const grid = createGrid();
    const old = grid.load();
    grid.search('latest');
    grid.debounce();
    const current = grid.load();
    grid.resolve(0);
    await old;
    assert.equal(grid.attributes.get('aria-busy'), 'true');
    grid.resolve(1, [{ id: 'current' }]);
    await current;
    assert.equal(grid.callbacks[1].rows[0].id, 'current');
    assert.equal(grid.attributes.get('aria-busy'), 'false');
});

test('a failed block shows one error rather than an empty-result claim', async () => {
    const grid = createGrid();
    const load = grid.load();
    grid.pending[0].reject(new Error('offline'));
    await load;
    assert.equal(grid.status.textContent, 'Unable to load records. Try again.');
    assert.equal(grid.progress.hidden, true);
    assert.equal(grid.callbacks[0].failed, 1);
});

test('grid-specific empty messages preserve the no-data versus no-match distinction', async () => {
    const grid = createGrid({ emptyText: 'No releases yet.', noResultsText: 'No releases match.' });
    const initial = grid.load(); grid.resolve(0); await initial;
    assert.equal(grid.status.textContent, 'No releases yet.');
    grid.search('v3'); grid.debounce();
    const searched = grid.load(); grid.resolve(1); await searched;
    assert.equal(grid.status.textContent, 'No releases match.');
});

test('refresh cancels a queued debounce instead of issuing another refresh later', async () => {
    const grid = createGrid();
    grid.search('query'); grid.refresh();
    assert.equal(grid.resets, 2);
    const load = grid.load(); grid.resolve(0, [{ id: 'one' }]); await load;
    grid.debounce();
    assert.equal(grid.attributes.get('aria-busy'), 'false');
});

test('destroyed grid ignores late responses and callbacks', async () => {
    const grid = createGrid();
    const load = grid.load(); grid.hide();
    grid.resolve(0, [{ id: 'late' }]); await load;
    assert.equal(grid.destroyed, true);
    assert.equal(grid.callbacks[0].rows, null);
    assert.equal(grid.callbacks[0].failed, 0);
});

test('missing grid engine clears loading and reports the actual initialization error', () => {
    const grid = createGrid({}, false);
    assert.equal(grid.status.textContent, 'The grid could not load.');
    assert.equal(grid.progress.hidden, true);
    assert.equal(grid.attributes.get('aria-busy'), 'false');
});

test('a new sort counts only its own ordered rows', async () => {
    const grid = createGrid();
    const first = grid.load(); grid.resolve(0, [{ id: 'a' }, { id: 'b' }], 10); await first;
    grid.sort();
    const sorted = grid.load(0, [{ colId: 'name', sort: 'desc' }]);
    assert.equal(grid.pending[1].url.searchParams.get('descending'), 'true');
    grid.resolve(1, [{ id: 'y' }, { id: 'z' }], 10); await sorted;
    assert.equal(grid.counts.at(-1), 2);
});

test('sort invalidation aborts and fences the previous ordered block', async () => {
    const grid = createGrid();
    const old = grid.load(); grid.sort();
    assert.equal(grid.pending[0].options.signal.aborted, true);
    const current = grid.load(0, [{ colId: 'name', sort: 'desc' }]);
    grid.resolve(0, [{ id: 'old' }]); await old;
    assert.equal(grid.callbacks[0].rows, null);
    assert.equal(grid.progress.hidden, false);
    grid.resolve(1, [{ id: 'current' }]); await current;
    assert.equal(grid.counts.at(-1), 1);
});

test('sorting consumes a queued search without replacing the vendor datasource', () => {
    const grid = createGrid();
    grid.search('latest'); grid.sort(); grid.debounce();
    assert.equal(grid.resets, 2);
    assert.equal(grid.datasourceResets, 0);
});
