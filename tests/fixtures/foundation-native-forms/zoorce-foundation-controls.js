(() => {
  const emit = (root, name, detail = {}) => root.dispatchEvent(new CustomEvent("zoorce:" + name, { bubbles: true, detail: { id: root.id, ...detail } }));
  const focusables = root => [...root.querySelectorAll('button:not([disabled]),a[href],[tabindex]:not([tabindex="-1"])')]
    .filter(item => !item.closest('[hidden]') && item.getAttribute('aria-disabled') !== 'true');
  const closeMenus = except => document.querySelectorAll('[data-z-dropdown-menu]').forEach(root => {
    if (root === except) return;
    root.querySelector('[data-z-menu-popover]')?.setAttribute('hidden', '');
    root.querySelector('[data-z-menu-trigger]')?.setAttribute('aria-expanded', 'false');
  });

  document.querySelectorAll('[data-z-dropdown-menu]').forEach(root => {
    const trigger = root.querySelector('[data-z-menu-trigger]');
    const popover = root.querySelector('[data-z-menu-popover]');
    const open = next => {
      popover.hidden = !next;
      trigger.setAttribute('aria-expanded', String(next));
      if (next) {
        closeMenus(root);
        focusables(popover)[0]?.focus();
      }
    };
    trigger.addEventListener('click', () => open(popover.hidden));
    root.addEventListener('click', event => {
      const submenuTrigger = event.target.closest('[data-z-menu-submenu-trigger]');
      if (submenuTrigger && !submenuTrigger.disabled) {
        const panel = submenuTrigger.parentElement?.querySelector('[data-z-menu-submenu-panel]');
        if (panel) {
          const next = panel.hidden;
          root.querySelectorAll('[data-z-menu-submenu-panel]').forEach(other => { if (other !== panel) other.hidden = true; });
          root.querySelectorAll('[data-z-menu-submenu-trigger]').forEach(other => { if (other !== submenuTrigger) other.setAttribute('aria-expanded', 'false'); });
          panel.hidden = !next;
          submenuTrigger.setAttribute('aria-expanded', String(next));
          if (next) focusables(panel)[0]?.focus();
        }
        return;
      }
      const item = event.target.closest('[data-z-menu-value]');
      if (!item || item.hasAttribute('disabled')) return;
      emit(root, 'menu:select', { value: item.dataset.zMenuValue, text: item.textContent.trim() });
      if (item.tagName !== 'A') open(false);
    });
    root.addEventListener('keydown', event => {
      if (event.key === 'Escape') {
        event.preventDefault();
        open(false);
        trigger.focus();
        return;
      }
      if (event.key === 'ArrowDown' && event.target === trigger) {
        event.preventDefault();
        open(true);
        return;
      }
      if (popover.hidden) return;
      const item = event.target.closest('[role="menuitem"]');
      const entries = focusables(popover);
      const index = entries.indexOf(item);
      if (index < 0) return;
      if (event.key === 'Enter' || event.key === ' ') {
        event.preventDefault();
        item.click();
      } else if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
        event.preventDefault();
        const next = event.key === 'Home' ? 0 : event.key === 'End' ? entries.length - 1
          : (index + (event.key === 'ArrowDown' ? 1 : -1) + entries.length) % entries.length;
        entries[next].focus();
      }
    });
  });
  document.addEventListener('pointerdown', event => {
    if (!event.target.closest('[data-z-dropdown-menu]')) closeMenus();
  });

  document.querySelectorAll('[data-z-speed-dial]').forEach(root => {
    const trigger = root.querySelector('[data-z-speed-trigger]');
    const actions = root.querySelector('[data-z-speed-actions]');
    const open = next => {
      actions.hidden = !next;
      trigger.setAttribute('aria-expanded', String(next));
      root.classList.toggle('is-open', next);
      if (next) focusables(actions)[0]?.focus();
    };
    trigger.addEventListener('click', () => open(actions.hidden));
    root.addEventListener('click', event => {
      const item = event.target.closest('[data-z-speed-value]');
      if (!item) return;
      emit(root, 'speed-dial:select', { value: item.dataset.zSpeedValue });
      open(false);
    });
    root.addEventListener('keydown', event => {
      if (event.key === 'Escape') {
        open(false);
        trigger.focus();
      }
    });
  });
  document.addEventListener('pointerdown', event => {
    if (!event.target.closest('[data-z-speed-dial]')) document.querySelectorAll('[data-z-speed-dial]').forEach(root => {
      const actions = root.querySelector('[data-z-speed-actions]');
      if (!actions) return;
      actions.hidden = true;
      root.querySelector('[data-z-speed-trigger]')?.setAttribute('aria-expanded', 'false');
      root.classList.remove('is-open');
    });
  });

  document.querySelectorAll('[data-z-message-dismiss]').forEach(button => button.addEventListener('click', () => {
    const root = button.closest('[data-z-message]');
    root.hidden = true;
    emit(root, 'message:dismiss');
  }));
  document.querySelectorAll('[data-z-message-action]').forEach(button => button.addEventListener('click', () => {
    const root = button.closest('[data-z-message]');
    if (root) emit(root, 'message:action', { text: button.textContent.trim() });
  }));
  document.querySelectorAll('[data-z-fab]').forEach(button => button.addEventListener('click', () => emit(button, 'fab:activate')));
  document.querySelectorAll('[data-z-progress-button]').forEach(button => button.addEventListener('click', () => emit(button, 'progress-button:activate')));
  document.querySelectorAll('[data-z-card]').forEach(card => {
    if (card.getAttribute('role') !== 'button') return;
    const activate = () => emit(card, 'card:activate');
    card.addEventListener('click', event => {
      if (event.defaultPrevented) return;
      const control = event.target.closest?.('a,button,input,select,textarea,label,form,[role="button"],[role="menuitem"],[contenteditable="true"]');
      if (control && control !== card) return;
      activate();
    });
    card.addEventListener('keydown', event => {
      if (event.defaultPrevented || event.target !== card) return;
      if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); activate(); }
    });
  });

  document.querySelectorAll('[data-z-component-dialog]').forEach(root => {
    const dialog = root.querySelector('[data-z-dialog-focus]');
    let opener = null;
    let pendingClose = null;
    const formState = new window.ZoorceFormState({ root, isElement: scope => scope instanceof HTMLElement });
    const markClean = scope => formState.markClean(scope);
    const hasUnsavedChanges = () => formState.hasUnsavedChanges();
    const open = (source = document.activeElement) => {
      if (!root.hidden && root.dataset.zDialogGuardUnsaved === 'true') { dialog.focus(); return; }
      opener = source instanceof HTMLElement ? source : null;
      root.hidden = false;
      pendingClose = null;
      dialog.focus();
      emit(root, 'dialog:open');
      markClean();
    };
    const commitClose = () => {
      // Recheck synchronous host prerequisites after any asynchronous discard prompt.
      try { if (typeof root.canClose === 'function' && root.canClose() !== true) return false; }
      catch { return false; }
      const previousOpener = opener;
      opener = null;
      root.hidden = true;
      formState.reset();
      emit(root, 'dialog:close');
      if (root.hidden) previousOpener?.focus();
      return true;
    };
    const close = (reason = 'programmatic') => {
      if (root.hidden) return Promise.resolve(false);
      const dirty = hasUnsavedChanges();
      if (pendingClose && dirty) return pendingClose;
      const beforeClose = new CustomEvent('zoorce:dialog:before-close', {
        bubbles: true, cancelable: true, detail: { id: root.id,
          reason: ['programmatic', 'button', 'backdrop', 'escape'].includes(reason) ? reason : 'programmatic', dirty }
      });
      if (root.dispatchEvent(beforeClose) === false) return Promise.resolve(false);
      if (root.dataset.zDialogGuardUnsaved !== 'true' || !hasUnsavedChanges()) return Promise.resolve(commitClose());

      const unchanged = formState.checkpoint();
      const returnFocus = document.activeElement;
      const current = () => !root.hidden && unchanged();
      const options = { title: 'Unsaved changes', message: root.dataset.zDialogDiscardMessage || 'Discard unsaved changes?',
        confirmText: 'Discard', cancelText: 'Keep editing', type: 'warning' };
      const request = Promise.resolve().then(() => typeof root.confirmDiscard === 'function'
        ? root.confirmDiscard(options) : window.confirm(options.message))
        .then(accepted => {
          if (!current()) return false;
          if (accepted !== true) { returnFocus?.focus(); return false; }
          const closed = commitClose();
          if (!closed) returnFocus?.focus();
          return closed;
        }).catch(() => {
          if (current()) { returnFocus?.focus(); emit(root, 'dialog:discard-error'); }
          return false;
        }).finally(() => { if (pendingClose === request) pendingClose = null; });
      pendingClose = request;
      return request;
    };
    root.open = open;
    root.close = close;
    root.markClean = markClean;
    root.capturePersistence = scope => formState.capturePersistence(scope);
    root.hasUnsavedChanges = hasUnsavedChanges;
    root.dialogCapabilities = Object.freeze({ dirtyGuard: true, synchronousCloseGuard: true, capturedPersistence: true, ignoredFormHelpers: true, fileSelectionIdentity: true, trackedHiddenFields: true });
    root.querySelectorAll('[data-z-dialog-close]').forEach(button => button.addEventListener('click', () => void close('button')));
    root.addEventListener('click', event => {
      if (event.target === root && root.dataset.zDialogBackdrop === 'true') void close('backdrop');
    });
    root.addEventListener('keydown', event => {
      if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); void close('escape'); }
      if (event.key === 'Tab') {
        const items = [...dialog.querySelectorAll('button:not([disabled]),a[href],input:not([disabled]):not([type="hidden"]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])')]
          .filter(item => item.tabIndex >= 0 && !item.closest('[hidden],[inert]') && item.getClientRects().length > 0 && getComputedStyle(item).visibility !== 'hidden');
        if (!items.length) { event.preventDefault(); return; }
        const first = items[0];
        const last = items[items.length - 1];
        if (document.activeElement === dialog || !dialog.contains(document.activeElement)) {
          event.preventDefault();
          (event.shiftKey ? last : first).focus();
          return;
        }
        if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
        if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
      }
    });
  });
  document.querySelectorAll('[data-z-dialog-open]').forEach(trigger => trigger.addEventListener('click', () => {
    const selector = trigger.dataset.zDialogOpen;
    if (!selector) return;
    let dialog = null;
    try { dialog = document.querySelector(selector); } catch { return; }
    dialog?.open?.(trigger);
  }));
})();
