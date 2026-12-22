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

    #read() {
      return new Map([...this.#root.querySelectorAll('input,select,textarea,[contenteditable="true"]')]
        .filter(field => !['hidden', 'button', 'submit', 'reset'].includes(field.type))
        .map(field => {
          const parents = [];
          for (let parent = field.parentElement; parent && parent !== this.#root; parent = parent.parentElement) parents.push(parent);
          return [field, { parents, value: JSON.stringify([field.name || field.id || '', field.type || field.tagName,
            field.isContentEditable ? field.innerHTML : field.type === 'file'
              ? [...(field.files || [])].map(file => [file.name, file.size, file.type, file.lastModified])
              : field.multiple ? [...field.selectedOptions].map(option => option.value).sort() : field.value,
            ['checkbox', 'radio'].includes(field.type) ? field.checked : null]) }];
        }));
    }

    #same(left, right) {
      return left.size === right.size && [...left].every(([field, state]) => right.get(field)?.value === state.value);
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
