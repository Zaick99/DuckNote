// I blocchi di codice colorati come nella versione Windows: la lingua e' quella scelta nella
// barra del blocco (attrs.language), o se e' "Automatica" quella indovinata dal testo; i pezzi
// li taglia lexer.js, copia esatta di CodeLexer.cs. Anche qui sono decorazioni: il testo del
// codice resta testo.
import { Plugin, PluginKey } from 'prosemirror-state';
import { Decoration, DecorationSet } from 'prosemirror-view';
import { paintLines } from './lexer.js';

// i pezzi colorati di un blocco: [{from, to, ink}], posizioni dentro il testo del blocco
export function lexCode(code, language = '') {
  const lines = code.split('\n');
  const spans = [];
  let offset = 0;
  paintLines(lines, language).forEach((row, i) => {
    let at = offset;
    for (const span of row) {
      if (span.ink !== 'plain') spans.push({ from: at, to: at + span.text.length, ink: span.ink });
      at += span.text.length;
    }
    offset += lines[i].length + 1;
  });
  return spans;
}

function decorateCode(node, pos) {
  return lexCode(node.textContent, node.attrs.language).map((span) =>
    Decoration.inline(pos + 1 + span.from, pos + 1 + span.to, { class: `dn-ink-${span.ink}` }));
}

function build(doc) {
  const decorations = [];
  doc.descendants((node, pos) => {
    if (node.type.name === 'code_block') {
      decorations.push(...decorateCode(node, pos));
      return false;
    }
    return !node.isTextblock;
  });
  return DecorationSet.create(doc, decorations);
}

const codeKey = new PluginKey('code');

export function codePlugin() {
  return new Plugin({
    key: codeKey,
    state: {
      init: (_, state) => build(state.doc),
      apply(tr, deco) {
        if (!tr.docChanged) return deco;
        let mapped = deco.map(tr.mapping, tr.doc);
        const blocks = new Map();
        const touch = (from, to) => {
          tr.doc.nodesBetween(from, Math.max(from, to), (node, pos) => {
            if (node.type.name === 'code_block') { blocks.set(pos, node); return false; }
            return !node.isTextblock;
          });
        };
        tr.mapping.maps.forEach((map, i) => {
          map.forEach((oldStart, oldEnd, newStart, newEnd) => {
            const rest = tr.mapping.slice(i + 1);
            touch(Math.max(0, rest.map(newStart, -1)), Math.min(tr.doc.content.size, rest.map(newEnd, 1)));
          });
        });
        // cambiare la lingua di un blocco non sposta niente (AttrStep): il blocco va ricolorato lo stesso
        tr.steps.forEach((step, i) => {
          if (step.jsonID !== 'attr') return;
          const pos = tr.mapping.slice(i + 1).map(step.pos);
          const node = tr.doc.nodeAt(pos);
          if (node?.type.name === 'code_block') blocks.set(pos, node);
        });
        for (const [pos, node] of blocks) {
          mapped = mapped.remove(mapped.find(pos, pos + node.nodeSize));
          mapped = mapped.add(tr.doc, decorateCode(node, pos));
        }
        return mapped;
      },
    },
    props: { decorations: (state) => codeKey.getState(state) },
  });
}
