(() => {
    /** Binds the draft import preview to its owned dialog and existing native multipart POST. */
    const form = document.getElementById('importDraftForm');
    const dialog = document.getElementById('importDraftModal');
    const input = document.getElementById('importPackage');
    const message = document.getElementById('importPackageInspection');
    const submit = document.getElementById('importDraftSubmit');
    if (!form || !dialog || !input || !message || !submit) return;
    let inspectUrl;
    try {
        if (!form.dataset.inspectUrl || typeof window.OrchestratorImportInspection !== 'function') throw new Error();
        inspectUrl = new URL(form.dataset.inspectUrl, window.location.href);
        if (inspectUrl.origin !== window.location.origin) throw new Error();
    } catch {
        submit.disabled = true; message.textContent = 'Package inspection is unavailable. Reload before importing.';
        form.addEventListener('submit', event => event.preventDefault());
        return;
    }
    const inspection = new window.OrchestratorImportInspection({ input, message, submit,
        createAbortController: () => new AbortController(),
        inspect: async (file, signal) => {
            const data = new FormData(); data.append('importPackage', file);
            const token = document.querySelector('#version-catalog-token input[name="__RequestVerificationToken"]')?.value;
            const response = await fetch(inspectUrl.href, { method: 'POST', credentials: 'same-origin', cache: 'no-store', signal,
                headers: token ? { RequestVerificationToken: token } : {}, body: data });
            if (!response.ok) throw new Error();
            return response.json();
        } });
    input.addEventListener('change', () => void inspection.inspectSelection());
    form.addEventListener('submit', event => inspection.guardSubmit(event));
    dialog.addEventListener('zoorce:dialog:open', event => {
        if (event.target === dialog && !dialog.hidden) void inspection.activate();
    });
    dialog.addEventListener('zoorce:dialog:close', event => {
        if (event.target === dialog && dialog.hidden) inspection.deactivate();
    });
    if (!dialog.hidden) void inspection.activate();
})();
