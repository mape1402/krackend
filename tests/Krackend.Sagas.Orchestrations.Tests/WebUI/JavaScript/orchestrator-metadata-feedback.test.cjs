const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const sourceRoot = path.resolve(__dirname, '../../../../src');
const page = fs.readFileSync(path.join(sourceRoot, 'Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDesign/Pages/Metadata/Index.cshtml'), 'utf8');
const inline = [...page.matchAll(/<script>\s*([\s\S]*?)<\/script>/g)].map(match => match[1]).find(script => script.includes('openPayloadSchemaDesigner'));
assert.ok(inline, 'Actual Metadata page controller must be present');
const packageRoot = process.env.NUGET_PACKAGES || path.join(os.homedir(), '.nuget', 'packages');
const resolved = JSON.parse(fs.readFileSync(path.join(sourceRoot, 'Krackend.Sagas.Orchestrations.ControlPlane.WebUI/obj/project.assets.json'), 'utf8'));
assert.ok(resolved.libraries['ButterMorph.Web.Razor/2.1.5'], 'Update the contract fixture when the actual resolved host package changes');
const publishedHost = fs.readFileSync(path.join(packageRoot, 'buttermorph.web.razor/2.1.5/staticwebassets/buttermorph/buttermorph-host.js'), 'utf8');
const hostListener = publishedHost.match(/window\.addEventListener\("message", (function \(event\) \{[\s\S]*?\n    \})\);/);
assert.ok(hostListener, 'Resolved published host listener must be inspected');

function createPage() {
    const listeners = [];
    const frames = [];
    const notifications = [];
    const refreshes = [];
    let clicks;
    let closes = 0;
    let navigations = 0;
    const root = { dispatchEvent(event) { refreshes.push(event.type); } };
    const closeFrame = () => { closes++; if (frames.length) frames.at(-1).isConnected = false; };
    const window = {
        location: { origin: 'https://test.example', pathname: '/metadata', set href(value) { navigations++; } },
        addEventListener(type, handler, capture) { if (type === 'message') listeners.push({ handler, capture: capture === true }); },
        setTimeout() {},
        ButterMorphHost: {
            openFrame() {
                if (frames.length) frames.at(-1).isConnected = false;
                const frame = { contentWindow: {}, contentDocument: null, isConnected: true, addEventListener() {} };
                frames.push(frame);
                return frame;
            }, closeFrame
        },
        OrchestratorMessages: { notify(options) { notifications.push(options); return Promise.resolve(true); } }
    };
    const document = {
        addEventListener(type, handler) { if (type === 'click') clicks = handler; },
        querySelector(selector) { return selector === '[data-catalog="metadata"]' ? root : null; }
    };
    // The real package subscribes first. DOM capture runs before its ordinary listener.
    const host = vm.runInNewContext('(' + hostListener[1] + ')', { window, closeFrame, sessionRegistrationType: 'registration', registerCloseRequest() {} });
    window.addEventListener('message', host);
    vm.runInNewContext(inline, { window, document, CustomEvent: class { constructor(type) { this.type = type; } } });
    return {
        frames, notifications, refreshes,
        open(id = 'new') { clicks({ target: { closest() { return { getAttribute() { return id; } }; } } }); return frames.at(-1); },
        send(overrides = {}) {
            let stopped = false;
            const event = { origin: window.location.origin, source: frames.at(-1)?.contentWindow,
                data: { type: 'ButterMorphPayloadSchemaDesignerSaved', contextKey: 'metadata:new' },
                ...overrides, stopImmediatePropagation() { stopped = true; } };
            for (const listener of [...listeners.filter(item => item.capture), ...listeners.filter(item => !item.capture)])
                if (!stopped) listener.handler(event);
        },
        closes: () => closes, navigations: () => navigations
    };
}

for (const type of ['ButterMorphPayloadSchemaDesignerSaved', 'ButterMorphDesignerSaved']) {
    test(`active metadata save ${type} closes once, refreshes in place and uses shared success feedback`, () => {
        const ui = createPage();
        ui.open();
        ui.send({ data: { type, contextKey: 'metadata:new' } });
        assert.equal(ui.closes(), 1);
        assert.deepEqual(ui.refreshes, ['krackend:catalog:refresh']);
        assert.equal(ui.notifications[0].type, 'success');
        assert.equal(ui.notifications[0].title, 'Metadata saved');
        assert.equal(ui.navigations(), 0);
    });
}

