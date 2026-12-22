(() => {
    /** Serializes an owned editor write through its projection while retaining uncertain-effect state. */
    class OrchestratorEditorOperation {
        #isCurrent; #canWrite; #report; #createCheckpoint; #owner = null; #unchanged = null; #stateUnavailable = false;
        #pending = false; #requiresReload = false; #permit = null; #submitted = false;

        /** Creates an operation gate with explicit owner, permission and feedback dependencies. */
        constructor({ isCurrent, canWrite, createCheckpoint, report }) {
            this.#isCurrent = isCurrent; this.#canWrite = canWrite; this.#createCheckpoint = createCheckpoint; this.#report = report;
        }

        /** Reports whether an owned operation is still running. */
        get pending() { return this.#pending; }

        /** Reports whether a possible write requires reload and reconciliation before another write. */
        get requiresReload() { return this.#requiresReload; }

        /** Rejects competing or unreconciled writes before transport and records an owned transport attempt. */
        beforeWrite(permit) {
            if (this.#requiresReload) throw new Error('Reload and reconcile the previous save before making another change.');
            if (this.#pending && permit !== this.#permit) throw new Error('Wait for the current editor save.');
            if (this.#pending) {
                if (this.#isCurrent(this.#owner) !== true) throw new Error();
                if (!this.#unchanged) {
                    try {
                        this.#unchanged = this.#createCheckpoint(this.#owner);
                        if (typeof this.#unchanged !== 'function') throw new Error();
                    } catch { this.#stateUnavailable = true; throw new Error(); }
                }
                if (this.#isCurrent(this.#owner) !== true) throw new Error();
                this.#submitted = true;
            }
        }

        #feedback(message, report) {
            try { (report || this.#report)(message); } catch { /* Rendering cannot undo or retry a write. */ }
        }

        /** Runs one current-owner operation and literal-success projection without releasing its gate between awaits. */
        async run({ owner, confirm, operation, project, report }) {
            if (this.#pending || this.#requiresReload) {
                this.#feedback(this.#requiresReload ? 'Reload and reconcile the previous save before making another change.'
                    : 'Wait for the current editor save.', report);
                return null;
            }
            if (this.#canWrite() !== true || this.#isCurrent(owner) !== true) return null;
            this.#pending = true; this.#submitted = false; this.#permit = {}; this.#owner = owner;
            this.#unchanged = null; this.#stateUnavailable = false;
            try {
                if (confirm) {
                    let unchanged;
                    try {
                        unchanged = this.#createCheckpoint(owner);
                        if (typeof unchanged !== 'function') throw new Error();
                    } catch { this.#stateUnavailable = true; throw new Error(); }
                    if (await confirm() !== true) {
                        this.#feedback('Save cancelled. Your changes remain in the editor.', report);
                        return null;
                    }
                    if (this.#isCurrent(owner) !== true || unchanged() !== true) throw new Error();
                }
                const value = await operation(this.#permit);
                if (this.#isCurrent(owner) !== true) throw new Error();
                if (await project() !== true) throw new Error();
                if (this.#isCurrent(owner) !== true) throw new Error();
                if (this.#submitted && this.#unchanged() !== true) {
                    this.#requiresReload = true;
                    this.#feedback('Newer edits remain open. Reconcile the previous save before reloading or saving again.', report);
                    return null;
                }
                return { value };
            } catch {
                if (this.#submitted) this.#requiresReload = true;
                this.#feedback(this.#stateUnavailable ? 'Reload with matched state components before saving.'
                    : this.#submitted ? 'The save could not be confirmed. Reload and reconcile before trying again.'
                        : 'Review the editor fields before saving.', report);
                return null;
            } finally {
                this.#pending = false; this.#permit = null; this.#submitted = false;
                this.#owner = null; this.#unchanged = null; this.#stateUnavailable = false;
            }
        }
    }
    window.OrchestratorEditorOperation = OrchestratorEditorOperation;
})();
