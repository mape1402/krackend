import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const script = fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js', import.meta.url), 'utf8');

function createPage({ view = 'forward', busyAvailable = true } = {}) {
    const requests = [], progress = [], bodyChildren = [];
    let roadmap, anchor;
    class ElementPort {
        constructor(tag = 'div') {
            this.tag = tag; this.children = []; this.dataset = {}; this.style = {}; this.listeners = new Map();
            this.hidden = false; this.isConnected = true;
            this.classList = { add() {}, remove() {}, toggle() {} };
        }
        addEventListener(name, callback) { this.listeners.set(name, [...this.listeners.get(name) ?? [], callback]); }
        async fire(name, event = {}) {
            let stopped = false;
            const data = { target: this, preventDefault() {}, stopImmediatePropagation() { stopped = true; }, ...event };
            for (const callback of this.listeners.get(name) ?? []) { await callback(data); if (stopped) break; }
        }
        append(...children) { this.children.push(...children); }
        replaceChildren(...children) { this.children = [...children]; }
        get firstElementChild() { return this.children[0] ?? null; }
        setAttribute() {}
        focus() {}
        remove() { const index = bodyChildren.indexOf(this); if (index >= 0) bodyChildren.splice(index, 1); }
        querySelector(selector) { return selector === 'button' ? this.children.find(item => item.tag === 'button') ?? null : null; }
        querySelectorAll() { return []; }
        closest(selector) {
            if (this === anchor && selector === '[data-roadmap-insert]') return this;
            if (this === roadmap && selector === '[data-roadmap-view-panel]') return { dataset: { roadmapViewPanel: view } };
            return null;
        }
        getBoundingClientRect() { return { left: 10, bottom: 30, width: 100, height: 100 }; }
    }
    const workspace = new ElementPort();
    workspace.dataset = { canEdit: 'true', orchestrationId: 'orch', versionId: 'version',
        stagePageTemplate: '/stages/__stageId__', saveCompensationTaskUrl: '/recovery-task' };
    const drawer = new ElementPort(); drawer.hidden = true;
    const drawerParts = new Map(['body', 'title', 'kind', 'actions', 'status'].map(name => [`[data-element-editor-${name}]`, new ElementPort()]));
    drawer.querySelector = selector => drawerParts.get(selector) ?? null;
    roadmap = new ElementPort(); roadmap.roadmapController = { nodes: new Map() };
    anchor = new ElementPort(); anchor.dataset = { roadmapScope: 'stage-flow', roadmapStage: 'stage-one' };
    const messages = busyAvailable ? { showBusy(options) { const item = { ...options, closed: false }; progress.push(item); return () => { item.closed = true; }; } } : {};
    const document = {
        body: { append: element => bodyChildren.push(element) },
        querySelector(selector) {
            if (selector === '[data-orchestration-designer]') return workspace;
            if (selector === '[data-element-editor-drawer]') return drawer;
            if (selector === '[data-roadmap-toast]') return bodyChildren.find(item => item.dataset.roadmapToast !== undefined) ?? null;
            return null;
        },
        querySelectorAll: selector => selector === '[data-orchestration-roadmap]' ? [roadmap] : [],
        createElement: tag => new ElementPort(tag), addEventListener() {}
    };
    const window = { location: { href: 'https://test.invalid/designer', origin: 'https://test.invalid', pathname: '/designer' },
        innerWidth: 1000, innerHeight: 800, OrchestratorMessages: messages,
        addEventListener() {}, setTimeout: () => 1, clearTimeout() {} };
    const context = vm.createContext({ document, window, URL, FormData,
        fetch(url, options) { return new Promise((resolve, reject) => requests.push({ url, options, resolve, reject })); } });
    for (const file of ['orchestrator-editor-operation.js', 'orchestrator-editor-load.js']) {
        vm.runInContext(fs.readFileSync(new URL('../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/' + file, import.meta.url), 'utf8'), context);
    }
    vm.runInContext(script, context);
    return {
        requests, progress, messages,
        async taskButton() {
            await roadmap.fire('click', { target: anchor });
            const menu = bodyChildren.find(item => item.className === 'ko-roadmap-insert-menu');
            return menu.children.find(item => item.title === 'Add task');
        },
        resolve(index, payload = {}, ok = true) { requests[index].resolve({ ok, status: ok ? 200 : 500,
            headers: { get: () => 'application/json' }, json: async () => payload }); },
        get toast() { return document.querySelector('[data-roadmap-toast]')?.textContent; }
    };
}

const settle = () => new Promise(resolve => setImmediate(resolve));

test('Add task shows progress before its request and rejects duplicate activation', async () => {
    const page = createPage();
    const button = await page.taskButton();
    const first = button.fire('click');
    assert.equal(page.progress[0].title, 'Creating task');
    assert.equal(page.progress[0].closed, false);
    assert.equal(page.requests.length, 1);
    await button.fire('click');
    assert.equal(page.requests.length, 1);
    page.resolve(0, { message: 'Creation failed' }, false);
    await first;
    assert.equal(page.progress[0].closed, true);
    assert.equal(page.toast, 'Creation failed');
});

test('failed creation releases the guard so another deliberate attempt can run', async () => {
    const page = createPage();
    const first = (await page.taskButton()).fire('click');
    page.resolve(0, { message: 'No task created' }, false); await first;
    const next = (await page.taskButton()).fire('click');
    assert.equal(page.requests.length, 2);
    page.resolve(1, { message: 'Still unavailable' }, false); await next;
    assert.equal(page.progress.every(item => item.closed), true);
});

test('progress remains through task placement and clears when placement fails', async () => {
    const page = createPage();
    const action = (await page.taskButton()).fire('click');
    page.resolve(0, { id: 'created' }); await settle();
    assert.match(page.requests[1].url, /handler=ReorderTasks/);
    assert.equal(page.progress[0].closed, false);
    page.resolve(1, { message: 'Placement failed' }, false); await action;
    assert.equal(page.progress[0].closed, true);
    assert.equal(page.toast, 'Placement failed');
});

test('progress remains while the created task editor is being fetched', async () => {
    const page = createPage();
    const action = (await page.taskButton()).fire('click');
    page.resolve(0, { id: 'created' }); await settle();
    page.resolve(1); await settle();
    assert.match(page.requests[2].url, /handler=ParallelGroups/);
    assert.equal(page.progress[0].closed, false);
    page.resolve(2, []); await settle();
    assert.match(page.requests[3].url, /handler=TaskForEdit/);
    assert.equal(page.progress[0].closed, false);
    page.resolve(3, {}, false); await action;
    assert.equal(page.progress[0].closed, true);
});

test('recovery task uses progress and the compensation endpoint', async () => {
    const page = createPage({ view: 'compensation' });
    const action = (await page.taskButton()).fire('click');
    assert.equal(page.progress[0].title, 'Creating recovery task');
    assert.equal(page.requests[0].url, '/recovery-task');
    page.resolve(0, { message: 'Recovery task failed' }, false); await action;
    assert.equal(page.progress[0].closed, true);
});

test('missing progress UI reports unavailable creation without a hidden mutation', async () => {
    const page = createPage({ busyAvailable: false });
    await (await page.taskButton()).fire('click');
    assert.equal(page.requests.length, 0);
    assert.equal(page.toast, 'Task creation is unavailable. Reload the page and try again.');
});
