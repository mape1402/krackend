(() => {
    const form = document.querySelector('[data-backend-lookup]');
    if (!form) return;
    // Each node editor owns its selection and request lifetime.
    globalThis.OrchestrationBackendMap = { attach };
    function attach(grid, kind, key, version, saved, commit) {
        const panel = document.createElement('div');
        panel.className = 'd-grid gap-2';
        const status = document.createElement('div');
        status.setAttribute('role', 'status');
        const input = (label, initial, maximum) => {
            const wrapper = document.createElement('label');
            wrapper.textContent = label;
            const control = document.createElement('input');
            control.className = 'form-control';
            control.value = initial || '';
            control.maxLength = maximum;
            wrapper.append(control);
            panel.append(wrapper);
            return control;
        };
        const button = (label, action) => {
            const control = document.createElement('button');
            control.type = 'button';
            control.className = 'z-button z-button-ghost';
            control.textContent = label;
            control.addEventListener('click', action);
            panel.append(control);
            return control;
        };
        const describe = node => node.key + ' @ ' + node.version + ' · ' + node.ownerTeam;
        const summary = entry => 'Linked: ' + describe(entry.target) + ' · Context: ' + describe(entry.context) +
            (entry.service ? ' · Service: ' + describe(entry.service) : ' · Context-owned');
        let current = null;
        if (saved) {
            try {
                current = JSON.parse(saved).entry;
                status.textContent = summary(current);
            } catch { status.textContent = 'Invalid saved link. Relink or remove it.'; }
        }
        const api = kind === 'api';
        const target = api ? input('API operation key', current?.target?.key, 100) : key;
        const revision = api ? input('API operation version', current?.target?.version, 64) : version;
        const owner = input('Owner team', current?.target?.ownerTeam, 100);
        let serial = 0;
        const values = () => [target.value, revision.value, owner.value, key.value, version.value];
        for (const control of new Set([target, revision, owner, key, version])) {
            control.addEventListener('input', () => {
                serial++;
                status.textContent = saved ? 'Previous link retained. Relink or remove it before saving changes.' : '';
            });
        }
        button('Link inventory version', async () => {
            const request = ++serial;
            const original = values();
            if (original.some(value => !value || value !== value.trim() || value === '.' || value === '..')) {
                status.textContent = 'Provide the exact contract, version and owner.';
                return;
            }
            const url = new URL(form.action);
            for (const [name, value] of Object.entries({ kind, key: target.value, version: revision.value, ownerTeam: owner.value }))
                url.searchParams.set(name, value);
            status.textContent = 'Checking inventory…';
            try {
                const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
                const entry = response.ok ? await response.json() : null;
                if (serial !== request || values().some((v, i) => original[i] !== v)) return;
                if (!entry) {
                    status.textContent = response.status === 404 ? 'Version not found.' :
                        response.status === 409 ? 'Ownership is incomplete or ambiguous.' : 'Map unavailable.';
                    return;
                }
                const contract = api ? entry.requestCommand : entry.target;
                if (!contract || contract.key !== key.value || contract.version !== version.value ||
                    entry.target.key !== target.value || entry.target.version !== revision.value ||
                    entry.target.ownerTeam !== owner.value || (api && !entry.service)) {
                    status.textContent = 'The selected version does not match this contract.';
                    return;
                }
                status.textContent = summary(entry);
                saved = JSON.stringify({ kind, entry });
                commit(saved);
                remove.hidden = false;
                key.dispatchEvent(new Event('change', { bubbles: true }));
            } catch {
                if (serial === request) status.textContent = 'Map unavailable.';
            }
        });
        const remove = button('Remove inventory link', () => {
            serial++;
            saved = '';
            commit('');
            remove.hidden = true;
            status.textContent = 'Link removed.';
            key.dispatchEvent(new Event('change', { bubbles: true }));
        });
        remove.hidden = !saved;
        panel.append(status);
        grid.append(panel);
    }

    const result = form.querySelector('[data-backend-result]');
    let serial = 0;
    function clear() {
        serial++;
        result.replaceChildren();
    }
    form.addEventListener('input', clear);
    form.addEventListener('submit', async event => {
        event.preventDefault();
        const request = ++serial;
        const url = new URL(form.action);
        for (const name of ['kind', 'key', 'version', 'ownerTeam']) {
            const value = form.elements[name].value;
            if (!value || value !== value.trim() || value === '.' || value === '..') {
                result.textContent = 'Enter an exact key, version and owner team without surrounding spaces.';
                return;
            }
            url.searchParams.set(name, value);
        }
        result.textContent = 'Looking up ownership…';
        try {
            const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
            if (request !== serial) return;
            if (!response.ok) {
                result.textContent = ({
                    400: 'Check the type, key, version and owner team.',
                    404: 'No exact inventory version found.',
                    409: 'Ownership is incomplete or ambiguous.',
                    401: 'You do not have access to the map.',
                    403: 'You do not have access to the map.'
                })[response.status] || 'The backend map is unavailable.';
                return;
            }
            const entry = await response.json();
            if (request !== serial) return;
            if (entry.target.key !== url.searchParams.get('key') || entry.target.version !== url.searchParams.get('version') ||
                entry.target.ownerTeam !== url.searchParams.get('ownerTeam')) throw new Error('Unexpected version');
            const rows = [['Version', entry.target], ['Bounded context', entry.context], ['Service', entry.service]];
            const items = rows.map(([label, node]) => {
                const row = document.createElement('div');
                if (label === 'Service' && node === null && url.searchParams.get('kind') !== 'api') {
                    row.textContent = 'Owned directly by the bounded context.';
                } else {
                    if (!node.key || !node.version || !node.ownerTeam || !node.id) throw new Error('Incomplete version');
                    row.textContent = label + ': ' + node.key + ' @ ' + node.version + ' · ' + node.ownerTeam;
                }
                return row;
            });
            result.replaceChildren(...items);
        } catch {
            if (request === serial) result.textContent = 'The backend map is unavailable.';
        }
    });
})();
