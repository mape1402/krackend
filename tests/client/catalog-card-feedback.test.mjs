import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const shared = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js', import.meta.url), 'utf8');
const variants = {
    catalog: { prefix: 'catalog', label: 'orchestrations', root: '[data-catalog]', cardsView: '[data-catalog-cards]', area: 'ControlPlane', script: 'catalog' },
    versions: { prefix: 'version', label: 'versions', root: '[data-version-catalog]', area: 'ControlPlane', script: 'versions' },
    'artifact groups': { prefix: 'artifact', label: 'artifacts', root: '[data-artifact-catalog]', area: 'Runtime', script: 'runtime-artifacts', kind: 'groups' },
    'artifact versions': { prefix: 'artifact', label: 'artifacts', root: '[data-artifact-catalog]', area: 'Runtime', script: 'runtime-artifacts', kind: 'versions' },
    'design nodes': { prefix: 'node', label: 'design nodes', root: '[data-design-node-catalog]', area: 'Runtime', script: 'runtime-design-nodes' }
};
const sourceFor = variant => fs.readFileSync(new URL(`../../src/Krackend.Sagas.Orchestrations.${variant.area}.WebUI/wwwroot/js/orchestrator-${variant.script}.js`, import.meta.url), 'utf8');

function createPage(kind, initialView = 'cards') {
    const variant = variants[kind];
    const pending = [], timers = new Map(), elements = new Map(), attributes = new Map(), created = [];
    let nextTimer = 0, gridOptions;
    class ElementPort {
        constructor() {
            this.children = []; this.listeners = new Map(); this.dataset = {}; this.hidden = false; this.value = ''; this.textContent = '';
            this.classList = {
                add: (...values) => { this.className = [...new Set([...(this.className || '').split(/\s+/).filter(Boolean), ...values])].join(' '); },
                remove: (...values) => { this.className = (this.className || '').split(/\s+/).filter(value => value && !values.includes(value)).join(' '); },
                contains: value => (this.className || '').split(/\s+/).includes(value)
            };
        }
        append(...children) { this.children.push(...children); }
        prepend(...children) { this.children.unshift(...children); }
        before(element) { this.progress = element; }
        setAttribute(key, value) { attributes.set(`${key}:${this.name}`, value); }
        removeAttribute() {}
        querySelector() { return null; }
        closest() { return null; }
        querySelectorAll() { return []; }
        replaceChildren() { this.children = []; }
        get childElementCount() { return this.children.length; }
        addEventListener(name, callback) { this.listeners.set(name, callback); }
        fire(name) { return this.listeners.get(name)?.(); }
        cloneNode() {
            const clone = new ElementPort(); clone.removed = [];
            clone.removeAttribute = key => clone.removed.push(key);
            clone.descendantAttributes = new Map([['id', 'original-progress-id']]);
            clone.querySelectorAll = selector => selector === '[id]' ? [{ removeAttribute: key => clone.descendantAttributes.delete(key) }] : [];
            return clone;
        }
    }
    const get = selector => {
        if (!elements.has(selector)) { const element = new ElementPort(); element.name = selector; elements.set(selector, element); }
        return elements.get(selector);
    };
    const prefix = variant.prefix;
    const grid = get('[data-krackend-grid]');
    grid.querySelector = get;
    const root = new ElementPort(); root.dataset = { catalog: 'orchestrations', label: 'orchestrations', source: '/catalog', kind: variant.kind };
    root.querySelector = get; root.querySelectorAll = () => [];
    const gridView = get(`[data-${prefix}-grid]`);
    const cardView = get(variant.cardsView ?? `[data-${prefix}-cards-view]`);
    cardView.hidden = initialView !== 'cards'; gridView.hidden = !cardView.hidden;
    const document = { readyState: 'loading', addEventListener() {},
        querySelector: selector => selector === variant.root ? root : null,
        getElementById: id => get(`#${id}`),
        querySelectorAll: () => [], createElement: () => { const element = new ElementPort(); created.push(element); return element; } };
    get('#artifactHistoryModal').querySelector = get;
    const window = { KrackendCatalogGrid: { mount: (_, options) => {
        gridOptions = options;
        return { api: { getColumnState: () => [], getColumnDef: () => null } };
    } } };
    const context = vm.createContext({ document, window, URL, AbortController, location: { href: 'https://test.invalid/' },
        localStorage: { getItem: () => initialView, setItem() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout(callback) { const id = ++nextTimer; timers.set(id, callback); return id; }, clearTimeout: id => timers.delete(id),
        requestAnimationFrame() {} });
    vm.runInContext(shared, context);
    // Select the real card-view event handler without creating unrelated dialogs.
    const controls = ['grid', 'cards'].map(view => {
        const control = get(`[data-${prefix}-view="${view}"]`); control.dataset[`${prefix}View`] = view; return control;
    });
    root.querySelectorAll = selector => selector === `[data-${prefix}-view]` ? controls : [];
    vm.runInContext(sourceFor(variant), context);
    const status = get(`[data-${prefix}-status]`), empty = get(`[data-${prefix}-empty]`);
    return {
        pending, status, empty, cardView, attributes, cards: get(`[data-${prefix}-cards]`),
        resolve(index, items = [], paging = {}) { pending[index].resolve({ ok: true, json: async () => ({ items, totalCount: items.length, hasMore: false, ...paging }) }); },
        more() { get(`[data-${prefix}-more]`).fire('click'); },
        view(value) { get(`[data-${prefix}-view="${value}"]`).fire('click'); },
        gridLoaded(loaded, total) { gridOptions.onLoaded({ totalCount: total }, loaded); },
        resetGrid() { gridOptions.onReset(); },
        counter: () => created.find(element => /loaded-count/.test(element.className || '')),
        search(value) { const input = get(`[data-${prefix}-search]`); input.value = value; input.fire('input'); },
        debounce() { const jobs = [...timers.values()]; timers.clear(); jobs.forEach(job => job()); }
    };
}

const settle = () => new Promise(resolve => setImmediate(resolve));

for (const [kind, { label }] of Object.entries(variants)) {
    test(`${kind} switching back restores the latest grid count instead of the card count`, async () => {
        const page = createPage(kind, 'grid'), counter = page.counter();
        page.gridLoaded(25, 80);
        assert.match(counter.textContent, /25.*80/);
        page.view('cards');
        assert.equal(counter.textContent, '', 'Unknown pending card count must not reuse a grid snapshot');
        page.resolve(0); await settle();
        assert.equal(counter.textContent, 'Showing 0 records');
        page.gridLoaded(50, 80);
        assert.equal(counter.textContent, 'Showing 0 records', 'Hidden grid updates cannot replace the visible card count');
        page.view('grid');
        assert.equal(page.counter(), counter);
        assert.match(counter.textContent, /50.*80/);
        page.resetGrid();
        assert.equal(counter.textContent, '', 'Invalidated counts are unknown until a current result arrives');
    });
    test(`${kind} cards show shared progress and one unfiltered empty status`, async () => {
        const page = createPage(kind);
        assert.equal(page.status.textContent, `Loading ${label}…`);
        assert.equal(page.status.progress.hidden, false);
        assert.equal(page.empty.hidden, true);
        assert.equal(page.status.progress.removed.includes('data-grid-loading'), true);
        assert.equal(page.status.progress.descendantAttributes.has('id'), false);
        page.resolve(0); await settle();
        assert.equal(page.status.textContent, `No ${label} yet.`);
        assert.equal(page.status.hidden, false);
        assert.equal(page.status.progress.hidden, true);
        assert.equal(page.empty.hidden, true);
    });
    test(`${kind} cards show search progress before debounce and distinct no-match feedback`, async () => {
        const page = createPage(kind);
        page.resolve(0); await settle();
        page.search('absent');
        assert.equal(page.counter().textContent, '', 'A pending new search must not show the previous count');
        assert.equal(page.pending.length, 1);
        assert.equal(page.status.textContent, 'Searching…');
        assert.equal(page.status.progress.hidden, false);
        page.debounce();
        page.resolve(1); await settle();
        assert.equal(page.status.textContent, `No matching ${label}. Try another search.`);
        assert.equal(page.empty.hidden, true);
    });
    test(`${kind} stale failures cannot replace current search feedback`, async () => {
        const page = createPage(kind);
        page.search('latest');
        assert.equal(page.pending[0].options.signal.aborted, true);
        page.debounce();
        page.pending[0].reject(new Error('old network failure')); await settle();
        assert.equal(page.status.textContent, 'Searching…');
        assert.equal(page.status.progress.hidden, false);
        page.resolve(1); await settle();
        assert.equal(page.status.textContent, `No matching ${label}. Try another search.`);
    });
    test(`${kind} stale results cannot clear replacement progress or show an old empty state`, async () => {
        const page = createPage(kind);
        page.search('latest'); page.debounce();
        page.resolve(0); await settle();
        assert.equal(page.status.textContent, 'Searching…');
        assert.equal(page.status.progress.hidden, false);
        page.resolve(1); await settle();
        assert.equal(page.status.textContent, `No matching ${label}. Try another search.`);
    });
    test(`${kind} failed requests keep the empty message hidden`, async () => {
        const page = createPage(kind);
        page.pending[0].reject(new Error('offline')); await settle();
        assert.match(page.status.textContent, /could not be loaded|Unable to load/);
        assert.equal(page.empty.hidden, true);
        assert.equal(page.status.progress.hidden, true);
    });
    if (variants[kind].area === 'Runtime') {
        test(`${kind} an empty later page does not hide loaded cards or announce an empty catalog`, async () => {
            const page = createPage(kind);
            page.resolve(0, [{ id: 'node-one', key: 'sample', name: 'Sample node', version: '1.0', status: 'Suspend', actions: [] }],
                { totalCount: 2, hasMore: true });
            await settle();
            assert.equal(page.cards.childElementCount, 1);
            assert.equal(page.status.textContent, '');
            page.more();
            assert.equal(page.status.progress.hidden, false);
            page.resolve(1, [], { totalCount: 1, hasMore: false });
            await settle();
            assert.equal(page.cards.childElementCount, 1);
            assert.equal(page.status.textContent, '');
            assert.equal(page.empty.hidden, true);
            assert.equal(page.status.progress.hidden, true);
        });
    }
}
