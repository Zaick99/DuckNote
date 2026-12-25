// Il blocco di codice con la sua barra: nome dello script, lingua dei colori, chiudi/apri, Copia
// ed Elimina. Il codice resta testo del documento (contentDOM); la barra e' fuori dal testo e la
// gestisce questa vista. Chiuso, il blocco mostra solo la barra (nome, quante righe, apri, Copia,
// Elimina) e il codice resta tutto nella nota: si copia e si salva anche cosi'. Nome, lingua e
// stato stanno negli attributi del nodo, e nel file della nota (vedi CodeHead.cs).
import { Plugin, PluginKey, Selection, TextSelection, NodeSelection } from 'prosemirror-state';
import { languages, AUTO_LABEL, languageOf, guessLanguage } from './lexer.js';
import { icons } from './icons.js';
import { still, easeOut, easeInOut } from './motion.js';
import { L } from './words.js';

export const CODE_NAME_MAX = 120;

// lo spazio sotto la barra che serve a una riga di testo: con meno la tendina non si vedrebbe
const ROOM = 48;

// come CodeHead.TidyName: spazi e caratteri di controllo diventano uno spazio, niente spazi ai
// lati, al massimo 120 caratteri senza spezzare una coppia surrogata
export function tidyName(text) {
  let name = String(text ?? '').replace(/[\s\u0000-\u001f\u007f-\u009f]+/gu, ' ').trim();
  if (name.length > CODE_NAME_MAX) {
    let cut = CODE_NAME_MAX;
    const code = name.charCodeAt(cut - 1);
    if (code >= 0xd800 && code <= 0xdbff) cut--;
    name = name.slice(0, cut).trimEnd();
  }
  return name;
}

const labelOf = (id) => languageOf(id)?.label ?? '';

// il titolo del blocco chiuso senza nome: la lingua scelta, o quella indovinata, o "Codice"
export function codeLabel(node, guessed = null) {
  const name = tidyName(node.attrs.name);
  if (name) return name;
  if (node.attrs.language) return labelOf(node.attrs.language) || L.T('Codice');
  const guess = guessed ?? guessLanguage(node.textContent.split('\n'));
  return guess && guess !== 'text' ? labelOf(guess) : L.T('Codice');
}

const lineCount = (text) => (text.length === 0 ? 0 : text.split('\n').length);
const lines = (count) => (count === 1 ? L.T('1 riga') : L.T`${count} righe`);

export class CodeView {
  constructor(node, view, getPos, send) {
    this.node = node;
    this.view = view;
    this.getPos = getPos;
    this.send = send;
    this.guessed = null;
    this.guessedFor = null;
    this.moves = [];
    this.gliding = false;

    this.dom = document.createElement('div');
    this.dom.className = 'dn-codebox';

    this.bar = document.createElement('div');
    this.bar.className = 'dn-code-bar';
    this.bar.contentEditable = 'false';
    this.bar.innerHTML = `
      <button type="button" class="dn-code-fold" data-act="fold">${icons.fold}</button>
      <input class="dn-code-name" type="text" spellcheck="false" autocomplete="off" maxlength="${CODE_NAME_MAX}" aria-label="${L.T('Nome dello script')}">
      <span class="dn-code-count" aria-hidden="true"></span>
      <span class="dn-code-tools">
        <select class="dn-code-lang" aria-label="${L.T('Lingua dei colori')}" title="${L.T('Lingua dei colori')}"></select>
        <button type="button" class="dn-code-copy" data-act="copy" title="${L.T('Copia tutto il codice')}" aria-label="${L.T('Copia')}">${icons.copy}</button>
        <button type="button" class="dn-code-drop" data-act="drop" title="${L.T('Elimina il blocco di codice')}" aria-label="${L.T('Elimina')}">${icons.trash}</button>
      </span>`;
    this.foldButton = this.bar.querySelector('.dn-code-fold');
    this.nameBox = this.bar.querySelector('.dn-code-name');
    this.count = this.bar.querySelector('.dn-code-count');
    this.select = this.bar.querySelector('.dn-code-lang');
    this.copyButton = this.bar.querySelector('.dn-code-copy');

    this.pre = document.createElement('pre');
    this.pre.className = 'dn-code';
    this.pre.spellcheck = false;
    this.contentDOM = document.createElement('code');
    this.pre.appendChild(this.contentDOM);
    this.dom.append(this.bar, this.pre);

    this.fillLanguages();
    this.bar.addEventListener('mousedown', (e) => {
      // i pulsanti non prendono il fuoco: il cursore resta dove era (nel codice, o nella riga)
      if (e.target.closest('button')) e.preventDefault();
    });
    this.bar.addEventListener('click', (e) => this.click(e));
    this.nameBox.addEventListener('input', () => this.rename(this.nameBox.value));
    this.nameBox.addEventListener('keydown', (e) => this.nameKey(e));
    this.nameBox.addEventListener('blur', () => { this.nameBox.value = tidyName(this.node.attrs.name); });
    this.select.addEventListener('change', () => this.setLanguage(this.select.value));
    this.render();
  }

