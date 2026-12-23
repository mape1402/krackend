const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

function createMessages(elements = {}, sharedToasts = null) {
    const listeners = new Map();
    const buttons = new Map();
    const host = {
        classList: { add() {}, remove() {} },
        setAttribute() {},
        set innerHTML(value) {
            this.content = value;
            buttons.clear();
        },
        querySelector(selector) {
            if (selector.includes('cancel') && !this.content.includes('orchestrator-message-cancel')) return null;
            if (!buttons.has(selector)) buttons.set(selector, {
                focus() { document.activeElement = this; },
                addEventListener(name, callback) { this[name] = callback; }
            });
            return buttons.get(selector);
        }
    };
    const document = {
        readyState: 'complete',
        body: { appendChild() {} },
        getElementById(id) { return elements[id] || null; },
        createElement(tag) {
            if (tag === 'span') return { dataset: {}, classList: { add() {}, remove() {} }, textContent: '' };
            return host;
        },
        querySelector(selector) { return selector === '[data-z-toast-stack]' && sharedToasts?.host !== false ? sharedToasts : null; },
        querySelectorAll() { return []; },
        addEventListener(name, listener) {
            if (!listeners.has(name)) listeners.set(name, new Set());
            listeners.get(name).add(listener);
        },
        removeEventListener(name, listener) { listeners.get(name)?.delete(listener); }
    };
    const window = { addEventListener() {}, Zoorce: sharedToasts?.api };
    const script = path.resolve(__dirname, '../../../../src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-messages.js');
    vm.runInNewContext(fs.readFileSync(script, 'utf8'), { document, window });
    return {
        messages: window.OrchestratorMessages,
        dispatch(form, submitter = null, defaultPrevented = false) {
            const event = { target: form, submitter, defaultPrevented, preventDefault() { this.defaultPrevented = true; } };
            const completion = [...(listeners.get('submit') || [])][0](event);
            return { event, completion };
        },
        submit(form, submitter = null) { return this.dispatch(form, submitter).completion; },
        closeDialog(dialog) { for (const listener of listeners.get('zoorce:dialog:close') || []) listener({ target: dialog }); },
        key(key, shiftKey = false) {
            const event = { key, shiftKey, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } };
            for (const listener of [...(listeners.get('keydown') || [])]) listener(event);
            return event;
        },
        focus(element) { document.activeElement = element; },
        focused() { return document.activeElement; },
        button(selector) { return host.querySelector(selector); },
        accept() { host.querySelector('.orchestrator-message-accept').click(); },
        modalContent() { return host.content || ''; },
        keyListeners() { return listeners.get('keydown')?.size || 0; }
    };
}

test('Escape still closes a confirmation after other keys', async () => {
    const ui = createMessages();
    const result = ui.messages.confirm({ title: 'Confirm', message: 'Continue?' });
    ui.key('Tab');
    ui.key('Escape');
    assert.equal(await result, false);
    assert.equal(ui.keyListeners(), 0);
});

function confirmedForm(ui) {
    const id = { type: 'hidden', name: 'id', value: 'node-A' };
    const token = { type: 'hidden', name: '__RequestVerificationToken', value: 'test-only-token' };
    const submitted = [];
    const form = {
        tagName: 'FORM', isConnected: true, action: '/nodes?handler=Suspend', method: 'post',
        enctype: 'application/x-www-form-urlencoded', target: '',
        dataset: { confirm: 'true', confirmTitle: 'Suspend node', confirmMessage: 'Suspend node A?', confirmAccept: 'Suspend' },
        elements: [id, token], setAttribute() {}, querySelectorAll() { return []; },
        requestSubmit(submitter = null) {
            const { event } = ui.dispatch(form, submitter);
            if (!event.defaultPrevented) submitted.push({ action: form.action, id: id.value, submitter });
        }
    };
    const button = { type: 'submit', name: 'command', value: 'suspend', isConnected: true, form };
    form.elements.push(button);
    return { form, id, token, button, submitted };
}

test('a confirmed form submits once and preserves the original submitter', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    const pending = ui.submit(state.form, state.button);
    assert.equal(state.submitted.length, 0);
    ui.accept();
    await pending;
    assert.equal(state.submitted.length, 1);
    assert.equal(state.submitted[0].submitter, state.button);
    assert.equal(state.submitted[0].id, 'node-A');
    assert.equal(state.form.dataset.orchestratorSubmitReady, undefined);
});

test('Escape denies the mutation and a later attempt requires its own confirmation', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    const first = ui.submit(state.form);
    ui.key('Escape');
    await first;
    assert.equal(state.submitted.length, 0);
    const next = ui.submit(state.form);
    assert.equal(ui.keyListeners(), 1);
    ui.accept();
    await next;
    assert.equal(state.submitted.length, 1);
});

test('duplicate submits of a pending form do not queue another destructive prompt', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    const first = ui.submit(state.form);
    await ui.submit(state.form);
    ui.accept();
    await first;
    assert.equal(state.submitted.length, 1);
    assert.equal(ui.keyListeners(), 0);
});

