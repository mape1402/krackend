(() => {
    const clamp = (value, minimum, maximum) => Math.min(maximum, Math.max(minimum, value));
    const minimumScale = .08;
    const maximumScale = 2.25;
    const initialize = root => {
        if (root.dataset.roadmapInitialized === 'true') return;
        root.dataset.roadmapInitialized = 'true';
        const viewport = root.querySelector('[data-roadmap-viewport]');
        let canvas = root.querySelector('[data-roadmap-canvas]');
        const zoomOutput = root.querySelector('[data-roadmap-zoom]');
        const focusButton = root.querySelector('[data-roadmap-focus]');
        const drawer = root.querySelector('[data-roadmap-node-drawer]');
        const backdrop = root.querySelector('[data-roadmap-drawer-backdrop]');
        const drawerTitle = root.querySelector('[data-roadmap-node-title]');
        const drawerKind = root.querySelector('[data-roadmap-node-kind]');
        const drawerFields = root.querySelector('[data-roadmap-node-fields]');
        const relatedLinks = root.querySelector('[data-roadmap-related-links]');
        const editNodeButton = drawer.querySelector('[data-roadmap-edit-node]');
        const payload = root.querySelector('[data-roadmap-payload]');
        if (!viewport || !drawer || !drawerFields) return;

        // Keep overlays outside the roadmap stacking context. In focus mode the
        // roadmap becomes a fixed, clipped surface; a fixed drawer nested inside
        // it can otherwise be clipped or painted without its scrollable content.
        // The controller retains the element references, so moving the overlay to
        // the document body does not change its behavior or require another page.
        if (backdrop) document.body.append(backdrop);
        document.body.append(drawer);

        const nodes = new Map((payload ? JSON.parse(payload.textContent || '[]') : []).map(node => [node.id ?? node.Id, node]));
        const initialScale = clamp(Number(root.dataset.initialZoom) || 1, minimumScale, maximumScale);
        let scale = initialScale;
        let translateX = 18;
        let translateY = 18;
        let dragging = false;
        let pointerX = 0;
        let pointerY = 0;
        let originX = 0;
        let originY = 0;
        let returnFocus = null;
        let focusReturnState = null;
        let selectedNodeId = null;
        let draggedNode = null;
        let suppressNodeClick = false;

        const applyTransform = () => {
            root.classList.toggle('is-overview-scale', scale < .38);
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
        const reset = () => {
            scale = initialScale;
            centerCanvas();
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
            const enteringFocusMode = !root.classList.contains('is-focus-mode');
            if (enteringFocusMode) {
                focusReturnState = { scale, translateX, translateY };
            }
            root.classList.toggle('is-focus-mode');
            const focused = root.classList.contains('is-focus-mode');
            focusButton.setAttribute('aria-label', focused ? 'Minimize roadmap' : 'Maximize roadmap');
            focusButton.setAttribute('title', focused ? 'Minimize roadmap' : 'Maximize roadmap');
            const icon = focusButton.querySelector('i');
            icon?.classList.toggle('bi-arrows-fullscreen', !focused);
            icon?.classList.toggle('bi-fullscreen-exit', focused);
            window.setTimeout(() => {
                if (focused) {
                    fit();
                    return;
                }

                if (focusReturnState) {
                    ({ scale, translateX, translateY } = focusReturnState);
                    focusReturnState = null;
                    applyTransform();
                    return;
                }

                fit();
            }, 30);
        });
        viewport.addEventListener('wheel', event => {
            if (!canvas) return;
            event.preventDefault();
            zoomAt(scale + (event.deltaY < 0 ? .08 : -.08), event.clientX, event.clientY);
        }, { passive: false });
        viewport.addEventListener('pointerdown', event => {
            if (!canvas || event.target.closest('[data-roadmap-node], [data-roadmap-node-actions], [data-roadmap-add-task], button, a, input, select, textarea')) return;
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
            root.querySelectorAll('[data-roadmap-node].is-selected').forEach(node => node.classList.remove('is-selected'));
            selectedNodeId = null;
            window.setTimeout(() => returnFocus?.focus?.({ preventScroll: true }), 0);
        };
        const value = (node, camel, pascal) => node?.[camel] ?? node?.[pascal];
        drawer.querySelector('[data-roadmap-drawer-close]')?.addEventListener('click', closeDrawer);
        backdrop?.addEventListener('click', closeDrawer);
        const openNode = (nodeId, focusButtonElement = null) => {
            const button = focusButtonElement || root.querySelector(`[data-roadmap-node="${CSS.escape(nodeId)}"]`);
            const node = nodes.get(nodeId);
            if (!node) return;
            selectedNodeId = nodeId;
            root.querySelectorAll('[data-roadmap-node].is-selected').forEach(item => item.classList.remove('is-selected'));
            button?.classList.add('is-selected');
            returnFocus = button || returnFocus;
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
            if (relatedLinks) {
                relatedLinks.replaceChildren();
                const set = root.closest('[data-roadmap-set]');
                const view = root.closest('[data-roadmap-view-panel]')?.dataset.roadmapViewPanel || 'forward';
                const relations = set?.roadmapRelations || [];
                relations.forEach(relation => {
                    const forwardNodeId = relation.forwardNodeId ?? relation.ForwardNodeId;
                    const compensationNodeId = relation.compensationNodeId ?? relation.CompensationNodeId;
                    const matches = view === 'forward' ? forwardNodeId === nodeId : compensationNodeId === nodeId;
                    if (!matches) return;
                    const targetView = view === 'forward' ? 'compensation' : 'forward';
                    const targetNodeId = view === 'forward' ? compensationNodeId : forwardNodeId;
                    const targetLabel = view === 'forward'
                        ? (relation.compensationLabel ?? relation.CompensationLabel)
                        : (relation.forwardLabel ?? relation.ForwardLabel);
                    const link = document.createElement('button');
                    link.type = 'button';
                    link.className = 'ko-roadmap-related-link';
                    link.innerHTML = `<i class="bi bi-arrow-left-right" aria-hidden="true"></i><span>${view === 'forward' ? 'View compensation' : 'View forward task'}<strong></strong></span>`;
                    link.querySelector('strong').textContent = targetLabel || targetNodeId;
                    link.addEventListener('click', () => set?.dispatchEvent(new CustomEvent('roadmap:navigate-related', {
                        detail: { view: targetView, nodeId: targetNodeId }
                    })));
                    relatedLinks.append(link);
                });
                relatedLinks.hidden = relatedLinks.childElementCount === 0;
            }
            drawer.hidden = false;
            if (backdrop) backdrop.hidden = false;
            drawer.querySelector('button')?.focus({ preventScroll: true });
        };
        editNodeButton?.addEventListener('click', () => {
            if (!selectedNodeId) return;
            const node = nodes.get(selectedNodeId);
            root.dispatchEvent(new CustomEvent('roadmap:edit-node', {
                bubbles: true,
                detail: { nodeId: selectedNodeId, node }
            }));
            closeDrawer();
        });
        const clearDropTarget = () => root
            .querySelectorAll('.is-drop-target, .is-drop-before, .is-drop-after')
            .forEach(item => item.classList.remove('is-drop-target', 'is-drop-before', 'is-drop-after'));
        let dropSlots = [];
        const clearDropSlots = () => {
            dropSlots.forEach(slot => slot.remove());
            dropSlots = [];
        };
        const addDropSlot = (bounds, data, label, className = '') => {
            const slot = document.createElement('div');
            slot.className = `ko-roadmap-drop-slot ${className}`.trim();
            slot.dataset.roadmapDropSlot = '';
            slot.dataset.roadmapDropLabel = label;
            Object.entries(data).forEach(([key, value]) => { slot.dataset[key] = value ?? ''; });
            slot.style.left = `${Math.max(4, bounds.left)}px`;
            slot.style.top = `${Math.max(4, bounds.top)}px`;
            slot.style.width = `${Math.max(18, bounds.width)}px`;
            slot.style.height = `${Math.max(18, bounds.height)}px`;
            document.body.append(slot);
            dropSlots.push(slot);
        };
        const createDropSlots = source => {
            clearDropSlots();
            const kind = source.dataset.roadmapKind || (source.hasAttribute('data-roadmap-parallel-group') ? 'parallelgroup' : '');
            if (kind === 'stage') {
                const stages = [...root.querySelectorAll('[data-roadmap-stage-frame]')]
                    .sort((left, right) => left.getBoundingClientRect().top - right.getBoundingClientRect().top);
                stages.forEach((stage, index) => {
                    if (stage.dataset.roadmapStageFrame === source.dataset.roadmapNode) return;
                    const bounds = stage.getBoundingClientRect();
                    addDropSlot({ left: bounds.left + 18, top: bounds.top - 18, width: bounds.width - 36, height: 22 }, {
                        targetNodeId: stage.dataset.roadmapStageFrame,
                        targetKind: 'stage',
                        targetParentId: stage.dataset.roadmapStageFrame,
                        before: 'true'
                    }, `Move before stage ${index + 1}`, 'is-stage-slot');
                    addDropSlot({ left: bounds.left + 18, top: bounds.bottom + 5, width: bounds.width - 36, height: 22 }, {
                        targetNodeId: stage.dataset.roadmapStageFrame,
                        targetKind: 'stage',
                        targetParentId: stage.dataset.roadmapStageFrame,
                        before: 'false'
                    }, index === stages.length - 1 ? 'Move to last stage' : `Move after stage ${index + 1}`, 'is-stage-slot');
                });
                return;
            }
            if (!['task', 'parallelgroup'].includes(kind)) return;
            const stageId = source.dataset.roadmapParent || source.dataset.roadmapStage || '';
            const stageFrame = root.querySelector(`[data-roadmap-stage-frame="${CSS.escape(stageId)}"]`);
            if (!stageFrame) return;
            const stageBounds = stageFrame.getBoundingClientRect();
            const sequentialTasks = [...root.querySelectorAll(`[data-roadmap-node][data-roadmap-kind="task"][data-roadmap-parent="${CSS.escape(stageId)}"]`)]
                .filter(task => !task.dataset.roadmapGroup);
            const groups = [...root.querySelectorAll(`[data-roadmap-parallel-group][data-roadmap-stage="${CSS.escape(stageId)}"]`)];
            const blocks = [...sequentialTasks, ...groups]
                .filter(block => block !== source && !block.contains(source))
                .sort((left, right) => left.getBoundingClientRect().left - right.getBoundingClientRect().left);
            const slotHeight = Math.max(70, Math.min(112, stageBounds.height - 54));
            blocks.forEach((block, index) => {
                const bounds = block.getBoundingClientRect();
                const targetKind = block.hasAttribute('data-roadmap-parallel-group') ? 'parallelgroup' : 'task';
                addDropSlot({ left: bounds.left - 20, top: bounds.top + (bounds.height - slotHeight) / 2, width: 30, height: slotHeight }, {
                    targetNodeId: block.dataset.roadmapNode || block.dataset.roadmapParallelGroup,
                    targetKind,
                    targetParentId: block.dataset.roadmapParent || block.dataset.roadmapStage,
                    targetGroupId: block.dataset.roadmapParallelGroup || '',
                    dropMode: 'external',
                    before: 'true'
                }, index === 0 ? 'Move to first position' : 'Move between blocks');
                addDropSlot({ left: bounds.right - 10, top: bounds.top + (bounds.height - slotHeight) / 2, width: 30, height: slotHeight }, {
                    targetNodeId: block.dataset.roadmapNode || block.dataset.roadmapParallelGroup,
                    targetKind,
                    targetParentId: block.dataset.roadmapParent || block.dataset.roadmapStage,
                    targetGroupId: block.dataset.roadmapParallelGroup || '',
                    dropMode: 'external',
                    before: 'false'
                }, index === blocks.length - 1 ? 'Move to last position' : 'Move after block');
            });
            if (kind === 'task') groups.forEach(group => {
                const groupId = group.dataset.roadmapParallelGroup || '';
                const tasks = [...root.querySelectorAll(`[data-roadmap-node][data-roadmap-kind="task"][data-roadmap-group="${CSS.escape(groupId)}"]`)]
                    .filter(task => task !== source)
                    .sort((left, right) => left.getBoundingClientRect().top - right.getBoundingClientRect().top);
                const groupBounds = group.getBoundingClientRect();
                tasks.forEach((task, index) => {
                    const bounds = task.getBoundingClientRect();
                    addDropSlot({ left: bounds.left + 14, top: bounds.top - 12, width: Math.max(60, bounds.width - 28), height: 22 }, {
                        targetNodeId: task.dataset.roadmapNode,
                        targetKind: 'task',
                        targetParentId: task.dataset.roadmapParent,
                        targetGroupId: groupId,
                        dropMode: 'group',
                        before: 'true'
                    }, index === 0 ? `Move to first lane in ${group.querySelector('strong')?.textContent || 'group'}` : 'Move between parallel lanes', 'is-group-slot');
                    addDropSlot({ left: bounds.left + 14, top: bounds.bottom + 2, width: Math.max(60, bounds.width - 28), height: 22 }, {
                        targetNodeId: task.dataset.roadmapNode,
                        targetKind: 'task',
                        targetParentId: task.dataset.roadmapParent,
                        targetGroupId: groupId,
                        dropMode: 'group',
                        before: 'false'
                    }, index === tasks.length - 1 ? 'Move to last parallel lane' : 'Move after parallel lane', 'is-group-slot');
                });
                if (tasks.length === 0) addDropSlot({ left: groupBounds.left + 20, top: groupBounds.top + 26, width: Math.max(70, groupBounds.width - 40), height: Math.max(30, groupBounds.height - 70) }, {
                    targetNodeId: groupId,
                    targetKind: 'parallelgroup',
                    targetParentId: group.dataset.roadmapStage,
                    targetGroupId: groupId,
                    dropMode: 'group',
                    before: 'false'
                }, 'Move into empty parallel group', 'is-group-slot');
            });
        };
        const dispatchMove = (source, slot) => {
            if (!source || !slot) return;
            root.dispatchEvent(new CustomEvent('roadmap:move-node', {
                bubbles: true,
                detail: {
                    nodeId: source.dataset.roadmapNode || source.dataset.roadmapParallelGroup || '',
                    kind: source.dataset.roadmapKind || (source.hasAttribute('data-roadmap-parallel-group') ? 'parallelgroup' : ''),
                    parentId: source.dataset.roadmapParent || source.dataset.roadmapStage || '',
                    groupId: source.dataset.roadmapParallelGroup || '',
                    targetNodeId: slot.dataset.targetNodeId || '',
                    targetKind: slot.dataset.targetKind || '',
                    targetParentId: slot.dataset.targetParentId || '',
                    targetGroupId: slot.dataset.targetGroupId || '',
                    dropMode: slot.dataset.dropMode || '',
                    before: slot.dataset.before === 'true'
                }
            }));
        };
        const resolveDropTarget = (source, clientX, clientY) => {
            const candidatesAtPoint = document.elementsFromPoint(clientX, clientY);
            const direct = candidatesAtPoint
                .map(candidate => candidate.closest?.('[data-roadmap-drop-slot]'))
                .find(Boolean);
            if (direct) return direct;

            const target = candidatesAtPoint
                .map(candidate => candidate.closest?.('[data-roadmap-node], [data-roadmap-parallel-group], [data-roadmap-stage-frame]'))
                .find(candidate => candidate && candidate !== source && !source.contains(candidate));
            if (!target) return null;
            const targetNodeId = target.dataset.roadmapNode || target.dataset.roadmapParallelGroup || target.dataset.roadmapStageFrame || '';
            const matches = dropSlots.filter(slot => slot.dataset.targetNodeId === targetNodeId);
            if (matches.length <= 1) return matches[0] || null;

            const bounds = target.getBoundingClientRect();
            const vertical = matches.some(slot => slot.dataset.dropMode === 'group' || slot.dataset.targetKind === 'stage');
            const before = vertical
                ? clientY < bounds.top + (bounds.height / 2)
                : clientX < bounds.left + (bounds.width / 2);
            return matches.find(slot => (slot.dataset.before === 'true') === before) || matches[0];
        };
        const bindPointerDrag = (button, allowed) => {
            if (!allowed || button.dataset.roadmapDragBound === 'true') return;
            button.dataset.roadmapDragBound = 'true';
            button.addEventListener('pointerdown', event => {
                const interactive = event.target.closest('[data-roadmap-node-actions], [data-roadmap-edit-parallel-group], [data-roadmap-add-group-task], [data-roadmap-add-flow], button, a, input, select, textarea');
                const dragHandle = button.hasAttribute('data-roadmap-node')
                    ? event.target.closest('.ko-roadmap-node-drag')
                    : event.target.closest('[data-roadmap-parallel-handle]');
                if (event.button !== 0 || !dragHandle || (interactive && interactive !== button)) return;
                event.preventDefault();
                event.stopPropagation();
                const startX = event.clientX;
                const startY = event.clientY;
                let active = false;
                let dropTarget = null;
                draggedNode = button;
                button.setPointerCapture?.(event.pointerId);
                const move = pointerEvent => {
                    if (!active && Math.hypot(pointerEvent.clientX - startX, pointerEvent.clientY - startY) < 6) return;
                    if (!active) {
                        active = true;
                        suppressNodeClick = true;
                        root.dataset.roadmapSuppressClick = 'true';
                        button.classList.add('is-dragging-node');
                        createDropSlots(button);
                    }
                    clearDropTarget();
                    dropSlots.forEach(slot => slot.classList.remove('is-active'));
                    dropTarget = resolveDropTarget(button, pointerEvent.clientX, pointerEvent.clientY);
                    if (dropTarget) {
                        dropTarget.classList.add('is-active');
                    }

                    const viewportBounds = viewport.getBoundingClientRect();
                    const edge = 54;
                    const speed = 12;
                    let moved = false;
                    if (pointerEvent.clientX < viewportBounds.left + edge) { translateX += speed; moved = true; }
                    else if (pointerEvent.clientX > viewportBounds.right - edge) { translateX -= speed; moved = true; }
                    if (pointerEvent.clientY < viewportBounds.top + edge) { translateY += speed; moved = true; }
                    else if (pointerEvent.clientY > viewportBounds.bottom - edge) { translateY -= speed; moved = true; }
                    if (moved) applyTransform();
                };
                const end = pointerEvent => {
                    document.removeEventListener('pointermove', move, true);
                    document.removeEventListener('pointerup', end, true);
                    document.removeEventListener('pointercancel', end, true);
                    button.releasePointerCapture?.(event.pointerId);
                    button.classList.remove('is-dragging-node');
                    clearDropTarget();
                    if (active && dropTarget) dispatchMove(button, dropTarget);
                    clearDropSlots();
                    draggedNode = null;
                    window.setTimeout(() => {
                        suppressNodeClick = false;
                        delete root.dataset.roadmapSuppressClick;
                    }, 0);
                };
                document.addEventListener('pointermove', move, true);
                document.addEventListener('pointerup', end, true);
                document.addEventListener('pointercancel', end, true);
            });
        };
        const bindInteractiveNodes = () => {
            root.querySelectorAll('[data-roadmap-node]').forEach(button => {
                button.setAttribute('draggable', 'false');
                button.addEventListener('click', () => {
                    if (!suppressNodeClick && root.dataset.roadmapSuppressClick !== 'true') openNode(button.dataset.roadmapNode, button);
                });
                button.addEventListener('keydown', event => {
                    if (event.key !== 'Enter' && event.key !== ' ') return;
                    event.preventDefault();
                    openNode(button.dataset.roadmapNode, button);
                });
                bindPointerDrag(button, root.classList.contains('ko-roadmap--design') && ['stage', 'task'].includes(button.dataset.roadmapKind));
            });
            root.querySelectorAll('[data-roadmap-parallel-group]').forEach(group =>
                bindPointerDrag(group, root.classList.contains('ko-roadmap--design')));
            root.querySelectorAll('[data-roadmap-node-actions]').forEach(actions => {
                actions.addEventListener('pointerdown', event => event.stopPropagation());
                actions.addEventListener('dragstart', event => event.preventDefault());
            });
        };
        bindInteractiveNodes();
        document.addEventListener('keydown', event => {
            if (event.key !== 'Escape') return;
            if (!drawer.hidden) { closeDrawer(); return; }
            if (root.classList.contains('is-focus-mode')) focusButton?.click();
        });
        window.setTimeout(() => {
            centerCanvas();
            applyTransform();
        }, 0);
        const state = () => ({ scale, translateX, translateY, selectedNodeId });
        /** Applies a complete matched fragment and confirms synchronous projection with literal true. */
        const refreshFrom = nextRoot => {
            if (!nextRoot) return false;
            const saved = state();
            const nextPayload = nextRoot.querySelector('[data-roadmap-payload]');
            const nextNodes = nextPayload ? JSON.parse(nextPayload.textContent) : null;
            const nextViewport = nextRoot.querySelector('[data-roadmap-viewport]');
            if (!Array.isArray(nextNodes) || !nextNodes.every(node => node && typeof (node.id ?? node.Id) === 'string'
                && (node.id ?? node.Id).trim()) || new Set(nextNodes.map(node => node.id ?? node.Id)).size !== nextNodes.length
                || !nextViewport?.querySelector('[data-roadmap-canvas]')) return false;
            nodes.clear();
            nextNodes.forEach(node => nodes.set(node.id ?? node.Id, node));

            viewport.replaceChildren(...[...nextViewport.childNodes].map(child => child.cloneNode(true)));
            canvas = viewport.querySelector('[data-roadmap-canvas]');
            if (!canvas) return false;
            const nextCounts = nextRoot.querySelector('.ko-roadmap-counts');
            const counts = root.querySelector('.ko-roadmap-counts');
            if (counts && nextCounts) counts.replaceChildren(...[...nextCounts.childNodes].map(child => child.cloneNode(true)));
            bindInteractiveNodes();
            scale = saved.scale;
            translateX = saved.translateX;
            translateY = saved.translateY;
            applyTransform();
            if (saved.selectedNodeId && nodes.has(saved.selectedNodeId)) openNode(saved.selectedNodeId);
            else if (saved.selectedNodeId) closeDrawer();
            return true;
        };
        root.roadmapController = { openNode, fit, reset, closeDrawer, nodes, state, refreshFrom };
    };
    const initializeSet = set => {
        if (set.dataset.roadmapSetInitialized === 'true') return;
        set.dataset.roadmapSetInitialized = 'true';
        const payload = set.querySelector('[data-roadmap-relations]');
        set.roadmapRelations = payload ? JSON.parse(payload.textContent || '[]') : [];
        const panels = [...set.querySelectorAll(':scope > [data-roadmap-view-panel]')];
        const sourceSwitcher = set.querySelector(':scope > .ko-roadmap-view-switcher');
        const switches = [...set.querySelectorAll(':scope > [data-roadmap-show-view], :scope > .ko-roadmap-view-switcher [data-roadmap-show-view]')];
        if (sourceSwitcher) {
            panels.forEach(panel => {
                const host = panel.querySelector('[data-roadmap-context-tools]');
                if (!host || host.querySelector('[data-roadmap-view-switcher-inline]')) return;
                const inline = sourceSwitcher.cloneNode(true);
                inline.dataset.roadmapViewSwitcherInline = '';
                host.append(inline);
                switches.push(...inline.querySelectorAll('[data-roadmap-show-view]'));
            });
            sourceSwitcher.hidden = true;
        }
        panels.filter(panel => !panel.hidden).forEach(panel => {
            panel.dataset.roadmapViewRevealed = 'true';
        });
        const show = (view, nodeId = null) => {
            panels.forEach(panel => panel.querySelector('[data-orchestration-roadmap]')?.roadmapController?.closeDrawer());
            panels.forEach(panel => { panel.hidden = panel.dataset.roadmapViewPanel !== view; });
            switches.forEach(button => {
                const active = button.dataset.roadmapShowView === view;
                button.classList.toggle('is-active', active);
                button.setAttribute('aria-pressed', String(active));
            });
            const panel = panels.find(item => item.dataset.roadmapViewPanel === view);
            const controller = panel?.querySelector('[data-orchestration-roadmap]')?.roadmapController;
            const firstReveal = panel?.dataset.roadmapViewRevealed !== 'true';
            if (panel) panel.dataset.roadmapViewRevealed = 'true';
            window.setTimeout(() => {
                // A large compensation backbone can legitimately span many stages. Showing
                // it initially as a tiny full-map thumbnail makes the editor unusable; start
                // at the configured authoring zoom and leave Fit as an explicit overview.
                if (firstReveal) controller?.reset();
                if (nodeId) controller?.openNode(nodeId);
            }, 0);
        };
        switches.forEach(button => button.addEventListener('click', () => show(button.dataset.roadmapShowView)));
        set.addEventListener('roadmap:navigate-related', event => show(event.detail.view, event.detail.nodeId));
    };
    const initializeAll = scope => {
        const target = scope || document;
        if (target.matches?.('[data-roadmap-set]')) initializeSet(target);
        target.querySelectorAll?.('[data-roadmap-set]').forEach(initializeSet);
        if (target.matches?.('[data-orchestration-roadmap]')) initialize(target);
        target.querySelectorAll?.('[data-orchestration-roadmap]').forEach(initialize);
    };
    window.KrackendRoadmaps = { initialize, initializeSet, initializeAll };
    initializeAll(document);
})();
