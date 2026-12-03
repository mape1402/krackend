import { EditorState } from '@codemirror/state';
import { EditorView, lineNumbers, highlightActiveLineGutter, keymap } from '@codemirror/view';
import { HighlightStyle, syntaxHighlighting, foldGutter, foldKeymap } from '@codemirror/language';
import { json } from '@codemirror/lang-json';
import { defaultKeymap } from '@codemirror/commands';
import { searchKeymap, highlightSelectionMatches } from '@codemirror/search';
import { tags } from '@lezer/highlight';

const colors = HighlightStyle.define([
  { tag: tags.propertyName, color: 'var(--od-json-key, #497de8)' },
  { tag: tags.string, color: 'var(--od-json-string, #15956c)' },
  { tag: tags.number, color: 'var(--od-json-number, #c47c14)' },
  { tag: tags.bool, color: 'var(--od-json-boolean, #c44770)' },
  { tag: tags.null, color: 'var(--od-json-null, #8d52bd)' },
  { tag: tags.punctuation, color: 'var(--od-json-punctuation, currentColor)' }
]);

const mountEditor = element => {
  if (!element || element.dataset.editorMounted === 'true') return;
  const source = element.textContent?.trim() || '{}';
  element.textContent = '';
  element.dataset.editorMounted = 'true';

  const state = EditorState.create({
    doc: source,
    extensions: [
      EditorState.readOnly.of(true),
      EditorView.editable.of(false),
      lineNumbers(),
      highlightActiveLineGutter(),
      foldGutter(),
      syntaxHighlighting(colors),
      json(),
      highlightSelectionMatches(),
      keymap.of([...defaultKeymap, ...searchKeymap, ...foldKeymap]),
      EditorView.theme({
        '&': { height: '100%', backgroundColor: 'transparent', color: 'inherit' },
        '.cm-scroller': {
          overflow: 'auto',
          fontFamily: 'ui-monospace, SFMono-Regular, Consolas, monospace'
        },
        '.cm-content': { minWidth: '0' },
        '.cm-gutters': {
          backgroundColor: 'transparent',
          color: 'inherit',
          borderRight: '1px solid var(--z-border)',
          opacity: '.72'
        },
        '.cm-activeLine, .cm-activeLineGutter': {
          backgroundColor: 'color-mix(in srgb, var(--z-primary) 8%, transparent)'
        }
      })
    ]
  });

  new EditorView({ state, parent: element });
};

document.querySelectorAll('[data-artifact-preview]').forEach(root => {
  const openButton = root.querySelector('[data-artifact-json-open]');
  const layer = root.querySelector('[data-artifact-json-layer]');
  const editor = root.querySelector('[data-artifact-json-editor]');
  const closeButtons = root.querySelectorAll('[data-artifact-json-close]');
  const closeButton = root.querySelector('.od-artifact-json-close');
  if (!openButton || !layer) return;

  const close = () => {
    layer.hidden = true;
    document.body.classList.remove('od-artifact-json-opened');
    openButton.focus();
  };

  openButton.addEventListener('click', () => {
    mountEditor(editor);
    layer.hidden = false;
    document.body.classList.add('od-artifact-json-opened');
    closeButton?.focus();
  });
  closeButtons.forEach(button => button.addEventListener('click', close));
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && !layer.hidden) close();
  });
});
