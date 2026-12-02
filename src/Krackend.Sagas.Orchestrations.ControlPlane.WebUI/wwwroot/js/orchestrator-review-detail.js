(() => {
    const root = document.querySelector('.od-review-workspace');
    if (!root) return;

    const drawer = root.querySelector('[data-review-node-drawer]');
    const backdrop = root.querySelector('[data-review-drawer-backdrop]');
    const drawerTitle = root.querySelector('[data-review-node-title]');
    const drawerKind = root.querySelector('[data-review-node-kind]');
    const drawerFields = root.querySelector('[data-review-node-fields]');
    const diagramRoot = root.querySelector('[data-z-diagram]');
    const diagramHome = diagramRoot?.closest('.od-review-roadmap-canvas');
    if (!drawer || !drawerFields || !diagramRoot) return;

    const syncDiagramFocus = () => {
        const focused = diagramRoot.classList.contains('is-focus-mode');
        if (focused) {
            if (backdrop) diagramRoot.append(backdrop);
            diagramRoot.append(drawer);
            return;
        }

        if (diagramHome && diagramRoot.parentNode !== diagramHome) diagramHome.append(diagramRoot);
        if (backdrop) root.append(backdrop);
        root.append(drawer);
    };

    new MutationObserver(syncDiagramFocus).observe(diagramRoot, { attributes: true, attributeFilter: ['class'] });
    syncDiagramFocus();

    let returnFocus = null;
    const closeDrawer = () => {
        drawer.hidden = true;
        if (backdrop) backdrop.hidden = true;
        returnFocus?.focus?.({ preventScroll: true });
    };

    root.querySelector('[data-review-drawer-close]')?.addEventListener('click', closeDrawer);
    backdrop?.addEventListener('click', closeDrawer);
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && !drawer.hidden) closeDrawer();
    });

    diagramRoot.addEventListener('zoorce:diagram:nodeclick', event => {
        const node = event.detail?.node;
        if (!node) return;

        returnFocus = document.activeElement;
        drawerTitle.textContent = node.title || 'Details';
        drawerKind.textContent = node.data?.Element || node.kind || 'Roadmap node';
        drawerFields.replaceChildren();

        Object.entries(node.data || {}).forEach(([label, value]) => {
            if (!value || label === 'Element' || (label === 'Description' && value === node.description)) return;
            const term = document.createElement('dt');
            term.textContent = label;
            const detail = document.createElement('dd');
            detail.textContent = value;
            drawerFields.append(term, detail);
        });

        if (node.description) {
            const term = document.createElement('dt');
            term.textContent = 'Description';
            const detail = document.createElement('dd');
            detail.textContent = node.description;
            drawerFields.append(term, detail);
        }

        drawer.hidden = false;
        if (backdrop) backdrop.hidden = false;
        drawer.querySelector('button')?.focus({ preventScroll: true });
    });
})();
