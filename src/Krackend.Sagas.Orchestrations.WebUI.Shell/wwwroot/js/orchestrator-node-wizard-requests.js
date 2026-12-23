(function () {
    /** Coordinates node wizard requests without replaying mutations or applying results to a changed editor. */
    class OrchestratorNodeWizardRequests {
        #revision = 0;
        #pending = false;
        #fetch;
        #createFormData;
        #readNodeId;
        #showBusy;

        /** Creates a coordinator with explicit transport, form, identity and feedback dependencies. */
        constructor({ fetch, createFormData, readNodeId, showBusy }) {
            this.#fetch = fetch;
            this.#createFormData = createFormData;
            this.#readNodeId = readNodeId;
            this.#showBusy = showBusy;
        }

        /** Invalidates UI results after closing or changing editors; it does not undo a server request. */
        invalidate() { this.#revision++; }

        /** Posts once and returns only a node result belonging to the still-current editor. */
        async post(form, title, message) {
            if (!form) throw new Error('Wizard form is not available.');
            if (this.#pending) throw new Error('Wait for the current node operation to finish.');
            this.#pending = true;
            const revision = this.#revision;
            const nodeId = this.#readNodeId() || null;
            let hideBusy = () => {};
            try {
                hideBusy = this.#showBusy({ title, message }) || hideBusy;
                const response = await this.#fetch(form.action, {
                    method: 'POST', body: this.#createFormData(form),
                    headers: { 'X-Requested-With': 'XMLHttpRequest' }
                });
                const text = await response.text();
                this.#assertCurrent(revision);
                let payload;
                try { payload = JSON.parse(text); }
                catch { throw new Error('The node operation returned an invalid response.'); }
                if (!response.ok) throw new Error(payload?.message || 'The wizard operation failed.');
                if (typeof payload?.node?.id !== 'string' || !payload.node.id.trim()
                    || nodeId && payload.node.id !== nodeId) {
                    throw new Error('The node operation did not confirm the expected node. Refresh before continuing.');
                }
                return payload;
            } catch (error) {
                this.#assertCurrent(revision);
                throw error;
            } finally {
                this.#pending = false;
                hideBusy();
            }
        }

        #assertCurrent(revision) {
            if (revision === this.#revision) return;
            const error = new Error('The node editor changed before its response arrived.');
            error.name = 'StaleWizardResponseError';
            throw error;
        }
    }

    window.OrchestratorNodeWizardRequests = OrchestratorNodeWizardRequests;
})();
