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
        const capabilities = dialog.dialogCapabilities;
        if (!form.dataset.inspectUrl || typeof window.OrchestratorImportInspection !== 'function'
            || capabilities?.dirtyGuard !== true
            || capabilities?.synchronousCloseGuard !== true || capabilities?.fileSelectionIdentity !== true
            || typeof dialog.hasUnsavedChanges !== 'function' || typeof window.OrchestratorMessages?.confirm !== 'function') throw new Error();
        inspectUrl = new URL(form.dataset.inspectUrl, window.location.href);
        if (inspectUrl.origin !== window.location.origin) throw new Error();
    } catch {
        input.disabled = true; submit.disabled = true; message.textContent = 'Package import is unavailable. Reload before importing.';
        form.addEventListener('submit', event => event.preventDefault());
        return;
    }
    dialog.dataset.zDialogGuardUnsaved = 'true';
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
    let submitting = false;
    const submittedMessage = () => { message.textContent = 'Import submission is in progress. Review the version list before importing again.'; };
    dialog.confirmDiscard = options => window.OrchestratorMessages.confirm(options);
    dialog.canClose = () => !submitting;
    dialog.addEventListener('zoorce:dialog:before-close', event => {
        if (event.target === dialog && submitting) event.preventDefault();
    });
    input.addEventListener('change', () => {
        if (submitting) submittedMessage();
        else void inspection.inspectSelection();
    });
    form.addEventListener('submit', event => {
        if (event.defaultPrevented) return;
        if (submitting) { event.preventDefault(); submittedMessage(); return; }
        if (!inspection.guardSubmit(event)) return;
        submitting = true;
        // Delegated validators may still cancel this same native submit event.
        window.setTimeout(() => {
            if (event.defaultPrevented) submitting = false;
            else submittedMessage();
        }, 0);
    });
    dialog.addEventListener('zoorce:dialog:open', event => {
        if (event.target !== dialog || dialog.hidden) return;
        if (submitting) submittedMessage();
        else void inspection.activate();
    });
    dialog.addEventListener('zoorce:dialog:close', event => {
        if (event.target === dialog && dialog.hidden && !submitting) {
            inspection.deactivate(); input.value = '';
        }
    });
    if (!dialog.hidden) void inspection.activate();
})();
