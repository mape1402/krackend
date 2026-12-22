const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const settle = () => new Promise(resolve => setImmediate(resolve));

function editor(side, { clipboard = false, fallbackResult = true, helper = true, owner = true } = {}) {
    const writes = [], timers = [], handlers = new Map();
    const dialog = { hidden: false, addEventListener(name, handler) { handlers.set(name, handler); },
        fire(name, target = dialog) { handlers.get(name)?.({ target }); } };
    const output = { value: 'synthetic-copy-value', selectionStart: 2, selectionEnd: 4, selectionDirection: 'forward',
        focus() { document.activeElement = this; }, select() { this.selectionStart = 0; this.selectionEnd = this.value.length; },
        setSelectionRange(start, end, direction) { this.selectionStart = start; this.selectionEnd = end; this.selectionDirection = direction; } };
    const button = { textContent: 'Copy', disabled: false }, status = { textContent: '' };
    const opener = { focus() { document.activeElement = this; } };
    let fallbacks = 0;
    const document = { activeElement: opener, getElementById: id => ({ generatedCredentialsJsonOutput: output,
        copyGeneratedCredentialsButton: button, generatedCredentialsCopyStatus: status })[id],
        execCommand() { fallbacks++; return fallbackResult; } };
    const navigator = { clipboard: clipboard ? { writeText(value) { return new Promise((resolve, reject) => writes.push({ value, resolve, reject })); } } : undefined };
    const window = { setTimeout(callback) { timers.push({ callback, cancelled: false }); return timers.length - 1; },
        clearTimeout(index) { if (timers[index]) timers[index].cancelled = true; } };
    const context = vm.createContext({ window, document, navigator, generatedCredentialsModal: dialog, generatedCredentialsModalElement: dialog,
        currentNode: owner ? { dataset: { id: 'node-A' } } : null });
    const helperPath = path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-copy-feedback.js');
    if (helper && fs.existsSync(helperPath)) vm.runInContext(fs.readFileSync(helperPath, 'utf8'), context);
    const page = side === 'CP' ? 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDistribution/Pages/RuntimeNodes/Index.cshtml'
        : 'src/Krackend.Sagas.Orchestrations.Runtime.WebUI/Areas/OrchestratorRuntime/Pages/DesignNodes/Index.cshtml';
    const source = fs.readFileSync(path.join(root, page), 'utf8');
    const marker = source.includes('const generatedCredentialCopy =') ? 'const generatedCredentialCopy =' : 'const copyGeneratedCredentials =';
    const start = source.indexOf(marker), end = source.indexOf('const handleNext =', start);
    assert.ok(start > 0 && end > start);
    vm.runInContext(source.slice(start, end) + '\nthis.copy = copyGeneratedCredentials;', context);
    return { output, button, status, dialog, document, opener, writes, timers,
        copy: () => context.copy(), fallbacks: () => fallbacks,
        changeOwner() { context.currentNode = { dataset: { id: 'node-B' } }; },
        recycleOwner() { context.currentNode.dataset.id = 'node-B'; } };
}

