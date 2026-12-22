(() => {
  /** Tracks private form baselines and stale-confirmation fences for an explicitly supplied editor root. */
  class ZoorceFormState {
    #root;
    #isElement;
    #baseline = null;
    #revision = 0;

    /** Creates an isolated tracker with the host's element identity predicate. */
    constructor({ root, isElement }) {
      this.#root = root;
      this.#isElement = isElement;
    }

    /** Describes the immutable state contracts available to direct consumers without exposing form data. */
    get capabilities() {
      return Object.freeze({ checkpoints: true, capturedPersistence: true, trackedHiddenFields: true,
        fileSelectionIdentity: true, ignoredFormHelpers: true });
    }

    #read() {
      return new Map([...this.#root.querySelectorAll('input,select,textarea,[contenteditable="true"]')]
        .filter(field => !['button', 'submit', 'reset'].includes(field.type)
          && (field.type !== 'hidden' || field.hasAttribute?.('data-z-form-state-track-hidden'))
          && !field.hasAttribute?.('data-z-form-state-ignore'))
        .map(field => {
          const parents = [];
          for (let parent = field.parentElement; parent && parent !== this.#root; parent = parent.parentElement) parents.push(parent);
          const files = field.type === 'file' ? [...(field.files || [])] : null;
          return [field, { parents, files, value: JSON.stringify([field.name || field.id || '', field.type || field.tagName,
            field.isContentEditable ? field.innerHTML : files !== null ? null
              : field.multiple ? [...field.selectedOptions].map(option => option.value).sort() : field.value,
            ['checkbox', 'radio'].includes(field.type) ? field.checked : null]) }];
        }));
    }

    #same(left, right) {
      return left.size === right.size && [...left].every(([field, state]) => {
        const current = right.get(field);
        return current?.value === state.value && (state.files === null ? current.files === null
          : current.files !== null && state.files.length === current.files.length
            && state.files.every((file, index) => file === current.files[index]));
      });
    }

    /** Acknowledges only a confirmed persisted root or attached panel without changing control values. */
    markClean(scope = this.#root) {
      if (scope !== this.#root && (!this.#isElement(scope) || !this.#root.contains(scope))) return false;
      if (scope !== this.#root && this.#baseline === null) return false;
      const current = this.#read();
      if (scope === this.#root) this.#baseline = current;
      else {
        for (const [field, state] of this.#baseline) if (scope.contains(field) || state.parents.includes(scope)) this.#baseline.delete(field);
        for (const [field, state] of current) if (scope.contains(field)) this.#baseline.set(field, state);
      }
      this.#revision++;
      return true;
    }

    /** Captures submitted scopes and returns a one-shot acknowledgement that preserves later edits. */
    capturePersistence(scope = this.#root) {
      const scopes = Array.isArray(scope) ? [...scope] : [scope];
      const valid = candidate => candidate === this.#root || this.#isElement(candidate) && this.#root.contains(candidate);
      if (this.#baseline === null || !scopes.length || !scopes.every(valid)) return () => false;
      const selected = (field, state) => scopes.some(candidate => candidate === this.#root
        || candidate.contains(field) || state.parents.includes(candidate));
      const captured = new Map([...this.#read()].filter(([field, state]) => selected(field, state)));
      const priorFields = [...this.#baseline].filter(([field, state]) => selected(field, state)).map(([field]) => field);
      const revision = this.#revision;
      let used = false;
      return () => {
        if (used) return false;
        used = true;
        try {
          if (this.#baseline === null || revision !== this.#revision || !scopes.every(valid)) return false;
          const current = this.#read();
          // A control moved to another owner cannot acknowledge that owner's new state.
          if ([...captured.keys()].some(field => current.has(field)
            && !scopes.some(candidate => candidate === this.#root || candidate.contains(field)))) return false;
          for (const field of priorFields) this.#baseline.delete(field);
          for (const [field, state] of captured) this.#baseline.set(field, state);
          this.#revision++;
          return true;
        } finally {
          captured.clear(); priorFields.length = 0; scopes.length = 0;
        }
      };
    }

    /** Reports whether current controls differ from the acknowledged baseline. */
    hasUnsavedChanges() {
      return this.#baseline !== null && !this.#same(this.#baseline, this.#read());
    }

    /** Returns a Boolean-only fence for current control state and acknowledgement/reset revision. */
    checkpoint() {
      const revision = this.#revision;
      const state = this.#read();
      return () => this.#revision === revision && this.#same(state, this.#read());
    }

    /** Releases the baseline and invalidates outstanding confirmation fences without resetting controls. */
    reset() {
      this.#baseline = null;
      this.#revision++;
    }
  }

  window.ZoorceFormState = ZoorceFormState;
})();
