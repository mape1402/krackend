const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const designer = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const roadmap = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Roadmaps/wwwroot/js/orchestration-roadmap.js'), 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));

function refresh({ compensation = true, result = true } = {}) {
    const requests = [], notices = [], applied = [], histories = [];
    const roots = {}, nextRoots = {};
    for (const view of ['forward', ...(compensation ? ['compensation'] : [])]) {
        roots[view] = { roadmapController: { refreshFrom(next) { applied.push({ view, next }); if (result instanceof Error) throw result; return result; } } };
        nextRoots[view] = {};
    }
    const panel = { hidden: false, querySelector: () => roots.forward };
    const current = { querySelector(selector) {
        const view = /panel="(forward|compensation)"/.exec(selector)?.[1];
        if (selector.endsWith('[data-orchestration-roadmap]')) return roots[view] || null;
        if (view) return roots[view] ? panel : null;
        return null;
    } };
    const replacement = { querySelector(selector) {
        if (selector === '[data-roadmap-relations]') return { textContent: '[]' };
        return nextRoots[/panel="(forward|compensation)"/.exec(selector)?.[1]] || null;
    } };
    const workspace = { isConnected: true, dataset: { orchestrationId: 'orch-A', versionId: 'version-A' }, querySelector: () => current };
    const returned = { dataset: { orchestrationId: 'orch-A', versionId: 'version-A' }, querySelector: () => replacement };
    const documentCopy = { querySelector(selector) { return selector === '[data-orchestration-designer]' ? returned : replacement; } };
    const window = { location: { href: 'https://test.invalid/designer?versionId=version-A' },
        history: { state: {}, replaceState(...args) { histories.push(args); } }, setTimeout() {} };
    const context = vm.createContext({ workspace, window, URL, orchestrationId: 'orch-A', versionId: 'version-A',
        notify: (...args) => notices.push(args), DOMParser: class { parseFromString() { return documentCopy; } },
        fetch: (url, options) => new Promise((resolve, reject) => requests.push({ url, options, resolve, reject })) });
    vm.runInContext(designer.slice(designer.indexOf('let roadmapRefresh ='), designer.indexOf('const showViewAfterReload =')) + '\nthis.refresh = refreshRoadmap;', context);
    return { context, workspace, current, returned, replacement, documentCopy, window, roots, nextRoots, requests, notices, applied, histories,
        run: (...args) => context.refresh(...args), respond(ok = true) { requests.at(-1).resolve({ ok, text: async () => '<fixture>' }); } };
}

for (const compensation of [false, true]) {
    test(`actual refresh confirms every present controller, compensation=${compensation}`, async () => {
        const ui = refresh({ compensation }); const running = ui.run(); await settle(); ui.respond();
        assert.equal(await running, true); assert.equal(ui.applied.length, compensation ? 2 : 1); assert.equal(ui.histories.length, 1);
    });
}

for (const result of [false, undefined, new Error('private projection')]) {
    test(`actual refresh rejects unconfirmed controller result ${String(result)}`, async () => {
        const ui = refresh({ result: result === undefined ? null : result });
        if (result === undefined) ui.roots.forward.roadmapController.refreshFrom = () => undefined;
        const running = ui.run(); await settle(); ui.respond();
        assert.equal(await running, false); assert.equal(ui.histories.length, 0);
        assert.equal(JSON.stringify(ui.notices).includes('private projection'), false);
    });
}

for (const change of ['detached', 'version', 'location', 'set', 'returned-owner', 'replacement', 'controller', 'root']) {
    test(`actual refresh rejects ${change} without reporting success`, async () => {
        const ui = refresh(); const running = ui.run(); await settle();
        if (change === 'detached') ui.workspace.isConnected = false;
        if (change === 'version') ui.workspace.dataset.versionId = 'other';
        if (change === 'location') ui.window.location.href += '#other';
        if (change === 'set') ui.workspace.querySelector = () => ({});
        if (change === 'returned-owner') ui.returned.dataset.orchestrationId = 'other';
        if (change === 'replacement') ui.returned.querySelector = () => null;
        if (change === 'controller') delete ui.roots.forward.roadmapController;
        if (change === 'root') delete ui.nextRoots.compensation;
        ui.respond(); assert.equal(await running, false); assert.equal(ui.histories.length, 0); assert.equal(ui.applied.length, 0);
    });
}