  fillLanguages() {
    const auto = document.createElement('option');
    auto.value = '';
    auto.textContent = AUTO_LABEL;
    this.select.appendChild(auto);
    for (const language of languages) {
      const option = document.createElement('option');
      option.value = language.id;
      option.textContent = language.label;
      this.select.appendChild(option);
    }
  }

  // la lingua indovinata si ricalcola solo quando il testo cambia
  guess() {
    const text = this.node.textContent;
    if (this.guessedFor !== text) {
      this.guessedFor = text;
      this.guessed = guessLanguage(text.split('\n'));
    }
    return this.guessed;
  }

  render() {
    const { language, folded } = this.node.attrs;
    const name = tidyName(this.node.attrs.name);
    this.dom.classList.toggle('dn-code-folded', !!folded);
    this.dom.dataset.language = language || '';
    this.foldButton.title = folded ? L.T('Mostra il codice') : L.T('Nascondi il codice (resta il nome)');
    this.foldButton.setAttribute('aria-label', this.foldButton.title);
    this.foldButton.setAttribute('aria-expanded', folded ? 'false' : 'true');
    if (document.activeElement !== this.nameBox) this.nameBox.value = name;
    const guess = language ? null : this.guess();
    this.nameBox.placeholder = folded ? codeLabel(this.node, guess) : L.T('Nome dello script');
    this.nameBox.title = name ? L.T`Nome dello script: ${name}` : L.T('Scrivi il nome dello script');
    this.count.textContent = folded ? lines(lineCount(this.node.textContent)) : '';
    const auto = this.select.options[0];
    auto.textContent = guess && guess !== 'text' ? `${AUTO_LABEL} · ${labelOf(guess)}` : AUTO_LABEL;
    if (this.select.value !== (language || '')) this.select.value = language || '';
  }

  update(node) {
    if (node.type !== this.node.type) return false;
    const turned = !!this.node.attrs.folded !== !!node.attrs.folded;
    const from = turned ? this.dom.getBoundingClientRect().height : 0;
    this.node = node;
    this.render();
    if (turned) this.roll(from);
    return true;
  }

  /**
   * Il blocco si apre e si chiude come una tendina: la barra sta ferma e il codice scende da sotto
   * (o ci rientra), con le righe dopo che lo seguono. Si muove solo la parte che si vede: uno
   * script di mille righe ci mette quanto uno di dieci. Un altro clic a meta' strada riparte da
   * dov'e'. Se ad aprirlo e' la ricerca il foglio deve gia' avere la sua altezza vera, per portare
   * in vista la parola: li' il codice entra solo in dissolvenza.
   */
  roll(from) {
    this.halt();
    if (still() || !this.dom.isConnected || typeof this.dom.animate !== 'function') return;
    const folded = !!this.node.attrs.folded;
    const glide = this.gliding;
    if (folded && !glide) return;

    this.dom.classList.add('dn-code-moving');
    const box = this.dom.getBoundingClientRect();
    const bar = this.bar.getBoundingClientRect().height;
    const seen = Math.min(box.height, Math.max(bar, window.innerHeight - box.top));
    const start = Math.min(from, seen);
    const end = folded ? bar : seen;
    const ms = folded ? 200 : 240;
    const run = (element, frames, time = ms, easing = easeOut) => this.moves.push(element.animate(frames, { duration: time, easing, fill: 'both' }));

    if (glide && Math.abs(end - start) >= 1) {
      run(this.dom, [{ height: `${start}px` }, { height: `${end}px` }], ms, folded ? easeInOut : easeOut);
    }
    const shown = box.height - bar < 1 ? 1 : Math.min(1, Math.max(0, (start - bar) / Math.max(1, seen - bar)));
    run(this.pre, folded
      ? [{ opacity: shown }, { opacity: 0 }]
      : [{ opacity: glide ? shown : 0, transform: glide ? 'translateY(-6px)' : 'none' }, { opacity: 1, transform: 'none' }]);
    run(folded ? this.count : this.select, [{ opacity: 0 }, { opacity: 1 }], 200);

    const moves = this.moves;
    Promise.allSettled(moves.map((move) => move.finished)).then(() => { if (this.moves === moves) this.halt(); });
  }

