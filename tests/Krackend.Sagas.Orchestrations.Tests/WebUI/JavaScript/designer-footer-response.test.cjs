const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '../../../..');
const source = fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const cases = [
    ['createForwardStageForm', '}));', 'forward', 'stage-A'],
    ['createTriggerForm', '}));', 'forward', 'trigger-A'],
    ['createParallelGroupForm', '}, view));', 'forward', undefined],
    ['createParallelGroupForm', '}, view));', 'compensation', 'group-A'],
    ['createCompensationStageForm', "}, 'compensation'));", 'compensation', 'stage-A'],
    ['createCompensationTaskForm', "}, 'compensation'));", 'compensation', 'task-A']
];

function callback([factory, terminator, view, id], response = {}, creating = false) {
    const start = source.indexOf('async permit =>', source.indexOf(`const ${factory} =`));
    const end = source.indexOf('\n        ' + terminator, start);
    assert.ok(start >= 0 && end > start);
    const code = source.slice(start, end) + '\n}';
    const values = {}, requests = [], reports = [];
    for (const match of code.matchAll(/\b(\w+)\.(?:value|checked|state)\b/g)) values[match[1]] = { value: '1', checked: false, state: { value: false } };
    for (const match of code.matchAll(/\b(\w+)\.value\(\)/g)) values[match[1]].value = () => 'CODE';
    const owner = {}, window = { location: { origin: 'https://test.invalid' } };
    const context = vm.createContext({ ...values, window, URL, Number,
        stageId: creating && factory.includes('Stage') ? '' : 'stage-A', taskId: creating ? '' : 'task-A', groupId: creating ? '' : 'group-A',
        orchestrationId: 'orch-A', versionId: 'version-A', parallelGroupId: '', view, payload: {}, token: 'fixture-only',
        model: { TriggerId: creating ? '' : 'trigger-A', HasEventValidation: false, EventValidationDsl: '', EventValidationErrorCode: 'TriggerValidationFailed' }, originalModel: {}, selectedRelations: new Set(factory === 'createCompensationTaskForm' ? [] : ['stage-B']),
        value: (payload, key, fallback) => payload[key] ?? fallback,
        workspace: { dataset: { saveStageUrl: '/stage', saveTriggerUrl: '/trigger', saveCompensationStageUrl: '/compensation-stage',
            saveCompensationTaskUrl: '/compensation-task', saveCompensationGroupUrl: '/compensation-group', stagePageTemplate: '/stage/__stageId__' } },
        handlerUrl: (url, handler) => `${url}?handler=${handler}`, syncSchemaBindings() {}, refreshRoadmap: async () => true,
        responseError: async () => 'private server response',
        fetch: async (url, options) => { requests.push({ url, options }); return { ok: true, redirected: false,
            json: async () => {
                const sent = JSON.parse(options.body), savedId = creating ? 'created-A' : id;
                const delayTicks = Math.max(0, sent.retryDelaySeconds) * 10000000;
                return { success: true, id: savedId, schemaKeyApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskSchemaKeyReceipt(sent.hasMessagingSchemaValidation || /[^\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/u.test(sent.messagingSchemaContractKey),
                        sent.messagingSchemaContractKey.replace(/^[\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+|[\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+$/gu, '')),
                    id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, schemaVersionApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskSchemaVersionReceipt(sent.hasMessagingSchemaValidation
                        || /[^\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/u.test(sent.messagingSchemaContractKey),
                        sent.messagingSchemaContractVersion === '' ? '1.0.0' : sent.messagingSchemaContractVersion.split('.').map(Number).join('.')),
                    id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, schemaControlsApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskSchemaControlsReceipt(sent.hasMessagingSchemaValidation,
                        sent.hasMessagingSchemaValidation || /[^\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/u.test(sent.messagingSchemaContractKey), sent.messagingSchemaStrictMode),
                    id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, relationTargetsApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskTargetsReceipt(sent.relations), id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, groupApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskGroupReceipt(sent.parallelGroupId), id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, activationApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskActivationReceipt(sent.relations.map(() => sent.activationPolicy)), id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, timeoutReconcileDelayApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskTimeoutReconcileDelayReceipt(sent.hasTimeoutPolicy && sent.timeoutBehavior === 'Reconcile',
                        Math.max(0, sent.timeoutReconcileDelaySeconds) * 10000000 === 9223372036854775808 ? '9223372036854775807'
                            : Math.trunc(Math.max(0, sent.timeoutReconcileDelaySeconds) * 10000000).toFixed(0)),
                    id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, timeoutReconcileApplied: factory === 'createCompensationTaskForm' ? {
                    ...compensationTaskTimeoutReconcileReceipt(sent.hasTimeoutPolicy && sent.timeoutBehavior === 'Reconcile', Math.max(0, sent.timeoutReconcileRetries)),
                    id: savedId, stageId: sent.stageId, versionId: sent.versionId
                } : undefined, timeoutResponseApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-timeout-response-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasTimeoutPolicy: sent.hasTimeoutPolicy, behavior: sent.hasTimeoutPolicy ? sent.timeoutBehavior : '',
                    action: sent.hasTimeoutPolicy && ['Wait', 'Reconcile'].includes(sent.timeoutBehavior) ? sent.timeoutAction : null,
                    waitTicks: sent.hasTimeoutPolicy && sent.timeoutBehavior === 'Wait'
                        ? Math.max(1, sent.timeoutWaitSeconds) * 10000000 === 9223372036854775808 ? '9223372036854775807' : Math.trunc(Math.max(1, sent.timeoutWaitSeconds) * 10000000).toFixed(0) : null
                } : undefined, timeoutBehaviorApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-timeout-behavior-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasTimeoutPolicy: sent.hasTimeoutPolicy, behavior: sent.hasTimeoutPolicy ? sent.timeoutBehavior : '',
                    failureCode: sent.hasTimeoutPolicy && sent.timeoutBehavior === 'Fail'
                        ? /[^\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/u.test(sent.timeoutFailErrorCode) ? sent.timeoutFailErrorCode : 'TIMEOUT' : null
                } : undefined, timeoutApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-timeout-duration-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasTimeoutPolicy: sent.hasTimeoutPolicy, timeoutTicks: sent.hasTimeoutPolicy
                        ? Math.max(1, sent.timeoutSeconds) * 10000000 === 9223372036854775808 ? '9223372036854775807' : Math.trunc(Math.max(1, sent.timeoutSeconds) * 10000000).toFixed(0) : null
                } : undefined, retryDelayApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-retry-delay-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasRetryPolicy: sent.hasRetryPolicy, delayTicks: sent.hasRetryPolicy
                        ? delayTicks === 9223372036854775808 ? '9223372036854775807' : Math.trunc(delayTicks).toFixed(0) : null
                } : undefined, retryApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-retry-controls-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasRetryPolicy: sent.hasRetryPolicy, maxRetries: sent.hasRetryPolicy ? Math.max(0, sent.retryMaxRetries) : null,
                    strategyType: sent.hasRetryPolicy ? 'Fixed' : '', stopOnNonRetryableError: sent.hasRetryPolicy ? sent.retryStopOnNonRetryableError : null
                } : undefined, messagingApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-messaging-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    topic: sent.topic.trim(), routingScope: sent.routingScope.trim() || null,
                    messagingVersion: sent.messagingVersion === '' ? '1.0.0' : sent.messagingVersion.split('.').map(Number).join('.')
                } : undefined, validationApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-validation-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasRequestValidation: sent.hasRequestValidation, requestValidationDsl: sent.hasRequestValidation ? sent.requestValidationDsl : '',
                    requestValidationErrorCode: sent.hasRequestValidation ? sent.requestValidationErrorCode.trim() || 'TriggerValidationFailed' : '',
                    hasResponseValidation: sent.hasResponseValidation, responseValidationDsl: sent.hasResponseValidation ? sent.responseValidationDsl : '',
                    responseValidationErrorCode: sent.hasResponseValidation ? sent.responseValidationErrorCode.trim() || 'TriggerValidationFailed' : ''
                } : undefined, executionApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-execution-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    dispatchType: sent.dispatchType, onErrorPolicy: sent.onErrorPolicy
                } : undefined, gateApplied: factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-gates-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    hasExecutionCondition: sent.hasExecutionCondition,
                    conditionExpression: sent.hasExecutionCondition ? sent.conditionExpression.trim() ? sent.conditionExpression : 'true' : '',
                    hasTransformation: sent.hasTransformation, transformationDsl: sent.hasTransformation && sent.transformationDsl.trim() ? sent.transformationDsl : ''
                } : undefined, eventApplied: factory === 'createTriggerForm' ? {
                    contract: 'forward-trigger-event-v1', id: savedId, versionId: new URL(url).searchParams.get('versionId'),
                    topic: sent.EventTopic.trim(), eventVersion: sent.EventVersion === '' ? '1.0.0' : sent.EventVersion.split('.').map(Number).join('.'),
                    hasValidation: sent.HasEventValidation, validationDsl: sent.HasEventValidation ? sent.EventValidationDsl : '',
                    validationErrorCode: sent.HasEventValidation ? sent.EventValidationErrorCode.trim() || 'TriggerValidationFailed' : ''
                } : undefined, applied: factory === 'createParallelGroupForm' && view === 'compensation' ? {
                    contract: 'compensation-group-fields-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    name: sent.name.trim(), joinPolicy: sent.joinPolicy, maxParallelAgents: sent.maxParallelAgents
                } : factory === 'createParallelGroupForm' && view === 'forward' ? {
                    contract: 'forward-group-fields-v1', id: sent.groupId, stageId: sent.stageId,
                    name: sent.name.trim().slice(0, 128), joinPolicy: sent.joinPolicy,
                    maxParallelAgents: sent.maxParallelAgents > 0 ? sent.maxParallelAgents : null
                } : factory === 'createTriggerForm' ? {
                    contract: 'forward-trigger-overview-v1', id: savedId, versionId: new URL(url).searchParams.get('versionId'),
                    key: sent.Key.trim(), triggerType: sent.TriggerType, description: sent.Description, isEnabled: sent.IsEnabled
                } : factory === 'createCompensationTaskForm' ? {
                    contract: 'compensation-task-overview-v1', id: savedId, stageId: sent.stageId, versionId: sent.versionId,
                    key: sent.key.trim(), name: sent.name.trim() || sent.key.trim(), notes: sent.notes.trim(), taskKind: sent.taskKind, isEnabled: sent.isEnabled
                } : factory === 'createForwardStageForm' || factory === 'createCompensationStageForm' ? {
                    contract: factory === 'createForwardStageForm' ? 'forward-stage-fields-v1' : 'compensation-stage-fields-v1', id: savedId, versionId: sent.versionId,
                    key: sent.key.trim(), name: sent.name.trim() || (factory === 'createCompensationStageForm' ? sent.key.trim() : ''), description: sent.description.trim(), isEnabled: sent.isEnabled,
                    hasExecutionCondition: sent.hasExecutionCondition,
                    conditionExpression: sent.hasExecutionCondition ? sent.conditionExpression.trim() ? sent.conditionExpression : 'true' : ''
                } : undefined };
            }, ...response }; } });
    vm.runInContext(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/wwwroot/js/orchestrator-editor-operation.js'), 'utf8'), context);
    const gate = new window.OrchestratorEditorOperation({ canWrite: () => true, isCurrent: current => current === owner,
        createCheckpoint: () => () => true, report: message => reports.push(message) });
    context.editorOperation = gate;
    if (context.joinPolicy) context.joinPolicy.value = 'WaitAll';
    if (context.triggerType) context.triggerType.value = 'Event';
    if (context.taskKind) context.taskKind.value = 'Messaging';
    if (factory === 'createCompensationTaskForm') { context.dispatch.value = 'FireAndForget'; context.onError.value = 'Stop'; context.version.value = '1.0.0'; context.messagingContractVersion.value = '1.0.0'; context.retryStrategy.value = 'Fixed'; context.timeoutBehavior.value = 'Fail'; context.timeoutAction.value = 'Block'; context.reconcileStrategy.value = 'Fixed'; context.activation.value = 'AnyCompleted'; }
    if (factory === 'createTriggerForm') context.version.value = '1.0.0';
    vm.runInContext(source.slice(source.indexOf('const postJson ='), source.indexOf('const readClipboard ='))
        + '\nthis.saveCallback = ' + code + ';', context);
    return { requests, reports, gate, context,
        run: () => gate.run({ owner, operation: context.saveCallback, project: async () => true }) };
}

