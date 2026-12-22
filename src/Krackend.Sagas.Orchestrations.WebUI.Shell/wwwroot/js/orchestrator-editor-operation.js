(() => {
    /** Serializes an owned editor write through its projection while retaining uncertain-effect state. */
    class OrchestratorEditorOperation {
        #isCurrent; #canWrite; #report; #pending = false; #requiresReload = false; #permit = null; #submitted = false;

        /** Creates an operation gate with explicit owner, permission and feedback dependencies. */
        constructor({ isCurrent, canWrite, report }) {
            this.#isCurrent = isCurrent; this.#canWrite = canWrite; this.#report = report;
        }

        /** Reports whether an owned operation is still running. */
        get pending() { return this.#pending; }

        /** Reports whether a possible write requires reload and reconciliation before another write. */
        get requiresReload() { return this.#requiresReload; }

        /** Rejects competing or unreconciled writes before transport and records an owned transport attempt. */
        beforeWrite(permit) {
            if (this.#requiresReload) throw new Error('Reload and reconcile the previous save before making another change.');
            if (this.#pending && permit !== this.#permit) throw new Error('Wait for the current editor save.');
            if (this.#pending) this.#submitted = true;
        }

        #feedback(message, report) {
            try { (report || this.#report)(message); } catch { /* Rendering cannot undo or retry a write. */ }
        }

        /** Runs one current-owner operation and projection without releasing its gate between awaits. */
        async run({ owner, operation, project, report }) {
            if (this.#pending || this.#requiresReload) {
                this.#feedback(this.#requiresReload ? 'Reload and reconcile the previous save before making another change.'
                    : 'Wait for the current editor save.', report);
                return null;
            }
            if (this.#canWrite() !== true || this.#isCurrent(owner) !== true) return null;
            this.#pending = true; this.#submitted = false; this.#permit = {};
            try {
                const value = await operation(this.#permit);
                if (this.#isCurrent(owner) !== true) throw new Error();
                await project();
                if (this.#isCurrent(owner) !== true) throw new Error();
                return { value };
            } catch {
                if (this.#submitted) this.#requiresReload = true;
                this.#feedback(this.#submitted ? 'The save could not be confirmed. Reload and reconcile before trying again.'
                    : 'Review the editor fields before saving.', report);
                return null;
            } finally {
                this.#pending = false; this.#permit = null; this.#submitted = false;
            }
        }
    }
    window.OrchestratorEditorOperation = OrchestratorEditorOperation;
})();
