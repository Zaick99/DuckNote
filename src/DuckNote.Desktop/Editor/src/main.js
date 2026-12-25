// L'editor della nota dentro il WebView di DuckNote. Tutto quello che la finestra chiede passa
// da window.dn (chiamato dal C# con InvokeScript); tutto quello che l'editor dice alla finestra
// passa da send() (invokeCSharpAction del WebView, un messaggio JSON per volta).
import { EditorState, Plugin, PluginKey, NodeSelection, TextSelection, Selection } from 'prosemirror-state';
import { EditorView, Decoration, DecorationSet } from 'prosemirror-view';
import { keymap } from 'prosemirror-keymap';
import { baseKeymap } from 'prosemirror-commands';
import { history } from 'prosemirror-history';
import { dropCursor } from 'prosemirror-dropcursor';
import { gapCursor } from 'prosemirror-gapcursor';
import { tableEditing, isInTable } from 'prosemirror-tables';
import { Node as PMNode, Slice, Fragment } from 'prosemirror-model';
import { schema, isMac } from './schema.js';
import { hostsPlugin, hostKey, hostAt, typingHost, setSettleDelay } from './hosts.js';
import { codePlugin } from './code.js';
import { findPlugin, FindBar } from './find.js';
import { InsetView, setInsetData, forgetInsets, leaveDrawing, liveDrawing } from './insets.js';
import { CodeView, foldGuard } from './codeview.js';
import { still } from './motion.js';
import {
  editorKeys, markdownRules, toolbarState, toggle, colour, link, linkRange, setLook, toggleCode, insertRule,
  clearFormatting, insertTable, insertFilledTable, setEnterContinues, endsByEnter, historyUndo, historyRedo, tableCommands, tableSpot, toggleTodo, tidyPlugin, withTrailingLine, insetSpot,
} from './commands.js';
import { L } from './words.js';

// ------------------------------------------------------------------ verso la finestra

const outbox = [];
function send(message) {
  const text = JSON.stringify(message);
  try {
    if (typeof window.invokeCSharpAction === 'function') {
      window.invokeCSharpAction(text);
      return;
    }
  } catch { /* nel browser dei test non c'e' la finestra */ }
  outbox.push(message);
}

// ------------------------------------------------------------------ la pagina

document.body.innerHTML = `
  <div class="dn-margin" aria-hidden="true"></div>
  <main class="dn-page">
    <header class="dn-header">
      <input class="dn-title" placeholder="${L.T('Senza titolo')}" spellcheck="false" aria-label="${L.T('Titolo della pagina')}" maxlength="120">
      <div class="dn-meta"></div>
    </header>
    <div id="dn-editor"></div>
  </main>
  <div class="dn-empty" hidden aria-hidden="true">
    <div class="dn-empty-art"></div>
    <div class="dn-empty-title">${L.T('Una pagina bianca')}</div>
    <div class="dn-empty-text"></div>
  </div>
  <div class="dn-overlay"></div>`;

// Sul Mac la vista nativa compare di colpo: nascosta dalla finestra la pagina si spegne, e quando
// torna entra in fretta (dissolvenza e 6 pixel di salita). Se la si usa senza che la finestra
// l'abbia detto (un clic, un tasto), si riaccende comunque.
const wakeEvents = ['pointerdown', 'keydown', 'focusin'];

function wake() {
  document.documentElement.classList.remove('dn-away');
  for (const name of wakeEvents) window.removeEventListener(name, wake, true);
}

let arrivalTimer;
function pageAway() {
  clearTimeout(arrivalTimer);
  const root = document.documentElement;
  root.classList.remove('dn-arrive');
  root.classList.add('dn-away');
  for (const name of wakeEvents) window.addEventListener(name, wake, true);
}

function pageArrive(fade) {
  const root = document.documentElement;
  wake();
  clearTimeout(arrivalTimer);
  root.classList.remove('dn-arrive');
  if (!fade || still()) return;
  void root.offsetWidth;
  root.classList.add('dn-arrive');
  arrivalTimer = setTimeout(() => root.classList.remove('dn-arrive'), 320);
}

const titleBox = document.querySelector('.dn-title');
const metaLine = document.querySelector('.dn-meta');
const emptyHint = document.querySelector('.dn-empty');

