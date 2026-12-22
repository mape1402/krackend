const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

// Execute the currently resolved published Layout API, not a replacement toast.
const packageRoot = process.env.NUGET_PACKAGES || path.join(os.homedir(), '.nuget', 'packages');
const layout = fs.readFileSync(path.join(packageRoot, 'zoorce.web.ui.layout', '1.4.0', 'staticwebassets', 'js', 'zoorce-layout.js'), 'utf8');
const messages = fs.readFileSync(path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-messages.js'), 'utf8');

function createPage() {
    let focusCalls = 0;
    let blockingHosts = 0;
    const timers = [];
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
        body: { appendChild() { blockingHosts++; } },
        querySelector(selector) { return selector === '[data-z-toast-stack]' ? stack : null; },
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
    return { window, stack, timers, focusCalls: () => focusCalls, blockingHosts: () => blockingHosts };
}

test('consumer success renders a nonblocking encoded toast through published Zoorce Layout 1.4.0', async () => {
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
