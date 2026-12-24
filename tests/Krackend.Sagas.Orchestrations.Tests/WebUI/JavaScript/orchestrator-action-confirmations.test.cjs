const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../../../..');

function element(tag) {
    return {
        tagName: tag.toUpperCase(), dataset: {}, children: [], attributes: {}, listeners: {},
        classList: { add() {}, remove() {} },
        setAttribute(name, value) { this.attributes[name] = value; },
        append(...items) { this.children.push(...items); },
        prepend(item) { this.children.unshift(item); },
        replaceChildren(...items) { this.children = items; },
        addEventListener(name, callback) { this.listeners[name] = callback; },
        cloneNode() { return { ...this }; }
    };
}

function find(node, predicate) {
    if (predicate(node)) return node;
    for (const child of node.children || []) {
        const result = find(child, predicate);
        if (result) return result;
    }
    return null;
}

function catalog(kind) {
    const form = {
        dataset: { activeUrl: '/active', inactiveUrl: '/inactive' },
        elements: Object.fromEntries(['id', 'domainId', 'teamId', 'orchestrationId', 'metadataDescriptorId', 'runtimeNodeId', 'isActive', 'status'].map(name => [name, { value: '' }])),
        requestSubmit() { this.requested = (this.requested || 0) + 1; }
    };
    const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-catalog.js'), 'utf8');
    const start = source.indexOf('const button = (icon, label) => {');
    const end = source.indexOf('const compactActions = item => {', start);
    assert.ok(start > 0 && end > start);
    const context = { kind, form, document: { createElement: element, getElementById() { return form; } } };
    vm.runInNewContext(`${source.slice(start, end)}; this.render = actions;`, context);
    return { form, render: context.render };
}

for (const kind of ['teams', 'domains', 'orchestrations']) {
    for (const active of [true, false]) {
        test(`${kind}: ${active ? 'deactivation' : 'activation'} names the actual item and action before submission`, () => {
            const page = catalog(kind);
            const tree = page.render({ id: 'item-A', displayName: '<literal item>', isActive: active, tags: [] });
            const labelled = find(tree, node => node.attributes?.['aria-label']);
            assert.equal(labelled.dataset.zTooltipText, labelled.attributes['aria-label']);
            const action = find(tree, node => node.listeners?.click);
            assert.ok(action);
            action.listeners.click();
            assert.equal(page.form.dataset.confirm, 'true');
            assert.ok(page.form.dataset.confirmMessage.includes('"<literal item>"'));
            assert.match(page.form.dataset.confirmTitle, active ? /Disable|inactive/ : /Enable|active/);
            assert.equal(page.form.requested, 1);
            if (kind === 'orchestrations') assert.equal(page.form.action, active ? '/inactive' : '/active');
            else assert.equal(page.form.elements.isActive.value, String(!active));
        });
    }
}

for (const [status, action, expected] of [
    ['Enabled', 'Suspend node', 'Suspend'], ['Pending', 'Suspend node', 'Suspend'],
    ['Suspend', 'Mark pending', 'Pending'], ['Suspend', 'Enable node', 'Enabled']
]) {
    test(`runtime node ${action} confirms the exact state and identity`, () => {
        const page = catalog('runtime-nodes');
        const tree = page.render({ id: 'runtime-A', displayName: 'Runtime A', node: { status } });
        const labelled = find(tree, node => node.attributes?.['aria-label']);
        assert.equal(labelled.dataset.zTooltipText, labelled.attributes['aria-label']);
        find(tree, node => node.textContent === action).listeners.click();
        assert.equal(page.form.dataset.confirmTitle, action);
        assert.ok(page.form.dataset.confirmMessage.includes('"Runtime A"'));
        assert.equal(page.form.elements.runtimeNodeId.value, 'runtime-A');
        assert.equal(page.form.elements.status.value, expected);
    });
}

test('runtime node delete retains its reference-preservation explanation', () => {
    const page = catalog('runtime-nodes');
    const tree = page.render({ id: 'runtime-A', displayName: 'Runtime A', node: { status: 'Enabled' } });
    find(tree, node => node.textContent === 'Delete node').listeners.click();
    assert.equal(page.form.dataset.confirmTitle, 'Delete node');
    assert.match(page.form.dataset.confirmMessage, /Existing release references will be preserved/);
});

test('metadata delete retains the snapshot explanation and names the selected descriptor', () => {
    const page = catalog('metadata');
    const tree = page.render({ id: 'metadata-A', displayName: 'Metadata A' });
    find(tree, node => node.textContent === 'Delete metadata').listeners.click();
    assert.equal(page.form.elements.metadataDescriptorId.value, 'metadata-A');
    assert.match(page.form.dataset.confirmMessage, /"Metadata A".*snapshots keep their copied schema/);
});

function runtimeActions(item) {
    const token = { name: '__RequestVerificationToken', value: 'test-only-token', cloneNode() { return { name: this.name, value: this.value }; } };
    const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/wwwroot/js/orchestrator-runtime-design-nodes.js'), 'utf8');
    const start = source.indexOf('const make = (tag, className, text) => {');
    const end = source.indexOf('const catalogGrid = window.KrackendCatalogGrid.mount', start);
    assert.ok(start > 0 && end > start);
    const context = {
        root: { dataset: { statusUrl: '/status', checkUrl: '/check' } },
        document: { createElement: element, querySelector() { return token; } }
    };
    vm.runInNewContext(`${source.slice(start, end)}; this.render = actions;`, context);
    return context.render(item);
}