for (const [name, change] of [
    ['target identity', state => { state.id.value = 'node-B'; }],
    ['CSRF token', state => { state.token.value = 'another-test-token'; }],
    ['handler URL', state => { state.form.action = '/nodes?handler=Delete'; }],
    ['method', state => { state.form.method = 'get'; }],
    ['target window', state => { state.form.target = '_blank'; }],
    ['prompt copy', state => { state.form.dataset.confirmMessage = 'Delete another node?'; }],
    ['removed form', state => { state.form.isConnected = false; }],
    ['removed submitter', state => { state.button.isConnected = false; }],
    ['disabled submitter', state => { state.button.disabled = true; }],
    ['submitter destination', state => { state.button.formAction = '/other'; }],
    ['new control', state => { state.form.elements.push({ name: 'extra', value: 'new' }); }],
    ['replaced control', state => { state.form.elements[0] = { ...state.id }; }],
    ['disabled field', state => { state.id.disabled = true; }]
]) {
    test(`a pending confirmation cannot authorize changed ${name}`, async () => {
        const ui = createMessages();
        const state = confirmedForm(ui);
        const pending = ui.submit(state.form, state.button);
        change(state);
        ui.accept();
        await pending;
        assert.equal(state.submitted.length, 0);
        assert.equal(ui.keyListeners(), 0);
    });
}

test('reusing a hidden action form cannot turn the first item approval into another mutation', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    const first = ui.submit(state.form);
    state.id.value = 'node-B';
    await ui.submit(state.form);
    ui.accept();
    await first;
    assert.equal(state.submitted.length, 0);
    const retry = ui.submit(state.form);
    ui.accept();
    await retry;
    assert.equal(state.submitted[0].id, 'node-B');
});

test('checkbox, multi-select and file changes invalidate confirmation privately', async () => {
    for (const [field, change] of [
        [{ type: 'checkbox', name: 'enabled', checked: false }, field => { field.checked = true; }],
        [{ type: 'select-multiple', name: 'roles', multiple: true, selectedOptions: [{ value: 'reader' }] }, field => { field.selectedOptions = [{ value: 'operator' }]; }],
        [{ type: 'file', name: 'input', files: [{}] }, field => { field.files = [{}]; }]
    ]) {
        const ui = createMessages();
        const state = confirmedForm(ui);
        state.form.elements.push(field);
        const pending = ui.submit(state.form);
        change(field);
        ui.accept();
        await pending;
        assert.equal(state.submitted.length, 0);
        assert.ok(!ui.modalContent().includes('__RequestVerificationToken'));
    }
});

test('an unchanged multiple-file form keeps the selected files when confirmed', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    const files = [{ name: 'one.json' }, { name: 'two.json' }];
    state.form.elements.push({ name: 'uploads', type: 'file', multiple: true, files });
    const pending = ui.submit(state.form);
    ui.accept();
    await pending;
    assert.equal(state.submitted.length, 1);
    assert.equal(state.form.elements.at(-1).files, files);
});

test('a change during the resubmission event cannot consume an older approval', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    state.form.requestSubmit = () => {
        state.id.value = 'node-B';
        const { event } = ui.dispatch(state.form);
        assert.equal(event.defaultPrevented, true);
    };
    const pending = ui.submit(state.form);
    ui.accept();
    await pending;
    assert.equal(state.submitted.length, 0);
});

test('a failed native resubmission does not retain a reusable approval', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    state.form.requestSubmit = () => { throw new Error('Detached test submitter'); };
    const pending = ui.submit(state.form);
    ui.accept();
    await assert.rejects(pending, /Detached test submitter/);
    const retry = ui.submit(state.form);
    assert.equal(ui.keyListeners(), 1);
    ui.key('Escape');
    await retry;
});

test('a submission already prevented by its owner does not start another flow', async () => {
    const ui = createMessages();
    const state = confirmedForm(ui);
    await ui.dispatch(state.form, null, true).completion;
    assert.equal(ui.keyListeners(), 0);
    assert.equal(state.submitted.length, 0);
});

test('confirmation focuses the safe action, traps both Tab directions and restores focus', async () => {
    const ui = createMessages();
    const opener = { isConnected: true, focus() { ui.focus(opener); } };
    ui.focus(opener);
    const pending = ui.messages.confirm({ title: 'Delete', message: 'Delete this item?' });
    const cancel = ui.button('.orchestrator-message-cancel');
    const accept = ui.button('.orchestrator-message-accept');
    assert.equal(ui.focused(), cancel);
    assert.equal(ui.key('Tab', true).defaultPrevented, true);
    assert.equal(ui.focused(), accept);
    assert.equal(ui.key('Tab').defaultPrevented, true);
    assert.equal(ui.focused(), cancel);
    ui.key('Escape');
    assert.equal(await pending, false);
    assert.equal(ui.focused(), opener);
});