// quello che la pagina bianca dice degli indirizzi: la verita', secondo le Impostazioni
function sayChecks(automatic) {
  emptyHint.querySelector('.dn-empty-text').textContent = automatic
    ? L.T('Scrivi qui. Titoli, elenchi, spunte e tabelle sono nella barra; gli indirizzi che scrivi vengono controllati da soli.')
    : L.T('Scrivi qui. Titoli, elenchi, spunte e tabelle sono nella barra; gli indirizzi che scrivi si controllano quando lo chiedi tu.');
}
sayChecks(true);
const mount = document.getElementById('dn-editor');

let readonly = false;
let view = null;
let findBar = null;

// ------------------------------------------------------------------ chi ascolta l'editor

let changeTimer = null;
let titleTimer = null;

function sendTitle() {
  if (!titleTimer) return;
  clearTimeout(titleTimer);
  titleTimer = null;
  send({ t: 'title', page: pageId, turn, text: titleBox.value });
}
let stateFrame = 0;
let lastState = '';
let lastActivity = 0;

function activity() {
  const now = Date.now();
  if (now - lastActivity > 4000) {
    lastActivity = now;
    send({ t: 'activity' });
  }
}

function reportState() {
  if (stateFrame) return;
  stateFrame = requestAnimationFrame(() => {
    stateFrame = 0;
    if (!view) return;
    const state = JSON.stringify(toolbarState(view.state));
    if (state !== lastState) {
      lastState = state;
      send({ t: 'state', ...JSON.parse(state) });
    }
  });
}

function isBlank(doc) {
  if (doc.childCount !== 1) return false;
  const only = doc.firstChild;
  return only.type === schema.nodes.paragraph && only.content.size === 0;
}

function showEmpty() {
  emptyHint.hidden = !(view && isBlank(view.state.doc));
}

const watcher = new Plugin({
  view: () => ({
    update(editorView, previous) {
      if (editorView.state.doc !== previous.doc) {
        clearTimeout(changeTimer);
        changeTimer = setTimeout(flush, 250);
        showEmpty();
        activity();
      } else if (hostKey.getState(previous)?.typing != null && hostKey.getState(editorView.state)?.typing == null) {
        // la parola che si scriveva e' finita (ci si e' fermati, o il cursore se n'e' andato):
        // adesso e' un indirizzo anche per la finestra, che lo mette in tabella e lo controlla
        send({ t: 'settled' });
      }
      reportState();
    },
  }),
});

// la pagina che c'e' adesso nell'editor: ogni modifica dice di quale e', perche' la finestra puo'
// essere gia' passata a un'altra quando le arriva
let pageId = '';
// quale caricamento: se nel frattempo la finestra ha cambiato il testo di questa pagina (e' arrivato
// quello di un altro computer) le parole del caricamento di prima non ci vanno sopra
let turn = 0;

function flush() {
  clearTimeout(changeTimer);
  changeTimer = null;
  if (view) send({ t: 'changed', page: pageId, turn, doc: view.state.doc.toJSON(), typing: typingHost(view.state) });
}

// quello che si e' scritto da meno di un attimo (testo e titolo) e la finestra non sa ancora
function settleNow() {
  if (changeTimer) flush();
  sendTitle();
}

// Le ultime pagine viste: tornandoci si ritrovano Annulla, il cursore e il punto in cui si era.
const visited = new Map();
const VISITED = 16;

function leavePage() {
  if (!view || !pageId) return;
  visited.delete(pageId);
  visited.set(pageId, { state: view.state, top: window.scrollY });
  if (visited.size > VISITED) visited.delete(visited.keys().next().value);
}

// ------------------------------------------------------------------ incollare

function pastePlain(text, editorView) {
  const { state } = editorView;
  const lines = text.replace(/\r\n?/g, '\n').split('\n');
  if (state.selection.$from.parent.type.spec.code || lines.length === 1) {
    editorView.dispatch(state.tr.insertText(text.replace(/\r\n?/g, '\n')).scrollIntoView());
    return;
  }
  const paragraphs = lines.map((line) => schema.nodes.paragraph.create(null, line ? schema.text(line) : null));
  editorView.dispatch(state.tr.replaceSelection(new Slice(Fragment.from(paragraphs), 1, 1)).scrollIntoView());
}

function readImage(file) {
  const reader = new FileReader();
  reader.onload = () => send({ t: 'pasteImage', dataUrl: reader.result, name: file.name || L.T('immagine') });
  reader.readAsDataURL(file);
}

// ------------------------------------------------------------------ l'editor

