(() => {
    'use strict';

    const root = document.querySelector('[data-runtime-health]');
    if (!root) return;

    const snapshotEndpoint = root.dataset.snapshotUrl;
    const historyEndpoint = root.dataset.historyUrl;
    const incidentsEndpoint = root.dataset.incidentsUrl;
    const statusNames = ['Unknown', 'Starting', 'Healthy', 'Degraded', 'Recovering', 'Unhealthy', 'Closed'];
    const attentionStatuses = new Set(['degraded', 'recovering', 'unhealthy', 'closed']);
    let selectedHours = 1;
    let latestSnapshot = null;
    let latestHistory = null;
    let incidentPage = 1;
    let incidentLoading = false;
    let incidentHasMore = false;
    const compactNumber = new Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 });
    const exactNumber = new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 });

    const statusName = value => {
        if (typeof value === 'number' || (typeof value === 'string' && /^\d+$/.test(value)))
            return statusNames[Number(value)] || 'Unknown';
        return value ? String(value) : 'Unknown';
    };
    const statusClass = value => statusName(value).toLowerCase();
    const needsAttention = value => attentionStatuses.has(statusClass(value));
    const numeric = value => Math.max(0, Number(value) || 0);
    const format = value => compactNumber.format(numeric(value));
    const formatExact = value => exactNumber.format(numeric(value));
    const findComponent = (snapshot, key) => (snapshot.components || []).find(component => component.key === key);
    const metrics = component => (component && (component.values || component.metrics)) || [];
    const metric = (component, key) => metrics(component).find(item => item.key === key);
    const number = (component, key) => Number(metric(component, key)?.value) || 0;
    const setText = (selector, value) => {
        const element = root.querySelector(selector);
        if (element) element.textContent = value;
    };
    const setNumber = (selector, value, suffix = '') => {
        const element = root.querySelector(selector);
        if (!element) return;
        element.textContent = `${format(value)}${suffix}`;
        element.title = `${formatExact(value)}${suffix}`;
    };
    const setKpi = (name, value, caption, status = 'healthy', exactValue = null) => {
        setText(`[data-health-kpi="${name}"]`, value);
        setText(`[data-health-kpi-caption="${name}"]`, caption);
        const readout = root.querySelector(`[data-readout="${name}"]`);
        if (readout) {
            readout.dataset.status = status;
            if (exactValue !== null) readout.title = exactValue;
        }
    };

    const statusRank = value => {
        const state = statusClass(value);
        if (state === 'closed' || state === 'unhealthy') return 4;
        if (state === 'degraded' || state === 'recovering') return 3;
        if (state === 'starting') return 2;
        if (state === 'unknown') return 1;
        return 0;
    };

    const humanize = value => String(value || '')
        .replace(/([a-z])([A-Z])/g, '$1 $2')
        .replace(/[._-]+/g, ' ')
        .replace(/\b\w/g, character => character.toUpperCase());

    const formatBytes = value => {
        const bytes = numeric(value);
        if (bytes < 1024) return `${format(bytes)} B`;
        const units = ['KB', 'MB', 'GB', 'TB'];
        let current = bytes / 1024;
        let index = 0;
        while (current >= 1024 && index < units.length - 1) { current /= 1024; index += 1; }
        return `${current.toLocaleString(undefined, { maximumFractionDigits: current >= 100 ? 0 : 1 })} ${units[index]}`;
    };

    const formatDuration = seconds => {
        const total = numeric(seconds);
        const days = Math.floor(total / 86400);
        const hours = Math.floor((total % 86400) / 3600);
        const minutes = Math.floor((total % 3600) / 60);
        if (days) return `${days}d ${hours}h`;
        if (hours) return `${hours}h ${minutes}m`;
        return `${minutes}m`;
    };

    const formatAge = seconds => {
        const total = Math.max(0, numeric(seconds));
        if (total < 60) return `${total.toLocaleString(undefined, { maximumFractionDigits: 1 })}s`;
        const minutes = Math.floor(total / 60);
        const remainingSeconds = Math.floor(total % 60);
        if (minutes < 60) return `${minutes}m ${remainingSeconds}s`;
        const hours = Math.floor(minutes / 60);
        const remainingMinutes = minutes % 60;
        if (hours < 24) return `${hours}h ${remainingMinutes}m`;
        const days = Math.floor(hours / 24);
        return `${days}d ${hours % 24}h`;
    };

    function trafficRate(samples, selector) {
        if (samples.length < 2) return 0;
        const last = samples[samples.length - 1];
        const lastTime = new Date(last.observedOnUtc).getTime();
        const cutoff = lastTime - 60_000;
        let first = samples[0];
        for (let index = samples.length - 2; index >= 0; index -= 1) {
            first = samples[index];
            if (new Date(first.observedOnUtc).getTime() <= cutoff) break;
        }
        const elapsedSeconds = Math.max((lastTime - new Date(first.observedOnUtc).getTime()) / 1_000, 1);
        return Math.max(0, (selector(last) - selector(first)) / elapsedSeconds);
    }

    const trafficSelectors = {
        triggers: sample => Number(sample.triggerMessagesProcessed) || 0,
        backchannels: sample => Number(sample.backchannelMessagesProcessed) || 0,
        events: sample => Number(sample.eventsPublished) || 0,
        dispatched: sample => Number(sample.tasksDispatched) || 0,
        retries: sample => Number(sample.taskRetries) || 0,
        processed: sample => Number(sample.tasksProcessed) || 0
    };

    function renderTraffic(snapshot) {
        const samples = snapshot.trafficSamples || [];
        const component = findComponent(snapshot, 'traffic:runtime');
        const latest = samples[samples.length - 1] || {
            triggerMessagesReceived: number(component, 'messages.trigger.received'),
            triggerMessagesProcessed: number(component, 'messages.trigger.processed'),
            backchannelMessagesReceived: number(component, 'messages.backchannel.received'),
            backchannelMessagesProcessed: number(component, 'messages.backchannel.processed'),
            eventsPublished: number(component, 'events.published'),
            tasksDispatched: number(component, 'tasks.dispatched'),
            taskRetries: number(component, 'tasks.retried'),
            tasksProcessed: number(component, 'tasks.processed'),
            tasksFailed: number(component, 'tasks.failed')
        };

        Object.entries(trafficSelectors).forEach(([key, selector]) => {
            setNumber(`[data-traffic-total="${key}"]`, selector(latest));
            setText(`[data-traffic-rate="${key}"]`, `${format(trafficRate(samples, selector))} /s`);
        });
    }

    function renderInventory(snapshot) {
        const replicas = findComponent(snapshot, 'replicas:provider');
        const pipeline = findComponent(snapshot, 'pipeline:instances');
        const completion = findComponent(snapshot, 'performance:completion-sla');

        const created = number(pipeline, 'created');
        const running = number(pipeline, 'running');
        const idle = number(pipeline, 'idle');
        const compensating = number(pipeline, 'compensating');
        const activeWork = created + running + compensating;
        const workStatus = idle > 0 ? 'degraded' : statusClass(pipeline?.status);
        setKpi('work', format(activeWork), `${format(running)} running · ${format(compensating)} compensating`, workStatus,
            `${formatExact(created)} created + ${formatExact(running)} running + ${formatExact(compensating)} compensating; ${formatExact(idle)} idle`);

        const oldestMetric = metric(pipeline, 'oldest-unresolved-age');
        const oldestValue = Number(oldestMetric?.value);
        const hasOldest = oldestMetric?.value !== null && oldestMetric?.value !== undefined && Number.isFinite(oldestValue);
        const oldestStatus = hasOldest && idle > 0 ? 'degraded' : statusClass(pipeline?.status);
        setKpi('oldest', hasOldest ? formatAge(oldestValue) : 'None',
            hasOldest ? (oldestMetric.displayValue || 'Oldest unresolved instance') : 'No unresolved instances',
            oldestStatus,
            hasOldest ? `${oldestMetric.displayValue || 'Unresolved'}; exact age ${formatExact(oldestValue)} seconds` : 'No created, running, idle or compensating instances');

        const backlogComponents = (snapshot.components || []).filter(component => component.key?.startsWith('backlog:'));
        const backlog = backlogComponents.reduce((sum, component) => sum + number(component, 'pending'), 0);
        const oldest = Math.max(0, ...backlogComponents.map(component => number(component, 'oldest-age')));
        const backlogStatus = backlogComponents.slice().sort((left, right) => statusRank(right.status) - statusRank(left.status))[0]?.status || 'Unknown';
        setKpi('backlog', format(backlog), backlog ? `Oldest ${oldest.toLocaleString(undefined, { maximumFractionDigits: 1 })}s` : 'No pending durable work',
            statusClass(backlogStatus), `${formatExact(backlog)} pending items; oldest ${formatExact(oldest)} seconds`);

        const p95Metric = metric(completion, 'p95');
        const p95 = Number(p95Metric?.value);
        const hasP95 = Number.isFinite(p95);
        setKpi('sla', hasP95 ? `${p95.toLocaleString(undefined, { maximumFractionDigits: 2 })}s` : 'N/A',
            hasP95 ? `${format(number(completion, 'within-sla'))}% within target` : 'No completions in current window',
            statusClass(completion?.status), hasP95 ? `${p95}s p95` : 'No terminal instances in the evaluation window');

        const alive = number(replicas, 'replicas.alive');
        const suspect = number(replicas, 'replicas.suspect');
        const dead = number(replicas, 'replicas.dead');
        const provider = replicas?.name?.match(/\(([^)]+)\)/)?.[1] || 'Local';
        setKpi('replicas', `${format(alive || 1)} alive`, `${provider}${suspect || dead ? ` · ${format(suspect)} suspect · ${format(dead)} dead` : ' · no affected replicas'}`,
            statusClass(replicas?.status), `${formatExact(alive || 1)} alive; ${formatExact(suspect)} suspect; ${formatExact(dead)} dead`);
    }

    function appendConnectorRow(target, label, configured, connected) {
        const row = document.createElement('div');
        row.className = 'runtime-health-connector-row';
        row.dataset.status = connected >= configured ? 'healthy' : 'degraded';
        const name = document.createElement('strong');
        name.textContent = label;
        const values = document.createElement('span');
        values.textContent = `${format(connected)} running`;
        values.title = `${formatExact(connected)} running`;
        const expected = document.createElement('small');
        expected.textContent = `${format(configured)} configured`;
        expected.title = `${formatExact(configured)} configured`;
        row.append(name, values, expected);
        target.appendChild(row);
    }

    function renderConnectors(snapshot) {
        const component = findComponent(snapshot, 'topology:ingresses');
        const roleTarget = root.querySelector('[data-health-connector-roles]');
        const transportTarget = root.querySelector('[data-health-connector-transports]');
        roleTarget?.replaceChildren();
        transportTarget?.replaceChildren();

        [['Triggers', 'trigger'], ['Backchannels', 'backchannel']].forEach(([label, key]) => {
            if (roleTarget) appendConnectorRow(roleTarget, label, number(component, `ingresses.${key}`), number(component, `ingresses.connected-${key}`));
        });

        const ignored = new Set(['total', 'active', 'connected', 'connected-artifacts', 'trigger', 'backchannel']);
        const transportMetrics = metrics(component)
            .filter(item => item.key?.startsWith('ingresses.') && !item.key.startsWith('ingresses.connected-'))
            .map(item => ({ item, key: item.key.substring('ingresses.'.length) }))
            .filter(entry => !ignored.has(entry.key))
            .filter(entry => numeric(entry.item.value) > 0 || number(component, `ingresses.connected-${entry.key}`) > 0);

        if (transportMetrics.length === 0) {
            const empty = document.createElement('p');
            empty.className = 'runtime-health-empty-inline';
            empty.textContent = 'No transport breakdown reported by this host.';
            transportTarget?.appendChild(empty);
        } else {
            transportMetrics.forEach(({ item, key }) => {
                const label = String(item.label || humanize(key)).replace(/\s+ingresses?$/i, '');
                if (transportTarget) appendConnectorRow(transportTarget, label, numeric(item.value), number(component, `ingresses.connected-${key}`));
            });
        }

        const configured = number(component, 'ingresses.active');
        const connected = number(component, 'ingresses.connected');
        const unavailable = Math.max(0, configured - connected);
        setText('[data-health-connectors-summary]', unavailable
            ? `${format(connected)} running · ${format(unavailable)} unavailable`
            : `${format(connected)} running · none unavailable`);
        setNumber('[data-health-ingress-connected]', connected);
        setNumber('[data-health-ingress-configured]', configured);
        setNumber('[data-health-trigger-count]', number(component, 'ingresses.connected-trigger'));
        setNumber('[data-health-backchannel-count]', number(component, 'ingresses.connected-backchannel'));
        const availability = configured > 0 ? Math.min(100, connected * 100 / configured) : 0;
        const availabilityTarget = root.querySelector('.runtime-health-ingress-availability');
        if (availabilityTarget) {
            availabilityTarget.dataset.healthIngressStatus = unavailable > 0 ? 'degraded' : 'healthy';
            availabilityTarget.title = `${formatExact(connected)} connected of ${formatExact(configured)} configured`;
        }
        root.querySelector('[data-health-ingress-bar]')?.style.setProperty('--value', `${availability}%`);

        const artifacts = findComponent(snapshot, 'topology:artifacts');
        const artifactTarget = root.querySelector('[data-health-artifacts]');
        artifactTarget?.replaceChildren();
        const artifactFacts = [
            ['Artifacts loaded', number(artifacts, 'artifacts.total')],
            ['Active', number(artifacts, 'artifacts.active')],
            ['Ready', number(artifacts, 'artifacts.active-ready')],
            ['Failed', number(artifacts, 'artifacts.failed')]
        ];
        artifactFacts.forEach(([label, value]) => {
            const item = document.createElement('span');
            const strong = document.createElement('strong');
            strong.textContent = format(value);
            strong.title = formatExact(value);
            item.append(label, strong);
            artifactTarget?.appendChild(item);
        });
        setNumber('[data-health-artifact-ready]', number(artifacts, 'artifacts.active-ready'));

        const replicas = findComponent(snapshot, 'replicas:provider');
        const replicaAlive = number(replicas, 'replicas.alive') || 1;
        setNumber('[data-health-replica-alive]', replicaAlive);
        setNumber('[data-replica-detail="alive"]', replicaAlive);
        setNumber('[data-replica-detail="suspect"]', number(replicas, 'replicas.suspect'));
        setNumber('[data-replica-detail="dead"]', number(replicas, 'replicas.dead'));
        setNumber('[data-replica-detail="left"]', number(replicas, 'replicas.left'));
        setText('[data-replica-provider]', replicas?.name || 'Replica provider unavailable');
    }

    function renderFlow(snapshot) {
        const target = root.querySelector('[data-health-flow]');
        target.replaceChildren();
        const pipeline = findComponent(snapshot, 'pipeline:instances');
        const completion = findComponent(snapshot, 'performance:completion-sla');
        const traffic = findComponent(snapshot, 'traffic:runtime');
        const recovery = findComponent(snapshot, 'recovery:stalled');
        const ingress = findComponent(snapshot, 'topology:ingresses');
        const triggerReceived = number(traffic, 'messages.trigger.received');
        const triggerProcessed = number(traffic, 'messages.trigger.processed');
        const backchannelReceived = number(traffic, 'messages.backchannel.received');
        const backchannelProcessed = number(traffic, 'messages.backchannel.processed');
        const stages = [
            { label: 'Intake', component: ingress, fact: () => `${format(triggerProcessed + backchannelProcessed)} inputs processed`, detail: () => `${formatExact(triggerReceived + backchannelReceived)} received; ${formatExact(triggerProcessed + backchannelProcessed)} processed; ${formatExact(number(ingress, 'ingresses.connected'))} connectors running` },
            { label: 'Engine', component: pipeline, fact: component => `${format(number(component, 'running') + number(component, 'compensating'))} executing`, detail: component => `${formatExact(number(component, 'running'))} running; ${formatExact(number(component, 'compensating'))} compensating; ${formatExact(number(recovery, 'candidates'))} recovery candidates; ${formatExact(number(recovery, 'advanced'))} advanced last cycle` },
            { label: 'Dispatch', component: findComponent(snapshot, 'backlog:dispatch'), fact: component => `${format(number(component, 'pending'))} pending`, detail: component => `${formatExact(number(component, 'pending'))} pending; oldest ${formatExact(number(component, 'oldest-age'))} seconds` },
            { label: 'Backchannel', component: findComponent(snapshot, 'backlog:backchannel'), fact: component => `${format(number(component, 'pending'))} pending`, detail: component => `${formatExact(number(component, 'pending'))} pending; oldest ${formatExact(number(component, 'oldest-age'))} seconds` },
            { label: 'Completion', component: completion, fact: component => metric(component, 'p95') ? `${Number(metric(component, 'p95').value).toLocaleString(undefined, { maximumFractionDigits: 2 })}s p95` : 'No recent sample', detail: () => completion?.summary || 'No recent terminal sample.' }
        ];

        stages.forEach((stage, index) => {
            const item = document.createElement('section');
            item.dataset.status = statusClass(stage.component?.status);
            item.title = stage.detail(stage.component);
            const ordinal = document.createElement('span');
            ordinal.textContent = String(index + 1).padStart(2, '0');
            const body = document.createElement('div');
            const title = document.createElement('strong');
            title.textContent = stage.label;
            const state = document.createElement('b');
            state.textContent = statusName(stage.component?.status);
            const fact = document.createElement('small');
            fact.textContent = stage.fact(stage.component);
            body.append(title, state, fact);
            item.append(ordinal, body);
            target.appendChild(item);
        });
    }

    function renderGates(snapshot) {
        const target = root.querySelector('[data-health-gates]');
        target.replaceChildren();
        const operations = findComponent(snapshot, 'runtime:operations');
        const gates = metrics(operations).filter(item => item.key?.startsWith('admission.'));
        gates.forEach(gate => {
            const item = document.createElement('span');
            const open = numeric(gate.value) > 0;
            item.dataset.status = open ? 'healthy' : 'unhealthy';
            item.textContent = `${humanize(gate.key.substring('admission.'.length))}: ${open ? 'Open' : 'Closed'}`;
            target.appendChild(item);
        });
    }

    function renderPressure(snapshot) {
        const component = findComponent(snapshot, 'resources:process');
        const target = root.querySelector('[data-health-pressure]');
        target.replaceChildren();
        const cpu = number(component, 'process.cpu');
        const replicaCount = Math.max(1, number(component, 'resources.replica-count'));
        const cpuCapacity = number(component, 'process.cpu-capacity') || 100;
        const cpuPercent = cpuCapacity ? cpu * 100 / cpuCapacity : 0;
        const workingSet = number(component, 'process.working-set');
        const heap = number(component, 'gc.heap');
        const memoryCeiling = number(component, 'gc.total-available-memory');
        const availableWorkers = number(component, 'threadpool.available-workers');
        const maximumWorkers = number(component, 'threadpool.maximum-workers');
        const usedWorkers = Math.max(0, maximumWorkers - availableWorkers);
        const workerPercent = maximumWorkers ? usedWorkers * 100 / maximumWorkers : 0;
        const availableIo = number(component, 'threadpool.available-io');
        const maximumIo = number(component, 'threadpool.maximum-io');
        const usedIo = Math.max(0, maximumIo - availableIo);
        const ioPercent = maximumIo ? usedIo * 100 / maximumIo : 0;
        const memoryPercent = memoryCeiling ? heap * 100 / memoryCeiling : 0;
        setText('[data-health-resource-scope]', replicaCount > 1
            ? `Aggregated across ${formatExact(replicaCount)} replicas`
            : 'Local replica capacity');
        const gaugeStatus = percent => percent >= 90 ? 'unhealthy' : percent >= 75 ? 'degraded' : 'healthy';
        const facts = [
            { label: 'CPU', value: `${cpuPercent.toLocaleString(undefined, { maximumFractionDigits: 1 })}%`, percent: cpuPercent, detail: `${Math.max(0, 100 - cpuPercent).toLocaleString(undefined, { maximumFractionDigits: 1 })}% aggregate capacity available` },
            { label: 'Memory', value: formatBytes(heap), percent: memoryPercent, detail: memoryCeiling ? `of ${formatBytes(memoryCeiling)} GC ceiling` : `${formatBytes(workingSet)} working set` },
            { label: 'Workers', value: format(usedWorkers), percent: workerPercent, detail: `${formatExact(availableWorkers)} available` },
            { label: 'I/O', value: format(usedIo), percent: ioPercent, detail: `${formatExact(availableIo)} available` }
        ];
        facts.forEach(fact => {
            const gauge = document.createElement('section');
            gauge.className = 'runtime-health-resource-gauge';
            gauge.dataset.status = gaugeStatus(fact.percent);
            const ring = document.createElement('div');
            ring.className = 'runtime-health-resource-ring';
            ring.style.setProperty('--value', `${Math.min(100, Math.max(0, fact.percent))}%`);
            const center = document.createElement('span');
            const value = document.createElement('strong');
            value.textContent = fact.value;
            const label = document.createElement('small');
            label.textContent = fact.label;
            center.append(value, label);
            ring.appendChild(center);
            const detail = document.createElement('p');
            detail.textContent = fact.detail;
            gauge.append(ring, detail);
            target.appendChild(gauge);
        });
    }

    function renderReadiness(snapshot) {
        const groups = { healthy: [], degraded: [], down: [], unknown: [] };
        (snapshot.components || []).forEach(component => {
            const state = statusClass(component.status);
            if (state === 'healthy') groups.healthy.push(component);
            else if (state === 'degraded' || state === 'recovering') groups.degraded.push(component);
            else if (state === 'unhealthy' || state === 'closed') groups.down.push(component);
            else groups.unknown.push(component);
        });

        const ring = root.querySelector('[data-health-readiness-ring]');
        ring.dataset.status = statusClass(snapshot.status);

        const state = statusClass(snapshot.status);
        const verdict = state === 'healthy' ? 'Ready'
            : state === 'degraded' || state === 'recovering' ? 'Limited'
                : state === 'unhealthy' || state === 'closed' ? 'Blocked'
                    : state === 'starting' ? 'Starting' : 'Unknown';
        setText('[data-health-readiness-verdict]', verdict);
        const activeProblems = groups.down.length + groups.degraded.length;
        setText('[data-health-readiness-summary]', activeProblems === 0 ? 'No blocking conditions'
            : groups.down.length > 0 ? `${groups.down.length} blocking condition${groups.down.length === 1 ? '' : 's'}`
                : `${groups.degraded.length} degraded condition${groups.degraded.length === 1 ? '' : 's'}`);
        setText('[data-health-readiness-detail]', activeProblems === 0
            ? 'All required checks are passing'
            : 'Open diagnostics to see the exact cause');

        const target = root.querySelector('[data-health-readiness-groups]');
        target.replaceChildren();
        const definitions = [
            ['down', 'Blocking conditions'],
            ['degraded', 'Degraded conditions'],
            ['unknown', 'Optional / no signal'],
            ['healthy', 'View passing checks']
        ];
        definitions.forEach(([key, label]) => {
            if (groups[key].length === 0) return;
            const details = document.createElement('details');
            details.dataset.status = key;
            details.open = true;
            const summary = document.createElement('summary');
            const marker = document.createElement('i');
            const name = document.createElement('span');
            name.textContent = label;
            summary.append(marker, name);
            const list = document.createElement('div');
            groups[key].forEach(component => {
                const item = document.createElement('span');
                const componentName = document.createElement('strong');
                componentName.textContent = component.name;
                const category = document.createElement('small');
                category.textContent = component.category;
                item.title = component.summary || statusName(component.status);
                item.append(componentName, category);
                list.appendChild(item);
            });
            details.append(summary, list);
            target.appendChild(details);
        });
    }

    function heartbeatSignal(point, key) {
        if (!point.hasData || point.hasGap) return { status: 'Unknown' };
        if (key === '$overall') return { status: point.status };
        return (point.signals || []).find(signal => signal.key === key) || { status: 'Unknown' };
    }

    function laneComponents(snapshot) {
        const components = snapshot.components || [];
        return [
            { key: '$overall', name: 'Runtime', status: snapshot.status },
            ...components.filter(component => component.category === 'Dependencies'),
            ...components.filter(component => component.key === 'topology:ingresses'),
            ...components.filter(component => component.key === 'replicas:provider')
        ];
    }

    function formatAxisTime(value) {
        const date = new Date(value);
        return selectedHours <= 24
            ? date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
            : date.toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
    }

    function renderTimeAxis(history) {
        const target = root.querySelector('[data-health-time-axis]');
        target.replaceChildren();
        const from = new Date(history.fromUtc).getTime();
        const to = new Date(history.toUtc).getTime();
        [0, .25, .5, .75, 1].forEach(position => {
            const label = document.createElement('span');
            label.textContent = formatAxisTime(from + (to - from) * position);
            target.appendChild(label);
        });
    }

    function renderOutages(history) {
        const target = root.querySelector('[data-health-outages]');
        const incidents = (history.incidents || []).slice(-3).reverse();
        target.hidden = incidents.length === 0;
        target.replaceChildren();
        incidents.forEach(incident => {
            const item = document.createElement('span');
            item.dataset.kind = incident.kind;
            const label = incident.kind === 'down' ? 'Down' : incident.kind === 'degraded' ? 'Degraded' : 'No signal';
            item.textContent = `${label} ${formatAxisTime(incident.startedOnUtc)}–${formatAxisTime(incident.endedOnUtc)} · ${incident.durationMinutes}m`;
            target.appendChild(item);
        });
    }

    function renderHeartbeat(history, snapshot) {
        const points = history.points || [];
        const lanes = laneComponents(snapshot);
        const target = root.querySelector('[data-health-heartbeat]');
        target.replaceChildren();
        if (!points.length || !lanes.length) {
            const empty = document.createElement('div');
            empty.className = 'runtime-health-heartbeat-empty';
            empty.textContent = 'Collecting health history';
            target.appendChild(empty);
            return;
        }

        lanes.forEach(lane => {
            const row = document.createElement('div');
            row.className = 'runtime-health-heartbeat-row';
            const label = document.createElement('div');
            label.className = 'runtime-health-heartbeat-label';
            const dot = document.createElement('i');
            dot.dataset.status = statusClass(lane.status);
            const name = document.createElement('span');
            name.textContent = lane.name;
            name.title = lane.summary || `${lane.name}: ${statusName(lane.status)}`;
            label.append(dot, name);

            const timeline = document.createElement('div');
            timeline.className = 'runtime-health-heartbeat-track';
            timeline.style.gridTemplateColumns = `repeat(${points.length}, minmax(2px, 1fr))`;
            points.forEach(point => {
                const signal = heartbeatSignal(point, lane.key);
                const pulse = document.createElement('i');
                pulse.dataset.status = statusClass(signal.status);
                pulse.title = `${new Date(point.observedOnUtc).toLocaleString()} · ${signal.name || lane.name} · ${statusName(signal.status)}`;
                timeline.appendChild(pulse);
            });

            const current = document.createElement('strong');
            current.dataset.status = statusClass(lane.status);
            current.textContent = statusName(lane.status);
            row.append(label, timeline, current);
            target.appendChild(row);
        });

        renderTimeAxis(history);
        renderOutages(history);
    }

    const svgElement = name => document.createElementNS('http://www.w3.org/2000/svg', name);

    function renderActivityChart(targetName, series, history) {
        const target = root.querySelector(`[data-health-chart="${targetName}"]`);
        target.replaceChildren();
        const points = history.points || [];
        const seriesValue = (point, item) => (Number(point[item.key]) || 0) * (item.scale || 1);
        const maximum = Math.max(0, ...points.flatMap(point => series.map(item => seriesValue(point, item))));
        if (!points.some(point => point.hasData) || maximum === 0) {
            const empty = document.createElement('div');
            empty.className = 'runtime-health-chart-empty';
            empty.innerHTML = '<strong>No traffic in this range</strong><span>The chart will appear when messages are processed.</span>';
            target.appendChild(empty);
            return;
        }

        const width = 960;
        const height = 156;
        const margin = { top: 8, right: 8, bottom: 24, left: 38 };
        const chartWidth = width - margin.left - margin.right;
        const chartHeight = height - margin.top - margin.bottom;
        const svg = svgElement('svg');
        svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
        svg.setAttribute('role', 'img');
        svg.setAttribute('aria-label', `${targetName} activity from ${new Date(history.fromUtc).toLocaleString()} to ${new Date(history.toUtc).toLocaleString()}`);

        for (let tick = 0; tick <= 3; tick += 1) {
            const value = maximum * (3 - tick) / 3;
            const y = margin.top + chartHeight * tick / 3;
            const line = svgElement('line');
            line.setAttribute('x1', margin.left);
            line.setAttribute('x2', width - margin.right);
            line.setAttribute('y1', y);
            line.setAttribute('y2', y);
            line.setAttribute('class', 'runtime-health-chart-gridline');
            svg.appendChild(line);
            const label = svgElement('text');
            label.setAttribute('x', margin.left - 8);
            label.setAttribute('y', y + 3);
            label.setAttribute('text-anchor', 'end');
            label.setAttribute('class', 'runtime-health-chart-axis-label');
            label.textContent = format(value);
            svg.appendChild(label);
        }

        series.forEach(item => {
            let segment = [];
            const flush = () => {
                if (segment.length === 0) return;
                if (segment.length > 1) {
                    const firstX = segment[0].split(',')[0];
                    const lastX = segment[segment.length - 1].split(',')[0];
                    const area = svgElement('polygon');
                    area.setAttribute('points', `${firstX},${margin.top + chartHeight} ${segment.join(' ')} ${lastX},${margin.top + chartHeight}`);
                    area.setAttribute('class', `runtime-health-chart-area ${item.className}`);
                    svg.appendChild(area);
                }
                const polyline = svgElement('polyline');
                polyline.setAttribute('points', segment.join(' '));
                polyline.setAttribute('class', `runtime-health-chart-line ${item.className}`);
                const title = svgElement('title');
                title.textContent = item.label;
                polyline.appendChild(title);
                svg.appendChild(polyline);
                segment = [];
            };
            points.forEach((point, index) => {
                if (!point.hasData) {
                    flush();
                    return;
                }
                const x = margin.left + chartWidth * index / Math.max(1, points.length - 1);
                const y = margin.top + chartHeight - seriesValue(point, item) / maximum * chartHeight;
                segment.push(`${x.toFixed(1)},${y.toFixed(1)}`);
            });
            flush();
        });

        [0, .5, 1].forEach(position => {
            const label = svgElement('text');
            label.setAttribute('x', margin.left + chartWidth * position);
            label.setAttribute('y', height - 9);
            label.setAttribute('text-anchor', position === 0 ? 'start' : position === 1 ? 'middle' : 'end');
            label.setAttribute('class', 'runtime-health-chart-axis-label');
            const time = new Date(new Date(history.fromUtc).getTime() +
                (new Date(history.toUtc).getTime() - new Date(history.fromUtc).getTime()) * position);
            label.textContent = formatAxisTime(time);
            svg.appendChild(label);
        });
        target.appendChild(svg);

        const legend = document.createElement('div');
        legend.className = 'runtime-health-chart-legend';
        series.forEach(item => {
            const label = document.createElement('span');
            const marker = document.createElement('i');
            marker.className = item.className;
            const observed = points.filter(point => point.hasData);
            const average = observed.length ? observed.reduce((sum, point) => sum + seriesValue(point, item), 0) / observed.length : 0;
            const peak = Math.max(0, ...observed.map(point => seriesValue(point, item)));
            label.append(marker, `${item.label} avg ${format(average)}/s · peak ${format(peak)}/s`);
            label.title = `${item.label}: ${formatExact(average)} average operations/second; ${formatExact(peak)} peak operations/second`;
            legend.appendChild(label);
        });
        target.appendChild(legend);
    }

    function renderActivity(history) {
        setText('[data-health-activity-bucket]', 'Operations / second');
        const scale = 1 / Math.max(1, (Number(history.bucketMinutes) || 1) * 60);
        const selected = root.querySelector('[data-activity-view]')?.value || 'flow';
        const allSeries = {
            trigger: { key: 'triggerMessages', label: 'Trigger inputs', className: 'series-trigger', scale },
            backchannel: { key: 'backchannelMessages', label: 'Backchannel inputs', className: 'series-backchannel', scale },
            events: { key: 'eventsPublished', label: 'Runtime events', className: 'series-events', scale },
            dispatched: { key: 'tasksDispatched', label: 'Tasks dispatched', className: 'series-dispatched', scale },
            processed: { key: 'tasksProcessed', label: 'Tasks processed', className: 'series-processed', scale },
            retries: { key: 'taskRetries', label: 'Retries', className: 'series-retries', scale },
            failed: { key: 'tasksFailed', label: 'Failures', className: 'series-failed', scale }
        };
        const views = {
            flow: ['trigger', 'backchannel', 'dispatched', 'processed'],
            inputs: ['trigger', 'backchannel', 'events'],
            tasks: ['dispatched', 'processed'],
            reliability: ['retries', 'failed'],
            all: Object.keys(allSeries)
        };
        const titles = { flow: 'Inputs + tasks', inputs: 'Inputs', tasks: 'Tasks', reliability: 'Retries + failures', all: 'All activity' };
        setText('[data-activity-title]', titles[selected] || titles.flow);
        renderActivityChart('activity', (views[selected] || views.flow).map(key => allSeries[key]), history);
    }

    function renderDurations(snapshot) {
        const completion = findComponent(snapshot, 'performance:completion-sla');
        const values = {
            minimum: metric(completion, 'minimum')?.value,
            average: metric(completion, 'average')?.value,
            p50: metric(completion, 'p50')?.value,
            p95: metric(completion, 'p95')?.value,
            maximum: metric(completion, 'maximum')?.value,
            sample: metric(completion, 'sample')?.value
        };
        Object.entries(values).forEach(([key, raw]) => {
            const element = root.querySelector(`[data-duration="${key}"]`);
            const value = Number(raw);
            if (!element) return;
            if (!Number.isFinite(value)) {
                element.textContent = 'No sample';
                element.removeAttribute('title');
                return;
            }
            element.textContent = key === 'sample'
                ? format(value)
                : `${value.toLocaleString(undefined, { maximumFractionDigits: 2 })}s`;
            element.title = key === 'sample' ? `${formatExact(value)} completed instances` : `${formatExact(value)} seconds`;
        });
        const target = root.querySelector('[data-health-durations]');
        if (target) target.dataset.status = statusClass(completion?.status);

        const outcomeKeys = ['completed', 'completed-with-errors', 'compensated', 'dead-lettered', 'failed', 'stopped-aborted'];
        outcomeKeys.forEach(key => {
            const outcome = metric(completion, `outcomes.${key}`)?.value;
            const element = root.querySelector(`[data-outcome="${key}"]`);
            if (!element) return;
            element.textContent = format(Number(outcome) || 0);
            element.title = `${formatExact(Number(outcome) || 0)} terminal instances`;
        });
        const outcomeSample = Number(metric(completion, 'outcomes.sample')?.value) || 0;
        const windowMinutes = Number(metric(completion, 'window-minutes')?.value);
        setText('[data-outcome-window]', outcomeSample > 0
            ? `${format(outcomeSample)} results · last ${format(windowMinutes)} min`
            : Number.isFinite(windowMinutes) ? `No results · last ${format(windowMinutes)} min` : 'No current sample');
        const outcomeTarget = root.querySelector('[data-health-outcomes]');
        if (outcomeTarget) outcomeTarget.dataset.hasSample = outcomeSample > 0 ? 'true' : 'false';
    }

    function renderAttention(snapshot) {
        const affected = (snapshot.components || [])
            .filter(component => needsAttention(component.status))
            .sort((left, right) => statusClass(right.status).localeCompare(statusClass(left.status)))
            .slice(0, 8);
        const panel = root.querySelector('[data-health-attention-panel]');
        const target = root.querySelector('[data-health-attention]');
        panel.hidden = affected.length === 0;
        setText('[data-health-attention-count]', affected.length);
        target.replaceChildren();
        affected.forEach(component => {
            const item = document.createElement('article');
            item.dataset.status = statusClass(component.status);
            const title = document.createElement('strong');
            title.textContent = component.name;
            const state = document.createElement('span');
            state.textContent = statusName(component.status);
            const summary = document.createElement('small');
            summary.textContent = component.summary || 'The check requires attention.';
            item.append(title, state, summary);
            target.appendChild(item);
        });
    }

    const incidentSeverity = value => {
        if (typeof value === 'number') return ['Unknown', 'Warning', 'Error', 'Critical'][value] || 'Warning';
        return value ? String(value) : 'Warning';
    };

    const shortCategory = value => {
        const parts = String(value || 'Runtime').split('.');
        return parts[parts.length - 1] || 'Runtime';
    };

    const incidentTime = value => new Date(value).toLocaleString([], {
        month: 'short', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit'
    });

    function openIncidentDetail(incident) {
        const dialog = root.querySelector('[data-incident-dialog]');
        const target = root.querySelector('[data-incident-detail]');
        if (!dialog || !target) return;
        target.replaceChildren();

        const heading = document.createElement('header');
        const severity = document.createElement('span');
        severity.className = `runtime-health-severity is-${incidentSeverity(incident.severity).toLowerCase()}`;
        severity.textContent = incidentSeverity(incident.severity);
        const title = document.createElement('h3');
        title.textContent = shortCategory(incident.category);
        heading.append(severity, title);

        const message = document.createElement('p');
        message.className = 'runtime-health-incident-message-full';
        message.textContent = incident.message;

        const facts = document.createElement('dl');
        const values = [
            ['Occurrences', formatExact(incident.occurrences)],
            ['Replica', incident.replicaId],
            ['First seen', incidentTime(incident.firstSeenOnUtc)],
            ['Last seen', incidentTime(incident.lastSeenOnUtc)],
            ['Event', incident.eventName || String(incident.eventId || '—')],
            ['Exception', incident.exceptionType || 'None'],
            ['Fingerprint', incident.fingerprint]
        ];
        values.forEach(([label, value]) => {
            const term = document.createElement('dt');
            term.textContent = label;
            const description = document.createElement('dd');
            description.textContent = value;
            facts.append(term, description);
        });

        const templateTitle = document.createElement('h4');
        templateTitle.textContent = 'Grouped template';
        const template = document.createElement('code');
        template.textContent = incident.messageTemplate;
        target.append(heading, message, facts, templateTitle, template);
        if (typeof dialog.showModal === 'function') dialog.showModal();
        else dialog.setAttribute('open', '');
    }

    function renderIncidents(result, append = false) {
        const body = root.querySelector('[data-health-incidents-body]');
        if (!body) return;
        if (!append) body.replaceChildren();
        const items = result.items || [];
        if (items.length === 0 && !append) {
            const row = document.createElement('tr');
            row.className = 'runtime-health-incident-empty';
            const cell = document.createElement('td');
            cell.colSpan = 8;
            cell.innerHTML = '<strong>No warnings or errors in this range</strong><span>The runtime log projection has no matching incidents.</span>';
            row.appendChild(cell);
            body.appendChild(row);
        } else {
            items.forEach(incident => {
                const row = document.createElement('tr');
                const level = incidentSeverity(incident.severity);
                row.dataset.severity = level.toLowerCase();

                const severityCell = document.createElement('td');
                const badge = document.createElement('span');
                badge.className = `runtime-health-severity is-${level.toLowerCase()}`;
                badge.textContent = level;
                severityCell.appendChild(badge);

                const messageCell = document.createElement('td');
                const message = document.createElement('strong');
                message.textContent = incident.message;
                message.title = incident.message;
                const exception = document.createElement('small');
                exception.textContent = incident.exceptionType || incident.eventName || `Event ${incident.eventId || 0}`;
                messageCell.append(message, exception);

                const categoryCell = document.createElement('td');
                categoryCell.textContent = shortCategory(incident.category);
                categoryCell.title = incident.category;
                const replicaCell = document.createElement('td');
                replicaCell.textContent = incident.replicaId;
                replicaCell.title = incident.replicaId;
                const firstCell = document.createElement('td');
                firstCell.textContent = incidentTime(incident.firstSeenOnUtc);
                const lastCell = document.createElement('td');
                lastCell.textContent = incidentTime(incident.lastSeenOnUtc);
                const countCell = document.createElement('td');
                countCell.textContent = format(incident.occurrences);
                countCell.title = formatExact(incident.occurrences);
                const actionCell = document.createElement('td');
                const view = document.createElement('button');
                view.type = 'button';
                view.className = 'runtime-health-view-incident';
                view.textContent = 'View';
                view.setAttribute('aria-label', `View ${level.toLowerCase()} incident details`);
                view.addEventListener('click', () => openIncidentDetail(incident));
                actionCell.appendChild(view);
                row.append(severityCell, messageCell, categoryCell, replicaCell, firstCell, lastCell, countCell, actionCell);
                body.appendChild(row);
            });
        }

        const total = Number(result.totalItems) || 0;
        const pageSize = Number(result.pageSize) || 25;
        const current = Number(result.page) || 1;
        incidentPage = current;
        const loaded = Math.min(total, current * pageSize);
        incidentHasMore = loaded < total;
        setText('[data-incident-page-summary]', `${format(loaded)} of ${format(total)} grouped incidents loaded`);
        setText('[data-incident-load-state]', incidentHasMore ? 'Scroll for more' : total > 0 ? 'All incidents loaded' : 'No incidents');
    }

    function renderSnapshot(snapshot) {
        latestSnapshot = snapshot;
        const sections = [
            ['Traffic', () => renderTraffic(snapshot)],
            ['Runtime pressure', () => renderPressure(snapshot)],
            ['Connector inventory', () => renderConnectors(snapshot)],
            ['Readiness', () => renderReadiness(snapshot)],
            ['Attention', () => renderAttention(snapshot)]
        ];
        if (latestHistory) sections.push(['Service continuity', () => renderHeartbeat(latestHistory, snapshot)]);
        const failedSections = [];
        sections.forEach(([name, render]) => {
            try {
                render();
            } catch (error) {
                failedSections.push(name);
                console.error(`Runtime health section '${name}' failed to render.`, error);
            }
        });
        if (failedSections.length > 0) {
            setText('[data-health-issue-summary]', `Dashboard incomplete: ${failedSections.join(', ')}`);
        }
    }

    function renderHistory(history) {
        latestHistory = history;
        renderActivity(history);
        if (latestSnapshot) {
            renderHeartbeat(history, latestSnapshot);
        }
    }

    async function refreshSnapshot() {
        let snapshot;
        try {
            const response = await fetch(snapshotEndpoint, { headers: { Accept: 'application/json' }, cache: 'no-store' });
            if (!response.ok) throw new Error(`Health endpoint returned ${response.status}`);
            snapshot = await response.json();
            setText('[data-health-connection]', 'Live');
            root.querySelector('.runtime-health-connection')?.classList.remove('is-offline');
        } catch (error) {
            console.error('Runtime health snapshot request failed.', error);
            setText('[data-health-connection]', 'Offline');
            setText('[data-health-issue-summary]', 'Health data unavailable');
            root.querySelector('.runtime-health-connection')?.classList.add('is-offline');
            return;
        }
        renderSnapshot(snapshot);
    }

    async function refreshHistory() {
        try {
            const url = new URL(historyEndpoint, window.location.origin);
            url.searchParams.set('hours', selectedHours);
            const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
            if (!response.ok) throw new Error(`History endpoint returned ${response.status}`);
            renderHistory(await response.json());
        } catch (error) {
            console.error('Runtime health history rendering failed.', error);
            setText('[data-health-activity-bucket]', 'History unavailable');
        }
    }

    async function refreshIncidents(resetPage = true, append = false) {
        if (!incidentsEndpoint || incidentLoading) return;
        const requestedPage = append ? incidentPage + 1 : 1;
        if (append && !incidentHasMore) return;
        incidentLoading = true;
        setText('[data-incident-load-state]', append ? 'Loading more…' : 'Loading…');
        try {
            const url = new URL(incidentsEndpoint, window.location.origin);
            url.searchParams.set('hours', selectedHours);
            url.searchParams.set('page', requestedPage);
            url.searchParams.set('pageSize', 25);
            const severity = root.querySelector('[data-incident-severity]')?.value;
            const search = root.querySelector('[data-incident-search]')?.value?.trim();
            if (severity) url.searchParams.set('severity', severity);
            if (search) url.searchParams.set('search', search);
            const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
            if (!response.ok) throw new Error(`Incident endpoint returned ${response.status}`);
            if (resetPage) root.querySelector('.runtime-health-incident-grid-wrap')?.scrollTo({ top: 0 });
            renderIncidents(await response.json(), append);
        } catch (error) {
            console.error('Runtime health incident rendering failed.', error);
            if (!append) {
                const body = root.querySelector('[data-health-incidents-body]');
                if (body) body.innerHTML = '<tr class="runtime-health-incident-empty"><td colspan="8"><strong>Incident history unavailable</strong><span>The live runtime remains independent from this projection.</span></td></tr>';
                setText('[data-incident-page-summary]', 'Unable to load incident history');
            }
            setText('[data-incident-load-state]', 'Load failed');
        } finally {
            incidentLoading = false;
        }
    }

    root.querySelectorAll('[data-history-hours]').forEach(button => {
        button.addEventListener('click', () => {
            selectedHours = Number(button.dataset.historyHours) || 1;
            root.querySelectorAll('[data-history-hours]').forEach(item => item.classList.toggle('is-active', item === button));
            refreshHistory();
            refreshIncidents(true);
        });
    });

    root.querySelector('[data-activity-view]')?.addEventListener('change', () => {
        if (latestHistory) renderActivity(latestHistory);
    });

    const openDrawer = selector => {
        const dialog = root.querySelector(selector);
        if (typeof dialog?.showModal === 'function') dialog.showModal();
        else dialog?.setAttribute('open', '');
    };
    root.querySelector('[data-health-readiness-open]')?.addEventListener('click', () => openDrawer('[data-health-readiness-dialog]'));
    root.querySelector('[data-health-topology-open]')?.addEventListener('click', () => openDrawer('[data-health-topology-dialog]'));

    root.querySelector('[data-incident-severity]')?.addEventListener('change', () => refreshIncidents(true));
    let searchTimer = null;
    root.querySelector('[data-incident-search]')?.addEventListener('input', () => {
        window.clearTimeout(searchTimer);
        searchTimer = window.setTimeout(() => refreshIncidents(true), 350);
    });
    const incidentRefresh = root.querySelector('[data-incident-refresh]');
    incidentRefresh?.addEventListener('click', async () => {
        const startedAt = performance.now();
        incidentRefresh.disabled = true;
        incidentRefresh.classList.add('is-loading');
        incidentRefresh.setAttribute('aria-busy', 'true');
        try {
            await refreshIncidents(true);
            const remainingFeedbackTime = 320 - (performance.now() - startedAt);
            if (remainingFeedbackTime > 0) {
                await new Promise(resolve => window.setTimeout(resolve, remainingFeedbackTime));
            }
        } finally {
            incidentRefresh.disabled = false;
            incidentRefresh.classList.remove('is-loading');
            incidentRefresh.removeAttribute('aria-busy');
        }
    });

    const incidentPanel = root.querySelector('.runtime-health-incidents-panel');
    const incidentFocus = root.querySelector('[data-incident-focus]');
    const toggleIncidentFocus = force => {
        const focused = typeof force === 'boolean' ? force : !incidentPanel?.classList.contains('is-focused');
        incidentPanel?.classList.toggle('is-focused', focused);
        document.body.classList.toggle('runtime-health-grid-focused', focused);
        if (incidentFocus) {
            incidentFocus.setAttribute('aria-pressed', String(focused));
            incidentFocus.setAttribute('aria-label', focused ? 'Restore incidents grid' : 'Maximize incidents grid');
            incidentFocus.setAttribute('title', focused ? 'Restore incidents grid' : 'Maximize incidents grid');
            const icon = incidentFocus.querySelector('i');
            icon?.classList.toggle('bi-arrows-fullscreen', !focused);
            icon?.classList.toggle('bi-fullscreen-exit', focused);
        }
    };
    incidentFocus?.addEventListener('click', () => toggleIncidentFocus());
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && incidentPanel?.classList.contains('is-focused')) toggleIncidentFocus(false);
    });

    const incidentGrid = root.querySelector('.runtime-health-incident-grid-wrap');
    const incidentSentinel = root.querySelector('[data-incident-sentinel]');
    if (incidentGrid && incidentSentinel && 'IntersectionObserver' in window) {
        new IntersectionObserver(entries => {
            if (entries.some(entry => entry.isIntersecting)) refreshIncidents(false, true);
        }, { root: incidentGrid, rootMargin: '0px 0px 100px 0px' }).observe(incidentSentinel);
    }

    if ('ResizeObserver' in window) {
        let observedWidth = root.getBoundingClientRect().width;
        let resizeTimer = null;
        new ResizeObserver(entries => {
            const width = entries[0]?.contentRect.width || 0;
            if (Math.abs(width - observedWidth) < 1) return;
            observedWidth = width;
            window.clearTimeout(resizeTimer);
            resizeTimer = window.setTimeout(() => {
                if (latestHistory) renderHistory(latestHistory);
            }, 90);
        }).observe(root);
    }

    refreshSnapshot();
    refreshHistory();
    refreshIncidents();
    window.setInterval(refreshSnapshot, 5_000);
    window.setInterval(refreshHistory, 60_000);
    window.setInterval(() => {
        if (!incidentGrid || incidentGrid.scrollTop < 2) refreshIncidents(true);
    }, 15_000);
})();
