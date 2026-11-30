(() => {
    const root = document.querySelector('[data-artifact-detail]');
    if (!root) return;

    root.querySelector('[data-artifact-version]')?.addEventListener('change', event => {
        if (event.currentTarget.value) window.location.assign(event.currentTarget.value);
    });

    const drawer = root.querySelector('[data-artifact-node-drawer]');
    const backdrop = root.querySelector('[data-artifact-drawer-backdrop]');
    const drawerTitle = root.querySelector('[data-artifact-node-title]');
    const drawerKind = root.querySelector('[data-artifact-node-kind]');
    const drawerFields = root.querySelector('[data-artifact-node-fields]');
    const diagramRoot = root.querySelector('[data-z-diagram]');
    const diagramHome = diagramRoot?.closest('.od-roadmap-surface');
    const syncDiagramFocus = () => {
        if (!diagramRoot || !drawer) return;
        const focused = diagramRoot.classList.contains('is-focus-mode');
        if (focused) {
            if (backdrop) diagramRoot.append(backdrop);
            diagramRoot.append(drawer);
            return;
        }

        // Zoorce normally restores the portaled diagram through its own
        // placeholder. Keep a defensive home reference because the placeholder
        // can be detached while focus mode is closing.
        if (diagramHome && diagramRoot.parentNode !== diagramHome) diagramHome.append(diagramRoot);
        if (backdrop) root.append(backdrop);
        root.append(drawer);
    };
    if (diagramRoot) {
        new MutationObserver(syncDiagramFocus).observe(diagramRoot, { attributes: true, attributeFilter: ['class'] });
        syncDiagramFocus();
    }
    let drawerReturnFocus = null;
    let drawerDiagramScrollTop = 0;
    const restoreDiagramScroll = () => {
        if (!diagramRoot) return;
        const top = drawerDiagramScrollTop;
        diagramRoot.scrollTop = top;
        window.setTimeout(() => { diagramRoot.scrollTop = top; }, 0);
        window.setTimeout(() => { diagramRoot.scrollTop = top; }, 50);
    };
    const closeDrawer = () => {
        if (!drawer) return;
        drawer.hidden = true;
        if (backdrop) backdrop.hidden = true;
        const activeView = root.querySelector('.od-artifact-detail-tabs a[aria-current="page"]');
        restoreDiagramScroll();
        window.setTimeout(() => {
            (activeView || drawerReturnFocus)?.focus?.({ preventScroll: true });
            restoreDiagramScroll();
        }, 0);
    };
    root.querySelector('[data-artifact-drawer-close]')?.addEventListener('click', closeDrawer);
    backdrop?.addEventListener('click', closeDrawer);
    document.addEventListener('keydown', event => { if (event.key === 'Escape' && drawer && !drawer.hidden) closeDrawer(); });
    (diagramRoot || root).addEventListener('zoorce:diagram:nodeclick', event => {
        if (!drawer || !drawerFields) return;
        const node = event.detail?.node;
        if (!node) return;
        drawerDiagramScrollTop = diagramRoot?.scrollTop ?? 0;
        drawerReturnFocus = document.activeElement;
        drawerTitle.textContent = node.title || 'Details';
        drawerKind.textContent = node.data?.Element || node.kind || 'Roadmap node';
        drawerFields.replaceChildren();
        Object.entries(node.data || {}).forEach(([label, value]) => {
            if (!value || label === 'Element' || (label === 'Description' && value === node.description)) return;
            const dt = document.createElement('dt'); dt.textContent = label;
            const dd = document.createElement('dd'); dd.textContent = value;
            drawerFields.append(dt, dd);
        });
        if (node.description) {
            const dt = document.createElement('dt'); dt.textContent = 'Description';
            const dd = document.createElement('dd'); dd.textContent = node.description;
            drawerFields.append(dt, dd);
        }
        drawer.hidden = false;
        if (backdrop) backdrop.hidden = false;
        drawer.querySelector('button')?.focus({ preventScroll: true });
        restoreDiagramScroll();
    });

    const ingressRoot = root.querySelector('[data-artifact-ingresses]');
    if (!ingressRoot) return;
    const cards = ingressRoot.querySelector('[data-ingress-cards]');
    const empty = ingressRoot.querySelector('[data-ingress-empty]');
    const status = ingressRoot.querySelector('[data-ingress-status]');
    const count = ingressRoot.querySelector('[data-ingress-count]');
    const more = ingressRoot.querySelector('[data-ingress-more]');
    const sentinel = ingressRoot.querySelector('[data-ingress-sentinel]');
    const search = ingressRoot.querySelector('[data-ingress-search]');
    const kind = ingressRoot.querySelector('[data-ingress-kind]');
    const transport = ingressRoot.querySelector('[data-ingress-transport]');
    const active = ingressRoot.querySelector('[data-ingress-active]');
    let page = 0, hasMore = true, loading = false, generation = 0, request = null, timer = 0;

    const text = (tag, className, value) => {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (value !== undefined && value !== null) node.textContent = value;
        return node;
    };
    const formatDate = value => value ? new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value)) : '—';
    const icon = item => item.transport.toLowerCase() === 'http' ? 'bi-globe2' : item.role === 'Backchannel' ? 'bi-arrow-return-left' : 'bi-broadcast-pin';
    const addCard = item => {
        const card = text('article', `od-ingress-card ${item.active ? 'is-active' : 'is-inactive'}`);
        const header = text('header');
        const mark = text('span', 'od-ingress-icon'); mark.append(text('i', `bi ${icon(item)}`));
        const heading = text('div');
        const origin = text('h3', '', String(item.origin || '').toLocaleLowerCase()); origin.title = item.origin;
        heading.append(text('span', '', item.role), origin);
        header.append(mark, heading, text('span', `od-ingress-state ${item.active ? 'is-active' : 'is-inactive'}`, item.active ? 'Active' : 'Inactive'));
        const tags = text('div', 'od-ingress-card-tags');
        [item.transport, item.originLabel, item.originVersion ? `v${item.originVersion}` : null, item.disposition]
            .filter(Boolean).forEach(value => tags.append(text('span', '', value)));
        const footer = text('footer');
        footer.append(text('span', '', `Updated ${formatDate(item.updatedOnUtc)}`));
        const configuration = text('code', '', item.key); configuration.title = item.key; footer.append(configuration);
        card.append(header, tags, footer);
        if (!item.active && item.deactivatedOnUtc) card.append(text('p', 'od-ingress-retired', `Deactivated ${formatDate(item.deactivatedOnUtc)}`));
        cards.append(card);
    };
    const load = async reset => {
        if (reset) {
            generation++; request?.abort(); request = null; page = 0; hasMore = true;
            loading = false;
            cards.replaceChildren(); status.textContent = ''; empty.hidden = true;
        }
        if (loading || !hasMore) return;
        loading = true;
        const current = generation;
        const controller = new AbortController(); request = controller;
        status.textContent = page ? 'Loading more ingresses…' : 'Loading ingresses…';
        more.hidden = true;
        try {
            const url = new URL(ingressRoot.dataset.source, window.location.href);
            url.searchParams.set('page', String(page + 1));
            url.searchParams.set('pageSize', '24');
            url.searchParams.set('search', search.value.trim());
            url.searchParams.set('kind', kind.value);
            url.searchParams.set('transport', transport.value);
            url.searchParams.set('active', active.value);
            const response = await fetch(url, { signal: controller.signal, headers: { Accept: 'application/json' } });
            if (!response.ok) throw new Error('Ingresses could not be loaded.');
            const result = await response.json();
            if (current !== generation) return;
            result.items.forEach(addCard);
            page++; hasMore = result.hasMore;
            count.textContent = `${Number(result.totalCount).toLocaleString()} ${Number(result.totalCount) === 1 ? 'ingress' : 'ingresses'}`;
            empty.hidden = cards.childElementCount > 0;
            more.hidden = !hasMore;
            status.textContent = '';
        } catch (error) {
            if (error.name !== 'AbortError') { status.textContent = error.message; more.hidden = false; }
        } finally {
            if (request === controller) { request = null; loading = false; }
        }
    };
    const refresh = () => { clearTimeout(timer); timer = window.setTimeout(() => load(true), 200); };
    search.addEventListener('input', refresh);
    [kind, transport, active].forEach(control => control.addEventListener('change', () => load(true)));
    more.addEventListener('click', () => load(false));
    if ('IntersectionObserver' in window) new IntersectionObserver(entries => {
        if (entries.some(entry => entry.isIntersecting)) load(false);
    }, { rootMargin: '240px' }).observe(sentinel);
    load(true);
})();