// lo scatto di una spunta appena messa: una classe per un attimo sulla riga, come decorazione
// (ProseMirror ridisegna una riga il cui DOM si tocca da fuori). Fuori dalla cronologia.
const tickKey = new PluginKey('tick');
const tickPlugin = new Plugin({
  key: tickKey,
  state: {
    init: () => DecorationSet.empty,
    apply(tr, set) {
      const meta = tr.getMeta(tickKey);
      if (meta?.clear) return DecorationSet.empty;
      let next = set.map(tr.mapping, tr.doc);
      const node = meta?.pos != null ? tr.doc.nodeAt(meta.pos) : null;
      if (node) next = DecorationSet.create(tr.doc, [Decoration.node(meta.pos, meta.pos + node.nodeSize, { class: meta.cls })]);
      return next;
    },
  },
  props: { decorations: (state) => tickKey.getState(state) },
});

function tick(editorView, pos, cls) {
  editorView.dispatch(editorView.state.tr.setMeta(tickKey, { pos, cls }).setMeta('addToHistory', false));
  setTimeout(() => {
    if (view === editorView && tickKey.getState(view.state) !== DecorationSet.empty) {
      view.dispatch(view.state.tr.setMeta(tickKey, { clear: true }).setMeta('addToHistory', false));
    }
  }, 600);
}

function plugins() {
  return [
    tickPlugin,
    history({ depth: 400, newGroupDelay: 600 }),
    markdownRules(),
    keymap(editorKeys({ askLink })),
    keymap(baseKeymap),
    dropCursor({ color: 'var(--c-Accent)', width: 2 }),
    gapCursor(),
    tableEditing(),
    hostsPlugin(),
    codePlugin(),
    foldGuard(),
    findPlugin(),
    tidyPlugin(),
    watcher,
  ];
}

function makeState(doc) {
  return EditorState.create({ schema, doc, plugins: plugins() });
}

function askLink() {
  if (!view) return;
  const { state } = view;
  const found = linkRange(state, state.selection.from);
  const text = found ? state.doc.textBetween(found.from, found.to) : state.doc.textBetween(state.selection.from, state.selection.to, ' ');
  send({ t: 'askLink', href: found?.href ?? '', text });
}

// ------------------------------------------------------------------ il cursore resta dov'e'

// Sul Mac, quando il WKWebView cede la tastiera (un clic sulla barra dell'app, un suo menu)
// WebKit cancella la selezione; quando la riprende la "ripristina" mettendo il cursore
// all'inizio del foglio, e ProseMirror lo seguiva: il cursore saltava in cima. Un cursore che
// finisce all'inizio senza un clic o un tasto di chi scrive torna dove l'editor lo aveva.
let lastTouch = 0;
const touchEvents = ['pointerdown', 'mousedown', 'touchstart', 'keydown'];
const TOUCH_MS = 600;

function keepCaret() {
  if (!view || view.composing || Date.now() - lastTouch < TOUCH_MS) return;
  const kept = view.state.selection;
  const start = Selection.atStart(view.state.doc).from;
  if (kept.from <= start) return;
  const dom = document.getSelection();
  if (!dom || dom.rangeCount === 0 || !dom.isCollapsed || !view.dom.contains(dom.anchorNode)) return;
  let at;
  try {
    at = view.posAtDOM(dom.anchorNode, dom.anchorOffset);
  } catch {
    return;
  }
  // focus() rimette nella pagina la selezione che l'editor ha: ProseMirror, che ascolta dopo, la
  // ritrova uguale e non cambia nulla
  if (at <= start) view.focus();
}

// il cursore l'ha messo chi scrive (un clic, un tasto), non l'apertura della pagina
let placed = false;

