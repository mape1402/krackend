const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '../../../../');
const designer = fs.readFileSync(path.join(root,
    'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'), 'utf8');
const roadmap = fs.readFileSync(path.join(root,
    'src/Krackend.Sagas.Orchestrations.WebUI.Roadmaps/Views/Shared/Components/OrchestrationRoadmap/RoadmapPanel.cshtml'), 'utf8');
const triggerEditor = designer.slice(
    designer.indexOf('const createTriggerForm'),
    designer.indexOf('const openForwardTriggerEditor'));
const taskEditor = designer.slice(
    designer.indexOf('const createTaskForm'),
    designer.indexOf('const openTaskEditor'));
const compensationTaskEditor = designer.slice(
    designer.indexOf('const createCompensationTaskForm'),
    designer.indexOf('const openCompensationElement'));

test('trigger editor exposes type-specific Event origin fields and schema binding', () => {
    assert.match(triggerEditor, /select\(\['Event'\]\)/);
    assert.match(triggerEditor, /field\('Trigger type', triggerType\)/);
    assert.match(triggerEditor, /field\('Topic', topic\)/);
    assert.match(triggerEditor, /field\('Version', version\)/);
    assert.match(triggerEditor, /section\('Schema binding'/);
    assert.match(triggerEditor, /schemaContractKind = 'Event'/);
    assert.doesNotMatch(triggerEditor, /Origin \/ destination|Input version/);
});

test('trigger availability uses a switch and input validation is not offered', () => {
    assert.match(triggerEditor, /toggleField\('Accept inputs'/);
    assert.doesNotMatch(triggerEditor, /EventValidationDsl|input-validation/);
    assert.doesNotMatch(roadmap, /data-roadmap-gate-action="input-validation"/);
    assert.doesNotMatch(roadmap, /data-roadmap-gate-action="schema-validation"|Bind payload contract/);
});

test('task editors keep schema binding and availability inside the general capture', () => {
    for (const editor of [taskEditor, compensationTaskEditor]) {
        assert.match(editor, /section\('Schema binding'/);
        assert.match(editor, /schemaContractKind = 'Command'/);
        assert.match(editor, /toggleField\('Available for execution'/);
        assert.match(editor, /OrchestratorSchemaContracts\?\.attachAll\(form\)/);
    }
    assert.doesNotMatch(designer, /const createSchemaGateForm/);
});