for (const side of ['CP', 'Runtime']) {
    test(`${side} a declined legacy clipboard copy cannot display Copied`, async () => {
        const ui = editor(side, { fallbackResult: false }); await ui.copy();
        assert.equal(ui.button.textContent, 'Copy'); assert.match(ui.status.textContent, /Copy failed/);
    });

    test(`${side} clipboard rejection uses static local feedback without leaking its exception`, async () => {
        const ui = editor(side, { clipboard: true }); const copying = ui.copy();
        ui.writes[0].reject(new Error('private-clipboard-canary'));
        await assert.doesNotReject(copying);
        assert.match(ui.status.textContent, /Copy failed/); assert.equal(ui.status.textContent.includes('canary'), false);
    });

    test(`${side} Copied appears only after the current clipboard write resolves`, async () => {
        const ui = editor(side, { clipboard: true }); const copying = ui.copy();
        assert.equal(ui.writes.length, 1); assert.equal(ui.writes[0].value, ui.output.value);
        assert.equal(ui.button.disabled, true); assert.equal(ui.button.textContent, 'Copy');
        ui.writes[0].resolve(); await copying;
        assert.equal(ui.button.textContent, 'Copied'); assert.equal(ui.button.disabled, false);
        assert.equal(ui.status.textContent, 'Copied to clipboard.');
        assert.equal(ui.status.textContent.includes(ui.output.value), false);
    });

    test(`${side} successful legacy copy restores the previous selection and focus`, async () => {
        const ui = editor(side); await ui.copy();
        assert.equal(ui.fallbacks(), 1); assert.equal(ui.button.textContent, 'Copied');
        assert.equal(ui.output.selectionStart, 2); assert.equal(ui.output.selectionEnd, 4);
        assert.equal(ui.output.selectionDirection, 'forward'); assert.equal(ui.document.activeElement, ui.opener);
    });

    test(`${side} copy cannot overlap an earlier write even after close and reopen`, async () => {
        const ui = editor(side, { clipboard: true }); const copying = ui.copy();
        await ui.copy(); assert.equal(ui.writes.length, 1);
        ui.dialog.hidden = true; ui.dialog.fire('zoorce:dialog:close');
        ui.output.value = 'newer-synthetic-copy-value'; ui.dialog.hidden = false; ui.dialog.fire('zoorce:dialog:open');
        await ui.copy(); assert.equal(ui.writes.length, 1); assert.equal(ui.button.disabled, true);
        ui.writes[0].resolve(); await copying;
        assert.equal(ui.button.textContent, 'Copy'); assert.equal(ui.status.textContent, ''); assert.equal(ui.button.disabled, false);
        const newer = ui.copy(); assert.equal(ui.writes.length, 2); ui.writes[1].resolve(); await newer;
        assert.equal(ui.button.textContent, 'Copied');
    });

    for (const change of ['changeOwner', 'recycleOwner']) {
        test(`${side} ${change} suppresses feedback from the previous owner`, async () => {
            const ui = editor(side, { clipboard: true }); const copying = ui.copy(); ui[change]();
            ui.writes[0].resolve(); await copying;
            assert.equal(ui.button.textContent, 'Copy'); assert.equal(ui.status.textContent, '');
            assert.equal(ui.button.disabled, false);
        });
    }

    test(`${side} newer displayed output survives a late clipboard result without stale feedback`, async () => {
        const ui = editor(side, { clipboard: true }); const copying = ui.copy();
        ui.output.value = 'newer-synthetic-copy-value'; ui.writes[0].resolve(); await copying;
        assert.equal(ui.output.value, 'newer-synthetic-copy-value'); assert.equal(ui.button.textContent, 'Copy');
        assert.equal(ui.status.textContent, '');
    });

    test(`${side} an obsolete feedback timer cannot reset a newer successful copy`, async () => {
        const ui = editor(side, { clipboard: true }); const first = ui.copy(); ui.writes[0].resolve(); await first;
        ui.dialog.fire('zoorce:dialog:open'); const second = ui.copy(); ui.writes[1].resolve(); await second;
        assert.equal(ui.timers[0].cancelled, true); ui.timers[0].callback();
        assert.equal(ui.button.textContent, 'Copied'); ui.timers[1].callback(); assert.equal(ui.button.textContent, 'Copy');
    });

    test(`${side} foreign or visible close notifications cannot reset current copy feedback`, async () => {
        const ui = editor(side, { clipboard: true }); const copying = ui.copy();
        ui.dialog.fire('zoorce:dialog:close', {}); ui.dialog.fire('zoorce:dialog:close');
        ui.writes[0].resolve(); await copying; assert.equal(ui.button.textContent, 'Copied');
    });

    test(`${side} hidden or empty output cannot trigger a clipboard write`, async () => {
        const ui = editor(side, { clipboard: true }); ui.dialog.hidden = true; await ui.copy();
        ui.dialog.hidden = false; ui.output.value = ''; await ui.copy(); assert.equal(ui.writes.length, 0);
    });

    test(`${side} server-rendered output can be copied before a node object is selected`, async () => {
        const ui = editor(side, { clipboard: true, owner: false }); const copying = ui.copy();
        ui.writes[0].resolve(); await copying; assert.equal(ui.button.textContent, 'Copied');
    });

    test(`${side} missing shared copy assets disable the action with static manual-copy feedback`, async () => {
        const ui = editor(side, { clipboard: true, helper: false }); await ui.copy();
        assert.equal(ui.button.disabled, true); assert.equal(ui.writes.length, 0);
        assert.match(ui.status.textContent, /Copy is unavailable/); assert.equal(ui.output.value, 'synthetic-copy-value');
    });
}