function create(doc) {
  for (const name of touchEvents) window.addEventListener(name, () => { lastTouch = Date.now(); }, true);
  // prima dell'editor: chi ascolta per primo rimette a posto il cursore prima che ProseMirror lo legga
  document.addEventListener('selectionchange', keepCaret);
  // un clic nel testo, o un tasto che non e' Annulla o Ripeti: si torna dal disegno al testo
  mount.addEventListener('pointerdown', (e) => { if (!e.target.closest?.('.dn-inset')) leaveDrawing(); }, true);
  for (const name of ['pointerdown', 'keydown']) mount.addEventListener(name, () => { placed = true; }, true);
  mount.addEventListener('keydown', (e) => {
    const history = (e.metaKey || e.ctrlKey) && /^[zy]$/i.test(e.key);
    if (!history && !['Shift', 'Control', 'Meta', 'Alt'].includes(e.key)) leaveDrawing();
  }, true);
  view = new EditorView(mount, {
    state: makeState(doc),
    editable: () => !readonly,
    attributes: { role: 'textbox', spellcheck: 'false', autocorrect: 'off', autocapitalize: 'off', 'aria-label': L.T('Testo della pagina'), 'aria-multiline': 'true' },
    nodeViews: {
      inset: (node, editorView, getPos) => new InsetView(node, editorView, getPos, send),
      code_block: (node, editorView, getPos) => new CodeView(node, editorView, getPos, send),
    },
    handlePaste(editorView, event) {
      const data = event.clipboardData;
      if (!data) return false;
      const image = [...data.files].find((file) => file.type.startsWith('image/'));
      if (image) {
        readImage(image);
        return true;
      }
      // copiato da DuckNote: tiene titoli, elenchi e segni; da fuori arriva testo semplice
      const html = data.getData('text/html');
      if (html && html.includes('data-pm-slice')) return false;
      const text = data.getData('text/plain');
      if (!text) return false;
      pastePlain(text, editorView);
      return true;
    },
    handleDrop(editorView, event) {
      const image = [...(event.dataTransfer?.files ?? [])].find((file) => file.type.startsWith('image/'));
      if (!image) return false;
      const at = editorView.posAtCoords({ left: event.clientX, top: event.clientY });
      if (at) editorView.dispatch(editorView.state.tr.setSelection(TextSelection.create(editorView.state.doc, at.pos)));
      readImage(image);
      return true;
    },
    handleClickOn(editorView, pos, node, nodePos, event, direct) {
      // il quadratino di una spunta
      if (node.type === schema.nodes.todo && direct) {
        const box = editorView.nodeDOM(nodePos)?.getBoundingClientRect();
        if (box && event.clientX - box.left < 22) {
          toggleTodo(nodePos)(editorView.state, editorView.dispatch);
          // lo scatto della casella e la riga che si spegne: solo per chi l'ha appena spuntata
          tick(editorView, nodePos, editorView.state.doc.nodeAt(nodePos)?.attrs.done ? 'dn-ticked' : 'dn-unticked');
          return true;
        }
      }
      return false;
    },
    handleDOMEvents: {
      click(editorView, event) {
        const anchor = event.target.closest?.('a[href]');
        if (!anchor) return false;
        event.preventDefault();
        if (isMac() ? event.metaKey : event.ctrlKey) send({ t: 'open', href: anchor.getAttribute('href') });
        return true;
      },
      contextmenu(editorView, event) {
        event.preventDefault();
        const at = editorView.posAtCoords({ left: event.clientX, top: event.clientY });
        const state = editorView.state;
        // il destro fuori dalla selezione sposta il cursore li', come in ogni editor
        if (at && (state.selection.empty || at.pos < state.selection.from || at.pos > state.selection.to)) {
          editorView.dispatch(state.tr.setSelection(TextSelection.create(state.doc, at.pos)));
        }
        const host = at ? hostAt(editorView.state, at.pos) : null;
        const block = at ? blockAt(editorView.state, at.inside >= 0 ? at.inside : at.pos) : null;
        // la riga del cursore: il suo testo e i collegamenti che ha (un'attivita' gia' legata?)
        const $row = editorView.state.selection.$from;
        const line = $row.parent.isTextblock ? $row.parent : null;
        const rowLinks = [];
        line?.forEach((child) => {
          const mark = schema.marks.link.isInSet(child.marks);
          if (mark && !rowLinks.includes(mark.attrs.href)) rowLinks.push(mark.attrs.href);
        });
        send({
          t: 'context',
          x: event.clientX,
          y: event.clientY,
          host,
          link: at ? linkRange(editorView.state, at.pos)?.href ?? null : null,
          selection: !editorView.state.selection.empty,
          inTable: isInTable(editorView.state),
          table: tableSpot(editorView.state),
          block,
          row: line && line.type.name !== 'code' ? { text: line.textContent, kind: line.type.name, links: rowLinks } : null,
        });
        return true;
      },
      keydown(editorView, event) {
        activity();
        if (dropPicked(event)) return true;
        if (event.key === 'Enter' && !event.shiftKey && !event.metaKey && !event.ctrlKey && !event.altKey && !event.isComposing && endsByEnter(editorView.state)) {
          send({ t: 'enterEnds' });
        }
        return appKey(event);
      },
      mousedown(editorView, event) { activity(); return endOfNote(event); },
    },
  });
  findBar = new FindBar(view, document.querySelector('.dn-overlay'));
  showEmpty();
  reportState();
}