test('explicit compensation task constructs only actions declared by the timeout contract', () => {
    class ElementPort {
        constructor() { this.children = []; this.dataset = {}; this.value = ''; }
        append(...nodes) { this.children.push(...nodes); }
        addEventListener() {}
    }
    const node = () => new ElementPort();
    const context = vm.createContext({
        document: { createElement: node }, el: node, section: node, field: node, toggleField: node,
        value: (payload, key, fallback = '') => payload[key] ?? fallback,
        chipEditor: () => ({ element: node(), value: () => '' })
    });
    vm.runInContext(source.slice(source.indexOf('const input ='), source.indexOf('const bind ='))
        + source.slice(source.indexOf('const checkbox ='), source.indexOf('const editorFooter ='))
        + source.slice(source.indexOf('const createCompensationTaskForm ='), source.indexOf('const reconcileRetries =', source.indexOf('const createCompensationTaskForm =')))
        + '\nreturn timeoutAction; }; this.buildAction = createCompensationTaskForm;', context);
    const control = context.buildAction({});
    assert.deepEqual(Array.from(control.children, option => option.value), ['Block', 'Continue']);
    assert.equal(control.value, 'Block');
});

function compensationTaskSchemaKeyReceipt(hasBinding = true, contractKey = '1') {
    return { contract: 'compensation-task-schema-key-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasSchemaBinding: hasBinding, contractKey: hasBinding ? contractKey : null };
}

for (const active of [false, true]) for (const field of Object.keys(compensationTaskSchemaKeyReceipt())) {
    test(`compensation task rejects schema key field ${field} with binding=${active}`, async () => {
        const result = compensationTaskResponse(); result.schemaControlsApplied = compensationTaskSchemaControlsReceipt(active, active);
        result.schemaVersionApplied = compensationTaskSchemaVersionReceipt(active);
        const receipt = compensationTaskSchemaKeyReceipt(active, 'commands.undo');
        receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different'; result.schemaKeyApplied = receipt;
        const ui = callback(cases[5], { json: async () => result }); ui.context.messagingSchema.state.value = active;
        ui.context.messagingContract.value = active ? 'commands.undo' : '';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects seventeen older receipts without schema key', async () => {
    const result = compensationTaskResponse(); delete result.schemaKeyApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

const dotnetTrimCharacters = '\t\n\v\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000';
for (const creating of [false, true]) for (const [key, expected] of [
    ['Commands.UnDo', 'Commands.UnDo'], [' commands.undo ', 'commands.undo'],
    [`${dotnetTrimCharacters}commands.undo${dotnetTrimCharacters}`, 'commands.undo'],
    [dotnetTrimCharacters, ''], ['', ''], ['\ufeffcommands.undo\ufeff', '\ufeffcommands.undo\ufeff'],
    ['\u180ecommands.undo\u200b', '\u180ecommands.undo\u200b'], ['I\u0130\u0131i\u212a\ud83d\ude00', 'I\u0130\u0131i\u212a\ud83d\ude00'],
    ['key \u0085 mid', 'key \u0085 mid']
]) {
    test(`compensation task confirms exact .NET-trimmed schema key ${JSON.stringify(key)} with creating=${creating}`, async () => {
        const result = compensationTaskResponse(); result.schemaControlsApplied = compensationTaskSchemaControlsReceipt(true, true);
        result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(true, expected);
        if (creating) { for (const receipt of Object.values(result)) if (receipt && typeof receipt === 'object') receipt.id = 'created-A'; result.id = 'created-A'; }
        const ui = callback(cases[5], { json: async () => result }, creating);
        ui.context.messagingSchema.state.value = true; ui.context.messagingContract.value = key;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, false);
        assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractKey, key);
        assert.equal(ui.context.messagingContract.value, key);
    });
}

test('compensation task preserves schema key case when comparing the receipt', async () => {
    const result = compensationTaskResponse(); result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(true, 'commands.undo');
    const ui = callback(cases[5], { json: async () => result }); ui.context.messagingContract.value = 'Commands.Undo';
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('compensation task captures schema key once for binding presence and transport', async () => {
    const ui = callback(cases[5]); let reads = 0;
    Object.defineProperty(ui.context.messagingContract, 'value', { get: () => ++reads === 1 ? ' commands.undo ' : 'changed' });
    assert.ok(await ui.run()); assert.equal(reads, 1);
    assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractKey, ' commands.undo ');
});

test('compensation task compares schema key to the serialized request after live mutation', async () => {
    const result = compensationTaskResponse(); result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(true, 'commands.undo');
    const ui = callback(cases[5], { json: async () => { ui.context.messagingContract.value = 'changed'; return result; } });
    ui.context.messagingContract.value = ' commands.undo ';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractKey, ' commands.undo ');
});

function compensationTaskSchemaVersionReceipt(hasBinding = true, contractVersion = '1.0.0') {
    return { contract: 'compensation-task-schema-version-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasSchemaBinding: hasBinding, contractVersion: hasBinding ? contractVersion : null };
}

for (const active of [false, true]) for (const field of Object.keys(compensationTaskSchemaVersionReceipt())) {
    test(`compensation task rejects schema version field ${field} with binding=${active}`, async () => {
        const result = compensationTaskResponse(); result.schemaControlsApplied = compensationTaskSchemaControlsReceipt(active, active, false);
        const receipt = compensationTaskSchemaVersionReceipt(active); receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different';
        result.schemaVersionApplied = receipt; result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(active, active ? 'commands.undo' : '');
        const ui = callback(cases[5], { json: async () => result }); ui.context.messagingSchema.state.value = active;
        ui.context.messagingContract.value = active ? 'commands.undo' : '';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects seventeen older receipts without schema version', async () => {
    const result = compensationTaskResponse(); delete result.schemaVersionApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const creating of [false, true]) for (const selection of ['', '02.004.006', '2147483647.0.1', '0.0.0']) {
    test(`compensation task confirms active schema version ${JSON.stringify(selection)} with creating=${creating}`, async () => {
        const ui = callback(cases[5], {}, creating); ui.context.messagingContractVersion.value = selection;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, false);
        assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractVersion, selection);
    });
}

for (const selection of ['broken', '1.2', '1..2.3', '-1.2.3', '1.2.3-beta', ' 1.2.3 ', '2147483648.0.0', 'Infinity.0.0', '1.2.3.4']) {
    test(`compensation task rejects unsupported active schema version ${JSON.stringify(selection)} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.messagingContractVersion.value = selection;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation task leaves an unused raw schema version unacknowledged', async () => {
    const ui = callback(cases[5]); ui.context.messagingContract.value = ''; ui.context.messagingSchema.state.value = false;
    ui.context.messagingContractVersion.value = 'unused.invalid.-3';
    assert.ok(await ui.run()); assert.equal(ui.context.messagingContractVersion.value, 'unused.invalid.-3');
    assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractVersion, 'unused.invalid.-3');
});

test('compensation task captures schema version once for preflight and transport', async () => {
    const ui = callback(cases[5]); let reads = 0;
    Object.defineProperty(ui.context.messagingContractVersion, 'value', { get: () => ++reads === 1 ? '2.4.6' : '9.9.9' });
    assert.ok(await ui.run()); assert.equal(reads, 1); assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractVersion, '2.4.6');
});

test('compensation task compares schema version to its serialized request after live mutation', async () => {
    const result = compensationTaskResponse(); result.schemaVersionApplied = compensationTaskSchemaVersionReceipt(true, '2.4.6');
    const ui = callback(cases[5], { json: async () => { ui.context.messagingContractVersion.value = '9.9.9'; return result; } });
    ui.context.messagingContractVersion.value = '2.4.6';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaContractVersion, '2.4.6');
});

function compensationTaskSchemaControlsReceipt(enabled = false, hasBinding = true, strict = false) {
    return { contract: 'compensation-task-schema-controls-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasSchemaValidation: enabled, hasSchemaBinding: hasBinding, isValidationEnabled: hasBinding ? enabled : null,
        strictMode: hasBinding ? strict : null };
}

for (const active of [false, true]) for (const field of Object.keys(compensationTaskSchemaControlsReceipt())) {
    test(`compensation task rejects schema control field ${field} with binding=${active}`, async () => {
        const result = compensationTaskResponse(); const receipt = compensationTaskSchemaControlsReceipt(active, active, true);
        receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different'; result.schemaControlsApplied = receipt;
        result.schemaVersionApplied = compensationTaskSchemaVersionReceipt(active);
        result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(active, active ? 'commands.undo' : '');
        const ui = callback(cases[5], { json: async () => result }); ui.context.messagingSchema.state.value = active;
        ui.context.messagingContract.value = active ? 'commands.undo' : ''; ui.context.messagingStrict.checked = true;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects seventeen older receipts without schema controls', async () => {
    const result = compensationTaskResponse(); delete result.schemaControlsApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const creating of [false, true]) for (const [enabled, key, strict, hasBinding] of [
    [false, '', false, false], [false, '', true, false], [true, 'commands.undo', true, true],
    [false, 'commands.undo', true, true], [true, '', false, true], [false, '\u0085', true, false], [false, '\ufeff', true, true]
]) {
    test(`compensation task confirms schema controls enabled=${enabled}, key=${JSON.stringify(key)}, strict=${strict}, creating=${creating}`, async () => {
        const result = compensationTaskResponse(); result.schemaControlsApplied = compensationTaskSchemaControlsReceipt(enabled, hasBinding, strict);
        result.schemaVersionApplied = compensationTaskSchemaVersionReceipt(hasBinding);
        result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(hasBinding, key);
        if (creating) for (const receipt of Object.values(result)) if (receipt && typeof receipt === 'object' && receipt.id === 'task-A') receipt.id = 'created-A';
        if (creating) result.id = 'created-A';
        const ui = callback(cases[5], { json: async () => result }, creating); ui.context.messagingSchema.state.value = enabled;
        ui.context.messagingContract.value = key; ui.context.messagingStrict.checked = strict;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, false);
        assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaStrictMode, strict);
        assert.equal(ui.context.messagingStrict.checked, strict);
    });
}

test('compensation task captures the schema strict control once before transport', async () => {
    const ui = callback(cases[5]); let reads = 0;
    Object.defineProperty(ui.context.messagingStrict, 'checked', { get: () => ++reads === 1 });
    assert.ok(await ui.run()); assert.equal(reads, 1);
    assert.equal(JSON.parse(ui.requests[0].options.body).messagingSchemaStrictMode, true);
});

test('compensation task compares schema controls to the serialized request after live mutation', async () => {
    const result = compensationTaskResponse(); result.schemaControlsApplied = compensationTaskSchemaControlsReceipt(true, true, true); result.schemaKeyApplied = compensationTaskSchemaKeyReceipt(true, 'commands.undo');
    const ui = callback(cases[5], { json: async () => {
        ui.context.messagingContract.value = ''; ui.context.messagingSchema.state.value = false;
        ui.context.messagingStrict.checked = false; return result;
    } });
    ui.context.messagingContract.value = 'commands.undo'; ui.context.messagingSchema.state.value = true; ui.context.messagingStrict.checked = true;
    assert.ok(await ui.run()); const sent = JSON.parse(ui.requests[0].options.body);
    assert.equal(sent.hasMessagingSchemaValidation, true); assert.equal(sent.messagingSchemaStrictMode, true);
});

function compensationTaskTargetsReceipt(targets = []) {
    return { contract: 'compensation-task-targets-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A', targets: [...targets] };
}

for (const linked of [false, true]) for (const field of Object.keys(compensationTaskTargetsReceipt())) {
    test(`compensation task rejects relation target field ${field} with linked=${linked}`, async () => {
        const targets = linked ? activationRelations : [];
        const result = compensationTaskResponse(); result.activationApplied = compensationTaskActivationReceipt(targets.map(() => 'AnyCompleted'));
        const receipt = compensationTaskTargetsReceipt(targets); receipt[field] = 'different'; result.relationTargetsApplied = receipt;
        const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(targets);
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects seventeen older receipts without target identities', async () => {
    const result = compensationTaskResponse(); delete result.relationTargetsApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const creating of [false, true]) {
    test(`compensation task confirms exact ordered Task and Trigger targets with creating=${creating}`, async () => {
        const ui = callback(cases[5], {}, creating); ui.context.selectedRelations = new Set(activationRelations);
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, false);
        assert.deepEqual(JSON.parse(ui.requests[0].options.body).relations, activationRelations);
    });
}

test('compensation task does not acknowledge a generated fallback ID for a malformed submitted target', async () => {
    const result = compensationTaskResponse(); result.activationApplied = compensationTaskActivationReceipt(['AnyCompleted']);
    result.relationTargetsApplied = compensationTaskTargetsReceipt(['Task:01ARZ3NDEKTSV4RRFFQ69G5FAV']);
    const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(['Task:not-a-ulid']);
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    assert.deepEqual(JSON.parse(ui.requests[0].options.body).relations, ['Task:not-a-ulid']);
});

test('compensation task compares target identities to the serialized request after selection mutation', async () => {
    const result = compensationTaskResponse(); result.activationApplied = compensationTaskActivationReceipt(['AnyCompleted', 'AnyCompleted']);
    result.relationTargetsApplied = compensationTaskTargetsReceipt(activationRelations);
    const ui = callback(cases[5], { json: async () => { ui.context.selectedRelations.clear(); return result; } });
    ui.context.selectedRelations = new Set(activationRelations);
    assert.ok(await ui.run()); assert.equal(ui.context.selectedRelations.size, 0);
    assert.deepEqual(JSON.parse(ui.requests[0].options.body).relations, activationRelations);
});

for (const targets of [null, {}, [], ['Task:01ARZ3NDEKTSV4RRFFQ69G5FAX', 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW'],
    ['Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAV', 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW'],
    ['Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW', 'Task:01ARZ3NDEKTSV4RRFFQ69G5FAV'],
    ['Task:01ARZ3NDEKTSV4RRFFQ69G5FAV', 'Task:01ARZ3NDEKTSV4RRFFQ69G5FAV'],
    ['Task:01ARZ3NDEKTSV4RRFFQ69G5FAV', 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW', 'Task:extra'],
    ['task:01ARZ3NDEKTSV4RRFFQ69G5FAV', 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW'],
    [{ type: 'Task', id: '01ARZ3NDEKTSV4RRFFQ69G5FAV' }, 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW']]) {
    test(`compensation task denies different target identity, type, collection or order ${JSON.stringify(targets)}`, async () => {
        const result = compensationTaskResponse(); result.activationApplied = compensationTaskActivationReceipt(['AnyCompleted', 'AnyCompleted']);
        result.relationTargetsApplied = { ...compensationTaskTargetsReceipt(), targets };
        const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(activationRelations);
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

function compensationTaskGroupReceipt(parallelGroupId = '') {
    return { contract: 'compensation-task-group-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        parallelGroupId, executionMode: parallelGroupId ? 'Parallel' : 'Sequential' };
}

const compensationGroupId = '01ARZ3NDEKTSV4RRFFQ69G5FAV';

for (const grouped of [false, true]) for (const field of Object.keys(compensationTaskGroupReceipt())) {
    test(`compensation task rejects group field ${field} with grouped=${grouped}`, async () => {
        const result = compensationTaskResponse();
        const receipt = compensationTaskGroupReceipt(grouped ? compensationGroupId : '');
        receipt[field] = 'different'; result.groupApplied = receipt;
        const ui = callback(cases[5], { json: async () => result }); ui.context.parallelGroupId = grouped ? compensationGroupId : '';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects sixteen other receipts without group membership', async () => {
    const result = compensationTaskResponse(); delete result.groupApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const creating of [false, true]) for (const grouped of [false, true]) {
    test(`compensation task confirms group membership with creating=${creating} and grouped=${grouped}`, async () => {
        const ui = callback(cases[5], {}, creating); ui.context.parallelGroupId = grouped ? compensationGroupId : '';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, false);
        assert.equal(JSON.parse(ui.requests[0].options.body).parallelGroupId, grouped ? compensationGroupId : '');
    });
}

test('compensation task compares group membership to the serialized request across awaits', async () => {
    const result = compensationTaskResponse(); result.groupApplied = compensationTaskGroupReceipt(compensationGroupId);
    const ui = callback(cases[5], { json: async () => { ui.context.parallelGroupId = ''; return result; } });
    ui.context.parallelGroupId = compensationGroupId;
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).parallelGroupId, compensationGroupId);
    assert.equal(ui.gate.requiresReload, false);
});

for (const groupReceipt of [null, {}, { ...compensationTaskGroupReceipt(), parallelGroupId: null },
    { ...compensationTaskGroupReceipt(), executionMode: 'sequential' }]) {
    test(`compensation task denies malformed or noncanonical group receipt ${JSON.stringify(groupReceipt)}`, async () => {
        const result = compensationTaskResponse(); result.groupApplied = groupReceipt;
        const ui = callback(cases[5], { json: async () => result });
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

function compensationTaskActivationReceipt(policies = []) {
    return { contract: 'compensation-task-activation-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasRelations: policies.length > 0, relationCount: policies.length, policies: [...policies] };
}

const activationRelations = ['Task:01ARZ3NDEKTSV4RRFFQ69G5FAV', 'Trigger:01ARZ3NDEKTSV4RRFFQ69G5FAW'];

for (const active of [false, true]) for (const field of Object.keys(compensationTaskActivationReceipt())) {
    test(`compensation task rejects activation field ${field} with relations=${active}`, async () => {
        const result = compensationTaskResponse();
        const receipt = compensationTaskActivationReceipt(active ? ['AnyCompleted', 'AnyCompleted'] : []);
        receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different'; result.activationApplied = receipt;
        result.relationTargetsApplied = compensationTaskTargetsReceipt(active ? activationRelations : []);
        const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(active ? activationRelations : []);
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects sixteen other receipts without activation controls', async () => {
    const result = compensationTaskResponse(); delete result.activationApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const policy of ['AnyCompleted', 'AllCompleted']) {
    test(`compensation task confirms activation ${policy} for each built relation`, async () => {
        const result = compensationTaskResponse(); result.activationApplied = compensationTaskActivationReceipt([policy, policy]);
        result.relationTargetsApplied = compensationTaskTargetsReceipt(activationRelations);
        const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(activationRelations); ui.context.activation.value = policy;
        assert.ok(await ui.run()); const sent = JSON.parse(ui.requests[0].options.body);
        assert.equal(sent.activationPolicy, policy); assert.deepEqual(sent.relations, activationRelations);
    });
}

for (const policy of ['unknown', '999', 'anycompleted', '']) {
    test(`compensation task denies unsupported active activation ${JSON.stringify(policy)} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.selectedRelations = new Set(activationRelations); ui.context.activation.value = policy;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation task leaves an unused activation selection unacknowledged', async () => {
    const ui = callback(cases[5]); ui.context.activation.value = 'inactive';
    assert.ok(await ui.run()); const sent = JSON.parse(ui.requests[0].options.body);
    assert.equal(sent.activationPolicy, 'inactive'); assert.deepEqual(sent.relations, []); assert.equal(ui.context.activation.value, 'inactive');
});

test('compensation task captures activation once before transport', async () => {
    const ui = callback(cases[5]); ui.context.selectedRelations = new Set(activationRelations);
    let reads = 0; Object.defineProperty(ui.context.activation, 'value', { get: () => ++reads === 1 ? 'AllCompleted' : 'AnyCompleted' });
    assert.ok(await ui.run()); assert.equal(reads, 1); assert.equal(JSON.parse(ui.requests[0].options.body).activationPolicy, 'AllCompleted');
});

test('compensation task snapshots the selected relation collection once', async () => {
    const ui = callback(cases[5]); let iterations = 0;
    ui.context.selectedRelations = { [Symbol.iterator]() { return (++iterations === 1 ? activationRelations : [])[Symbol.iterator](); } };
    assert.ok(await ui.run()); assert.equal(iterations, 1); assert.deepEqual(JSON.parse(ui.requests[0].options.body).relations, activationRelations);
});

for (const policies of [['AnyCompleted'], ['AnyCompleted', 'AllCompleted'], { length: 2, 0: 'AnyCompleted', 1: 'AnyCompleted' }]) {
    test(`compensation task denies inconsistent activation rows ${JSON.stringify(policies)}`, async () => {
        const result = compensationTaskResponse(); result.activationApplied = { ...compensationTaskActivationReceipt(['AnyCompleted', 'AnyCompleted']), policies };
        result.relationTargetsApplied = compensationTaskTargetsReceipt(activationRelations);
        const ui = callback(cases[5], { json: async () => result }); ui.context.selectedRelations = new Set(activationRelations);
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

function compensationTaskTimeoutReconcileDelayReceipt(active = false, delayTicks = '10000000') {
    return { contract: 'compensation-task-timeout-reconcile-delay-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasReconcilePolicy: active, delayTicks: active ? delayTicks : null };
}

for (const active of [false, true]) for (const field of Object.keys(compensationTaskTimeoutReconcileDelayReceipt(active))) {
    test(`compensation task rejects reconcile delay ${field} with active=${active}`, async () => {
        const result = compensationTaskResponse(active ? { ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' } : undefined, active, active ? 'Reconcile' : 'Fail');
        const receipt = compensationTaskTimeoutReconcileDelayReceipt(active);
        receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different'; result.timeoutReconcileDelayApplied = receipt;
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = active; ui.context.timeoutBehavior.value = active ? 'Reconcile' : 'Fail';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects eleven older receipts without reconcile delay', async () => {
    const result = compensationTaskResponse(); delete result.timeoutReconcileDelayApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const [raw, expected] of [['-3', '0'], ['0', '0'], ['0.00000001', '0'], ['0.00000015', '1'],
    ['1.23456789', '12345678'], ['100000000000.00002', '1000000000000000128'], ['922337203685.4775', '9223372036854775807'], ['', '0']]) {
    test(`compensation task confirms built reconcile delay ticks for ${JSON.stringify(raw)}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true, 'Reconcile');
        result.timeoutReconcileDelayApplied = compensationTaskTimeoutReconcileDelayReceipt(true, expected);
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile'; ui.context.reconcileDelay.value = raw;
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutReconcileDelaySeconds, Number(raw || 0));
        assert.equal(ui.context.reconcileDelay.value, raw);
    });
}

for (const raw of ['NaN', 'Infinity', '-Infinity', '1e308', '922337203686']) {
    test(`compensation task rejects unrepresentable active reconcile delay ${raw} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile'; ui.context.reconcileDelay.value = raw;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const [enabled, behavior] of [[true, 'Fail'], [true, 'Wait'], [false, 'Reconcile']]) {
    test(`compensation task leaves inactive reconcile delay unacknowledged with enabled=${enabled} mode=${behavior}`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = enabled; ui.context.timeoutBehavior.value = behavior; ui.context.reconcileDelay.value = '1e308';
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutReconcileDelaySeconds, 1e308);
        assert.equal(ui.context.reconcileDelay.value, '1e308');
    });
}

test('compensation task captures reconcile delay once for preflight and transport', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile';
    let reads = 0; Object.defineProperty(ui.context.reconcileDelay, 'value', { get: () => ++reads === 1 ? '2.5' : '99' });
    assert.ok(await ui.run()); assert.equal(reads, 1); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutReconcileDelaySeconds, 2.5);
});

function compensationTaskTimeoutReconcileReceipt(active = false, maxRetries = 1) {
    return { contract: 'compensation-task-timeout-reconcile-controls-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasReconcilePolicy: active, maxRetries: active ? maxRetries : null, strategyType: active ? 'Fixed' : '', stopOnNonRetryableError: active ? false : null };
}

for (const active of [false, true]) for (const field of Object.keys(compensationTaskTimeoutReconcileReceipt(active))) {
    test(`compensation task rejects reconcile control ${field} with active=${active}`, async () => {
        const result = compensationTaskResponse(active ? { ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' } : undefined, active, active ? 'Reconcile' : 'Fail');
        const receipt = compensationTaskTimeoutReconcileReceipt(active);
        receipt[field] = typeof receipt[field] === 'boolean' ? !receipt[field] : 'different';
        result.timeoutReconcileApplied = receipt;
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = active; ui.context.timeoutBehavior.value = active ? 'Reconcile' : 'Fail';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects ten older receipts without reconcile controls', async () => {
    const result = compensationTaskResponse(); delete result.timeoutReconcileApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 1); assert.equal(ui.gate.requiresReload, true);
});

for (const [raw, expected] of [['-3', 0], ['0', 0], ['3', 3], ['2147483647', 2147483647], ['', 0]]) {
    test(`compensation task confirms built reconcile count ${JSON.stringify(raw)}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true, 'Reconcile');
        result.timeoutReconcileApplied = compensationTaskTimeoutReconcileReceipt(true, expected);
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile'; ui.context.reconcileRetries.value = raw;
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutReconcileRetries, Number(raw || 0));
        assert.equal(ui.context.reconcileRetries.value, raw);
    });
}

for (const raw of ['NaN', 'Infinity', '-Infinity', '1.5', '2147483648', '-2147483649', '1e308']) {
    test(`compensation task rejects unbindable active reconcile count ${raw} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile';
        ui.context.reconcileRetries.value = raw;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const strategy of ['Other', 'fixed', '']) {
    test(`compensation task rejects unsupported active reconcile strategy ${JSON.stringify(strategy)}`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile';
        ui.context.reconcileStrategy.value = strategy;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const [enabled, behavior] of [[true, 'Fail'], [true, 'Wait'], [false, 'Reconcile']]) {
    test(`compensation task leaves inactive reconcile strategy unacknowledged with enabled=${enabled} mode=${behavior}`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = enabled; ui.context.timeoutBehavior.value = behavior;
        ui.context.reconcileStrategy.value = 'inactive';
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutReconcileRetryStrategyType, 'inactive');
        assert.equal(ui.context.reconcileStrategy.value, 'inactive');
    });
}

for (const control of ['reconcileRetries', 'reconcileStrategy']) {
    test(`compensation task captures ${control} only once for preflight and transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Reconcile';
        let reads = 0;
        Object.defineProperty(ui.context[control], 'value', { get: () => ++reads === 1 ? control === 'reconcileRetries' ? '3' : 'Fixed' : 'invalid' });
        assert.ok(await ui.run()); assert.equal(reads, 1);
        const sent = JSON.parse(ui.requests[0].options.body);
        assert.equal(control === 'reconcileRetries' ? sent.timeoutReconcileRetries : sent.timeoutReconcileRetryStrategyType, control === 'reconcileRetries' ? 3 : 'Fixed');
    });
}

function compensationTaskTimeoutResponseReceipt() {
    return { contract: 'compensation-task-timeout-response-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasTimeoutPolicy: false, behavior: '', action: null, waitTicks: null };
}

for (const field of Object.keys(compensationTaskTimeoutResponseReceipt())) {
    test(`compensation task rejects a different timeout response field ${field}`, async () => {
        const receipt = compensationTaskTimeoutResponseReceipt(); receipt[field] = typeof receipt[field] === 'boolean' ? true : 'different';
        const result = compensationTaskResponse(); result.timeoutResponseApplied = receipt;
        const ui = callback(cases[5], { json: async () => result });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects nine older receipts without timeout response', async () => {
    const result = compensationTaskResponse(); delete result.timeoutResponseApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const behavior of ['Wait', 'Reconcile']) for (const action of ['Block', 'Continue']) {
    test(`compensation task confirms timeout ${behavior} action ${action}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true, behavior);
        result.timeoutResponseApplied.action = action;
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = behavior; ui.context.timeoutAction.value = action;
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutAction, action);
    });
}

for (const [seconds, expected] of [['-3', '10000000'], ['0', '10000000'], ['1.23456789', '12345678'],
    ['100000000000.00002', '1000000000000000128'], ['922337203685.4775', '9223372036854775807'], ['', '150000000']]) {
    test(`compensation task matches built wait ticks for ${JSON.stringify(seconds)}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true, 'Wait');
        result.timeoutResponseApplied.waitTicks = expected;
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Wait'; ui.context.timeoutWait.value = seconds;
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutWaitSeconds, seconds === '' ? 15 : Number(seconds));
        assert.equal(ui.context.timeoutWait.value, seconds);
    });
}

for (const seconds of ['NaN', 'Infinity', '-Infinity', '1e308', '922337203686']) {
    test(`compensation task denies unsupported active wait ${seconds} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Wait'; ui.context.timeoutWait.value = seconds;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const behavior of ['Wait', 'Reconcile']) for (const action of ['unknown', '999', 'Compensate']) {
    test(`compensation task denies undeclared ${behavior} action ${action} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = behavior; ui.context.timeoutAction.value = action;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const [enabled, behavior, action] of [[true, 'Fail', 'inactive'], [false, 'Fail', 'inactive'], [true, 'Reconcile', 'Block']]) {
    test(`compensation task leaves unused wait input untouched for enabled=${enabled} mode=${behavior}`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = enabled; ui.context.timeoutBehavior.value = behavior;
        ui.context.timeoutAction.value = action; ui.context.timeoutWait.value = '1e308';
        assert.ok(await ui.run()); const sent = JSON.parse(ui.requests[0].options.body);
        assert.equal(sent.timeoutWaitSeconds, 1e308); assert.equal(sent.timeoutAction, action);
    });
}

test('compensation task captures wait control once for preflight and body', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Wait';
    let reads = 0; Object.defineProperty(ui.context.timeoutWait, 'value', { get: () => ++reads === 1 ? '2.5' : '99' });
    assert.ok(await ui.run()); assert.equal(reads, 1); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutWaitSeconds, 2.5);
});

test('compensation task captures action control once for preflight and body', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Wait';
    let reads = 0; Object.defineProperty(ui.context.timeoutAction, 'value', { get: () => ++reads === 1 ? 'Continue' : 'Compensate' });
    assert.ok(await ui.run()); assert.equal(reads, 1); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutAction, 'Continue');
});

function compensationTaskTimeoutBehaviorReceipt() {
    return { contract: 'compensation-task-timeout-behavior-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasTimeoutPolicy: false, behavior: '', failureCode: null };
}

for (const field of Object.keys(compensationTaskTimeoutBehaviorReceipt())) {
    test(`compensation task rejects a different timeout behavior field ${field}`, async () => {
        const receipt = compensationTaskTimeoutBehaviorReceipt(); receipt[field] = typeof receipt[field] === 'boolean' ? true : 'different';
        const result = compensationTaskResponse(); result.timeoutBehaviorApplied = receipt;
        const ui = callback(cases[5], { json: async () => result });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects eight older receipts without timeout behavior', async () => {
    const result = compensationTaskResponse(); delete result.timeoutBehaviorApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const behavior of ['Fail', 'Wait', 'Reconcile']) {
    test(`compensation task confirms built timeout behavior ${behavior}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true, behavior);
        result.timeoutBehaviorApplied = { ...compensationTaskTimeoutBehaviorReceipt(), hasTimeoutPolicy: true, behavior,
            failureCode: behavior === 'Fail' ? ' explicit code ' : null };
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = behavior; ui.context.timeoutError.value = ' explicit code ';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        assert.equal(JSON.parse(ui.requests[0].options.body).timeoutBehavior, behavior);
    });
}

for (const [code, expected] of [['', 'TIMEOUT'], [' ', 'TIMEOUT'], ['\u0085\t', 'TIMEOUT'], [' \u3000 ', 'TIMEOUT'],
    ['\uFEFF', '\uFEFF'], [' explicit code ', ' explicit code ']]) {
    test(`compensation task matches the actual timeout failure code ${JSON.stringify(code)}`, async () => {
        const result = compensationTaskResponse({ ...compensationTaskTimeoutReceipt(), hasTimeoutPolicy: true, timeoutTicks: '10000000' }, true);
        result.timeoutBehaviorApplied.failureCode = expected;
        const ui = callback(cases[5], { json: async () => result });
        ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = 'Fail'; ui.context.timeoutError.value = code;
        assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutFailErrorCode, code);
        assert.equal(ui.context.timeoutError.value, code);
    });
}

for (const behavior of ['unknown', '999', 'fail']) {
    test(`compensation task denies undeclared active timeout behavior ${behavior} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutBehavior.value = behavior;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation task leaves inactive timeout behavior and failure text untouched', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = false;
    ui.context.timeoutBehavior.value = 'inactive'; ui.context.timeoutError.value = ' retained raw ';
    assert.ok(await ui.run()); const sent = JSON.parse(ui.requests[0].options.body);
    assert.equal(sent.timeoutBehavior, 'inactive'); assert.equal(sent.timeoutFailErrorCode, ' retained raw ');
});

test('compensation task captures timeout behavior only once for preflight and body', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = true;
    let reads = 0; Object.defineProperty(ui.context.timeoutBehavior, 'value', { get: () => ++reads === 1 ? 'Fail' : 'Wait' });
    assert.ok(await ui.run()); assert.equal(reads, 1);
    assert.equal(JSON.parse(ui.requests[0].options.body).timeoutBehavior, 'Fail');
});

function compensationTaskTimeoutReceipt() {
    return { contract: 'compensation-task-timeout-duration-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasTimeoutPolicy: false, timeoutTicks: null };
}

function compensationTaskResponse(timeoutApplied = compensationTaskTimeoutReceipt(), hasTimeoutPolicy = false, behavior = 'Fail') {
    return { success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), applied: compensationTaskOverviewReceipt(),
        gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(),
        validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(),
        retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt(), timeoutApplied,
        timeoutBehaviorApplied: { ...compensationTaskTimeoutBehaviorReceipt(), hasTimeoutPolicy, behavior: hasTimeoutPolicy ? behavior : '', failureCode: hasTimeoutPolicy && behavior === 'Fail' ? '1' : null },
        timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(hasTimeoutPolicy && behavior === 'Reconcile'),
        timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(hasTimeoutPolicy && behavior === 'Reconcile'),
        timeoutResponseApplied: { ...compensationTaskTimeoutResponseReceipt(), hasTimeoutPolicy, behavior: hasTimeoutPolicy ? behavior : '',
            action: hasTimeoutPolicy && ['Wait', 'Reconcile'].includes(behavior) ? 'Block' : null, waitTicks: hasTimeoutPolicy && behavior === 'Wait' ? '10000000' : null } };
}

for (const field of Object.keys(compensationTaskTimeoutReceipt())) {
    test(`compensation task rejects a different timeout duration field ${field}`, async () => {
        const applied = compensationTaskTimeoutReceipt(); applied[field] = typeof applied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[5], { json: async () => compensationTaskResponse(applied) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects seven older receipts without timeout duration', async () => {
    const result = compensationTaskResponse(); delete result.timeoutApplied;
    const ui = callback(cases[5], { json: async () => result });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const [seconds, expected] of [['-3', '10000000'], ['0', '10000000'], ['1.23456789', '12345678'],
    ['100000000000.00002', '1000000000000000128'], ['922337203685.4775', '9223372036854775807'], ['', '300000000']]) {
    test(`compensation task matches built timeout ticks for ${JSON.stringify(seconds)}`, async () => {
        const ui = callback(cases[5], { json: async () => compensationTaskResponse({ ...compensationTaskTimeoutReceipt(),
            hasTimeoutPolicy: true, timeoutTicks: expected }, true) });
        ui.context.timeout.state.value = true; ui.context.timeoutSeconds.value = seconds;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        assert.equal(JSON.parse(ui.requests[0].options.body).timeoutSeconds, seconds === '' ? 30 : Number(seconds));
        assert.equal(ui.context.timeoutSeconds.value, seconds);
    });
}

for (const seconds of ['NaN', 'Infinity', '-Infinity', '1e308', '922337203686']) {
    test(`compensation task denies unsupported active timeout ${seconds} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.timeout.state.value = true; ui.context.timeoutSeconds.value = seconds;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation task leaves inactive oversized timeout input unacknowledged', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = false; ui.context.timeoutSeconds.value = '1e308';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).timeoutSeconds, 1e308);
});

test('compensation task captures timeout control only once before building its body', async () => {
    const ui = callback(cases[5]); ui.context.timeout.state.value = true;
    let reads = 0; Object.defineProperty(ui.context.timeoutSeconds, 'value', { get: () => ++reads === 1 ? '2.5' : '99' });
    assert.ok(await ui.run()); assert.equal(reads, 1);
    assert.equal(JSON.parse(ui.requests[0].options.body).timeoutSeconds, 2.5);
});

function compensationTaskRetryDelayReceipt() {
    return { contract: 'compensation-task-retry-delay-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasRetryPolicy: false, delayTicks: null };
}

for (const field of Object.keys(compensationTaskRetryDelayReceipt())) {
    test(`compensation task rejects a different retry delay field ${field}`, async () => {
        const retryDelayApplied = compensationTaskRetryDelayReceipt();
        retryDelayApplied[field] = typeof retryDelayApplied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
            gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(),
            messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects older six receipts without fixed retry delay', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
        gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(),
        messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const [seconds, expected] of [[-3, '0'], [0.00000001, '0'], [0.00000015, '1'], [0.1, '1000000'],
    [1.23456789, '12345678'], [100000000000.00002, '1000000000000000128'], [922337203685.4775, '9223372036854775807']]) {
    test(`compensation task matches actual TimeSpan retry ticks for ${seconds}`, async () => {
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
            gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(),
            messagingApplied: compensationTaskMessagingReceipt(), retryApplied: { ...compensationTaskRetryReceipt(), hasRetryPolicy: true, maxRetries: 1,
                strategyType: 'Fixed', stopOnNonRetryableError: false },
            retryDelayApplied: { ...compensationTaskRetryDelayReceipt(), hasRetryPolicy: true, delayTicks: expected } }) });
        ui.context.retry.state.value = true; ui.context.retryDelay.value = String(seconds);
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        assert.equal(JSON.parse(ui.requests[0].options.body).retryDelaySeconds, seconds);
        assert.equal(ui.context.retryDelay.value, String(seconds));
    });
}

for (const seconds of ['NaN', 'Infinity', '-Infinity', '1e308', '922337203686']) {
    test(`compensation task denies unsupported active delay ${seconds} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.retry.state.value = true; ui.context.retryDelay.value = seconds;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation task leaves an inactive oversized raw delay unacknowledged', async () => {
    const ui = callback(cases[5]); ui.context.retry.state.value = false; ui.context.retryDelay.value = '1e308';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).retryDelaySeconds, 1e308);
});

function compensationTaskRetryReceipt() {
    return { contract: 'compensation-task-retry-controls-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasRetryPolicy: false, maxRetries: null, strategyType: '', stopOnNonRetryableError: null };
}

for (const field of Object.keys(compensationTaskRetryReceipt())) {
    test(`compensation task rejects a different retry control ${field}`, async () => {
        const retryApplied = compensationTaskRetryReceipt();
        retryApplied[field] = typeof retryApplied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
            gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(),
            validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied, retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects older five receipts without retry controls', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
        gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(),
        validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const enabled of [false, true]) for (const stop of [false, true]) {
    test(`compensation task confirms retry=${enabled} stop=${stop} controls`, async () => {
        const ui = callback(cases[5]); ui.context.retry.state.value = enabled; ui.context.retryStop.checked = stop;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    });
}

test('compensation task confirms the existing nonnegative retry count without rewriting raw input', async () => {
    const ui = callback(cases[5]); ui.context.retry.state.value = true; ui.context.retries.value = '-5';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).retryMaxRetries, -5);
});

test('compensation task denies an unsupported active retry strategy before transport', async () => {
    const ui = callback(cases[5]); ui.context.retry.state.value = true; ui.context.retryStrategy.value = 'Unknown';
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
});

test('compensation task does not acknowledge an inactive raw retry strategy', async () => {
    const ui = callback(cases[5]); ui.context.retry.state.value = false; ui.context.retryStrategy.value = 'Unknown';
    assert.ok(await ui.run()); assert.equal(JSON.parse(ui.requests[0].options.body).retryStrategyType, 'Unknown');
});

function compensationTaskMessagingReceipt() {
    return { contract: 'compensation-task-messaging-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        topic: '1', routingScope: '1', messagingVersion: '1.0.0' };
}

for (const field of Object.keys(compensationTaskMessagingReceipt())) {
    test(`compensation task rejects a different messaging destination field ${field}`, async () => {
        const messagingApplied = compensationTaskMessagingReceipt(); messagingApplied[field] = 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
            gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(),
            validationApplied: compensationTaskValidationReceipt(), messagingApplied, retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects older four receipts without messaging destination', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
        gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const [version, scope] of [['', ' '], ['002.03.0004', ' original-scope '], ['2147483647.0.0', '']]) {
    test(`compensation task confirms normalized messaging version ${JSON.stringify(version)}`, async () => {
        const ui = callback(cases[5]); ui.context.version.value = version; ui.context.routingScope.value = scope;
        ui.context.topic.value = ' commands.recover ';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        const sent = JSON.parse(ui.requests[0].options.body);
        assert.equal(sent.topic, ' commands.recover '); assert.equal(sent.routingScope, scope); assert.equal(sent.messagingVersion, version);
    });
}

for (const version of ['1.2', '-1.2.3', '1.2.2147483648', '1.2.3-beta', ' 1.2.3 ']) {
    test(`compensation task denies unsupported messaging version ${JSON.stringify(version)} before transport`, async () => {
        const ui = callback(cases[5]); ui.context.version.value = version;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

function compensationTaskValidationReceipt() {
    return { contract: 'compensation-task-validation-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasRequestValidation: false, requestValidationDsl: '', requestValidationErrorCode: '',
        hasResponseValidation: false, responseValidationDsl: '', responseValidationErrorCode: '' };
}

for (const field of Object.keys(compensationTaskValidationReceipt())) {
    test(`compensation task rejects a different payload validation field ${field}`, async () => {
        const validationApplied = compensationTaskValidationReceipt();
        validationApplied[field] = typeof validationApplied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
            gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied, messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects older overview gate and execution receipts without payload validation', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(),
        gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const requestEnabled of [false, true]) for (const responseEnabled of [false, true]) {
    test(`compensation task confirms request=${requestEnabled} response=${responseEnabled} validation`, async () => {
        const ui = callback(cases[5]);
        ui.context.requestValidation.state.value = requestEnabled; ui.context.responseValidation.state.value = responseEnabled;
        ui.context.requestDsl.value = ' request original '; ui.context.responseDsl.value = ' response original ';
        ui.context.requestError.value = ' REQUEST_INVALID '; ui.context.responseError.value = ' RESPONSE_INVALID ';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    });
}

test('compensation task retains enabled blank validation DSL and legacy error fallback', async () => {
    const ui = callback(cases[5]);
    ui.context.requestValidation.state.value = true; ui.context.responseValidation.state.value = true;
    ui.context.requestDsl.value = ''; ui.context.responseDsl.value = ' ';
    ui.context.requestError.value = ' '; ui.context.responseError.value = '';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    const sent = JSON.parse(ui.requests[0].options.body);
    assert.equal(sent.requestValidationDsl, ''); assert.equal(sent.responseValidationDsl, ' ');
    assert.equal(sent.requestValidationErrorCode, ' '); assert.equal(sent.responseValidationErrorCode, '');
});

function compensationTaskExecutionReceipt() {
    return { contract: 'compensation-task-execution-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A', dispatchType: 'FireAndForget', onErrorPolicy: 'Stop' };
}

for (const field of ['contract', 'id', 'stageId', 'versionId', 'dispatchType', 'onErrorPolicy']) {
    test(`compensation task rejects a different dispatch/error field ${field}`, async () => {
        const executionApplied = compensationTaskExecutionReceipt(); executionApplied[field] = 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(), gateApplied: compensationTaskGateReceipt(), executionApplied, validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects older overview and gate receipts without execution fields', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(), gateApplied: compensationTaskGateReceipt(), validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const dispatch of ['FireAndForget', 'FireAndWaitCallback']) {
    for (const onError of ['Stop', 'Continue']) {
        test(`compensation task confirms dispatch=${dispatch} error=${onError}`, async () => {
            const ui = callback(cases[5]); ui.context.dispatch.value = dispatch; ui.context.onError.value = onError;
            assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        });
    }
}

for (const [control, value] of [['dispatch', 'Unknown'], ['onError', 'StopAndCompensate']]) {
    test(`compensation task denies undeclared ${control} before transport`, async () => {
        const ui = callback(cases[5]); ui.context[control].value = value;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

function compensationTaskGateReceipt() {
    return { contract: 'compensation-task-gates-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        hasExecutionCondition: false, conditionExpression: '', hasTransformation: false, transformationDsl: '' };
}

function compensationTaskOverviewReceipt() {
    return { contract: 'compensation-task-overview-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A',
        key: '1', name: '1', notes: '1', taskKind: 'Messaging', isEnabled: false };
}

for (const field of ['contract', 'id', 'stageId', 'versionId', 'hasExecutionCondition', 'conditionExpression', 'hasTransformation', 'transformationDsl']) {
    test(`compensation task rejects a different condition/transformation field ${field}`, async () => {
        const gateApplied = compensationTaskGateReceipt();
        gateApplied[field] = typeof gateApplied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(), gateApplied, executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects an older overview-only response without gate fields', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied: compensationTaskOverviewReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const [enabled, blank] of [[false, false], [true, false], [true, true]]) {
    test(`compensation task qualifies effective gates enabled=${enabled} blank=${blank}`, async () => {
        const ui = callback(cases[5]); ui.context.condition.state.value = enabled; ui.context.transformation.state.value = enabled;
        ui.context.conditionDsl.value = blank ? ' ' : ' payload.ok '; ui.context.transformationDsl.value = blank ? ' ' : ' map original ';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        assert.equal(JSON.parse(ui.requests[0].options.body).conditionExpression, blank ? ' ' : ' payload.ok ');
    });
}

for (const field of ['contract', 'id', 'stageId', 'versionId', 'key', 'name', 'notes', 'taskKind', 'isEnabled']) {
    test(`compensation task rejects a different overview field ${field}`, async () => {
        const applied = { contract: 'compensation-task-overview-v1', id: 'task-A', stageId: 'stage-A', versionId: 'version-A', key: '1', name: '1', notes: '1', taskKind: 'Messaging', isEnabled: false };
        applied[field] = field === 'isEnabled' ? true : 'different';
        const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), applied, gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation task rejects an older success and id without overview fields', async () => {
    const ui = callback(cases[5], { json: async () => ({ success: true, id: 'task-A', schemaKeyApplied: compensationTaskSchemaKeyReceipt(), schemaVersionApplied: compensationTaskSchemaVersionReceipt(), schemaControlsApplied: compensationTaskSchemaControlsReceipt(), relationTargetsApplied: compensationTaskTargetsReceipt(), groupApplied: compensationTaskGroupReceipt(), activationApplied: compensationTaskActivationReceipt(), timeoutReconcileDelayApplied: compensationTaskTimeoutReconcileDelayReceipt(), timeoutReconcileApplied: compensationTaskTimeoutReconcileReceipt(), timeoutResponseApplied: compensationTaskTimeoutResponseReceipt(), timeoutBehaviorApplied: compensationTaskTimeoutBehaviorReceipt(), timeoutApplied: compensationTaskTimeoutReceipt(), gateApplied: compensationTaskGateReceipt(), executionApplied: compensationTaskExecutionReceipt(), validationApplied: compensationTaskValidationReceipt(), messagingApplied: compensationTaskMessagingReceipt(), retryApplied: compensationTaskRetryReceipt(), retryDelayApplied: compensationTaskRetryDelayReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('compensation task verifies name fallback and trimmed overview text', async () => {
    const ui = callback(cases[5]); ui.context.key.value = ' recovery.key '; ui.context.name.value = ' '; ui.context.notes.value = ' Notes ';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
});

test('compensation task denies an unsupported kind before transport', async () => {
    const ui = callback(cases[5]); ui.context.taskKind.value = 'Http';
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
});

function triggerEventReceipt() {
    return { contract: 'forward-trigger-event-v1', id: 'trigger-A', versionId: 'version-A', topic: '1', eventVersion: '1.0.0',
        hasValidation: false, validationDsl: '', validationErrorCode: '' };
}

function triggerOverviewReceipt() {
    return { contract: 'forward-trigger-overview-v1', id: 'trigger-A', versionId: 'version-A', key: '1', triggerType: 'Event', description: '1', isEnabled: false };
}

for (const field of ['contract', 'id', 'versionId', 'topic', 'eventVersion', 'hasValidation', 'validationDsl', 'validationErrorCode']) {
    test(`forward trigger rejects a different event field ${field}`, async () => {
        const eventApplied = triggerEventReceipt(); eventApplied[field] = field === 'hasValidation' ? true : 'different';
        const ui = callback(cases[1], { json: async () => ({ success: true, id: 'trigger-A', applied: triggerOverviewReceipt(), eventApplied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('forward trigger rejects an older overview-only receipt without event fields', async () => {
    const ui = callback(cases[1], { json: async () => ({ success: true, id: 'trigger-A', applied: triggerOverviewReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const enabled of [false, true]) {
    test(`forward trigger qualifies effective event validation when enabled=${enabled}`, async () => {
        const ui = callback(cases[1]); ui.context.model.HasEventValidation = enabled;
        ui.context.model.EventValidationDsl = ' payload.ok '; ui.context.model.EventValidationErrorCode = ' ';
        ui.context.topic.value = ' events.original '; ui.context.version.value = '001.02.3';
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    });
}

test('forward trigger qualifies the existing empty event version fallback', async () => {
    const ui = callback(cases[1]); ui.context.version.value = '';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
});

for (const version of ['1', '1.0', '-1.0.0', '2147483648.0.0']) {
    test(`forward trigger rejects unsupported event version ${version} before transport`, async () => {
        const ui = callback(cases[1]); ui.context.version.value = version;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

for (const field of ['contract', 'id', 'versionId', 'key', 'triggerType', 'description', 'isEnabled']) {
    test(`forward trigger rejects a different overview field ${field}`, async () => {
        const applied = { contract: 'forward-trigger-overview-v1', id: 'trigger-A', versionId: 'version-A', key: '1',
            triggerType: 'Event', description: '1', isEnabled: false };
        applied[field] = field === 'isEnabled' ? true : 'different';
        const ui = callback(cases[1], { json: async () => ({ success: true, id: 'trigger-A', applied, eventApplied: triggerEventReceipt() }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('forward trigger rejects an older success and id without overview fields', async () => {
    const ui = callback(cases[1], { json: async () => ({ success: true, id: 'trigger-A', eventApplied: triggerEventReceipt() }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('forward trigger denies an unsupported type before transport', async () => {
    const ui = callback(cases[1]); ui.context.triggerType.value = 'Unknown';
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
});

test('forward trigger preserves the declared untrimmed description contract', async () => {
    const ui = callback(cases[1]); ui.context.description.value = ' Description ';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    assert.equal(JSON.parse(ui.requests[0].options.body).Description, ' Description ');
});

for (const field of ['contract', 'id', 'versionId', 'key', 'name', 'description', 'isEnabled', 'hasExecutionCondition', 'conditionExpression']) {
    test(`compensation stage rejects a different applied field ${field}`, async () => {
        const applied = { contract: 'compensation-stage-fields-v1', id: 'stage-A', versionId: 'version-A', key: '1', name: '1',
            description: '1', isEnabled: false, hasExecutionCondition: false, conditionExpression: '' };
        applied[field] = typeof applied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[4], { json: async () => ({ success: true, id: 'stage-A', applied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation stage rejects an older success and id without applied fields', async () => {
    const ui = callback(cases[4], { json: async () => ({ success: true, id: 'stage-A' }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

for (const expression of [' ', ' payload.ok ']) {
    test(`compensation stage validates name fallback and condition normalization for ${JSON.stringify(expression)}`, async () => {
        const ui = callback(cases[4]); ui.context.key.value = ' recovery.key '; ui.context.name.value = ' ';
        ui.context.description.value = ' Description '; ui.context.condition.state.value = true; ui.context.conditionDsl.value = expression;
        assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
    });
}

for (const field of ['contract', 'id', 'stageId', 'versionId', 'name', 'joinPolicy', 'maxParallelAgents']) {
    test(`compensation group rejects a different applied field ${field}`, async () => {
        const applied = { contract: 'compensation-group-fields-v1', id: 'group-A', stageId: 'stage-A', versionId: 'version-A', name: '1', joinPolicy: 'WaitAll', maxParallelAgents: 1 };
        applied[field] = field === 'maxParallelAgents' ? 2 : 'different';
        const ui = callback(cases[3], { json: async () => ({ success: true, id: 'group-A', applied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('compensation group rejects an older success and id without applied fields', async () => {
    const ui = callback(cases[3], { json: async () => ({ success: true, id: 'group-A' }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('compensation group retains its untruncated normalized name contract', async () => {
    const ui = callback(cases[3]); ui.context.name.value = ` ${'A'.repeat(140)} `;
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
});

for (const limit of ['0', '-1', '1.2']) {
    test(`compensation group rejects invalid agent limit ${limit} before transport`, async () => {
        const ui = callback(cases[3]); ui.context.maxAgents.value = limit;
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}

test('compensation group rejects an undeclared join choice before transport', async () => {
    const ui = callback(cases[3]); ui.context.joinPolicy.value = 'unknown';
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
});

for (const field of ['contract', 'id', 'stageId', 'name', 'joinPolicy', 'maxParallelAgents']) {
    test(`forward group rejects a different applied field ${field}`, async () => {
        const applied = { contract: 'forward-group-fields-v1', id: 'group-A', stageId: 'stage-A', name: '1', joinPolicy: 'WaitAll', maxParallelAgents: 1 };
        applied[field] = field === 'maxParallelAgents' ? 2 : 'different';
        const ui = callback(cases[2], { json: async () => ({ success: true, applied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('forward group rejects an older Boolean-only server without applied fields', async () => {
    const ui = callback(cases[2], { json: async () => ({ success: true }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('forward group accepts declared name truncation and nonpositive limit normalization', async () => {
    const ui = callback(cases[2]); ui.context.name.value = ` ${'A'.repeat(140)} `; ui.context.maxAgents.value = '0';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
});

test('forward group rejects an undeclared join policy before transport', async () => {
    const ui = callback(cases[2]); ui.context.joinPolicy.value = 'unknown';
    assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
});

for (const field of ['contract', 'id', 'versionId', 'key', 'name', 'description', 'isEnabled', 'hasExecutionCondition', 'conditionExpression']) {
    test(`forward stage rejects a different applied field ${field}`, async () => {
        const applied = { contract: 'forward-stage-fields-v1', id: 'stage-A', versionId: 'version-A', key: '1', name: '1',
            description: '1', isEnabled: false, hasExecutionCondition: false, conditionExpression: '' };
        applied[field] = typeof applied[field] === 'boolean' ? true : 'different';
        const ui = callback(cases[0], { json: async () => ({ success: true, id: 'stage-A', applied }) });
        assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
    });
}

test('forward stage rejects an older server without the applied-field contract', async () => {
    const ui = callback(cases[0], { json: async () => ({ success: true, id: 'stage-A' }) });
    assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
});

test('forward stage verifies known text normalization without treating it as whole-form clean ack', async () => {
    const ui = callback(cases[0]); ui.context.key.value = ' stage.key '; ui.context.name.value = ' Stage '; ui.context.description.value = ' Description ';
    assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
});

for (const entry of cases) {
    const label = `${entry[0]}/${entry[2]}`;
    for (const payload of [{ success: false }, { success: 'true' }, null]) {
        test(`${label} rejects unconfirmed JSON ${JSON.stringify(payload)}`, async () => {
            const ui = callback(entry, { json: async () => payload });
            assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true); assert.equal(ui.requests.length, 1);
        });
    }
    for (const outcome of ['http', 'redirect', 'parse']) {
        test(`${label} rejects ${outcome} failure without exposing response data`, async () => {
            const response = outcome === 'http' ? { ok: false } : outcome === 'redirect' ? { redirected: true }
                : { json: async () => { throw new Error('private parse body'); } };
            const ui = callback(entry, response);
            assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
            assert.equal(JSON.stringify(ui.reports).includes('private'), false);
        });
    }
    if (entry[3] !== undefined) {
        for (const id of ['', ' ', 'other-record', 12, undefined]) {
            test(`${label} rejects wrong returned identity ${String(id)}`, async () => {
                const ui = callback(entry, { json: async () => ({ success: true, id }) });
                assert.equal(await ui.run(), null); assert.equal(ui.gate.requiresReload, true);
            });
        }
    }
    test(`${label} confirms its declared success contract with one serialized body`, async () => {
        const ui = callback(entry); assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        assert.equal(ui.requests[0].options.redirect, 'error'); assert.equal(typeof ui.requests[0].options.body, 'string');
        assert.equal(ui.gate.requiresReload, false);
    });
    if (entry[3] !== undefined) {
        test(`${label} creation accepts a confirmed nonblank returned identity`, async () => {
            const ui = callback(entry, {}, true); assert.ok(await ui.run()); assert.equal(ui.requests.length, 1);
        });
    }
    test(`${label} denies a foreign endpoint before transport`, async () => {
        const ui = callback(entry);
        for (const key of Object.keys(ui.context.workspace.dataset)) ui.context.workspace.dataset[key] = 'https://other.invalid/__stageId__';
        assert.equal(await ui.run(), null); assert.equal(ui.requests.length, 0); assert.equal(ui.gate.requiresReload, false);
    });
}