  halt() {
    for (const move of this.moves) move.cancel();
    this.moves = [];
    this.dom.classList.remove('dn-code-moving');
  }

  // dentro la barra comandano i suoi controlli; il destro resta all'editor (il menu della nota)
  stopEvent(e) {
    return e.type !== 'contextmenu' && !!e.target.closest?.('.dn-code-bar');
  }

  // quel che cambia nella barra (il nome scritto, il conteggio) non e' testo della nota
  ignoreMutation(mutation) {
    return !this.contentDOM.contains(mutation.target);
  }

  pos() {
    const pos = this.getPos();
    return typeof pos === 'number' ? pos : null;
  }

  click(e) {
    const button = e.target.closest('button[data-act]');
    if (!button) return;
    e.preventDefault();
    if (button.dataset.act === 'fold') this.toggleFold();
    else if (button.dataset.act === 'copy') this.copy();
    else if (button.dataset.act === 'drop') this.drop();
  }

  toggleFold() {
    const pos = this.pos();
    if (pos === null) return;
    const folding = !this.node.attrs.folded;
    const { state } = this.view;
    const tr = state.tr.setNodeAttribute(pos, 'folded', folding).setMeta('addToHistory', false);
    const end = pos + this.node.nodeSize;
    const { from, to } = state.selection;
    if (folding && from < end && to > pos) {
      // il cursore era nel codice: va sulla riga sotto, che c'e' sempre (tidyPlugin)
      tr.setSelection(Selection.near(tr.doc.resolve(end), 1));
    } else if (!folding) {
      // aperto con un clic: il cursore all'inizio del codice, che resta in vista sotto la barra
      // (in fondo a uno script lungo la vista salterebbe via dal nome)
      tr.setSelection(TextSelection.create(tr.doc, pos + 1));
    }
    // in fondo alla vista non c'e' niente da far scorrere, e il cursore va portato dentro subito.
    // Altrove la riga del cursore e' gia' davanti, sotto la barra: non si chiede di mostrarla, o
    // si scorrerebbe il riquadro ancora basso, e la barra con lui
    this.gliding = !still() && window.innerHeight - this.bar.getBoundingClientRect().bottom > ROOM;
    try {
      this.view.dispatch(this.gliding ? tr : tr.scrollIntoView());
    } finally {
      this.gliding = false;
    }
    this.view.focus();
  }

  copy() {
    this.send({ t: 'copy', text: this.node.textContent, label: codeLabel(this.node) });
    this.copyButton.innerHTML = icons.copied;
    this.copyButton.title = L.T('Copiato negli appunti');
    this.copyButton.setAttribute('aria-label', L.T('Copiato'));
    this.copyButton.classList.add('dn-on');
    clearTimeout(this.copied);
    this.copied = setTimeout(() => {
      this.copyButton.innerHTML = icons.copy;
      this.copyButton.title = L.T('Copia tutto il codice');
      this.copyButton.setAttribute('aria-label', L.T('Copia'));
      this.copyButton.classList.remove('dn-on');
    }, 1400);
  }