test('HTTP failure returns false and a later explicit queued refresh remains usable', async () => {
    const ui = refresh(); const first = ui.run(), second = ui.run(); await settle(); assert.equal(ui.requests.length, 1);
    ui.respond(false); assert.equal(await first, false); await settle(); assert.equal(ui.requests.length, 2);
    ui.respond(); assert.equal(await second, true);
});

test('a missing roadmap set denies refresh before fetching', async () => {
    const ui = refresh(); ui.workspace.querySelector = () => null;
    assert.equal(await ui.run(), false); assert.equal(ui.requests.length, 0);
});

test('an unavailable requested compensation panel cannot be a successful refresh', async () => {
    const ui = refresh({ compensation: false }); const running = ui.run('compensation'); await settle(); ui.respond();
    assert.equal(await running, false); assert.equal(ui.applied.length, 0);
});

function project({ payload = '[]', viewport = true, canvas = true, appliedCanvas = true } = {}) {
    let changed = 0;
    const nodes = new Map([['old', {}]]), nextCanvas = {};
    const nextViewport = { childNodes: [], querySelector: () => canvas ? nextCanvas : null };
    const nextRoot = { querySelector(selector) {
        if (selector === '[data-roadmap-payload]') return payload === null ? null : { textContent: payload };
        if (selector === '[data-roadmap-viewport]') return viewport ? nextViewport : null;
        return null;
    } };
    const context = vm.createContext({ nodes, nextRoot, root: { querySelector: () => null },
        viewport: { replaceChildren() { changed++; }, querySelector: () => appliedCanvas ? nextCanvas : null }, canvas: {},
        state: () => ({ scale: 1, translateX: 2, translateY: 3, selectedNodeId: null }),
        bindInteractiveNodes() {}, applyTransform() {}, openNode() {}, closeDrawer() {}, scale: 1, translateX: 0, translateY: 0 });
    vm.runInContext(roadmap.slice(roadmap.indexOf('const refreshFrom ='), roadmap.indexOf('root.roadmapController =')) + '\nthis.project = refreshFrom;', context);
    return { run: () => context.project(nextRoot), nodes, changed: () => changed };
}

test('actual roadmap projection returns literal true after applying the complete fragment', () => {
    const ui = project(); assert.equal(ui.run(), true); assert.equal(ui.changed(), 1); assert.equal(ui.nodes.size, 0);
});

test('actual roadmap projection accepts distinct camel and Pascal identities', () => {
    const ui = project({ payload: '[{"id":"first"},{"Id":"second"}]' });
    assert.equal(ui.run(), true); assert.equal(ui.nodes.has('old'), false);
    assert.equal(ui.nodes.has('first'), true); assert.equal(ui.nodes.has('second'), true);
});

test('failure after viewport replacement cannot confirm a partial projection', () => {
    const ui = project({ appliedCanvas: false });
    assert.equal(ui.run(), false); assert.equal(ui.changed(), 1); assert.equal(ui.nodes.has('old'), false);
});

for (const options of [{ payload: null }, { payload: '{}' }, { payload: '[null]' }, { payload: '[{"id":""}]' },
    { payload: '[{"id":"same"},{"id":"same"}]' }, { viewport: false }, { canvas: false }]) {
    test(`actual roadmap projection rejects an incomplete fragment ${JSON.stringify(options)}`, () => {
        const ui = project(options); assert.equal(ui.run(), false); assert.equal(ui.changed(), 0); assert.equal(ui.nodes.has('old'), true);
    });
}

test('a caught actual refresh failure keeps the actual owned operation uncertain', async () => {
    const ui = refresh();
    vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), ui.context);
    const gate = new ui.window.OrchestratorEditorOperation({ canWrite: () => true, isCurrent: () => true,
        createCheckpoint: () => () => true, report() {} });
    const running = gate.run({ owner: {}, operation: async permit => { gate.beforeWrite(permit); }, project: ui.run });
    await settle(); ui.respond(false);
    assert.equal(await running, null); assert.equal(gate.requiresReload, true); assert.equal(gate.pending, false);
});
