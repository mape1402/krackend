(() => {
    /** Serializes confirmed UI changes and fences uncertain outcomes without replaying mutations. */
    class OrchestratorConfirmedChange {
        #confirm; #notify; #pending = false; #requiresReload = false;

        /** Creates a controller with explicit shared confirmation and notification dependencies. */
        constructor({ confirm, notify }) { this.#confirm = confirm; this.#notify = notify; }

        /** Gets whether an unconfirmed mutation requires authoritative reconciliation before another change. */
        get requiresReload() { return this.#requiresReload; }

        async #feedback(options) {
            try { await this.#notify(options); } catch { /* Feedback failure cannot undo or retry a mutation. */ }
        }

        /** Confirms one captured scope, applies only a current literal-success result and never retries. */
        async run({ current, confirmation, change, apply, setPending, success }) {
            if (this.#pending) return false;
            if (this.#requiresReload) {
                await this.#feedback({ title: 'Review the stage', message: 'Reload before another stage change.', type: 'error' }); return false;
            }
            if (!current()) return false;
            this.#pending = true;
            let started = false;
            try {
                setPending(true);
                if (typeof this.#confirm !== 'function') throw new Error();
                if (await this.#confirm(confirmation) !== true || !current()) return false;
                started = true;
                const result = await change();
                if (result?.success !== true || !current() || await apply(result) !== true) throw new Error();
                await this.#feedback({ ...success, type: 'success' });
                return true;
            } catch {
                if (started) this.#requiresReload = true;
                await this.#feedback({ title: 'Review the stage', type: 'error', message: started
                    ? 'The stage change could not be confirmed. Reload before another change.'
                    : 'Confirmation is unavailable. Reload before trying again.' });
                return false;
            } finally {
                this.#pending = false;
                try { setPending(false); } catch { /* A replaced control does not authorize another mutation. */ }
            }
        }
    }
    window.OrchestratorConfirmedChange = OrchestratorConfirmedChange;
})();
