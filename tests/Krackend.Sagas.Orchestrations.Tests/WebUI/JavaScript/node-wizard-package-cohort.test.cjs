const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const crypto = require('node:crypto');

const root = path.resolve(__dirname, '../../../..');
const receipt = JSON.parse(fs.readFileSync(path.join(root, 'docs/dependencies/ec116-zoorce.json'), 'utf8'));
const assets = JSON.parse(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/obj/project.assets.json'), 'utf8'));
const cache = process.env.NUGET_PACKAGES || path.join(os.homedir(), '.nuget/packages');

test('the consumed dialog and layout belong to the same frozen published cohort', () => {
    for (const id of ['Zoorce.Web.UI', 'Zoorce.Web.UI.Foundation', 'Zoorce.Web.UI.Layout'])
        assert.ok(assets.libraries[`${id}/${receipt.internalVersion}`], `Missing matched ${id}`);
    for (const identity of Object.keys(assets.libraries).filter(id => id.startsWith('Zoorce.'))) {
        const [id, version] = identity.split('/');
        assert.equal(version, receipt.internalVersion, `Mixed dependency cohort: ${id}`);
        assert.ok(receipt.packages.some(p => p.id === id && p.version === version));
    }
});

test('every consumed Zoorce archive matches the retained publisher digest', () => {
    for (const identity of Object.keys(assets.libraries).filter(id => id.startsWith('Zoorce.'))) {
        const [id, version] = identity.split('/');
        const archive = path.join(cache, id.toLowerCase(), version, `${id.toLowerCase()}.${version}.nupkg`);
        const actual = crypto.createHash('sha256').update(fs.readFileSync(archive)).digest('hex');
        assert.equal(actual, receipt.packages.find(p => p.id === id).sha256, id);
    }
});
