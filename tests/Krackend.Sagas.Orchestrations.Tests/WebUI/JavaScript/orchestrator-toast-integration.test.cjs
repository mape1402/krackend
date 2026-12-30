const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');
const resolvePublishedZoorcePackage = require('./published-zoorce-package.cjs');

// Execute the currently resolved published Layout API, not a replacement toast.
const { directory, version: layoutVersion } = resolvePublishedZoorcePackage('Zoorce.Web.UI.Layout');
const layout = fs.readFileSync(path.join(directory, 'staticwebassets', 'js', 'zoorce-layout.js'), 'utf8');
const messages = fs.readFileSync(path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-messages.js'), 'utf8');
const designer = fs.readFileSync(path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');

function createPage() {
    let focusCalls = 0;
    let blockingHosts = 0;
    const timers = [];
    const legacyToasts = [];
    const element = tag => ({
        tag, children: [], dataset: {}, attributes: {}, listeners: {}, textContent: '',
        classList: { contains() { return false; }, add() {}, remove() {} },
        append(...children) { this.children.push(...children); },
        prepend(child) { this.children.unshift(child); },
        setAttribute(name, value) { this.attributes[name] = value; },
        addEventListener(name, handler) { this.listeners[name] = handler; },
        querySelector(selector) { return selector === '[data-z-toast-dismiss]' ? this.children.find(child => child.dataset.zToastDismiss !== undefined) : null; },
        focus() { focusCalls++; }, remove() { this.removed = true; }
    });
    const stack = element('div');
    const document = {
        readyState: 'complete', documentElement: { dataset: { zoorceTheme: 'light' } },
        body: { appendChild() { blockingHosts++; }, append(element) { legacyToasts.push(element); } },
        querySelector(selector) { return selector === '[data-z-toast-stack]' ? stack : selector === '[data-roadmap-toast]' ? legacyToasts[0] || null : null; },
        querySelectorAll() { return []; }, getElementById() { return null; },
        createElement: element, addEventListener() {}, removeEventListener() {}, dispatchEvent() {}
    };
    const window = {
        addEventListener() {}, location: { pathname: '/', hash: '' },
        matchMedia() { return { matches: true, addEventListener() {} }; },
        setTimeout(callback, duration) { timers.push({ callback, duration }); return timers.length; },
        clearTimeout() {}
    };
    const context = vm.createContext({ document, window, localStorage: { getItem() { return null; } }, CustomEvent: class {} });
    vm.runInContext(layout, context);
    vm.runInContext(messages, context);
    const notify = designer.slice(designer.indexOf('const notify ='), designer.indexOf('const confirmAction ='));
    vm.runInContext(notify.replace('const notify =', 'this.designerNotify ='), context);
    return { window, stack, timers, legacyToasts, designerNotify: context.designerNotify,
        focusCalls: () => focusCalls, blockingHosts: () => blockingHosts };
}

test(`consumer success renders a nonblocking encoded toast through resolved published Zoorce Layout ${layoutVersion}`, async () => {
    const page = createPage();
    assert.equal(await page.window.OrchestratorMessages.notify({ title: '<team>', message: '<img onerror=alert(1)>', type: 'success' }), true);
    assert.equal(page.stack.children.length, 1);
    const toast = page.stack.children[0];
    assert.equal(toast.className, 'z-toast z-toast-success');
    assert.equal(toast.attributes.role, 'status');
    assert.equal(toast.children[1].children[0].textContent, '<team>');
    assert.equal(toast.children[1].children[1].textContent, '<img onerror=alert(1)>');
    assert.equal(toast.children[2].attributes['aria-label'], 'Dismiss notification');
    assert.equal(page.focusCalls(), 0);
    assert.equal(page.blockingHosts(), 0);
    assert.equal(page.timers[0].duration, 5200);
});

test('success remains visible and dismissible when returned from an awaited consumer operation', async () => {
    const page = createPage();
    await page.window.OrchestratorMessages.notify({ title: 'Environment saved', message: 'Saved.', type: 'success' });
    const toast = page.stack.children[0];
    toast.children[2].listeners.click();
    page.timers.find(timer => timer.duration === 180).callback();
    assert.equal(toast.removed, true);
    assert.equal(page.blockingHosts(), 0);
});

test('actual designer success uses the same published nonblocking toast without a second local notification', async () => {
    const page = createPage(); page.designerNotify('<stage> saved.', 'success');
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(page.stack.children.length, 1); assert.equal(page.legacyToasts.length, 0);
    const toast = page.stack.children[0];
    assert.equal(toast.className, 'z-toast z-toast-success');
    assert.equal(toast.children[1].children[1].textContent, '<stage> saved.');
    assert.equal(page.focusCalls(), 0); assert.equal(page.blockingHosts(), 0);
});

test('a legacy designer host without the shared adapter retains visible local success feedback', () => {
    const page = createPage(); delete page.window.OrchestratorMessages;
    page.designerNotify('Task saved.', 'success');
    assert.equal(page.stack.children.length, 0); assert.equal(page.legacyToasts.length, 1);
    assert.equal(page.legacyToasts[0].textContent, 'Task saved.'); assert.equal(page.legacyToasts[0].hidden, false);
});

test('designer warnings retain their existing feedback without entering a blocking message', () => {
    const page = createPage(); page.designerNotify('Clipboard unavailable.', 'warning');
    assert.equal(page.stack.children.length, 0); assert.equal(page.legacyToasts[0].dataset.tone, 'warning');
    assert.equal(page.blockingHosts(), 0);
});

test('a synchronous notification failure cannot reject the completed designer operation', () => {
    const page = createPage(); page.window.OrchestratorMessages.notify = () => { throw new Error('private rendering details'); };
    assert.doesNotThrow(() => page.designerNotify('Task saved.', 'success'));
    assert.equal(page.legacyToasts.length, 0);
});

test('an asynchronous notification failure cannot reject or repeat the completed designer operation', async () => {
    const page = createPage(); let attempts = 0;
    page.window.OrchestratorMessages.notify = () => { attempts++; return Promise.reject(new Error('private rendering details')); };
    page.designerNotify('Task saved.', 'success'); await new Promise(resolve => setImmediate(resolve));
    assert.equal(attempts, 1); assert.equal(page.legacyToasts.length, 0);
});
