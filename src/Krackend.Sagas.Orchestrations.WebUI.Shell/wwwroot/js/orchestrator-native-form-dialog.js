(() => {
    /** Guards native form initialization and dismissal using the matched shared Foundation dialog. */
    class OrchestratorNativeFormDialog {
        #dialog; #form; #confirmDiscard; #report; #schedule; #baseUrl; #action = null;
        #pending = false; #opening = false; #bound = false; #handler;

        /** Creates a dialog adapter with explicit form, confirmation, feedback and scheduling dependencies. */
        constructor({ dialog, form, confirmDiscard, report, schedule, baseUrl, handler = 'Upsert' }) {
            this.#dialog = dialog; this.#form = form; this.#confirmDiscard = confirmDiscard;
            this.#report = report; this.#schedule = schedule; this.#baseUrl = baseUrl;
            this.#handler = handler;
            try { this.#action = new URL(form.action, baseUrl).href; } catch { /* Deny unavailable forms before initialization. */ }
            form?.addEventListener('submit', event => {
                if (event.defaultPrevented) return;
                if (!this.#ready() || !this.#bound || dialog.hidden || this.#pending || this.#opening) {
                    event.preventDefault(); this.#report('Reopen the form or wait for the current submission.'); return;
                }
                this.#pending = true;
                // Evaluate delegated cancellation in a later task, after this native event has finished.
                this.#schedule(() => { if (event.defaultPrevented) this.#pending = false; }, 0);
            });
        }

        #ready() {
            const capabilities = this.#dialog?.dialogCapabilities;
            let action;
            try { action = new URL(this.#form.action, this.#baseUrl); } catch { return false; }
            return capabilities?.dirtyGuard === true && capabilities?.synchronousCloseGuard === true
                && capabilities?.trackedHiddenFields === true && typeof this.#dialog.open === 'function'
                && typeof this.#dialog.hasUnsavedChanges === 'function' && typeof this.#confirmDiscard === 'function'
                && this.#dialog.contains(this.#form) && action.href === this.#action
                && action.origin === new URL(this.#baseUrl).origin && typeof this.#handler === 'string'
                && this.#handler.length > 0 && action.searchParams.get('handler') === this.#handler
                && this.#form.method?.toLowerCase() === 'post';
        }

        #beginOpening() {
            if (this.#pending || this.#opening) { this.#report('Wait for the current form operation.'); return false; }
            if (!this.#ready()) { this.#report('The editor requires matched components. Reload before editing.'); return false; }
            if (!this.#dialog.hidden) { this.#dialog.querySelector('[data-z-dialog-focus]')?.focus?.(); return false; }
            if (!this.#bound) {
                this.#dialog.dataset.zDialogGuardUnsaved = 'true';
                this.#dialog.confirmDiscard = this.#confirmDiscard;
                this.#dialog.canClose = () => !this.#pending && !this.#opening;
                this.#dialog.addEventListener('zoorce:dialog:before-close', event => {
                    if (event.target === this.#dialog && (this.#pending || this.#opening)) event.preventDefault();
                });
                this.#bound = true;
            }
            return true;
        }

        #initialize(initialize, opener, current = () => true) {
            if (!this.#ready() || !this.#dialog.hidden || current() !== true) return false;
            const result = initialize();
            if (result && typeof result.then === 'function') throw new Error();
            if (!this.#ready() || !this.#dialog.hidden || current() !== true) return false;
            this.#dialog.open(opener);
            return this.#dialog.hidden === false;
        }

        /** Initializes a closed editor once; visible drafts and pending submissions cannot be replaced. */
        open(initialize, opener) {
            if (!this.#beginOpening()) return false;
            this.#opening = true;
            try {
                return this.#initialize(initialize, opener);
            } catch {
                this.#report('The form could not be opened. Reload before editing.'); return false;
            } finally { this.#opening = false; }
        }

        /** Reserves one read before synchronous initialization, requiring the caller's exact scope to remain current. */
        async loadAndOpen({ load, initialize, current, opener }) {
            if (!this.#beginOpening()) return false;
            this.#opening = true;
            try {
                if (typeof current !== 'function' || current() !== true) return false;
                const payload = await load();
                return this.#initialize(() => initialize(payload), opener, current);
            } catch {
                this.#report('The form could not be loaded. Reopen it to try again.'); return false;
            } finally { this.#opening = false; }
        }
    }
    window.OrchestratorNativeFormDialog = OrchestratorNativeFormDialog;
})();
