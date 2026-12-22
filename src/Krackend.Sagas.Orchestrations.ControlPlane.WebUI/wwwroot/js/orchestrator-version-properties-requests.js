(function () {
    /** Coordinates one version editor's loads and confirmed writes without replaying uncertain mutations. */
    class OrchestratorVersionPropertiesRequests {
        #fetch;
        #createAbortController;
        #orchestrationId;
        #session = null;

        /** Creates a coordinator with explicit transport, cancellation and orchestration identity. */
        constructor({ fetch, createAbortController, orchestrationId }) {
            this.#fetch = fetch;
            this.#createAbortController = createAbortController;
            this.#orchestrationId = orchestrationId;
        }

        /** Gets whether a load or mutation is still pending. */
        get pending() { return this.#session?.phase === 'loading' || this.#session?.phase === 'saving'; }

        /** Gets whether the current authoritative editor can submit a mutation. */
        get ready() { return this.#session?.phase === 'ready' && this.#session.editable; }

        /** Cancels a pending read or closes the editor, retaining an in-flight write until it settles. */
        close() {
            if (this.#session?.phase === 'saving') return false;
            this.#session?.controller.abort();
            this.#session = null;
            return true;
        }

        /** Loads one authoritative version; overlapping or obsolete editor results are ignored. */
        async load(versionId, url) {
            if (this.#session) return null;
            if (typeof versionId !== 'string' || !versionId.trim()) throw new Error('A version identity is required.');
            const session = { versionId, phase: 'loading', controller: this.#createAbortController() };
            this.#session = session;
            try {
                const response = await this.#fetch(url, { credentials: 'same-origin', cache: 'no-store', signal: session.controller.signal });
                if (this.#session !== session) return null;
                if (!response.ok) throw new Error();
                const item = await response.json();
                if (this.#session !== session) return null;
                if (item?.id !== versionId) throw new Error();
                session.editable = item.status === 'Draft';
                session.phase = 'ready';
                return item;
            } catch {
                if (this.#session !== session) return null;
                this.#session = null;
                throw new Error('The expected version properties could not be loaded. Reload before continuing.');
            }
        }

        /** Posts a captured draft once and requires an acknowledgement for the same version. */
        async save(versionId, url, payload, headers = {}) {
            const session = this.#session;
            if (!session || session.phase !== 'ready' || !session.editable || session.versionId !== versionId
                || payload?.versionId !== versionId || payload?.orchestrationId !== this.#orchestrationId) {
                throw new Error('Close and reload the version editor before saving.');
            }
            const body = JSON.stringify(payload);
            session.phase = 'saving';
            try {
                const response = await this.#fetch(url, { method: 'POST', credentials: 'same-origin',
                    headers: { ...headers, 'Content-Type': 'application/json' }, body });
                if (!response.ok) throw new Error();
                const acknowledgement = await response.json();
                if (acknowledgement?.success !== true || acknowledgement.versionId !== versionId) throw new Error();
                session.phase = 'ready';
                return true;
            } catch {
                // A failed response does not establish that the server performed no write.
                session.phase = 'uncertain';
                throw new Error('The save could not be confirmed. Close and reload this version before trying again.');
            }
        }
    }

    window.OrchestratorVersionPropertiesRequests = OrchestratorVersionPropertiesRequests;
})();