for (const [status, label, expected] of [
    ['Enabled', 'Suspend node', 'Suspend'], ['Pending', 'Suspend node', 'Suspend'],
    ['Suspend', 'Mark pending', 'Pending'], ['Suspend', 'Enable node', 'Enabled']
]) {
    test(`design node ${label} creates a confirmed POST with the existing CSRF token`, () => {
        const tree = runtimeActions({ id: 'design-A', name: 'Design A', status });
        const form = find(tree, node => node.tagName === 'FORM' && node.children.some(child => child.textContent === label));
        assert.equal(form.method, 'post');
        assert.equal(form.dataset.confirm, 'true');
        assert.equal(form.dataset.confirmTitle, label);
        assert.ok(form.dataset.confirmMessage.includes('"Design A"'));
        assert.equal(form.children.find(child => child.name === 'designNodeId').value, 'design-A');
        assert.equal(form.children.find(child => child.name === 'status').value, expected);
        assert.equal(form.children.find(child => child.name === '__RequestVerificationToken').value, 'test-only-token');
    });
}

test('connection probes remain outside the state-change confirmation path', () => {
    const tree = runtimeActions({ id: 'design-A', name: 'Design A', status: 'Enabled', distributionMode: 'HybridSync' });
    const form = find(tree, node => node.tagName === 'FORM' && node.children.some(child => child.textContent === 'Check connection'));
    assert.equal(form.dataset.confirm, undefined);
    assert.equal(form.action, '/check');
});

function versionActions(action) {
    const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestrator-versions.js'), 'utf8');
    const start = source.indexOf('const actionLabels = '), end = source.indexOf('if (gridToolbar)', start);
    const context = { make(tag, className, text) { const node = element(tag); node.className = className; node.textContent = text; return node; },
        root: { dataset: { orchestrationId: 'orchestration-A', actionUrl: '/action', exportUrl: '/export' } },
        roadmapUrl: id => `/roadmap/${id}`, document: { createElement: element, querySelector() {
            return { name: '__RequestVerificationToken', value: 'fixture-only', cloneNode() { return { name: this.name, value: this.value }; } };
        } } };
    vm.runInNewContext(`${source.slice(start, end)}; this.render = actions;`, context);
    return find(context.render({ id: 'version-A', version: '<selected version>', actions: [action] }), node => node.tagName === 'FORM');
}

for (const action of ['RequestDeployment', 'RequestDeprecation', 'RequestArchive', 'Abandon']) {
    test(`version ${action} requires confirmation for the exact submitted candidate`, () => {
        const form = versionActions(action);
        assert.equal(form.dataset.confirm, 'true');
        assert.ok(form.dataset.confirmMessage.includes('"<selected version>"'));
        assert.equal(form.dataset.confirmAccept, form.children.find(node => node.tagName === 'BUTTON').textContent);
        assert.equal(form.children.find(node => node.name === 'versionId').value, 'version-A');
        assert.equal(form.children.find(node => node.name === 'action').value, action);
        assert.equal(form.children.find(node => node.name === '__RequestVerificationToken').value, 'fixture-only');
        assert.equal(form.action, '/action');
    });
}

for (const action of ['OpenReview', 'ExportVersion']) {
    test(`version ${action} does not acquire mutation-confirmation copy`, () => {
        assert.equal(versionActions(action).dataset.confirm, undefined);
    });
}

function artifactActions(status, lifecycleStatus) {
    const form = { dataset: { orchestratorBusy: 'true' }, elements: { artifactId: { value: '' } }, requestSubmit() { this.requested = true; } };
    const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/wwwroot/js/orchestrator-runtime-artifacts.js'), 'utf8');
    const start = source.indexOf('const make = (tag, className, text) => {'), end = source.indexOf('const catalogGrid = ', start);
    const context = { kind: 'versions', root: { dataset: {} }, document: { createElement: element, getElementById() { return form; } } };
    vm.runInNewContext(`${source.slice(start, end)}; this.render = cardActions;`, context);
    return { form, tree: context.render({ id: 'artifact-A', version: '<selected version>', isActive: true, status, lifecycleStatus, totalTriggerCount: 1 }) };
}

for (const [status, lifecycle, label, title] of [
    ['Ready', 'Deployed', 'Request standup', 'Request standup'],
    ['Draining', 'Deprecated', 'Rollback to this version', 'Request rollback']
]) {
    test(`artifact ${title} confirms the selected version before its existing busy POST`, () => {
        const page = artifactActions(status, lifecycle);
        find(page.tree, node => node.textContent === label).listeners.click();
        assert.equal(page.form.dataset.confirm, 'true');
        assert.equal(page.form.dataset.confirmTitle, title);
        assert.ok(page.form.dataset.confirmMessage.includes('"<selected version>"'));
        assert.equal(page.form.elements.artifactId.value, 'artifact-A');
        assert.equal(page.form.dataset.orchestratorBusy, 'true');
        assert.equal(page.form.requested, true);
    });
}
