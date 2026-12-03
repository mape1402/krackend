(() => {
    const clamp = (value, minimum, maximum) => Math.min(maximum, Math.max(minimum, value));
    const minimumScale = .18;
    const maximumScale = 2.25;
    const initialize = root => {
        if (root.dataset.roadmapInitialized === 'true') return;
        root.dataset.roadmapInitialized = 'true';
        const viewport = root.querySelector('[data-roadmap-viewport]');
        const canvas = root.querySelector('[data-roadmap-canvas]');
        const zoomOutput = root.querySelector('[data-roadmap-zoom]');
        const focusButton = root.querySelector('[data-roadmap-focus]');
        const drawer = root.querySelector('[data-roadmap-node-drawer]');
        const backdrop = root.querySelector('[data-roadmap-drawer-backdrop]');
        const drawerTitle = root.querySelector('[data-roadmap-node-title]');
        const drawerKind = root.querySelector('[data-roadmap-node-kind]');
        const drawerFields = root.querySelector('[data-roadmap-node-fields]');
        const payload = root.querySelector('[data-roadmap-payload]');
        if (!viewport || !drawer || !drawerFields) return;

        const nodes = new Map((payload ? JSON.parse(payload.textContent || '[]') : []).map(node => [node.id ?? node.Id, node]));
        let scale = clamp(Number(root.dataset.initialZoom) || 1, minimumScale, maximumScale);
        let translateX = 18;
        let translateY = 18;
        let dragging = false;
        let pointerX = 0;
        let pointerY = 0;
        let originX = 0;
        let originY = 0;
        let returnFocus = null;

        const applyTransform = () => {
            if (canvas) {
                canvas.style.zoom = String(scale);
                canvas.style.left = `${translateX / scale}px`;
                canvas.style.top = `${translateY / scale}px`;
                canvas.style.transform = 'none';
            }
            if (zoomOutput) zoomOutput.textContent = `${Math.round(scale * 100)}%`;
        };
        const centerCanvas = () => {
            if (!canvas) return;
            const scaledWidth = canvas.offsetWidth * scale;
            const scaledHeight = canvas.offsetHeight * scale;
            translateX = scaledWidth <= viewport.clientWidth - 40
                ? Math.max(20, (viewport.clientWidth - scaledWidth) / 2)
                : 24;
            translateY = Math.max(20, (viewport.clientHeight - scaledHeight) / 2);
        };
        const zoomAt = (nextScale, clientX, clientY) => {
            if (!canvas) return;
            nextScale = clamp(nextScale, minimumScale, maximumScale);
            const bounds = viewport.getBoundingClientRect();
            const x = clientX - bounds.left;
            const y = clientY - bounds.top;
            const worldX = (x - translateX) / scale;
            const worldY = (y - translateY) / scale;
            translateX = x - (worldX * nextScale);
            translateY = y - (worldY * nextScale);
            scale = nextScale;
            applyTransform();
        };
        const fit = () => {
            if (!canvas) return;
            const padding = 40;
            const width = Number.parseFloat(canvas.style.width) || canvas.offsetWidth;
            const height = Number.parseFloat(canvas.style.height) || canvas.offsetHeight;
            scale = clamp(Math.min((viewport.clientWidth - padding) / width, (viewport.clientHeight - padding) / height, 1), minimumScale, maximumScale);
            translateX = Math.max(20, (viewport.clientWidth - (width * scale)) / 2);
            translateY = Math.max(20, (viewport.clientHeight - (height * scale)) / 2);
            applyTransform();
        };

        const viewportCenter = () => {
            const bounds = viewport.getBoundingClientRect();
            return { x: bounds.left + (bounds.width / 2), y: bounds.top + (bounds.height / 2) };
        };
        root.querySelector('[data-roadmap-zoom-in]')?.addEventListener('click', () => {
            const center = viewportCenter(); zoomAt(scale + .1, center.x, center.y);
        });
        root.querySelector('[data-roadmap-zoom-out]')?.addEventListener('click', () => {
            const center = viewportCenter(); zoomAt(scale - .1, center.x, center.y);
        });
        root.querySelector('[data-roadmap-fit]')?.addEventListener('click', fit);
        focusButton?.addEventListener('click', () => {
            root.classList.toggle('is-focus-mode');
            const focused = root.classList.contains('is-focus-mode');
            focusButton.setAttribute('aria-label', focused ? 'Minimize roadmap' : 'Maximize roadmap');
            focusButton.setAttribute('title', focused ? 'Minimize roadmap' : 'Maximize roadmap');
            const icon = focusButton.querySelector('i');
            icon?.classList.toggle('bi-arrows-fullscreen', !focused);
            icon?.classList.toggle('bi-fullscreen-exit', focused);
            window.setTimeout(() => {
                centerCanvas();
                applyTransform();
            }, 30);
        });
        viewport.addEventListener('wheel', event => {
            if (!canvas) return;
            event.preventDefault();
            zoomAt(scale + (event.deltaY < 0 ? .08 : -.08), event.clientX, event.clientY);
        }, { passive: false });
        viewport.addEventListener('pointerdown', event => {
            if (!canvas || event.target.closest('[data-roadmap-node]')) return;
            dragging = true; pointerX = event.clientX; pointerY = event.clientY; originX = translateX; originY = translateY;
            viewport.classList.add('is-dragging'); viewport.setPointerCapture(event.pointerId);
        });
        viewport.addEventListener('pointermove', event => {
            if (!dragging) return;
            translateX = originX + event.clientX - pointerX; translateY = originY + event.clientY - pointerY; applyTransform();
        });
        const endDrag = event => { if (!dragging) return; dragging = false; viewport.classList.remove('is-dragging'); viewport.releasePointerCapture?.(event.pointerId); };
        viewport.addEventListener('pointerup', endDrag);
        viewport.addEventListener('pointercancel', endDrag);

        const closeDrawer = () => {
            drawer.hidden = true;
            if (backdrop) backdrop.hidden = true;
            window.setTimeout(() => returnFocus?.focus?.({ preventScroll: true }), 0);
        };
        const value = (node, camel, pascal) => node?.[camel] ?? node?.[pascal];
        root.querySelector('[data-roadmap-drawer-close]')?.addEventListener('click', closeDrawer);
        backdrop?.addEventListener('click', closeDrawer);
        root.querySelectorAll('[data-roadmap-node]').forEach(button => button.addEventListener('click', () => {
            const node = nodes.get(button.dataset.roadmapNode);
            if (!node) return;
            returnFocus = button;
            const data = value(node, 'data', 'Data') || {};
            drawerTitle.textContent = value(node, 'title', 'Title') || 'Details';
            drawerKind.textContent = data.Element || value(node, 'kind', 'Kind') || 'Roadmap node';
            drawerFields.replaceChildren();
            Object.entries(data).forEach(([label, fieldValue]) => {
                const description = value(node, 'description', 'Description');
                if (fieldValue === null || fieldValue === '' || label === 'Element' || (label === 'Description' && fieldValue === description)) return;
                const term = document.createElement('dt'); term.textContent = label;
                const detail = document.createElement('dd'); detail.textContent = String(fieldValue);
                drawerFields.append(term, detail);
            });
            const description = value(node, 'description', 'Description');
            if (description) {
                const term = document.createElement('dt'); term.textContent = 'Description';
                const detail = document.createElement('dd'); detail.textContent = description;
                drawerFields.append(term, detail);
            }
            drawer.hidden = false;
            if (backdrop) backdrop.hidden = false;
            drawer.querySelector('button')?.focus({ preventScroll: true });
        }));
        document.addEventListener('keydown', event => {
            if (event.key !== 'Escape') return;
            if (!drawer.hidden) { closeDrawer(); return; }
            if (root.classList.contains('is-focus-mode')) focusButton?.click();
        });
        window.setTimeout(() => {
            centerCanvas();
            applyTransform();
        }, 0);
    };
    document.querySelectorAll('[data-orchestration-roadmap]').forEach(initialize);
})();
