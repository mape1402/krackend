import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const shared = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js', import.meta.url), 'utf8');
const sourceFor = name => fs.readFileSync(new URL(`../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-${name}.js`, import.meta.url), 'utf8');

function createPage(kind) {
    const pending = [], timers = new Map(), elements = new Map(), attributes = new Map();
    let nextTimer = 0;
    class ElementPort {
        constructor() { this.children = []; this.listeners = new Map(); this.dataset = {}; this.hidden = false; this.value = ''; this.textContent = ''; }
        append(...children) { this.children.push(...children); }
        prepend(...children) { this.children.unshift(...children); }
        before(element) { this.progress = element; }
        setAttribute(key, value) { attributes.set(`${key}:${this.name}`, value); }
        removeAttribute() {}
        querySelector() { return null; }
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
    const version = kind === 'versions';
    const prefix = version ? 'version' : 'catalog';
    const grid = get('[data-krackend-grid]');
    grid.querySelector = get;
    const root = new ElementPort(); root.dataset = { catalog: 'orchestrations', label: 'orchestrations', source: '/catalog' };
    root.querySelector = get; root.querySelectorAll = () => [];
    const gridView = get(`[data-${prefix}-grid]`);
    const cardView = get(version ? '[data-version-cards-view]' : '[data-catalog-cards]');
    cardView.hidden = false; gridView.hidden = true;
    const document = { readyState: 'loading', addEventListener() {},
        querySelector: selector => selector === (version ? '[data-version-catalog]' : '[data-catalog]') ? root : null,
        querySelectorAll: () => [], createElement: () => new ElementPort() };
    const window = { KrackendCatalogGrid: { mount: () => ({ api: { getColumnState: () => [] } }) } };
    const context = vm.createContext({ document, window, URL, AbortController, location: { href: 'https://test.invalid/' },
        localStorage: { getItem: () => 'cards', setItem() {} },
        fetch(url, options) { return new Promise((resolve, reject) => pending.push({ url, options, resolve, reject })); },
        setTimeout(callback) { const id = ++nextTimer; timers.set(id, callback); return id; }, clearTimeout: id => timers.delete(id) });
    vm.runInContext(shared, context);
    // Select the real card-view event handler without creating unrelated dialogs.
    const control = get(`[data-${prefix}-view="cards"]`); control.dataset[version ? 'versionView' : 'catalogView'] = 'cards';
    root.querySelectorAll = selector => selector === `[data-${prefix}-view]` ? [control] : [];
    vm.runInContext(sourceFor(kind), context);
    const status = get(`[data-${prefix}-status]`), empty = get(`[data-${prefix}-empty]`);
    return {
        pending, status, empty, cardView, attributes,
        resolve(index, items = []) { pending[index].resolve({ ok: true, json: async () => ({ items, totalCount: items.length, hasMore: false }) }); },
        search(value) { const input = get(`[data-${prefix}-search]`); input.value = value; input.fire('input'); },
        debounce() { const jobs = [...timers.values()]; timers.clear(); jobs.forEach(job => job()); }
    };
}

const settle = () => new Promise(resolve => setImmediate(resolve));

for (const kind of ['catalog', 'versions']) {
    const label = kind === 'versions' ? 'versions' : 'orchestrations';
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
        assert.equal(page.pending.length, 1);
        assert.equal(page.status.textContent, 'Searching…');
        assert.equal(page.status.progress.hidden, false);
        page.debounce();
        page.resolve(1); await settle();
        assert.equal(page.status.textContent, `No matching ${label}. Try another search.`);
        assert.equal(page.empty.hidden, true);
    });
    test(`${kind} cards show an error when the active search rejects with AbortError without cancellation`, async () => {
        const page = createPage(kind);
        page.resolve(0); await settle();
        page.search('active'); page.debounce();
        assert.equal(page.status.textContent, 'Searching…');
        assert.equal(page.status.progress.hidden, false);

        const request = page.pending[1];
        assert.equal(request.options.signal.aborted, false);
        request.reject(new DOMException('Fetch rejected', 'AbortError')); await settle();

        assert.match(page.status.textContent, /could not be loaded|Unable to load/);
        assert.equal(page.status.hidden, false);
        assert.equal(page.status.progress.hidden, true);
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
}
