(() => {
    const root = document.querySelector('[data-catalog]');
    if (!root) return;
    const kind = root.dataset.catalog;
    const label = root.dataset.label;
    const preferenceKey = `krackend-${kind}-view`;
    const grid = root.querySelector('[data-krackend-grid]');
    const gridView = root.querySelector('[data-catalog-grid]');
    const cardView = root.querySelector('[data-catalog-cards]');
    const cards = root.querySelector('[data-catalog-card-items]');
    const search = root.querySelector('[data-catalog-search]');
    const sort = root.querySelector('[data-catalog-sort]');
    const status = root.querySelector('[data-catalog-status]');
    const empty = root.querySelector('[data-catalog-empty]');
    const more = root.querySelector('[data-catalog-more]');
    const form = root.querySelector('[data-catalog-action-form]');
    const sentinel = root.querySelector('[data-catalog-sentinel]');
    const gridSearch = grid.querySelector('[data-grid-search]');
    const gridToolbar = grid.querySelector('.z-toolbar');
    const viewControls = root.querySelector('.od-catalog-controls');
    const toolbarEnd = document.createElement('div');
    toolbarEnd.className = 'od-catalog-toolbar-end';
    const gridCount = document.createElement('span');
    gridCount.className = 'od-catalog-loaded-count';
    gridCount.setAttribute('aria-live', 'polite');
    toolbarEnd.append(gridCount);
    const cardToolbar = document.createElement('div');
    cardToolbar.className = 'od-catalog-toolbar';
    const records = new Map();
    let page = 0, hasMore = false, request = null, searchTimer = 0, generation = 0, searchPending = false;
    const feedback = window.KrackendCatalogUI.createFeedback({ region: cardView, status, empty, more, label,
        progressTemplate: grid.querySelector('[data-grid-loading]'), progressHost: cardView.querySelector('.od-catalog-filters') });

    // The grid and card variants deliberately share one stable toolbar contract:
    // search on the left, loaded count and the selected view on the right.  This
    // prevents the view switch from moving controls or growing the search field.
    if (gridToolbar) {
        gridToolbar.append(toolbarEnd);
    }
    if (cardView) {
        const filters = cardView.querySelector('.od-catalog-filters');
        if (filters) {
            while (filters.firstChild) cardToolbar.append(filters.firstChild);
            filters.remove();
        }
        cardView.prepend(cardToolbar);
    }
    const placeToolbarEnd = showCards => {
        const target = showCards ? cardToolbar : gridToolbar;
        if (target) target.append(toolbarEnd);
        if (viewControls) toolbarEnd.append(viewControls);
    };
    const counts = window.KrackendCatalogUI.createLoadedCount({ element: gridCount, format: (loaded, total) => total > loaded
            ? `Showing ${loaded.toLocaleString()} loaded of ${total.toLocaleString()}`
            : total ? `Showing ${loaded.toLocaleString()} of ${total.toLocaleString()}` : 'Showing 0 records'
    });

    const button = (icon, label) => {
        const element = document.createElement('button');
        element.type = 'button';
        element.className = 'z-button z-button-ghost od-icon-action';
        element.title = label;
        element.dataset.zTooltipText = label;
        element.setAttribute('aria-label', label);
        const glyph = document.createElement('i');
        glyph.className = `bi ${icon}`;
        glyph.setAttribute('aria-hidden', 'true');
        element.append(glyph);
        return element;
    };
    const configureConfirmation = (target, action, subject, consequence = '') => Object.assign(target.dataset, {
        confirm: 'true', confirmTitle: action, confirmMessage: `${action} "${subject}"?${consequence ? ` ${consequence}` : ''}`,
        confirmAccept: action, confirmType: 'warning'
    });
    const actions = item => {
        if (kind === 'releases') {
            const details = button('bi-eye', `Details for release ${item.id}`);
            details.classList.add('js-open-release-details');
            details.dataset.releaseId = item.id;
            return details;
        }
        if (kind === 'artifacts') {
            const group = document.createElement('div'); group.className = 'dropdown';
            const toggle = button('bi-three-dots-vertical', `Actions for ${item.displayName} version ${item.version}`);
            toggle.dataset.bsToggle = 'dropdown'; toggle.setAttribute('aria-expanded', 'false');
            const menu = document.createElement('ul'); menu.className = 'dropdown-menu dropdown-menu-end';
            const details = document.createElement('a');
            details.href = item.detailsUrl; details.className = 'dropdown-item'; details.textContent = 'View details';
            const release = document.createElement('a');
            release.href = item.releaseUrl;
            release.className = 'dropdown-item'; release.textContent = 'Create release';
            for (const action of [details, release]) { const entry = document.createElement('li'); entry.append(action); menu.append(entry); }
            group.append(toggle, menu);
            return group;
        }
        if (kind === 'runtime-nodes') {
            const group = document.createElement('div');
            group.className = 'od-catalog-actions';
            group.dataset.runtimeNode = 'true';
            Object.entries(item.node).forEach(([key, value]) => { group.dataset[key] = value ?? ''; });
            const configure = button('bi-gear', `Configure ${item.displayName}`);
            configure.classList.add('js-open-runtime-node-setup-card');
            const details = button('bi-eye', `Details for ${item.displayName}`);
            details.classList.add('js-open-runtime-node-view');
            const dropdown = document.createElement('div');
            dropdown.className = 'dropdown';
            const toggle = button('bi-three-dots-vertical', `Actions for ${item.displayName}`);
            toggle.dataset.bsToggle = 'dropdown';
            toggle.setAttribute('aria-expanded', 'false');
            const menu = document.createElement('ul');
            menu.className = 'dropdown-menu dropdown-menu-end';
            const entry = (text, formId, fields = {}, danger = false) => {
                const li = document.createElement('li');
                const action = document.createElement('button');
                action.type = 'button';
                action.className = `dropdown-item${danger ? ' text-danger' : ''}`;
                action.textContent = text;
                action.addEventListener('click', () => {
                    const target = document.getElementById(formId);
                    target.elements.runtimeNodeId.value = item.id;
                    Object.entries(fields).forEach(([key, value]) => { target.elements[key].value = value; });
                    if (fields.status || danger) configureConfirmation(target, text, item.displayName,
                        danger ? 'Existing release references will be preserved.' : '');
                    target.requestSubmit();
                });
                li.append(action);
                menu.append(li);
            };
            if (item.node.status === 'Pending' || item.node.status === 'Enabled')
                entry('Suspend node', 'runtime-node-status-form', { status: 'Suspend' });
            if (item.node.status === 'Suspend') {
                entry('Mark pending', 'runtime-node-status-form', { status: 'Pending' });
                entry('Enable node', 'runtime-node-status-form', { status: 'Enabled' });
            }
            if (item.node.status === 'Enabled' && ['DesignPublishesToRuntime', 'HybridSync'].includes(item.node.distributionMode))
                entry('Check connection', 'runtime-node-check-form');
            entry('Delete node', 'runtime-node-delete-form', {}, true);
            dropdown.append(toggle, menu);
            group.append(configure, details, dropdown);
            return group;
        }
        if (kind === 'teams') {
            const group = document.createElement('div');
            group.className = 'od-catalog-actions';
            const edit = button('bi-pencil', `Edit ${item.displayName}`);
            edit.classList.add('js-open-team-modal');
            Object.assign(edit.dataset, { mode: 'edit', id: item.id, key: item.key,
                displayName: item.displayName, description: item.description ?? '' });
            const members = button('bi-people', `Members of ${item.displayName}`);
            members.classList.add('js-open-members-modal');
            Object.assign(members.dataset, { teamId: item.id, teamName: item.displayName });
            const change = button(item.isActive ? 'bi-pause-circle' : 'bi-play-circle',
                `${item.isActive ? 'Disable' : 'Enable'} ${item.displayName}`);
            change.addEventListener('click', () => {
                const statusForm = document.getElementById('team-status-form');
                statusForm.elements.teamId.value = item.id;
                statusForm.elements.isActive.value = String(!item.isActive);
                configureConfirmation(statusForm, item.isActive ? 'Disable team' : 'Enable team', item.displayName);
                statusForm.requestSubmit();
            });
            group.append(edit, members, change);
            return group;
        }
        if (kind === 'environments') {
            const group = document.createElement('div');
            group.dataset.environment = 'true';
            Object.assign(group.dataset, { id: item.id, name: item.displayName, code: item.key,
                description: item.description ?? '', isEnabled: String(item.isActive) });
            const edit = button('bi-pencil', `Edit ${item.displayName}`);
            edit.classList.add('js-edit-environment');
            group.append(edit);
            return group;
        }
        if (kind === 'reviews' || kind === 'release-orchestrations' || kind === 'assignments') {
            const link = document.createElement('a');
            link.className = 'z-button z-button-ghost od-icon-action';
            link.href = item.openUrl;
            link.title = kind === 'reviews' ? 'Open review' : kind === 'assignments' ? 'View attempts' : 'Open releases';
            link.setAttribute('aria-label', `${link.title} for ${item.displayName}`);
            link.dataset.zTooltipText = `${link.title} for ${item.displayName}`;
            const icon = document.createElement('i');
            icon.className = 'bi bi-eye';
            icon.setAttribute('aria-hidden', 'true');
            link.append(icon);
            return link;
        }
        if (kind === 'orchestrations') {
            const group = document.createElement('div');
            group.className = 'dropdown js-orchestration-card';
            Object.assign(group.dataset, {
                orchestrationId: item.id, orchestrationKey: item.key, orchestrationName: item.displayName,
                orchestrationDomainId: item.domainId ?? '', orchestrationDomainDisplay: item.domain ?? '',
                orchestrationOwnerTeamId: item.ownerTeamId ?? '', orchestrationOwnerTeamDisplay: item.ownerTeam ?? '',
                orchestrationDescription: item.description ?? '', orchestrationTags: (item.tags ?? []).join(',')
            });
            const toggle = button('bi-three-dots-vertical', `Actions for ${item.displayName}`);
            toggle.dataset.bsToggle = 'dropdown';
            toggle.setAttribute('aria-expanded', 'false');
            const menu = document.createElement('ul');
            menu.className = 'dropdown-menu dropdown-menu-end';
            const entry = element => { const li = document.createElement('li'); li.append(element); menu.append(li); };
            const open = document.createElement('a');
            open.className = 'dropdown-item';
            open.href = item.openUrl;
            open.textContent = 'Open';
            entry(open);
            const edit = document.createElement('button');
            edit.type = 'button';
            edit.className = 'dropdown-item js-open-orchestration-modal';
            edit.dataset.mode = 'edit';
            edit.textContent = 'Edit';
            entry(edit);
            const change = document.createElement('button');
            change.type = 'button';
            change.className = 'dropdown-item';
            change.textContent = item.isActive ? 'Set inactive' : 'Set active';
            change.addEventListener('click', () => {
                form.elements.orchestrationId.value = item.id;
                form.action = item.isActive ? form.dataset.inactiveUrl : form.dataset.activeUrl;
                configureConfirmation(form, item.isActive ? 'Set orchestration inactive' : 'Set orchestration active', item.displayName);
                form.requestSubmit();
            });
            entry(change);
            group.append(toggle, menu);
            return group;
        }
        if (kind === 'metadata') {
            const group = document.createElement('div');
            group.className = 'dropdown';
            const toggle = button('bi-three-dots-vertical', `Actions for ${item.displayName}`);
            toggle.dataset.bsToggle = 'dropdown';
            toggle.setAttribute('aria-expanded', 'false');
            const menu = document.createElement('ul');
            menu.className = 'dropdown-menu dropdown-menu-end';
            const designItem = document.createElement('li');
            const design = document.createElement('button');
            design.type = 'button';
            design.className = 'dropdown-item js-open-payload-schema-designer';
            design.dataset.id = item.id;
            design.textContent = 'Design schema';
            designItem.append(design);
            const deleteItem = document.createElement('li');
            const remove = document.createElement('button');
            remove.type = 'button';
            remove.className = 'dropdown-item text-danger';
            remove.textContent = 'Delete metadata';
            remove.addEventListener('click', () => {
                form.elements.metadataDescriptorId.value = item.id;
                configureConfirmation(form, 'Delete metadata', item.displayName, 'Existing orchestration snapshots keep their copied schema.');
                form.requestSubmit();
            });
            deleteItem.append(remove);
            menu.append(designItem, deleteItem);
            group.append(toggle, menu);
            return group;
        }
        const group = document.createElement('div');
        group.className = 'od-catalog-actions';
        const edit = button('bi-pencil', `Edit ${item.displayName}`);
        edit.classList.add('js-open-domain-modal');
        Object.assign(edit.dataset, { mode: 'edit', id: item.id, key: item.key,
            displayName: item.displayName, description: item.description ?? '' });
        const toggle = button(item.isActive ? 'bi-pause-circle' : 'bi-play-circle',
            `${item.isActive ? 'Disable' : 'Enable'} ${item.displayName}`);
        toggle.addEventListener('click', () => {
            form.elements.domainId.value = item.id;
            form.elements.isActive.value = String(!item.isActive);
            configureConfirmation(form, item.isActive ? 'Disable domain' : 'Enable domain', item.displayName);
            form.requestSubmit();
        });
        group.append(edit, toggle);
        return group;
    };
    const compactActions = item => {
        const group = actions(item);
        if (!['teams', 'domains', 'environments', 'runtime-nodes'].includes(kind)) return group;
        const dropdown = document.createElement('div');
        dropdown.className = 'dropdown';
        const toggle = button('bi-three-dots-vertical', `Actions for ${item.displayName}`);
        toggle.dataset.bsToggle = 'dropdown';
        toggle.setAttribute('aria-expanded', 'false');
        const menu = document.createElement('ul');
        menu.className = 'dropdown-menu dropdown-menu-end';
        Array.from(group.children).forEach(child => {
            if (child.classList.contains('dropdown')) {
                const existing = child.querySelector('.dropdown-menu');
                if (existing) menu.append(...Array.from(existing.children));
                return;
            }
            const entry = document.createElement('li');
            child.classList.remove('btn', 'btn-sm', 'btn-outline-secondary', 'z-button', 'z-button-ghost', 'od-icon-action');
            child.classList.add('dropdown-item');
            const label = document.createElement('span');
            label.textContent = child.title;
            child.append(label);
            entry.append(child);
            menu.append(entry);
        });
        dropdown.append(toggle, menu);
        group.replaceChildren(dropdown);
        return group;
    };
    const catalogGrid = window.KrackendCatalogGrid.mount(grid, {
        renderCell: (field, item) => {
            if (field === 'actions') return compactActions(item);
            if (field === 'artifactType' && kind === 'artifacts') {
                const badge = window.KrackendCatalogUI.badge(item.typeLabel, item.typeTone);
                badge.classList.add('od-grid-type');
                return badge;
            }
            return null;
        },
        onLoaded: (result, loaded) => counts.update('grid', loaded, Number(result.totalCount ?? 0)),
        onReset: () => counts.reset('grid')
    });

    const appendCard = item => {
        const card = document.createElement('article');
        card.className = 'od-item-card';
        const top = document.createElement('div');
        top.className = 'od-item-top';
        const identity = document.createElement('div');
        const name = document.createElement('h2');
        name.className = 'od-item-title';
        name.textContent = item.displayName;
        const key = document.createElement('p');
        key.className = 'od-item-meta';
        key.textContent = item.key;
        identity.append(name, key);
        const icons = { orchestrations:'diagram-3', domains:'collection', metadata:'braces', environments:'layers', 'runtime-nodes':'hdd-network', teams:'people', reviews:'clipboard-check', artifacts:'box-seam', releases:'rocket-takeoff', 'release-orchestrations':'diagram-3', assignments:'list-check' };
        top.append(window.KrackendCatalogUI.cardIcon(icons[kind] || 'grid'), identity, compactActions(item));
        if (item.status) {
            const badge = window.KrackendCatalogUI.status(item.status);
            card.append(top, badge);
        } else if (kind === 'artifacts') {
            card.append(top, window.KrackendCatalogUI.badge(item.typeLabel, item.typeTone));
        } else card.append(top);
        if (kind === 'reviews') {
            const states = document.createElement('div');
            states.className = 'od-card-states';
            [item.approval, item.application].filter(Boolean).forEach(value => states.append(window.KrackendCatalogUI.status(value)));
            card.append(states);
        }
        if (kind === 'teams' || kind === 'orchestrations') {
            const actor = document.createElement('p');
            actor.className = 'od-item-meta';
            actor.textContent = `Status changed by: ${item.statusChangedBy?.trim() || 'Not recorded'}`;
            const changed = document.createElement('p');
            changed.className = 'od-item-meta';
            changed.textContent = `Status changed (UTC): ${item.statusChangedOnUtc?.trim() || 'Not recorded'}`;
            card.append(actor, changed);
        }
        cards.append(card);
    };
    const load = async reset => {
        if (reset) {
            clearTimeout(searchTimer);
            searchPending = false;
            generation++;
            request?.abort();
            request = null;
            page = 0;
            cards.replaceChildren();
            counts.reset('cards');
        }
        if (searchPending || request || (!reset && !hasMore)) return;
        const currentGeneration = generation;
        const controller = new AbortController();
        request = controller;
        const query = search.value.trim();
        feedback.pending(query);
        try {
            const url = new URL(root.dataset.source, location.href);
            url.searchParams.set('page', String(page + 1));
            url.searchParams.set('pageSize', '25');
            url.searchParams.set('search', query);
            const [sortField, direction] = sort.value.split(':');
            url.searchParams.set('sort', sortField);
            url.searchParams.set('descending', String(direction === 'desc'));
            const response = await fetch(url, { headers: { Accept: 'application/json' }, signal: controller.signal });
            if (!response.ok) throw new Error(`Unable to load ${label}.`);
            const result = await response.json();
            if (generation !== currentGeneration || request !== controller || controller.signal.aborted) return;
            result.items.forEach(appendCard);
            page++;
            hasMore = result.hasMore;
            feedback.complete(query, cards.childElementCount);
            more.hidden = !hasMore;
            counts.update('cards', cards.childElementCount, Number(result.totalCount ?? 0));
            if (hasMore && result.items.length) requestAnimationFrame(() => {
                const rect = sentinel.getBoundingClientRect();
                if (currentGeneration === generation && !cardView.hidden && rect.top <= window.innerHeight + 200 && rect.bottom >= -200) load(false);
            });
        } catch (error) {
            if (error.name !== 'AbortError' && generation === currentGeneration && request === controller) {
                feedback.fail(`Unable to load ${label}. Please try again.`);
                more.hidden = false;
                hasMore = true;
            }
        } finally {
            if (request === controller) {
                request = null;
                feedback.finish();
            }
        }
    };
    search.addEventListener('input', () => {
        clearTimeout(searchTimer);
        generation++;
        request?.abort();
        request = null;
        searchPending = true;
        counts.reset('cards');
        feedback.pending(search.value);
        searchTimer = setTimeout(() => load(true), 200);
    });
    sort.addEventListener('change', () => load(true));
    const refreshCatalog = () => {
        clearTimeout(searchTimer);
        catalogGrid?.refresh();
        if (!cardView.hidden) return load(true);
        generation++;
        request?.abort();
        request = null;
        page = 0;
        cards.replaceChildren();
        counts.reset('cards');
        feedback.finish();
    };
    root.addEventListener('krackend:catalog:refresh', refreshCatalog);
    if (kind === 'runtime-nodes') document.addEventListener('krackend:runtime-node-updated', refreshCatalog);
    more.addEventListener('click', () => load(false));
    if ('IntersectionObserver' in window) {
        new IntersectionObserver(entries => {
            if (!cardView.hidden && entries.some(entry => entry.isIntersecting)) load(false);
        }, { rootMargin: '200px' }).observe(sentinel);
    }
    const setView = control => {
        const showCards = control.dataset.catalogView === 'cards';
        gridView.hidden = showCards;
        cardView.hidden = !showCards;
        placeToolbarEnd(showCards);
        counts.select(showCards ? 'cards' : 'grid');
        root.querySelectorAll('[data-catalog-view]').forEach(item =>
            item.setAttribute('aria-pressed', String(item === control)));
        try { localStorage.setItem(preferenceKey, control.dataset.catalogView); } catch { /* Preference is optional. */ }
        if (showCards) {
            const changed = search.value !== gridSearch.value;
            search.value = gridSearch.value;
            const previousSort = sort.value;
            const selectedSort = catalogGrid?.api.getColumnState().find(column => column.sort);
            if (selectedSort) {
                const value = selectedSort.colId + (selectedSort.sort === 'desc' ? ':desc' : '');
                if ([...sort.options].some(option => option.value === value)) sort.value = value;
            }
            if (changed || previousSort !== sort.value || (page === 0 && !request)) load(true);
        } else if (gridSearch.value !== search.value) {
            gridSearch.value = search.value;
            gridSearch.dispatchEvent(new Event('input', { bubbles: true }));
        }
        if (!showCards && catalogGrid) {
            const [field, direction] = sort.value.split(':');
            if (catalogGrid.api.getColumnDef(field)?.sortable)
                catalogGrid.api.applyColumnState({ state: [{ colId: field, sort: direction === 'desc' ? 'desc' : 'asc' }], defaultState: { sort: null } });
        }
    };
    root.querySelectorAll('[data-catalog-view]').forEach(control => control.addEventListener('click', () => setView(control)));
    placeToolbarEnd(false);
    try {
        if (localStorage.getItem(preferenceKey) === 'cards') setView(root.querySelector('[data-catalog-view="cards"]'));
    } catch { /* Preference is optional. */ }
})();