test('closing a Zoorce dialog clears its previous form validation', () => {
    const ui = createMessages();
    const calls = [];
    const invalid = { classList: { remove(value) { calls.push(value); } }, removeAttribute(value) { calls.push(value); } };
    const form = { querySelectorAll(selector) { return selector === '.is-invalid' || selector === '[aria-invalid="true"]' ? [invalid] : []; } };
    ui.closeDialog({ querySelectorAll(selector) { return selector === 'form' ? [form] : []; } });
    assert.deepEqual(calls, ['is-invalid', 'aria-invalid']);
});

test('validation displays the field error and immediately focuses the invalid tab', async () => {
    const calls = [];
    const ui = createMessages({ general: { click() { calls.push('tab'); } } });
    const field = {
        name: 'Input.Name', type: 'text', value: '', dataset: {},
        getAttribute(name) { return name === 'data-val-required' ? 'Name is required.' : null; },
        setAttribute() {},
        classList: { add() {}, remove() {} },
        closest(selector) { return selector === '[role="tabpanel"]' ? { getAttribute() { return 'general'; } } : null; },
        focus() { calls.push('focus'); },
        insertAdjacentElement(position, element) { calls.push(element.textContent || 'error'); }
    };
    const form = {
        tagName: 'FORM', dataset: { orchestratorValidate: 'true' }, elements: [field],
        setAttribute() {}, querySelectorAll() { return []; },
        querySelector(selector) { return selector === '.is-invalid' ? field : null; }
    };
    field.form = form;
    await ui.submit(form);
    assert.deepEqual(calls, ['error', 'tab', 'focus']);
});

test('wizard validation returns false for missing fields and true after correction', () => {
    const ui = createMessages();
    let invalid = false;
    const field = {
        name: 'Input.Name', type: 'text', value: '', dataset: {},
        getAttribute(name) { return name === 'data-val-required' ? 'Name is required.' : null; },
        setAttribute() {}, removeAttribute() {},
        classList: { add() { invalid = true; }, remove() { invalid = false; } },
        closest() { return null; }, focus() {}, insertAdjacentElement() {}
    };
    const form = {
        elements: [field], querySelectorAll(selector) { return selector === '.is-invalid' && invalid ? [field] : []; },
        querySelector(selector) { return selector === '.is-invalid' && invalid ? field : null; }
    };
    field.form = form;
    assert.equal(ui.messages.validateForm(form), false);
    field.value = 'Example';
    assert.equal(ui.messages.validateForm(form), true);
    assert.equal(ui.messages.validateForm(null), false);
});

test('closing a message removes its listener before the next message', async () => {
    const ui = createMessages();
    const first = ui.messages.notify({ title: 'First' });
    ui.accept();
    assert.equal(await first, true);
    assert.equal(ui.keyListeners(), 0);
    const second = ui.messages.confirm({ title: 'Second' });
    assert.equal(ui.keyListeners(), 1);
    ui.key('Escape');
    assert.equal(await second, false);
    assert.equal(ui.keyListeners(), 0);
});

test('success uses the shared Zoorce toast without entering the blocking dialog queue', async () => {
    const calls = [];
    const ui = createMessages({}, { api: { success(title, message) { calls.push([title, message]); } } });
    assert.equal(await ui.messages.notify({ title: 'Saved <team>', message: '<script>literal</script>', type: 'success' }), true);
    assert.deepEqual(calls, [['Saved <team>', '<script>literal</script>']]);
    assert.equal(ui.modalContent(), '');
    assert.equal(ui.keyListeners(), 0);
    const confirmation = ui.messages.confirm({ title: 'Disable', message: 'Continue?' });
    ui.key('Escape');
    assert.equal(await confirmation, false);
});

test('success does not consume or replace a pending destructive confirmation', async () => {
    const calls = [];
    const ui = createMessages({}, { api: { success(title) { calls.push(title); } } });
    const confirmation = ui.messages.confirm({ title: 'Delete', message: 'Continue?' });
    await ui.messages.notify({ title: 'Saved', type: 'SUCCESS' });
    assert.deepEqual(calls, ['Saved']);
    assert.equal(ui.keyListeners(), 1);
    assert.ok(ui.modalContent().includes('Delete'));
    ui.key('Escape');
    assert.equal(await confirmation, false);
});

test('success on a legacy host without a toast region retains visible feedback', async () => {
    const ui = createMessages({}, { host: false, api: { success() { throw new Error('Should not silently drop feedback'); } } });
    const result = ui.messages.notify({ title: 'Legacy saved', type: 'success' });
    assert.ok(ui.modalContent().includes('Legacy saved'));
    ui.accept();
    assert.equal(await result, true);
});

test('error notifications remain explicit and do not report toast success', async () => {
    const ui = createMessages({}, { api: { success() { throw new Error('Error must not become success'); } } });
    const result = ui.messages.notify({ title: 'Save failed', type: 'error' });
    assert.ok(ui.modalContent().includes('Save failed'));
    ui.accept();
    assert.equal(await result, true);
});
