const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const designer = fs.readFileSync(
    path.resolve(__dirname, '../../../..', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/wwwroot/js/orchestration-designer.js'),
    'utf8');
const pageModel = fs.readFileSync(
    path.resolve(__dirname, '../../../..', 'src/Krackend.Sagas.Orchestrations.ControlPlane.WebUI/Areas/OrchestratorDesign/Pages/OrchestrationVersions/Details.cshtml.cs'),
    'utf8');

test('opens the current ButterMorph context directly from the unified editor', () => {
    assert.match(designer, /const openButterMorph = \(contextKey, designerKind, title\)/);
    assert.match(designer, /encodeURIComponent\(contextKey\)/);
    assert.match(designer, /\/buttermorph\/validations\/designer/);
    assert.match(designer, /\/buttermorph\/designer/);
    assert.doesNotMatch(designer, /orchestrator-buttermorph-context\.js/);
});

test('resolves compatibility contexts on every page request and refreshes after a save', () => {
    assert.match(pageModel, /OnGetButterMorphContext/);
    assert.match(pageModel, /OrchestrationButterMorphContextCompatibility\.Resolve/);
    assert.match(designer, /ButterMorphDesignerSaved/);
    assert.match(designer, /ButterMorphValidationDesignerSaved/);
    assert.match(designer, /refreshRoadmap\(activeDesignerView\(\)\)/);
});
