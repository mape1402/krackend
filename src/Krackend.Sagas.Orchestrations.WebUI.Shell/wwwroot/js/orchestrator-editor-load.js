(() => {
    /** Owns the latest asynchronous editor read without replacing a visible draft or reviving a closed request. */
    class OrchestratorEditorLoad {
        #isHidden; #canOpen; #isCurrent; #focus; #report; #generation = 0; #pending = false;

        /** Creates a read gate with explicit visibility, context, focus and feedback dependencies. */
        constructor({ isHidden, canOpen, isCurrent, focus, report }) {
            this.#isHidden = isHidden; this.#canOpen = canOpen; this.#isCurrent = isCurrent;
            this.#focus = focus; this.#report = report;
        }

        /** Reports whether the latest read is still pending. */
        get pending() { return this.#pending; }

        /** Invalidates outstanding reads without cancelling or changing server effects. */
        invalidate() { this.#generation++; this.#pending = false; }

        /** Loads only the latest current request, then runs its synchronous presentation exactly once. */
        async run(read) {
            if (this.#canOpen() !== true || this.#isCurrent() !== true) return false;
            if (this.#isHidden() !== true) { this.#focus(); return false; }
            const generation = ++this.#generation;
            const current = () => generation === this.#generation && this.#canOpen() === true
                && this.#isCurrent() === true && this.#isHidden() === true;
            this.#pending = true;
            try {
                const present = await read(current);
                if (!current()) return false;
                if (typeof present !== 'function') throw new Error();
                const opened = present();
                if (opened && typeof opened.then === 'function') throw new Error();
                return opened === true;
            } catch {
                if (current()) {
                    try { this.#report('The editor could not be loaded. Reopen it to try again.'); } catch { /* Feedback does not retry reads. */ }
                }
                return false;
            } finally {
                if (generation === this.#generation) this.#pending = false;
            }
        }
    }
    window.OrchestratorEditorLoad = OrchestratorEditorLoad;
})();
