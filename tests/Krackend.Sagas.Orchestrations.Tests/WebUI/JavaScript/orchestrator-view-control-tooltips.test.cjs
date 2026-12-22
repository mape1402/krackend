const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const source = fs.readFileSync(path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-catalog-ui.js'), 'utf8');

function page() {
    const controls = [];
    let notify;
    const root = { querySelectorAll(selector) { return selector.startsWith('.od-catalog-controls') ? controls : []; } };
    const document = {
        readyState: 'complete', documentElement: {}, querySelectorAll: () => [root],
        createElement() { return {}; }
    };
    vm.runInNewContext(source, { document, window: { addEventListener() {} },
        MutationObserver: class { constructor(callback) { notify = callback; } observe() {} },
        requestAnimationFrame(callback) { callback(); return 1; }, cancelAnimationFrame() {} });
    return {
        control(label, tooltip, title) {
            const attributes = new Map([['aria-label', label]]);
            const dataset = {};
            if (tooltip !== undefined) { attributes.set('data-z-tooltip-text', tooltip); dataset.zTooltipText = tooltip; }
            if (title !== undefined) attributes.set('title', title);
            const control = { dataset, getAttribute: key => attributes.get(key), hasAttribute: key => attributes.has(key),
                setAttribute(key, value) { attributes.set(key, value); } };
            controls.push(control); return control;
        },
        refresh() { notify(); }
    };
}

test('new static view controls receive visible-focus copy and native fallback', () => {
    const ui = page(), control = ui.control('Grid view'); ui.refresh();
    assert.equal(control.dataset.zTooltipText, 'Grid view');
    assert.equal(control.getAttribute('title'), 'Grid view');
    assert.equal(control.getAttribute('aria-label'), 'Grid view');
});

test('explicit tooltip copy and native titles remain owned by their author', () => {
    const ui = page(), control = ui.control('Card view', 'Custom explanation', 'Existing fallback'); ui.refresh();
    assert.equal(control.dataset.zTooltipText, 'Custom explanation');
    assert.equal(control.getAttribute('title'), 'Existing fallback');
});

test('a blank accessible label does not invent a tooltip or fallback', () => {
    const ui = page(), control = ui.control('  '); ui.refresh();
    assert.equal(control.dataset.zTooltipText, undefined);
    assert.equal(control.hasAttribute('title'), false);
});
