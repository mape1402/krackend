(() => {
    /** Binds wizard dirty-state acknowledgement to the actual submitted fields and authoritative node response. */
    class OrchestratorNodeWizardPersistence {
        #dialog;
        #requests;
        #readNodeId;
        #confirmDiscard;
        #baseUrl;
        #contracts;
        #bound = false;

        /** Creates a host adapter with explicit dialog, transport coordinator and per-form persistence contracts. */
        constructor({ dialog, requests, readNodeId, confirmDiscard, baseUrl, contracts }) {
            this.#dialog = dialog; this.#requests = requests; this.#readNodeId = readNodeId;
            this.#confirmDiscard = confirmDiscard; this.#baseUrl = baseUrl;
            this.#contracts = new Map(contracts.filter(contract => contract.form).map(contract => {
                let action = null;
                try { action = new URL(contract.form.action, baseUrl).href; } catch { /* Reject this form before transport. */ }
                return [contract.form, { ...contract, action }];
            }));
        }

        /** Gets whether the page must reload authoritative state before another wizard operation. */
        get requiresReload() { return this.#requests.requiresReload === true; }

        /** Verifies the matched API and enables shared dirty dismissal before a setup editor opens. */
        prepare() {
            if (this.requiresReload) throw new Error('Reload this page before another node operation. The previous save could not be confirmed for this editor.');
            if (this.#requests.pending) throw new Error('Wait for the current node operation to finish.');
            const capabilities = this.#dialog?.dialogCapabilities;
            if (this.#requests.supportsPersistenceCapture !== true || typeof this.#requests.requireReload !== 'function'
                || capabilities?.capturedPersistence !== true || capabilities?.synchronousCloseGuard !== true
                || capabilities?.ignoredFormHelpers !== true || typeof this.#dialog.capturePersistence !== 'function'
                || typeof this.#dialog.hasUnsavedChanges !== 'function') {
                throw new Error('The node editor requires the matched Foundation components. Reload before continuing.');
            }
            if (!this.#bound) {
                this.#dialog.dataset.zDialogGuardUnsaved = 'true';
                this.#dialog.canClose = () => !this.#requests.pending;
                this.#dialog.confirmDiscard = this.#confirmDiscard;
                this.#dialog.addEventListener('zoorce:dialog:before-close', event => {
                    if (event.target === this.#dialog && this.#requests.pending) event.preventDefault();
                });
                this.#bound = true;
            }
        }

        /** Posts a declared persistence scope once; unrelated operations never acknowledge editable panels. */
        async post(form, title, message) {
            if (this.requiresReload) this.prepare();
            const contract = this.#contracts.get(form);
            if (!contract) return this.#requests.post(form, title, message);
            this.prepare();
            let action, sameOrigin = false;
            try { action = new URL(form.action, this.#baseUrl); sameOrigin = action.origin === new URL(this.#baseUrl).origin; } catch { /* Fail closed with public copy below. */ }
            if (this.#dialog.hidden || !sameOrigin || action?.href !== contract.action || action?.searchParams.get('handler') !== contract.handler) {
                throw new Error('Reopen the expected node editor before saving.');
            }
            let captured = false;
            try {
                return await this.#requests.post(form, title, message, body => {
                    const read = name => {
                        const values = body.getAll(name);
                        if (values.length !== 1 || typeof values[0] !== 'string') throw new Error('Review the node form before saving.');
                        return values[0].trim();
                    };
                    if (read(contract.identityField) !== (this.#readNodeId() || '')) throw new Error('Reopen the expected node before saving.');
                    const expected = Object.entries(contract.fields).map(([property, name]) => [property, read(name)]);
                    if (!expected.length && !contract.acknowledgement) throw new Error('The node operation has no persistence acknowledgement contract.');
                    const scopes = contract.scopes(body);
                    if (!Array.isArray(scopes) || !scopes.length || scopes.some(scope => !scope || !this.#dialog.contains(scope))) {
                        throw new Error('The persisted node fields are unavailable. Reopen the editor.');
                    }
                    const acknowledge = this.#dialog.capturePersistence(scopes);
                    captured = true;
                    return payload => {
                        if (contract.acknowledgement && payload[contract.acknowledgement] !== true
                            || Object.prototype.hasOwnProperty.call(payload, 'success') && payload.success !== true || expected.some(([property, value]) =>
                            !Object.prototype.hasOwnProperty.call(payload.node, property)
                            || payload.node[property] !== null && typeof payload.node[property] !== 'string'
                            || String(payload.node[property] ?? '').trim() !== value) || acknowledge() !== true) {
                            throw new Error('The saved node fields could not be confirmed for this editor. Reload before continuing.');
                        }
                        return true;
                    };
                });
            } catch (error) {
                if (captured) {
                    this.#requests.requireReload();
                    const uncertain = new Error('The node save could not be confirmed for this editor. Reload this page before trying again.');
                    if (error?.name === 'StaleWizardResponseError') uncertain.name = error.name;
                    throw uncertain;
                }
                throw error;
            }
        }
    }
    window.OrchestratorNodeWizardPersistence = OrchestratorNodeWizardPersistence;
})();
