/** Verifies the actual catalog card renderer's status attribution as text. */
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = fs.readFileSync(path.join(__dirname, '../../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-catalog.js'), 'utf8');
const start = source.indexOf('    const appendCard = item => {');
const end = source.indexOf('    const load = async reset => {', start);
assert.ok(start >= 0 && end > start, 'Actual card renderer must be located');

class Element {
    constructor(tag) { this.tag = tag; this.children = []; this.textContent = ''; }
    append(...children) { this.children.push(...children); }
}
const render = (kind, item) => {
    const cards = new Element('section');
    const create = tag => new Element(tag);
    const window = { KrackendCatalogUI: { cardIcon: () => create('i'), status: () => create('span') } };
    const context = { kind, item, cards, document: { createElement: create }, window, compactActions: () => create('div') };
    vm.runInNewContext(source.slice(start, end) + '\nappendCard(item);', context);
    return cards.children[0].children.filter(child => child.tag === 'p');
};
for (const kind of ['teams', 'orchestrations']) {
    test(`${kind} cards show the actual recorded operator and UTC time`, () => {
        const nodes = render(kind, { displayName: 'Record', key: 'key', status: 'Inactive', statusChangedBy: 'operator-id', statusChangedOnUtc: '2026-12-22 11:00:00Z' });
        assert.deepEqual(nodes.map(node => node.textContent), ['Status changed by: operator-id', 'Status changed (UTC): 2026-12-22 11:00:00Z']);
    });
    test(`${kind} older payloads show explicit unknown attribution`, () => {
        assert.deepEqual(render(kind, { displayName: 'Record', key: 'key' }).map(node => node.textContent),
            ['Status changed by: Not recorded', 'Status changed (UTC): Not recorded']);
    });
    test(`${kind} operator text is not interpreted as markup`, () => {
        const actor = '<img src=x onerror=alert(1)>';
        const node = render(kind, { displayName: 'Record', key: 'key', statusChangedBy: actor })[0];
        assert.equal(node.textContent, 'Status changed by: ' + actor);
        assert.equal(node.children.length, 0);
    });
}