  drop() {
    const pos = this.pos();
    if (pos === null) return;
    const label = codeLabel(this.node);
    const tr = this.view.state.tr.delete(pos, pos + this.node.nodeSize);
    tr.setSelection(Selection.near(tr.doc.resolve(Math.min(pos, tr.doc.content.size)), 1));
    this.view.dispatch(tr.scrollIntoView());
    this.view.focus();
    this.send({ t: 'codeDropped', label });
  }

  rename(text) {
    const pos = this.pos();
    if (pos === null) return;
    const name = tidyName(text);
    if (name === tidyName(this.node.attrs.name)) return;
    this.view.dispatch(this.view.state.tr.setNodeAttribute(pos, 'name', name).setMeta('addToHistory', false));
  }

  setLanguage(id) {
    const pos = this.pos();
    if (pos === null) return;
    this.view.dispatch(this.view.state.tr.setNodeAttribute(pos, 'language', languageOf(id)?.id ?? ''));
    this.view.focus();
  }

  // Invio, Esc o freccia giu' nel nome: si torna al codice (o alla riga sotto, se e' chiuso)
  nameKey(e) {
    if (e.key !== 'Enter' && e.key !== 'Escape' && e.key !== 'ArrowDown') return;
    e.preventDefault();
    const pos = this.pos();
    if (pos === null) return;
    this.rename(this.nameBox.value);
    const node = this.view.state.doc.nodeAt(pos);
    const end = pos + (node?.nodeSize ?? this.node.nodeSize);
    const tr = this.view.state.tr;
    tr.setSelection(node?.attrs.folded ? Selection.near(tr.doc.resolve(end), 1) : TextSelection.create(tr.doc, pos + 1));
    this.view.dispatch(tr.scrollIntoView());
    this.view.focus();
  }

  destroy() {
    this.halt();
    clearTimeout(this.copied);
  }
}

// ------------------------------------------------------------------ il cursore e i blocchi chiusi

export const revealKey = new PluginKey('reveal');

// il blocco di codice chiuso che contiene pos (non i suoi bordi), o null
function foldedAt(doc, pos) {
  const $pos = doc.resolve(pos);
  for (let depth = $pos.depth; depth > 0; depth--) {
    const node = $pos.node(depth);
    if (node.type.name === 'code_block') return node.attrs.folded ? { node, pos: $pos.before(depth) } : null;
  }
  return null;
}

/**
 * Il cursore non entra in un blocco chiuso: si scrive solo nel codice che si vede. Se ci finisce
 * (frecce, Annulla, un clic sul bordo) passa oltre, dalla parte verso cui andava; se ci arriva la
 * ricerca (revealKey), il blocco si apre per mostrare la parola trovata.
 */
export function foldGuard() {
  return new Plugin({
    appendTransaction(transactions, oldState, newState) {
      const { selection } = newState;
      if (selection instanceof NodeSelection) return null;
      const hit = foldedAt(newState.doc, selection.from) ?? foldedAt(newState.doc, selection.to);
      if (!hit) return null;
      const tr = newState.tr;
      if (transactions.some((t) => t.getMeta(revealKey))) {
        return tr.setNodeAttribute(hit.pos, 'folded', false).setMeta('addToHistory', false);
      }
      const forward = oldState.selection.head <= hit.pos || selection.head >= oldState.selection.head;
      const after = outside(tr.doc, hit.pos + hit.node.nodeSize, 1);
      const before = outside(tr.doc, hit.pos, -1);
      const target = (forward ? after ?? before : before ?? after) ?? NodeSelection.create(tr.doc, hit.pos);
      return tr.setSelection(target);
    },
  });
}

// il primo posto per il cursore da pos in avanti (dir 1) o indietro (-1) fuori dai blocchi chiusi
function outside(doc, pos, dir) {
  let $pos = doc.resolve(pos);
  for (let step = 0; step < 10000; step++) {
    const found = Selection.findFrom($pos, dir, true);
    if (!found) return null;
    const hit = foldedAt(doc, found.from);
    if (!hit) return found;
    $pos = doc.resolve(dir > 0 ? hit.pos + hit.node.nodeSize : hit.pos);
  }
  return null;
}
