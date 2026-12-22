(() => {
    /** Binds a generated-output response to its submitted node and blocks replay after an uncertain generation. */
    class OrchestratorGeneratedOutput {
        #form; #identityField; #requests; #setup; #dialog; #output; #name; #readNode; #prepare; #updateNode; #baseUrl; #action = null;
        #active = false;

        /** Creates a controller with explicit request, editor, display and node identity dependencies. */
        constructor({ form, identityField, requests, setupDialog, dialog, output, name, readNode, prepare, updateNode, baseUrl }) {
            this.#form = form; this.#identityField = identityField; this.#requests = requests; this.#setup = setupDialog;
            this.#dialog = dialog; this.#output = output; this.#name = name; this.#readNode = readNode;
            this.#prepare = prepare; this.#updateNode = updateNode; this.#baseUrl = baseUrl;
            try { this.#action = new URL(form.action, baseUrl).href; } catch { /* Reject the unavailable form before transport. */ }
        }

        #assertOwner(node, id) {
            if (this.#readNode() === node && node.dataset.id === id && !this.#setup.hidden && this.#dialog.hidden) return;
            const error = new Error('The generation editor changed before its result arrived.');
            error.name = 'StaleWizardResponseError'; throw error;
        }

        /** Generates once and displays only a confirmed current result without acknowledging unrelated editable fields. */
        async generate(title, message) {
            if (this.#requests.requiresReload) throw new Error('Reload this page before another node operation.');
            if (this.#active || this.#requests.pending) throw new Error('Wait for the current node operation to finish.');
            if (!this.#form || !this.#setup || !this.#dialog || !this.#output || !this.#name
                || typeof this.#dialog.open !== 'function' || this.#requests.supportsPersistenceCapture !== true
                || typeof this.#requests.requireReload !== 'function') throw new Error('Generated output requires the matched editor components. Reload before continuing.');
            this.#prepare();
            if (this.#setup.hidden) throw new Error('Open the expected node setup before generating credentials.');
            if (!this.#dialog.hidden) throw new Error('Close the generated output before generating another package.');
            const node = this.#readNode(), id = node?.dataset?.id;
            if (typeof id !== 'string' || !id.trim()) throw new Error('Save the expected node before generating credentials.');
            let action;
            try { action = new URL(this.#form.action, this.#baseUrl); } catch { /* Fail closed below. */ }
            if (!action || action.href !== this.#action || action.origin !== new URL(this.#baseUrl).origin
                || action.searchParams.get('handler') !== 'WizardGenerateCredentials' || this.#form.method?.toLowerCase() !== 'post') {
                throw new Error('Reopen the expected generation form before continuing.');
            }
            let started = false;
            this.#active = true;
            try {
                const payload = await this.#requests.post(this.#form, title, message, body => {
                    this.#assertOwner(node, id);
                    const values = body.getAll(this.#identityField);
                    if (values.length !== 1 || typeof values[0] !== 'string' || values[0] !== id)
                        throw new Error('Reopen the expected node before generating credentials.');
                    started = true;
                    return result => {
                        this.#assertOwner(node, id);
                        if (typeof result.credentialsJson !== 'string' || !result.credentialsJson.trim()
                            || Object.prototype.hasOwnProperty.call(result, 'success') && result.success !== true) return false;
                        return true;
                    };
                });
                this.#assertOwner(node, id);
                this.#updateNode(payload.node);
                this.#assertOwner(node, id);
                this.#name.textContent = node.dataset.name || 'Node';
                this.#output.value = payload.credentialsJson;
                this.#dialog.open();
            } catch (error) {
                if (!started) throw error;
                this.#requests.requireReload();
                const uncertain = new Error('Generation could not be confirmed. Review the node and reload before another operation.');
                if (error?.name === 'StaleWizardResponseError') uncertain.name = error.name;
                throw uncertain;
            } finally { this.#active = false; }
        }
    }
    window.OrchestratorGeneratedOutput = OrchestratorGeneratedOutput;
})();