for (const invalid of ['origin', 'source', 'context', 'missing-context', 'other-designer']) {
    test(`untrusted ${invalid} Saved message cannot close the editor or invent success`, () => {
        const ui = createPage();
        const frame = ui.open();
        const overrides = invalid === 'origin' ? { origin: 'https://other.example' }
            : invalid === 'source' ? { source: {} }
            : { data: { type: invalid === 'other-designer' ? 'ButterMorphDesignerSaved' : 'ButterMorphPayloadSchemaDesignerSaved',
                contextKey: invalid === 'context' ? 'metadata:other' : invalid === 'other-designer' ? 'orchestration:other' : undefined } };
        ui.send(overrides);
        assert.equal(ui.closes(), 0);
        assert.equal(frame.isConnected, true);
        assert.equal(ui.notifications.length, 0);
        assert.equal(ui.refreshes.length, 0);
    });
}

test('duplicate specific and generic Saved events produce only one toast and refresh', () => {
    const ui = createPage();
    const frame = ui.open();
    ui.send();
    ui.send({ source: frame.contentWindow, data: { type: 'ButterMorphDesignerSaved', contextKey: 'metadata:new' } });
    assert.equal(ui.notifications.length, 1);
    assert.equal(ui.refreshes.length, 1);
    assert.equal(ui.closes(), 1);
});

test('editing an existing descriptor requires its exact active context and uses fixed success copy', () => {
    const ui = createPage();
    ui.open('existing-descriptor');
    ui.send({ data: { type: 'ButterMorphPayloadSchemaDesignerSaved', contextKey: 'metadata:existing-descriptor', title: '<img>', message: 'untrusted copy' } });
    assert.equal(ui.notifications.length, 1);
    assert.equal(ui.notifications[0].title, 'Metadata saved');
    assert.equal(ui.notifications[0].message, 'The metadata schema was saved.');
    assert.equal(ui.navigations(), 0);
});

test('a late save from a cancelled or replaced editor cannot affect the current editor', () => {
    const ui = createPage();
    const old = ui.open();
    old.isConnected = false;
    ui.send();
    assert.equal(ui.notifications.length, 0);
    const current = ui.open();
    ui.send({ source: old.contentWindow });
    assert.equal(current.isConnected, true);
    assert.equal(ui.closes(), 0);
    ui.send();
    assert.equal(ui.notifications.length, 1);
});

test('failed-save messages do not report completion or close the active editor', () => {
    const ui = createPage();
    const frame = ui.open('existing');
    ui.send({ data: { type: 'ButterMorphSaveFailed', contextKey: 'metadata:existing' } });
    assert.equal(ui.notifications.length, 0);
    assert.equal(ui.closes(), 0);
    assert.equal(frame.isConnected, true);
});

const catalog = fs.readFileSync(path.join(sourceRoot, 'Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-catalog.js'), 'utf8');
const refresh = catalog.match(/const refreshCatalog = \(\) => \{([\s\S]*?)\n    \};/);
assert.ok(refresh, 'Actual reusable catalog refresh must be present');
for (const hidden of [true, false]) {
    test(`catalog refresh preserves its current ${hidden ? 'grid' : 'card'} view and invalidates the correct source`, () => {
        const calls = [];
        const context = vm.createContext({
            catalogGrid: { refresh() { calls.push('grid'); } }, cardView: { hidden, removeAttribute(name) { calls.push(name); } },
            load(reset) { calls.push(reset); }, clearTimeout() { calls.push('clear-timer'); }, searchTimer: 1,
            feedback: { finish() { calls.push('finish-feedback'); } },
            counts: { reset(view) { calls.push(`reset-${view}-count`); } },
            generation: 2, request: { abort() { calls.push('abort'); } }, page: 3, cards: { replaceChildren() { calls.push('clear-cards'); } }
        });
        vm.runInContext('const refreshCatalog = () => {' + refresh[1] + '\n}; refreshCatalog();', context);
        assert.equal(context.cardView.hidden, hidden);
        assert.equal(calls.filter(value => value === 'grid').length, 1);
        if (hidden) {
            assert.equal(context.generation, 3);
            assert.equal(context.request, null);
            assert.equal(context.page, 0);
            assert.ok(calls.includes('abort'));
            assert.ok(calls.includes('clear-cards'));
            assert.ok(calls.includes('finish-feedback'), 'Aborting hidden card work clears its shared progress state');
            assert.ok(calls.includes('reset-cards-count'));
        } else assert.ok(calls.includes(true));
    });
}
