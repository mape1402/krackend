(() => {
    /** Keeps package inspection and submit eligibility bound to the selected file and visible import session. */
    class OrchestratorImportInspection {
        #input;
        #message;
        #submit;
        #inspect;
        #createAbortController;
        #active = false;
        #generation = 0;
        #controller = null;
        #pendingFile = null;
        #approvedFile = null;

        /** Creates an inspector with explicit controls, read-only transport and cancellation dependencies. */
        constructor({ input, message, submit, inspect, createAbortController }) {
            this.#input = input; this.#message = message; this.#submit = submit;
            this.#inspect = inspect; this.#createAbortController = createAbortController;
            this.#reset();
        }

        #show(message, invalid = false) {
            this.#message.textContent = message;
            this.#message.classList.toggle('od-import-invalid', invalid);
        }

        #reset() {
            this.#generation++;
            this.#controller?.abort();
            this.#controller = null; this.#pendingFile = null; this.#approvedFile = null;
            this.#submit.disabled = true; this.#show('');
        }

        #current(generation, file, controller) {
            return this.#active && generation === this.#generation && controller === this.#controller
                && this.#input.files?.length === 1 && this.#input.files[0] === file;
        }

        /** Starts a fresh visible session and re-inspects any retained file rather than reusing older approval. */
        activate() { this.#active = true; return this.inspectSelection(); }

        /** Invalidates preview requests and approval when the owned dialog actually closes. */
        deactivate() { this.#active = false; this.#reset(); }

        /** Inspects one current file; obsolete successes and failures cannot affect the current editor. */
        async inspectSelection() {
            this.#reset();
            if (!this.#active || !this.#input.files?.length) return;
            if (this.#input.files.length !== 1) { this.#show('Select one package file.', true); return; }
            const file = this.#input.files[0], generation = this.#generation;
            const controller = this.#createAbortController(); this.#controller = controller; this.#pendingFile = file;
            this.#show('Checking package…');
            try {
                const result = await this.#inspect(file, controller.signal);
                if (!this.#current(generation, file, controller)) return;
                const valid = result?.isValid === true;
                const message = typeof result?.message === 'string' && result.message.trim()
                    ? result.message : valid ? 'Package is valid.' : 'Package could not be inspected.';
                this.#show(message, !valid);
                if (valid) { this.#approvedFile = file; this.#submit.disabled = false; }
            } catch {
                if (this.#current(generation, file, controller)) this.#show('Package could not be inspected. Try selecting it again.', true);
            } finally {
                if (this.#controller === controller) { this.#controller = null; this.#pendingFile = null; }
            }
        }

        /** Allows native submission only for the exact currently selected file with a completed positive inspection. */
        guardSubmit(event) {
            if (this.#active && this.#approvedFile && this.#input.files?.length === 1
                && this.#input.files[0] === this.#approvedFile && !this.#controller && !this.#submit.disabled) return true;
            event.preventDefault(); this.#submit.disabled = true;
            if (this.#active && this.#controller && this.#input.files?.length === 1 && this.#input.files[0] === this.#pendingFile) {
                this.#show('Checking package…');
            } else {
                void this.inspectSelection();
                if (!this.#active || this.#input.files?.length !== 1)
                    this.#show('Select one package and wait for its inspection before importing.', true);
            }
            return false;
        }
    }
    window.OrchestratorImportInspection = OrchestratorImportInspection;
})();