// Un clic nello spazio vuoto sotto l'ultima riga (nel foglio o nel margine in fondo) porta il
// cursore in fondo alla nota, come su un foglio di carta; con Maiusc la selezione arriva fin li'.
// L'ultimo blocco e' sempre una riga di testo (tidyPlugin), quindi il cursore ha dove stare.
function endOfNote(event) {
  if (!view || readonly || event.button !== 0 || event.detail > 1) return false;
  if (event.target.closest?.('.dn-header, .dn-overlay, .dn-inset, .dn-code-bar, button, input, select, a, table')) return false;
  const last = view.dom.lastElementChild;
  if (!last || event.clientY <= last.getBoundingClientRect().bottom) return false;
  event.preventDefault();
  const { state } = view;
  const end = Selection.atEnd(state.doc);
  const selection = event.shiftKey ? TextSelection.create(state.doc, state.selection.anchor, end.head) : end;
  view.focus();
  view.dispatch(state.tr.setSelection(selection).scrollIntoView());
  return true;
}

// La pagina e' stata appena scelta nella barra laterale e nessuno ha ancora toccato il testo:
// Canc (o Cmd+Backspace) e' per lei, non per la prima lettera, che sparirebbe senza che si noti.
// La finestra chiede conferma. Un clic nel foglio, o un tasto qualunque, e Canc e' di nuovo del testo
let picked = false;

function dropPicked(event) {
  if (['Shift', 'Control', 'Alt', 'Meta', 'CapsLock', 'F2'].includes(event.key)) return false;
  const wasPicked = picked && !readonly;
  picked = false;
  const drops = (event.key === 'Delete' && !event.metaKey && !event.ctrlKey && !event.altKey && !event.shiftKey)
    || (event.key === 'Backspace' && isMac() && event.metaKey);
  if (!wasPicked || !drops) return false;
  event.preventDefault();
  send({ t: 'key', key: 'dropSheet' });
  return true;
}

window.addEventListener('pointerdown', () => { picked = false; }, true);

// fuori dal testo (il margine in fondo al foglio): ProseMirror non lo vede, lo si prende qui
document.addEventListener('mousedown', (event) => {
  if (view && !view.dom.contains(event.target)) endOfNote(event);
});

// il blocco eliminabile col destro: tabella, separazione, codice, citazione
function blockAt(state, pos) {
  const $pos = state.doc.resolve(Math.min(Math.max(pos, 0), state.doc.content.size));
  for (let depth = $pos.depth; depth >= 0; depth--) {
    const node = $pos.node(depth);
    if (node.type === schema.nodes.table) return { kind: 'table', pos: $pos.before(depth) };
    if (node.type === schema.nodes.code_block) return { kind: 'code', pos: $pos.before(depth) };
    if (node.type === schema.nodes.quote) return { kind: 'quote', pos: $pos.before(depth) };
  }
  const after = $pos.nodeAfter;
  if (after?.type === schema.nodes.rule) return { kind: 'rule', pos: $pos.pos };
  return null;
}

// le scorciatoie della finestra: dal WebView i tasti non arrivano alla finestra, li si passa
function appKey(event) {
  const mod = isMac() ? event.metaKey : event.ctrlKey;
  const key = event.key;
  let name = null;
  if (key === 'F9' && !mod && !event.altKey) name = 'sidebar';
  else if (mod && (key === '\\' || event.code === 'Backslash' || event.code === 'IntlBackslash')) name = 'sidebar';
  else if (mod && !event.shiftKey && (key === 'l' || key === 'L')) name = 'lock';
  else if (mod && !event.shiftKey && !event.altKey && (key === 's' || key === 'S')) name = 'save';
  else if (mod && !event.shiftKey && !event.altKey && (key === 'n' || key === 'N')) name = 'newSheet';
  else if (mod && event.shiftKey && (key === 'f' || key === 'F')) name = 'searchSheets';
  else if (mod && !event.shiftKey && (key === 'f' || key === 'F')) { findBar.open(view.state.doc.textBetween(view.state.selection.from, view.state.selection.to, ' ')); event.preventDefault(); return true; }
  else if (key === 'F2' && !mod && !event.altKey && !event.shiftKey && !titleBox.readOnly) { titleBox.focus(); titleBox.select(); event.preventDefault(); return true; }
  else if (key === 'F3') { if (findBar.isOpen) findBar.hop(event.shiftKey ? -1 : 1); else findBar.open(''); event.preventDefault(); return true; }
  else if (mod && (key === '+' || key === '=' )) name = 'zoomIn';
  else if (mod && (key === '-' || key === '_') && !event.shiftKey) name = 'zoomOut';
  else if (mod && key === '0' && !event.altKey) name = 'zoomReset';
  else if (mod && key === ',') name = 'settings';
  else if (event.altKey && key === 'F10') name = 'toolbar';
  else if (mod && !event.shiftKey && !event.altKey && (key === 'p' || key === 'P')) name = 'palette';
  else if (isMac() && event.metaKey && key === '[') name = 'back';
  if (!name) return false;
  event.preventDefault();
  send({ t: 'key', key: name });
  return true;
}

