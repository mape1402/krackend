(() => {
    const remoteSources = new Set();
    const registerRemoteSource = source => {
        if (!source || remoteSources.has(source) || !window.ZoorceData?.register) return;
        window.ZoorceData.register(source, {
            load: async request => {
                const url = new URL(source, window.location.href);
                Object.entries(request?.query || {}).forEach(([key, value]) => {
                    if (value !== undefined && value !== null && value !== '') url.searchParams.set(key, String(value));
                });

                const response = await fetch(url, {
                    headers: { Accept: 'application/json' },
                    signal: request?.signal,
                    credentials: 'same-origin'
                });
                if (!response.ok) throw new Error(`Unable to load grid data (${response.status}).`);

                const payload = await response.json();
                return {
                    items: Array.isArray(payload?.items) ? payload.items : [],
                    totalCount: Number(payload?.totalCount ?? payload?.totalRows ?? 0),
                    hasMore: Boolean(payload?.hasMore)
                };
            }
        });
        remoteSources.add(source);
    };

    const registerGridSource = grid => {
        try {
            const configuration = JSON.parse(grid.querySelector('[data-z-grid-config]')?.textContent || '{}');
            registerRemoteSource(configuration?.binding?.source);
        } catch {
            // A malformed optional grid configuration remains owned by its host page.
        }
    };

    window.KrackendCatalogData = Object.freeze({ registerRemoteSource, registerGridSource });

    const badge = (value, tone = '') => {
        const element = document.createElement('span');
        const normalizedTone = String(tone || '').trim().toLowerCase();
        element.className = `z-badge${['success', 'warning', 'danger'].includes(normalizedTone) ? ` z-badge-${normalizedTone}` : ''}`;
        element.textContent = String(value ?? '').trim();
        return element;
    };
    const status = value => {
        const label = String(value ?? '').trim();
        const normalized = label.replace(/[^a-z]/gi, '').toLowerCase();
        const success = ['active', 'enabled', 'completed', 'deployed', 'applied', 'approved', 'ready', 'acknowledged', 'succeeded'];
        const warning = ['pending', 'pendingdeployment', 'pendingdeprecation', 'pendingarchive', 'inreview', 'inprogress', 'running', 'waiting', 'queued', 'processing', 'todeploy', 'todeprecate', 'toarchive'];
        const danger = ['failed', 'deadlettered', 'rejected', 'error', 'cancelled'];
        return badge(label, success.includes(normalized) ? 'success' : warning.includes(normalized) ? 'warning' : danger.includes(normalized) ? 'danger' : '');
    };
    const cardIcon = name => {
        const icon = document.createElement('i');
        icon.className = `bi bi-${name} od-card-icon`;
        icon.setAttribute('aria-hidden', 'true');
        return icon;
    };
    // Static view controls use the same focus/hover contract as dynamically rendered actions.
    const describeViewControls = root => root.querySelectorAll('.od-catalog-controls button[aria-label], .od-catalog-controls a[aria-label]').forEach(control => {
        const label = control.getAttribute('aria-label')?.trim();
        if (!label) return;
        if (!control.hasAttribute('data-z-tooltip-text')) control.dataset.zTooltipText = label;
        if (!control.hasAttribute('title')) control.setAttribute('title', label);
    });
    /** Creates persistent loading, empty and error feedback for one catalog region. */
    const createFeedback = ({ region, status, empty, more, label = 'records', progress: existingProgress, progressTemplate, progressHost,
        emptyText = `No ${label} yet.`, noResultsText = `No matching ${label}. Try another search.` }) => {
        const progress = existingProgress ?? progressTemplate?.cloneNode(true);
        if (progress && !existingProgress) {
            progress.removeAttribute('data-grid-loading');
            progress.removeAttribute('id');
            progress.querySelectorAll('[id]').forEach(node => node.removeAttribute('id'));
            progress.hidden = true;
            if (progressHost) progressHost.append(progress);
            else status.before(progress);
        }
        status.setAttribute('role', 'status');
        status.hidden = false;
        if (empty) empty.hidden = true;
        const finish = () => {
            region.setAttribute('aria-busy', 'false');
            if (progress) progress.hidden = true;
        };
        return Object.freeze({
            pending(query = '') {
                region.setAttribute('aria-busy', 'true');
                if (progress) progress.hidden = false;
                if (empty) empty.hidden = true;
                if (more) more.hidden = true;
                status.textContent = query.trim() ? 'Searching…' : `Loading ${label}…`;
            },
            complete(query, count, note = '') {
                finish();
                if (empty) empty.hidden = true;
                const message = count > 0 ? '' : query.trim() ? noResultsText : emptyText;
                status.textContent = [message, note].filter(Boolean).join(' ');
            },
            fail(message) {
                finish();
                if (empty) empty.hidden = true;
                status.textContent = message;
            },
            finish
        });
    };
    /** Owns one count element while retaining independent grid and card snapshots. */
    const createLoadedCount = ({ element, format }) => {
        const snapshots = new Map();
        let selected = 'grid';
        const render = () => { element.textContent = snapshots.get(selected) ?? ''; };
        return Object.freeze({
            select(view) { selected = view; render(); },
            update(view, loaded, total) { snapshots.set(view, format(loaded, total)); if (view === selected) render(); },
            reset(view) { snapshots.delete(view); if (view === selected) render(); }
        });
    };
    window.KrackendCatalogUI = { badge, status, cardIcon, createFeedback, createLoadedCount };
    const start = () => {
        const roots = document.querySelectorAll('[data-catalog], [data-version-catalog], [data-runtime-catalog], [data-artifact-catalog], [data-design-node-catalog]');
        let frame = 0;
        const resize = () => {
            cancelAnimationFrame(frame);
            frame = requestAnimationFrame(() => roots.forEach(root => root.querySelectorAll('[data-z-data-grid]').forEach(grid => {
                if (!grid.getClientRects().length) return;
                const viewport = grid.querySelector('[data-z-grid-viewport]');
                if (!viewport) return;
                const footer = grid.querySelector('.z-grid-footer');
                const footerHeight = footer?.parentElement === grid ? footer.getBoundingClientRect().height : 0;
                let available = Math.max(220, Math.floor(window.innerHeight - viewport.getBoundingClientRect().top - footerHeight));
                viewport.style.setProperty('--z-grid-viewport-height', `${available}px`);
                const overflow = Math.max(0, document.documentElement.scrollHeight - document.documentElement.clientHeight);
                if (overflow) {
                    available = Math.max(220, available - overflow);
                    viewport.style.setProperty('--z-grid-viewport-height', `${available}px`);
                }
            })));
        };
        const decorate = root => {
            describeViewControls(root);
            root.querySelectorAll('[data-z-grid-field="status"], [data-z-grid-field="statusLabel"], [data-z-grid-field="approval"], [data-z-grid-field="application"], [data-z-grid-field="lifecycleStatus"]').forEach(cell => {
                if (cell.firstElementChild || !cell.textContent.trim() || cell.textContent.trim() === '-') return;
                cell.replaceChildren(status(cell.textContent));
            });
        };
        roots.forEach(root => {
            root.querySelectorAll('[data-z-data-grid]').forEach(grid => {
                registerGridSource(grid);
                const toolbar = grid.querySelector('.z-toolbar');
                const footer = grid.querySelector('.z-grid-footer');
                if (toolbar && footer && footer.parentElement === grid) toolbar.append(footer);
                // Zoorce discovers grids before this host script is loaded. Recreate
                // the controller after its endpoint is registered so all catalogs use
                // the same host-owned HTTP transport.
                window.ZoorceDataGrid?.dispose(grid);
                window.ZoorceDataGrid?.mount(grid);
            });
            new MutationObserver(() => { decorate(root); resize(); }).observe(root, { childList:true, subtree:true, attributes:true, attributeFilter:['hidden'] });
            decorate(root);
        });
        window.addEventListener('resize', resize);
        resize();
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
    else start();
})();
