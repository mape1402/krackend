(() => {
    const initialize = root => {
        if (root.dataset.roadmapInitialized === 'true') return;
        root.dataset.roadmapInitialized = 'true';
        const drawer = root.querySelector('[data-roadmap-node-drawer]');
        const backdrop = root.querySelector('[data-roadmap-drawer-backdrop]');
        const drawerTitle = root.querySelector('[data-roadmap-node-title]');
        const drawerKind = root.querySelector('[data-roadmap-node-kind]');
        const drawerFields = root.querySelector('[data-roadmap-node-fields]');
        const diagramRoot = root.querySelector('[data-z-diagram]');
        const diagramHome = diagramRoot?.closest('.ko-roadmap-surface');
        if (!drawer || !drawerFields || !diagramRoot) return;

        const syncDiagramFocus = () => {
            if (diagramRoot.classList.contains('is-focus-mode')) {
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
        let diagramScrollTop = 0;
        const restoreDiagramScroll = () => {
            diagramRoot.scrollTop = diagramScrollTop;
            window.setTimeout(() => { diagramRoot.scrollTop = diagramScrollTop; }, 0);
            window.setTimeout(() => { diagramRoot.scrollTop = diagramScrollTop; }, 50);
        };
        const closeDrawer = () => {
            drawer.hidden = true;
            if (backdrop) backdrop.hidden = true;
            restoreDiagramScroll();
            window.setTimeout(() => returnFocus?.focus?.({ preventScroll: true }), 0);
        };
        root.querySelector('[data-roadmap-drawer-close]')?.addEventListener('click', closeDrawer);
        backdrop?.addEventListener('click', closeDrawer);
        document.addEventListener('keydown', event => {
            if (event.key === 'Escape' && !drawer.hidden) closeDrawer();
        });
        diagramRoot.addEventListener('zoorce:diagram:nodeclick', event => {
            const node = event.detail?.node;
            if (!node) return;
            diagramScrollTop = diagramRoot.scrollTop;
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
            restoreDiagramScroll();
        });
    };
    document.querySelectorAll('[data-orchestration-roadmap]').forEach(initialize);
})();