window.addEventListener('keydown', (event) => {
  // i tasti premuti fuori dall'editor (nel titolo, nella ricerca) valgono lo stesso
  if (view && !view.dom.contains(event.target)) {
    activity();
    // fuori dall'editor (il fuoco su un tasto del disegno): Annulla e Ripeti restano del disegno
    const mod = isMac() ? event.metaKey : event.ctrlKey;
    if (mod && liveDrawing() && /^[zy]$/i.test(event.key) && event.target !== titleBox) {
      event.preventDefault();
      if (event.key.toLowerCase() === 'y' || event.shiftKey) historyRedo(view.state, view.dispatch);
      else historyUndo(view.state, view.dispatch);
      return;
    }
    if (event.target !== titleBox || !['Enter', 'Escape'].includes(event.key)) appKey(event);
  }
}, false);

window.addEventListener('pointerdown', activity, true);

// ------------------------------------------------------------------ il titolo

titleBox.addEventListener('input', () => {
  showEmpty();
  clearTimeout(titleTimer);
  titleTimer = setTimeout(sendTitle, 400);
});
titleBox.addEventListener('keydown', (event) => {
  if (event.key === 'Enter' || event.key === 'ArrowDown') {
    event.preventDefault();
    titleTimer ??= 1;
    sendTitle();
    view?.focus();
  } else if (event.key === 'Escape') {
    event.preventDefault();
    titleBox.value = titleBox.dataset.saved ?? '';
    if (titleTimer) sendTitle();
    view?.focus();
  }
});
titleBox.addEventListener('blur', () => {
  if (titleBox.value !== (titleBox.dataset.saved ?? '')) titleTimer ??= 1;
  sendTitle();
});

// ------------------------------------------------------------------ cosa chiede la finestra

const commands = {
  undo: () => historyUndo(view.state, view.dispatch),
  redo: () => historyRedo(view.state, view.dispatch),
  bold: () => toggle(schema.marks.bold)(view.state, view.dispatch),
  italic: () => toggle(schema.marks.italic)(view.state, view.dispatch),
  underline: () => toggle(schema.marks.underline)(view.state, view.dispatch),
  strike: () => toggle(schema.marks.strike)(view.state, view.dispatch),
  highlight: () => toggle(schema.marks.highlight)(view.state, view.dispatch),
  code: () => toggle(schema.marks.code)(view.state, view.dispatch),
  colour: (token) => colour(token)(view.state, view.dispatch),
  look: (look) => setLook(look)(view.state, view.dispatch),
  codeBlock: () => toggleCode(view.state, view.dispatch),
  rule: () => insertRule(view.state, view.dispatch),
  clear: () => clearFormatting(view.state, view.dispatch),
  link: (arg) => link(arg?.href, arg?.text)(view.state, view.dispatch),
  // tutta la riga del cursore diventa il collegamento (un'attivita' del calendario nata da lei)
  linkRow: (href) => {
    const $from = view.state.selection.$from;
    if (!href || !$from.parent.isTextblock || $from.parent.content.size === 0) return false;
    const from = $from.start();
    const to = $from.end();
    const tr = view.state.tr.removeMark(from, to, schema.marks.link).addMark(from, to, schema.marks.link.create({ href }));
    view.dispatch(tr);
    return true;
  },
  // il primo punto del foglio col collegamento dato: il cursore ci va, e si vede
  reveal: (href) => {
    let found = -1;
    view.state.doc.descendants((node, pos) => {
      if (found >= 0) return false;
      if (node.isText && node.marks.some((mark) => mark.type === schema.marks.link && mark.attrs.href === href)) found = pos;
      return true;
    });
    if (found < 0) return false;
    view.dispatch(view.state.tr.setSelection(TextSelection.create(view.state.doc, found)).scrollIntoView());
    view.focus();
    return true;
  },
  askLink: () => askLink(),
  table: () => insertTable(view.state, view.dispatch),
  addRow: () => tableCommands.addRowAfter(view.state, view.dispatch),
  addRowAbove: () => tableCommands.addRowBefore(view.state, view.dispatch),
  removeRow: () => tableCommands.deleteRow(view.state, view.dispatch),
  addColumn: () => tableCommands.addColumnAfter(view.state, view.dispatch),
  addColumnLeft: () => tableCommands.addColumnBefore(view.state, view.dispatch),
  removeColumn: () => tableCommands.deleteColumn(view.state, view.dispatch),
  removeTable: () => tableCommands.deleteTable(view.state, view.dispatch),
  find: () => (findBar.isOpen ? findBar.close() : findBar.open(view.state.doc.textBetween(view.state.selection.from, view.state.selection.to, ' '))),
  // la ricerca nel foglio gia' scritta (dalla palette): si apre e va alla prima
  findText: (text) => findBar.open(String(text ?? '')),
  dropBlock: (pos) => {
    const node = view.state.doc.nodeAt(pos);
    if (!node) return false;
    view.dispatch(view.state.tr.delete(pos, pos + node.nodeSize).scrollIntoView());
    return true;
  },
  selectAll: () => view.dispatch(view.state.tr.setSelection(new TextSelection(view.state.doc.resolve(0), view.state.doc.resolve(view.state.doc.content.size)))),
  paste: (text) => pastePlain(text ?? '', view),
  copyHost: (host) => navigator.clipboard?.writeText(host),
};

