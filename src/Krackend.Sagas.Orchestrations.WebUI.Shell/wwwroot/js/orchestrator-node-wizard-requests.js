(function () {
    /** Coordinates node wizard requests without replaying mutations or applying results to a changed editor. */
    class OrchestratorNodeWizardRequests {
        #revision = 0;
        #pending = false;
        #requiresReload = false;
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

        /** Gets whether one node request is awaiting its final response. */
        get pending() { return this.#pending; }

        /** Gets whether the coordinator binds persistence capture to its actual submitted FormData. */
        get supportsPersistenceCapture() { return true; }

        /** Gets whether any declared node operation requires authoritative page reconciliation. */
        get requiresReload() { return this.#requiresReload; }

        /** Blocks further posts after an unconfirmed declared mutation; invalidation does not undo this gate. */
        requireReload() { this.#requiresReload = true; }

        /** Posts once and returns only a node result belonging to the still-current editor. */
        async post(form, title, message, capturePersistence) {
            if (this.#requiresReload) throw new Error('Reload this page before another node operation.');
            if (!form) throw new Error('Wizard form is not available.');
            if (this.#pending) throw new Error('Wait for the current node operation to finish.');
            this.#pending = true;
            const revision = this.#revision;
            const nodeId = this.#readNodeId() || null;
            const action = form.action;
            let hideBusy = () => {};
            try {
                hideBusy = this.#showBusy({ title, message }) || hideBusy;
                const body = this.#createFormData(form);
                const confirmPersistence = capturePersistence?.(body);
                if (capturePersistence && typeof confirmPersistence !== 'function') throw new Error('The persistence scope could not be captured.');
                const response = await this.#fetch(action, {
                    method: 'POST', body,
                    headers: { 'X-Requested-With': 'XMLHttpRequest' }
                });
                const text = await response.text();
                this.#assertCurrent(revision, nodeId);
                let payload;
                try { payload = JSON.parse(text); }
                catch { throw new Error('The node operation returned an invalid response.'); }
                if (!response.ok) throw new Error(payload?.message || 'The wizard operation failed.');
                if (typeof payload?.node?.id !== 'string' || !payload.node.id.trim()
                    || nodeId && payload.node.id !== nodeId) {
                    throw new Error('The node operation did not confirm the expected node. Refresh before continuing.');
                }
                if (confirmPersistence && confirmPersistence(payload) !== true) throw new Error('The persisted node fields were not confirmed.');
                return payload;
            } catch (error) {
                this.#assertCurrent(revision, nodeId);
                throw error;
            } finally {
                this.#pending = false;
                hideBusy();
            }
        }

        #assertCurrent(revision, nodeId) {
            if (revision === this.#revision && (this.#readNodeId() || null) === nodeId) return;
            const error = new Error('The node editor changed before its response arrived.');
            error.name = 'StaleWizardResponseError';
            throw error;
        }
    }

    window.OrchestratorNodeWizardRequests = OrchestratorNodeWizardRequests;
})();
