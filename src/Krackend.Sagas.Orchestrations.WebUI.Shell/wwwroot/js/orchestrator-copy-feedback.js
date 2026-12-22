(() => {
    /** Applies clipboard feedback only to the current visible output and its owning dialog session. */
    class OrchestratorCopyFeedback {
        #output; #button; #status; #dialog; #clipboard; #document; #readContext; #schedule; #cancelScheduled;
        #label; #generation = 0; #pending = null; #timer = null;

        /** Creates a reusable copy controller with explicit controls, browser services and owner identity. */
        constructor({ output, button, status, dialog, clipboard, document, readContext, schedule, cancelScheduled }) {
            this.#output = output; this.#button = button; this.#status = status; this.#dialog = dialog;
            this.#clipboard = clipboard; this.#document = document; this.#readContext = readContext;
            this.#schedule = schedule; this.#cancelScheduled = cancelScheduled; this.#label = button.textContent;
            dialog.addEventListener('zoorce:dialog:open', event => {
                if (event.target === dialog && !dialog.hidden) this.#reset();
            });
            dialog.addEventListener('zoorce:dialog:close', event => {
                if (event.target === dialog && dialog.hidden) this.#reset();
            });
            this.#reset();
        }

        #updateDisabled() {
            this.#button.disabled = Boolean(this.#pending) || this.#dialog.hidden
                || typeof this.#output.value !== 'string' || !this.#output.value.length;
        }

        #reset() {
            this.#generation++;
            if (this.#timer !== null) this.#cancelScheduled(this.#timer);
            this.#timer = null; this.#button.textContent = this.#label; this.#status.textContent = '';
            // Closing or replacing the session cannot cancel an outstanding browser clipboard write.
            this.#updateDisabled();
        }

        #current(generation, text, context) {
            try {
                const current = this.#readContext();
                return generation === this.#generation && !this.#dialog.hidden && this.#output.value === text
                    && current.owner === context.owner && current.id === context.id;
            } catch { return false; }
        }

        #copySelection() {
            const focus = this.#document.activeElement;
            const { selectionStart, selectionEnd, selectionDirection } = this.#output;
            try {
                this.#output.focus(); this.#output.select();
                return this.#document.execCommand?.('copy') === true;
            } finally {
                if (typeof selectionStart === 'number' && typeof selectionEnd === 'number')
                    this.#output.setSelectionRange(selectionStart, selectionEnd, selectionDirection);
                focus?.focus?.();
            }
        }

        /** Copies once and reports whether feedback belongs to the current session, never a server or delivery result. */
        async copy() {
            if (this.#pending || this.#dialog.hidden || typeof this.#output.value !== 'string' || !this.#output.value.length) return false;
            this.#reset();
            const generation = this.#generation, text = this.#output.value, operation = {};
            let context;
            this.#pending = operation; this.#updateDisabled(); this.#status.textContent = 'Copying…';
            try {
                context = this.#readContext();
                if (typeof this.#clipboard?.writeText === 'function') await this.#clipboard.writeText(text);
                else if (!this.#copySelection()) throw new Error();
                if (!this.#current(generation, text, context)) return false;
                this.#button.textContent = 'Copied'; this.#status.textContent = 'Copied to clipboard.';
                this.#timer = this.#schedule(() => {
                    if (!this.#current(generation, text, context)) return;
                    this.#button.textContent = this.#label; this.#status.textContent = ''; this.#timer = null;
                }, 1200);
                return true;
            } catch {
                if (this.#current(generation, text, context)) this.#status.textContent = 'Copy failed. Select the text and copy it manually.';
                return false;
            } finally {
                if (this.#pending === operation) {
                    this.#pending = null;
                    if (generation === this.#generation && !this.#current(generation, text, context)) {
                        this.#button.textContent = this.#label; this.#status.textContent = '';
                    }
                    this.#updateDisabled();
                }
            }
        }
    }
    window.OrchestratorCopyFeedback = OrchestratorCopyFeedback;
})();