window.dn = {
  // un foglio nell'editor. Quello di prima manda alla finestra le ultime parole. Se c'e' gia'
  // stato e il testo e' lo stesso si ritrovano la sua cronologia di Annulla e il cursore
  load(doc, options = {}) {
    settleNow();
    picked = false;
    leavePage();
    const node = withTrailingLine(PMNode.fromJSON(schema, typeof doc === 'string' ? JSON.parse(doc) : doc));
    pageId = options.id ?? '';
    turn = options.turn ?? 0;
    if (findBar?.isOpen) findBar.close();
    const seen = pageId ? visited.get(pageId) : null;
    const back = seen && seen.state.doc.eq(node) ? seen : null;
    placed = !!back;
    if (!view) create(node);
    else view.updateState(back ? back.state : makeState(node));
    readonly = !!options.readonly;
    view.setProps({ editable: () => !readonly });
    titleBox.value = options.title ?? '';
    titleBox.dataset.saved = titleBox.value;
    titleBox.readOnly = readonly;
    metaLine.textContent = options.meta ?? '';
    if (options.hosts) this.hosts(options.hosts.states, options.hosts.hidden);
    if (options.settleMs) setSettleDelay(options.settleMs);
    window.scrollTo(0, back ? back.top : 0);
    showEmpty();
    lastState = '';
    reportState();
    if (options.focus !== false && !readonly) {
      if (!back) view.dispatch(view.state.tr.setSelection(TextSelection.atStart(view.state.doc)));
      view.focus();
      if (back) window.scrollTo(0, back.top);
    }
    return true;
  },

  // Impostazioni > Scrittura: Invio continua elenchi e codice
  enter(continues) { setEnterContinues(continues); return true; },

  // i controlli automatici sono accesi (la pagina bianca lo dice com'e')
  checks(automatic) { sayChecks(!!automatic); return true; },

  // l'impostazione "Una parola diventa host dopo (ms)"
  settle(ms) { setSettleDelay(ms); },

  // il foglio adesso, subito (per salvare prima di bloccare o chiudere)
  doc() {
    if (!view) return null;
    clearTimeout(changeTimer);
    changeTimer = null;
    sendTitle();
    return JSON.stringify(view.state.doc.toJSON());
  },

  // come doc(), e di quale pagina e': la finestra puo' averne chiesta un'altra nel frattempo
  now() { return view ? JSON.stringify({ page: pageId, turn, doc: JSON.parse(this.doc()) }) : null; },

  // via tutto dalla pagina: la nota si chiude a chiave
  clear() {
    forgetInsets();
    visited.clear();
    pageId = '';
    clearTimeout(changeTimer);
    changeTimer = null;
    clearTimeout(titleTimer);
    titleTimer = null;
    if (view) view.updateState(makeState(schema.nodes.doc.create(null, schema.nodes.paragraph.create())));
    titleBox.value = '';
    metaLine.textContent = '';
    return true;
  },

  meta(text) { metaLine.textContent = text ?? ''; },

  title(text) {
    if (document.activeElement !== titleBox) {
      titleBox.value = text ?? '';
      titleBox.dataset.saved = titleBox.value;
      showEmpty();
    }
  },

  focusTitle() { titleBox.focus(); titleBox.select(); },

  theme(vars, dark) {
    const root = document.documentElement;
    for (const [name, value] of Object.entries(vars)) root.style.setProperty(`--c-${name}`, value);
    root.dataset.theme = dark ? 'dark' : 'light';
  },

  zoom(percent) {
    document.documentElement.style.setProperty('--zoom', String(Math.max(0.5, Math.min(3, percent / 100))));
  },

  hosts(states, hidden) {
    if (view) view.dispatch(view.state.tr.setMeta(hostKey, { states: states ?? {}, hidden: hidden ?? [] }));
  },

  insetData(id, value) { setInsetData(id, value); },

  insertInset(attrs) {
    if (!view) return false;
    const node = schema.nodes.inset.create(attrs);
    const at = insetSpot(view.state);
    const tr = at === null ? view.state.tr.replaceSelectionWith(node, false) : view.state.tr.insert(at, node);
    view.dispatch(tr.scrollIntoView());
    view.focus();
    return true;
  },

  // una tabella di risultati (dalla Rete) dove sta il cursore, annullabile come le altre; la
  // pagina della nota puo' non essere in primo piano, quindi niente fuoco
  insertRows(header, rows) {
    if (!view || readonly) return false;
    // nessuno ha messo il cursore in questa pagina: sta in cima perche' si e' appena aperta, e la
    // tabella finirebbe sopra a tutto. Va in fondo, dove si aggiunge
    if (!placed && view.state.selection.from <= 1) view.dispatch(view.state.tr.setSelection(TextSelection.atEnd(view.state.doc)));
    const done = insertFilledTable(view.state, view.dispatch, header, rows);
    view.dispatch(view.state.tr.scrollIntoView());
    return done;
  },

  cmd(name, arg) {
    if (!view || (readonly && !['find', 'findText', 'selectAll', 'copyHost', 'reveal'].includes(name))) return false;
    const done = commands[name]?.(arg);
    if (name !== 'find' && name !== 'findText' && name !== 'askLink') view.focus();
    return done !== false;
  },

  // `row`: la tastiera arriva da una pagina appena scelta nella barra laterale (vedi dropPicked)
  focus(row) { view?.focus(); picked = !!row; },

  /** La modalita' scrittura: il testo in una colonna comoda al centro. */
  writing(on) {
    document.documentElement.classList.toggle('dn-writing', !!on);
    return true;
  },

  /** La tastiera va altrove (la ricerca nei fogli): l'editor lascia il cursore. */
  blur() {
    view?.dom.blur();
    if (document.activeElement && document.activeElement !== document.body) document.activeElement.blur();
    return true;
  },

  /** La pagina torna in primo piano; fade: entra con una dissolvenza breve. */
  shown(fade = false) {
    pageArrive(fade);
    // il disegno di adesso e' sullo schermo (due fotogrammi): la finestra puo' mostrare la pagina
    requestAnimationFrame(() => requestAnimationFrame(() => send({ t: 'painted' })));
    return true;
  },

  /** La finestra nasconde la pagina (un'altra pagina in primo piano). */
  hidden() {
    pageAway();
    return true;
  },

  // un titolo dell'indice: la pagina scorre fin li', con un po' d'aria sopra
  heading(index) {
    if (!view) return false;
    let seen = -1;
    let target = null;
    view.state.doc.descendants((node, pos) => {
      if (target != null) return false;
      if (node.type === schema.nodes.heading && ++seen === index) target = pos;
      return true;
    });
    if (target == null) return false;
    view.dispatch(view.state.tr.setSelection(TextSelection.create(view.state.doc, target + 1)));
    const top = view.coordsAtPos(target + 1).top + window.scrollY - 60;
    window.scrollTo({ top: top < 120 ? 0 : top, behavior: 'smooth' });
    view.focus();
    return true;
  },

  // per i test: i messaggi che sarebbero andati alla finestra
  outbox() { return outbox.splice(0); },

  get view() { return view; },
};

create(schema.nodes.doc.create(null, schema.nodes.paragraph.create()));
send({ t: 'ready' });
