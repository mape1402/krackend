const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const pages = [
    ['Control Plane', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml'],
    ['Runtime', 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml']
];

function action(file, { close = async () => true, prepare = () => {} } = {}) {
    const source = fs.readFileSync(path.join(root, file), 'utf8');
    const start = source.indexOf("document.querySelector('.js-view-edit-basic')?.addEventListener");
    const end = source.indexOf('});', start) + 3;
    assert.ok(start > 0 && end > start);
    const selected = { dataset: { id: 'node-A', name: 'Selected node' } }, opened = [], errors = [];
    let handler, closes = 0;
    const context = vm.createContext({ currentNode: selected,
        document: { querySelector: () => ({ addEventListener(_, callback) { handler = callback; } }) },
        wizardPersistence: { prepare }, viewModal: { close() { closes++; return close(); } },
        populateSetupModal: node => opened.push(node),
        populateBasicModal() { throw new Error('Legacy compact editor must not be opened.'); },
        fillBasicModal() { throw new Error('Legacy compact editor must not replace the selected fields.'); },
        basicModal: { open() { throw new Error('Legacy compact editor must stay closed.'); } },
        showWizardError: async error => { errors.push(error.message); }
    });
    vm.runInContext(source.slice(start, end), context);
    return { selected, opened, errors, click: () => handler(), closes: () => closes,
        select: node => { context.currentNode = node; } };
}

for (const [name, file] of pages) {
    test(`${name} Edit basic waits for close then opens the same guarded setup for its selected node`, async () => {
        const page = action(file), pending = page.click();
        assert.equal(page.opened.length, 0);
        await pending;
        assert.equal(page.closes(), 1); assert.deepEqual(page.opened, [page.selected]); assert.equal(page.errors.length, 0);
    });

    for (const verdict of [false, undefined]) {
        test(`${name} Edit basic preserves context after ${verdict === false ? 'cancelled' : 'unconfirmed'} dismissal`, async () => {
            const page = action(file, { close: async () => verdict }); await page.click();
            assert.equal(page.closes(), 1); assert.equal(page.opened.length, 0); assert.equal(page.errors.length, 0);
        });
    }

    test(`${name} missing matched components keeps the read-only view open`, async () => {
        const page = action(file, { prepare() { throw new Error('Matched source unavailable.'); } }); await page.click();
        assert.equal(page.closes(), 0); assert.equal(page.opened.length, 0); assert.equal(page.errors.length, 1);
    });

    test(`${name} late dismissal cannot switch the basic editor to a newer selected node`, async () => {
        let dismiss;
        const page = action(file, { close: () => new Promise(resolve => { dismiss = resolve; }) });
        const pending = page.click(); page.select({ dataset: { id: 'node-B' } }); dismiss(true); await pending;
        assert.equal(page.opened.length, 0); assert.equal(page.errors.length, 0);
    });

    test(`${name} an absent selection has no close or editor effects`, async () => {
        const page = action(file); page.select(null); await page.click();
        assert.equal(page.closes(), 0); assert.equal(page.opened.length, 0); assert.equal(page.errors.length, 0);
    });

    test(`${name} a selected element with no node identity cannot open the editor`, async () => {
        const page = action(file); page.selected.dataset.id = ''; await page.click();
        assert.equal(page.closes(), 0); assert.equal(page.opened.length, 0);
    });

    test(`${name} a recycled selected element cannot change node identity during dismissal`, async () => {
        let dismiss;
        const page = action(file, { close: () => new Promise(resolve => { dismiss = resolve; }) });
        const pending = page.click(); page.selected.dataset.id = 'node-B'; dismiss(true); await pending;
        assert.equal(page.opened.length, 0);
    });
}
