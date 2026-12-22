const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const source = fs.readFileSync(path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-ag-grid.js'), 'utf8');

function grid(renderCell) {
    class Element {
        constructor() { this.dataset = {}; this.attributes = {}; this.textContent = ''; this.classList = { add() {} }; }
        setAttribute(name, value) { this.attributes[name] = value; }
        querySelectorAll() { return []; }
    }
    const config = { binding: { source: '/fixture' }, pageSize: 25,
        columns: ['name', 'status', 'actions'].map(field => ({ field, title: field, sortable: true })) };
    const search = { value: '', addEventListener() {} };
    const status = {};
    const root = Object.assign(new Element(), { querySelector(selector) { return {
        '[data-grid-host]': {}, '[data-grid-search]': search, '[data-grid-state]': status,
        '[data-krackend-grid-config]': { textContent: JSON.stringify(config) }
    }[selector]; }, addEventListener() {} });
    let options;
    const agGrid = { themeQuartz: { withParams: value => value }, createGrid(host, value) { options = value; return { setGridOption() {} }; } };
    const window = { agGrid, addEventListener() {}, KrackendCatalogUI: { status(value) { const badge = new Element(); badge.textContent = value; return badge; } } };
    vm.runInNewContext(source, {
        window, agGrid, document: { documentElement: {}, createElement: () => new Element(), addEventListener() {} },
        getComputedStyle: () => ({ getPropertyValue: () => '' }), MutationObserver: class { observe() {} }, Element,
        setTimeout, clearTimeout
    });
    window.KrackendCatalogGrid.mount(root, { renderCell });
    return { Element, render(field, value, cell = new Element(), data = { id: 'fixture' }) {
        return { content: options.columnDefs.find(column => column.field === field).cellRenderer({ value, data, eGridCell: cell }), cell };
    } };
}

test('full text is attached to the actual grid cell instead of a nonfocusable child', () => {
    const page = grid();
    const { content, cell } = page.render('name', 'A complete long display name');
    assert.equal(cell.dataset.zTooltipText, 'A complete long display name');
    assert.equal(cell.attributes.title, 'A complete long display name');
    assert.equal(content.textContent, 'A complete long display name');
    assert.equal(content.dataset.zTooltipText, undefined);
    assert.equal(content.attributes.tabindex, undefined);
});

test('a custom rendered label supplies the tooltip copy actually shown to users', () => {
    let custom;
    const page = grid(() => custom);
    custom = new page.Element(); custom.textContent = 'Not recorded';
    const { cell, content } = page.render('name', null);
    assert.equal(content, custom);
    assert.equal(cell.dataset.zTooltipText, 'Not recorded');
});

test('status badges keep their visible text and complete cell description', () => {
    const { cell, content } = grid().render('status', 'Pending deployment');
    assert.equal(cell.dataset.zTooltipText, 'Pending deployment');
    assert.equal(content.textContent, 'Pending deployment');
});

test('action cells leave descriptive ownership to their actual buttons', () => {
    const page = grid();
    const { cell } = page.render('actions', 'actions');
    assert.equal(cell.dataset.zTooltipText, undefined);
    assert.equal(cell.attributes.title, undefined);
});

test('a recycled cell replaces both its visible copy and native title fallback', () => {
    const page = grid(), cell = new page.Element();
    page.render('name', 'Old row', cell);
    const next = page.render('name', 'New row', cell);
    assert.equal(next.content.textContent, 'New row');
    assert.equal(cell.dataset.zTooltipText, 'New row');
    assert.equal(cell.attributes.title, 'New row');
});

test('an unloaded recycled row clears owned copy with an explicit empty fallback', () => {
    const page = grid(), cell = new page.Element();
    page.render('name', 'Old row', cell);
    const next = page.render('name', null, cell, null);
    assert.equal(cell.dataset.zTooltipText, undefined);
    assert.equal(cell.attributes.title, '');
    assert.equal(next.content, '');
});

for (const value of [0, false, '<img src=x onerror=fixture>']) {
    test(`literal ${JSON.stringify(value)} is preserved without HTML interpretation`, () => {
        const { cell, content } = grid().render('name', value);
        assert.equal(content.textContent, String(value));
        assert.equal(cell.dataset.zTooltipText, String(value));
    });
}
