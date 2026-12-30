const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '../../../..');
const assets = JSON.parse(fs.readFileSync(path.join(root, 'src/Krackend.Sagas.Orchestrations.WebUI.Shell/obj/project.assets.json'), 'utf8'));
const receipt = JSON.parse(fs.readFileSync(path.join(root, 'docs/dependencies/ec116-zoorce.json'), 'utf8'));

module.exports = function resolvePublishedZoorcePackage(id) {
    const matches = Object.entries(assets.libraries).filter(([identity]) => identity.startsWith(id + '/'));
    assert.equal(matches.length, 1, `Restore one unambiguous ${id} version for the actual Shell graph`);
    const [identity, library] = matches[0];
    const version = identity.split('/')[1];
    const expected = receipt.packages.find(package => package.id === id);
    assert.ok(expected, `${id} must belong to the frozen published cohort`);
    assert.equal(version, expected.version, `Test the ${id} selected by the matched published cohort`);
    const archiveName = `${id.toLowerCase()}.${version}.nupkg`;
    const directory = Object.keys(assets.packageFolders).map(folder => path.join(folder, library.path))
        .find(folder => fs.existsSync(path.join(folder, archiveName)));
    assert.ok(directory, `The ${id} archive selected by the actual restore must exist`);
    const archive = fs.readFileSync(path.join(directory, archiveName));
    assert.equal(crypto.createHash('sha256').update(archive).digest('hex'), expected.sha256, `Use the verified published ${id} archive`);
    return { directory, version };
};
