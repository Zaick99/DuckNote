// La mappa della rete dentro al WebView di DuckNote (WKWebView sul Mac, WebView2 su Windows).
// Tutto quello che la finestra chiede passa da window.dm (InvokeScript / ExecuteScriptAsync);
// tutto quello che la mappa dice alla finestra passa da send(): un messaggio JSON per volta.

import { h, icon, fill, typingIn, modKey, isMac, shortcut } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import { GRID, KIND, PORTED, mapVlans, boundsOf, centerOf, normalizeDoc, sizeOf, kindFromScan, freePort, portLabel, physical, linkAtPort, hostKey } from './model.js';
import { Store, snap } from './store.js';
import { Scene } from './scene.js';
import { Pointer } from './interact.js';
import { Popups } from '../common/popups.js';
import { kindPicker } from './picker.js';
import { Library, segments, toolButton, textButton } from './panels.js';
import { Inspector, fromNetwork } from './inspector.js';
import { Overview } from './overview.js';
import { PortTip } from './porttip.js';
import { arrange } from './layout.js';
import { mapPng, mapSvg, devicesTable, linksTable, fileName } from './exporter.js';
import { pressable, stop, pageAway, pageArrive } from '../common/motion.js';
import { send, takeOutbox, activity, windowKey, applyTheme } from '../common/bridge.js';

// ------------------------------------------------------------------ la pagina

const store = new Store();
const app = h('div', { class: 'dm-app' });
const popupLayer = h('div', { class: 'dm-popups' });
const toolbar = h('header', { class: 'dm-toolbar' });
const stage = h('div', { class: 'dm-stage' });
const canvas = h('div', { class: 'dm-canvas', tabindex: '-1' });
const sink = h('textarea', { class: 'dm-sink', 'aria-label': 'Mappa della rete', tabindex: '0', spellcheck: 'false', autocomplete: 'off' });
stage.append(canvas);
document.body.append(app, popupLayer, sink);

const scene = new Scene(canvas, store);
// il riquadro di una porta col mouse sopra (numero, stato, chi c'e' dall'altra parte, VLAN)
new PortTip(scene, store);
const popups = new Popups(popupLayer);

let mode = 'move';
let clip = null;
let pasteCount = 0;
// La mappa si apre da guardare: pulita, senza libreria ne' strumenti, coi riquadri delle reti e
// della legenda. «Modifica mappa» (o E) apre tutto il resto, «Fine» torna a guardare; una mappa
// vuota si apre gia' in modifica. damaged: la nota non si e' letta per intero e non si salva,
// la mappa si puo' solo guardare.
let editing = false;
let damaged = false;
// la finestra dice quando la pagina si vede: l'onda dell'apertura aspetta che si veda
let front = true;
let pendingEnter = false;

/** La tastiera alla mappa (e agli appunti): un campo nascosto, con un carattere selezionato. */
function focusSink() {
  if (document.activeElement !== sink) sink.focus({ preventScroll: true });
  sink.value = ' ';
  sink.select();
}

const pointer = new Pointer(scene, store, {
  mode: () => mode,
  focusSink,
  closePopups: () => popups.close(),
  kindPicker: (x, y, choose, title) => kindPicker(popups, x, y, choose, title),
  contextMenu: (x, y, hit, world) => contextMenu(x, y, hit, world),
  inspect: (field) => inspector.focus(field),
  changedView: () => viewChanged(),
  hint: (text, tone) => hint(text, tone),
  zoneDrawn: (rect, at) => zoneDrawn(rect, at),
});

// ------------------------------------------------------------------ barra in alto

const libraryToggle = toolButton(uiIcons.library, 'Mostra o nascondi la libreria', () => (app.classList.contains('narrow') ? openLibrary(!app.classList.contains('library-open')) : setLibrary(app.classList.contains('no-library'))));
// in vista le mappe della nota sono schede, come in Vantage; in modifica il menu col nome
const mapTabs = h('nav', { class: 'dm-map-tabs', 'aria-label': 'Le mappe della nota' });
const mapButton = h('button', { class: 'dm-tool wide dm-map-button dm-press', type: 'button', title: 'Le mappe della nota' },
  icon(uiIcons.map, 15), h('span', { class: 'dm-map-name' }), icon(uiIcons.down, 12));
mapButton.addEventListener('click', () => (popups.current?.anchor === mapButton ? popups.close() : mapMenu()));

const modes = segments([
  { id: 'move', label: 'Sposta', icon: uiIcons.pointer, title: 'Seleziona e sposta (V)' },
  { id: 'connect', label: 'Collega', icon: uiIcons.link, title: 'Tira un cavo da un apparato all\'altro (C)' },
], (value) => setMode(value));

// lo strumento Zona: premuto, il prossimo trascinamento sulla mappa disegna una zona; finita
// la zona si spegne, per un'altra si ripreme (gli apparati scelti si raggruppano dal menu)
const zoneButton = textButton(uiIcons.zone, 'Zona', 'Disegna una zona: premi e trascina sulla mappa (Z). Una alla volta', () => setMode(mode === 'zone' ? 'move' : 'zone'), { 'aria-pressed': 'false' });
const undoButton = toolButton(uiIcons.undo, `Annulla (${shortcut('Z')})`, () => undo());
const redoButton = toolButton(uiIcons.redo, `Ripeti (${isMac() ? '⇧⌘Z' : 'Ctrl+Y'})`, () => redo());
const vlanButton = textButton(null, 'VLAN', 'Mostra solo una VLAN', () => (popups.current?.anchor === vlanButton ? popups.close() : vlanMenu()));
vlanButton.dataset.menuAlign = 'right';
const search = h('input', {
  class: 'dm-field dm-search', type: 'search', placeholder: 'Cerca', spellcheck: 'false', 'aria-label': 'Cerca un apparato',
  role: 'combobox', 'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': 'dm-search-results',
});
// i risultati della ricerca: nome, stato e indirizzo, da scorrere con le frecce (e per chi usa un
// lettore di schermo l'elenco degli apparati che il disegno non sa dire)
const searchResults = h('div', { class: 'dm-search-results', id: 'dm-search-results', role: 'listbox', 'aria-label': 'Apparati trovati', hidden: true });
const searchBox = h('label', { class: 'dm-search-box' }, icon(uiIcons.search, 13), search, searchResults);
// quello che si dice a chi non vede la mappa: l'apparato raggiunto, il ritorno alla vista intera
const spoken = h('div', { class: 'dm-sr', 'aria-live': 'polite', role: 'status' });
document.body.append(spoken);
const layoutButton = textButton(uiIcons.layout, 'Disponi', 'Mette in ordine la mappa: dall\'alto (Internet) verso il basso (gli apparati finali)', () => arrangeNow());
const exportButton = textButton(uiIcons.export, 'Esporta', 'Immagine, disegno o inventario', () => (popups.current?.anchor === exportButton ? popups.close() : exportMenu()));
exportButton.dataset.menuAlign = 'right';
const readonlyChip = h('span', { class: 'dm-chip tone-Orange', hidden: true }, 'Sola lettura');
const editButton = h('button', { class: 'dm-button small primary dm-press dm-edit-toggle', type: 'button', onclick: () => setEditing(!editing) });

// in vista restano la mappa, la ricerca, il filtro VLAN e l'esportazione
const editOnly = (el) => {
  el.classList.add('dm-edit-only');
  return el;
};
mapButton.classList.add('dm-edit-only');
toolbar.append(
  editOnly(libraryToggle), mapTabs, mapButton, editOnly(h('span', { class: 'dm-sep' })),
  editOnly(modes.el), editOnly(zoneButton), editOnly(h('span', { class: 'dm-sep' })),
  editOnly(undoButton), editOnly(redoButton), readonlyChip,
  h('span', { class: 'dm-spacer' }),
  vlanButton, searchBox, editOnly(layoutButton), exportButton, editButton);

// ------------------------------------------------------------------ libreria, scheda, zoom

const library = new Library(store, canvas, {
  addKind: (kind, x, y) => addKind(kind, x, y),
  addHost: (host, x, y) => addHost(host, x, y),
  addAll: (hosts) => addHosts(hosts ?? store.hosts),
  reveal: (id) => reveal(id),
  openNetwork: () => send({ t: 'network' }),
  vlan: () => scene.filter.vlan,
  pickVlan: (id) => setVlan(id),
}, popups);

const inspector = new Inspector(store, {
  popups,
  focusMap: focusSink,
  check: (host) => send({ t: 'check', host }),
  reveal: (host) => send({ t: 'reveal', host }),
  open: (host, kind, label) => send({ t: 'open', host, kind, label }),
  // l'indirizzo pubblico di un apparato esposto: l'app lo ricontrolla (solo http e https) e lo apre
  openUrl: (href) => send({ t: 'url', href }),
  autofill: (id) => autofill(id),
  scan: (range) => send({ t: 'scan', range }),
  duplicate: () => duplicate(),
  remove: () => removeSelection(),
  align: (how) => align(how),
  spread: (axis) => spread(axis),
  arrange: () => arrangeNow(true),
  zoneAround: () => addZone(),
  connectSelected: () => connectSelected(),
  connectTo: (a, b) => connectNodes(a, b),
  connectMany: (ids, target) => connectMany(ids, target),
  show: (id) => reveal(id),
  addHosts: (list) => addHosts(list),
  remind: (node) => {
    if (node) send({ t: 'remind', map: store.map.id, node: node.id, name: node.name, host: node.host });
  },
});

const zoomLabel = h('button', { class: 'dm-zoom-value', type: 'button', title: 'Zoom al 100%', onclick: () => zoomTo(1) });
const zoom = h('div', { class: 'dm-zoom' },
  toolButton(uiIcons.minus, `Riduci (${shortcut('-')})`, () => zoomBy(1 / 1.25)),
  zoomLabel,
  toolButton(uiIcons.add, `Ingrandisci (${shortcut('+')})`, () => zoomBy(1.25)),
  textButton(null, 'Adatta', `Adatta alla finestra (${shortcut('0')})`, () => fitAll(), { class: 'dm-tool wide dm-press dm-fit' }));

const statusLine = h('div', { class: 'dm-statusline' });

const emptyAdd = h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: () => addHosts(store.hosts) });
const emptyScan = h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => send({ t: 'network' }) }, icon(uiIcons.network, 14), h('span', {}, 'Analizza la rete'));
const empty = h('div', { class: 'dm-empty', hidden: true },
  h('div', { class: 'dm-empty-art' }),
  h('div', { class: 'dm-empty-title' }, 'Disegna la tua rete'),
  h('div', { class: 'dm-empty-text' }, 'Trascina un apparato dalla libreria, oppure parti dagli host che DuckNote ha già trovato. Per collegare due apparati tira un cavo dal bordo dell\'uno all\'altro.'),
  h('div', { class: 'dm-empty-buttons' }, emptyAdd, emptyScan));

const overview = new Overview(store, {
  vlan: () => scene.filter.vlan,
  pickVlan: (id) => setVlan(id),
  frameZone: (zone) => scene.frameRect(zone, { maxZoom: 1.15, right: covered() }),
  stateOf: (node) => store.stateOf(node),
});

/** Quanto della tela coprono a destra i riquadri delle reti e della legenda (in vista). */
function covered() {
  return !editing && !overview.el.hidden && !app.classList.contains('inspecting') ? overview.el.getBoundingClientRect().width + 24 : 0;
}

stage.append(empty, overview.el, inspector.el, zoom, statusLine);
app.append(toolbar, h('div', { class: 'dm-main' }, library.el, stage));
pressable(document.body);

// ------------------------------------------------------------------ chi ascolta

let saveTimer = 0;
function scheduleSave() {
  clearTimeout(saveTimer);
  saveTimer = setTimeout(flush, 350);
}

function flush() {
  clearTimeout(saveTimer);
  saveTimer = 0;
  rememberView();
  send({ t: 'changed', doc: store.doc });
}

function rememberView() {
  const { x, y, k } = scene.view;
  store.map.view = { x: Math.round(x), y: Math.round(y), k: Math.round(k * 1000) / 1000 };
}

let viewTimer = 0;
function viewChanged() {
  // la vista si ricorda col prossimo salvataggio: scorrere da sola non riscrive la nota
  clearTimeout(viewTimer);
  viewTimer = setTimeout(rememberView, 400);
}

scene.onView((view) => {
  zoomLabel.textContent = `${Math.round(view.k * 100)}%`;
});

store.on((what) => {
  if (what === 'map') {
    scene.invalidate();
    scheduleSave();
    showChrome();
  } else if (what === 'select') {
    scene.invalidate();
  } else if (what === 'hosts') {
    scene.invalidate();
    fillPending();
  } else if (what === 'doc') {
    showChrome();
  }
  // la scheda di un apparato si apre a destra, dove stanno i riquadri: per il tempo che serve li copre
  app.classList.toggle('inspecting', store.sel.size > 0);
  inspector.refresh(what);
  if (what !== 'select') {
    library.renderHosts();
    library.renderVlans();
    overview.render();
  } else showStatus();
});

function showChrome() {
  const map = store.map;
  mapButton.querySelector('.dm-map-name').textContent = map.name;
  showTabs();
  undoButton.disabled = !store.canUndo;
  redoButton.disabled = !store.canRedo;
  const vlans = vlanList();
  vlanButton.hidden = vlans.length === 0;
  if (scene.filter.vlan != null && !vlans.includes(scene.filter.vlan)) setVlan(null);
  readonlyChip.hidden = !damaged;
  for (const el of [zoneButton, layoutButton]) el.disabled = store.readonly;
  modes.el.classList.toggle('disabled', store.readonly);
  fill(editButton, icon(editing ? uiIcons.check : uiIcons.pen, 13), h('span', {}, editing ? 'Fine' : 'Modifica mappa'));
  editButton.disabled = damaged;
  editButton.title = damaged
    ? 'La nota non si è letta per intero: la mappa si può solo guardare'
    : editing ? 'Torna a guardare la mappa (E)' : 'Sposta, collega, aggiungi apparati e zone (E)';
  showEmpty();
  showStatus();
}

/** Le schede delle mappe (in vista): una per mappa, poi "Nuova mappa" e il menu delle altre azioni. */
function showTabs() {
  const maps = store.doc.maps;
  const current = store.map.id;
  fill(mapTabs,
    ...maps.map((item) => h('button', {
      class: `dm-map-tab${item.id === current ? ' on' : ''}`,
      type: 'button',
      title: item.id === current ? 'La mappa aperta' : `Apri «${item.name}»`,
      onclick: () => {
        if (item.id !== store.map.id) switchMap(item.id);
      },
      oncontextmenu: (event) => {
        event.preventDefault();
        if (item.id !== store.map.id) switchMap(item.id);
        mapMenu(event.currentTarget);
      },
    }, item.name)),
    damaged ? null : h('button', { class: 'dm-map-tab add', type: 'button', title: 'Una mappa nuova nella nota', onclick: () => editThen(newMap) }, '+ Nuova mappa'));
}

/** Vista o modifica: in vista niente si sposta e niente si scrive, la scheda mostra e basta. */
function setEditing(on) {
  const next = !!on && !damaged;
  if (next === editing && store.readonly === (damaged || !next)) return;
  editing = next;
  store.readonly = damaged || !editing;
  if (!editing) {
    pointer.cancel();
    popups.close();
    setMode('move');
  }
  app.classList.toggle('viewing', !editing);
  if (editing) toolbar.append(editButton);
  else zoom.append(editButton);
  showChrome();
  inspector.refresh('doc');
  overview.render();
  scene.invalidate();
}

function showEmpty() {
  const blank = store.map.nodes.length === 0 && store.map.zones.length === 0;
  const count = store.hosts.length;
  fill(emptyAdd, icon(uiIcons.add, 14), h('span', {}, count === 1 ? 'Aggiungi l\'host trovato' : `Aggiungi i ${count} host trovati`));
  emptyAdd.hidden = count === 0 || damaged;
  emptyScan.hidden = count > 0;
  empty.hidden = !blank;
}

// un avviso che passa, in fondo a destra (una porta gia' occupata, un cavo spostato)
let passing = null;
let passingTimer = 0;
function hint(text, tone = 'ok') {
  passing = { text, tone };
  clearTimeout(passingTimer);
  passingTimer = setTimeout(() => {
    passing = null;
    showStatus();
  }, 3600);
  showStatus();
}

function showStatus() {
  const map = store.map;
  const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
  const parts = [plural(map.nodes.length, 'apparato', 'apparati'), plural(map.links.length, 'cavo', 'cavi')];
  if (map.zones.length) parts.push(plural(map.zones.length, 'zona', 'zone'));
  const down = map.nodes.filter((node) => store.stateOf(node) === 'down').length;
  const sel = store.sel.size;
  fill(statusLine, 
    h('span', {}, parts.join(' · ')),
    down ? h('span', { class: 'dm-status-down' }, h('span', { class: 'dm-dot st-down' }), plural(down, 'spento', 'spenti')) : null,
    sel > 1 ? h('span', {}, `${sel} selezionati`) : null,
    mode === 'connect' ? h('span', { class: 'dm-status-hint' }, 'Trascina da un apparato all\'altro per collegarli. Esc per tornare a Sposta.') : null,
    mode === 'zone' ? h('span', { class: 'dm-status-hint' }, 'Trascina sulla mappa per disegnare la zona. Esc per annullare.') : null,
    passing ? h('span', { class: `dm-status-pass ${passing.tone}` }, passing.text) : null);
}

// ------------------------------------------------------------------ modi, libreria, zoom

function setMode(value) {
  mode = !store.readonly && (value === 'connect' || value === 'zone') ? value : 'move';
  modes.set(mode === 'connect' ? 'connect' : 'move');
  app.classList.toggle('connecting', mode === 'connect');
  app.classList.toggle('zoning', mode === 'zone');
  zoneButton.classList.toggle('on', mode === 'zone');
  zoneButton.setAttribute('aria-pressed', String(mode === 'zone'));
  showStatus();
}

/**
 * Lo strumento Zona ha finito: la zona disegnata (un clic senza trascinare ne mette una di misura
 * normale li') col nome da scrivere, e lo strumento si spegne.
 */
function zoneDrawn(rect, at) {
  setMode('move');
  if (store.readonly) return;
  const box = rect && rect.w >= 60 && rect.h >= 40 ? rect : { x: at.x - 210, y: at.y - 130, w: 420, h: 260 };
  const zone = store.addZone(box);
  if (!zone) return;
  store.select([zone.id]);
  inspector.focus('name');
}

function setLibrary(shown) {
  app.classList.toggle('no-library', !shown);
  libraryToggle.classList.toggle('on', shown);
  try {
    localStorage.setItem('dm-library', shown ? '1' : '0');
  } catch { /* senza memoria del browser: si ricomincia con la libreria aperta */ }
}

// lo zoom dei pulsanti tiene fermo il centro della parte di tela che si vede: in vista, a destra
// ci sono i riquadri delle reti e della legenda
function zoomBy(factor) {
  const { left, top, w, h: height } = scene.size;
  scene.zoomAt(left + (w - covered()) / 2, top + height / 2, factor);
  viewChanged();
}

function zoomTo(k) {
  const { w, h: height } = scene.size;
  const free = w - covered();
  const middle = scene.toWorld(scene.size.left + free / 2, scene.size.top + height / 2);
  scene.animateTo(free / 2 - middle.x * k, height / 2 - middle.y * k, k);
  viewChanged();
}

function fitAll(animate = true) {
  const box = boundsOf(store.map);
  // in vista i riquadri delle reti e della legenda stanno a destra: la mappa si inquadra accanto
  if (box) scene.frameRect(box, { animate, right: covered() });
  else {
    const { w, h: height } = scene.size;
    scene.setView(w / 2, height / 3, 1);
  }
  viewChanged();
}

/**
 * Mostra la mappa com'era: la vista salvata, oppure tutto inquadrato. Una pagina nascosta non
 * ha ancora misure: l'inquadratura aspetta che la tela ne abbia.
 */
let needsFit = false;
function showMap() {
  stop(scene, 'view');
  if (!editing && !damaged && store.map.nodes.length === 0 && store.map.zones.length === 0) setEditing(true);
  scene.forget();
  scene.render();
  const view = store.map.view;
  needsFit = false;
  if (view) scene.setView(view.x, view.y, view.k);
  else if (scene.size.w < 10 || scene.size.h < 10) needsFit = true;
  else fitAll(false);
  if (front) scene.enter();
  else pendingEnter = true;
}

new ResizeObserver(() => {
  if (needsFit && scene.size.w >= 10 && scene.size.h >= 10) {
    needsFit = false;
    fitAll(false);
  }
}).observe(canvas);

// ------------------------------------------------------------------ aggiungere

/** Dove posare un apparato del tipo dato: il punto lasciato, oppure il centro della vista (a scalare se occupato). */
function spot(clientX, clientY, kind) {
  const size = sizeOf({ kind });
  if (clientX != null) {
    const at = scene.toWorld(clientX, clientY);
    return { x: at.x - size.w / 2, y: at.y - size.h / 2 };
  }
  const middle = scene.middle();
  let x = snap(middle.x - size.w / 2);
  let y = snap(middle.y - size.h / 2);
  while (store.map.nodes.some((node) => Math.abs(node.x - x) < 12 && Math.abs(node.y - y) < 12)) {
    x += 24;
    y += 24;
  }
  return { x, y };
}

function added(node) {
  if (!node) return;
  scene.pulse.add(node.id);
  store.select([node.id]);
  focusSink();
}

function addKind(kind, clientX, clientY) {
  const at = spot(clientX, clientY, kind);
  added(store.addNode(kind, at.x, at.y));
}

function addHost(host, clientX, clientY) {
  const at = spot(clientX, clientY, kindFromScan(host));
  added(store.nodeFromHost(host, at.x, at.y));
}

function addHosts(list) {
  if (!editing) setEditing(true);
  const ids = store.addHosts(list, scene.middle());
  if (ids.length === 0) return;
  for (const id of ids) scene.pulse.add(id);
  scene.render();
  const box = boundsOf(store.map);
  if (box) scene.frameRect(box);
}

function addZone() {
  if (store.readonly) return;
  const nodes = store.selected('node').map((node) => node.id);
  let zone;
  if (nodes.length) zone = store.zoneAround(nodes);
  else {
    const middle = scene.middle();
    zone = store.addZone({ x: middle.x - 210, y: middle.y - 130, w: 420, h: 260 });
  }
  if (zone) {
    store.select([zone.id]);
    inspector.focus('name');
  }
}

/**
 * Un cavo fra due apparati scelti dalla scheda («Collega a…»), senza trascinare: un cavo vero
 * va sulle prime porte libere dei due, se ne hanno; il Wi-Fi e la VPN non hanno prese.
 */
function connectNodes(a, b) {
  const map = store.map;
  const from = store.node(a);
  const to = store.node(b);
  if (!from || !to) return;
  const wired = physical({ kind: store.kindBetween(from, to) });
  const ends = [from, to].map((node) => {
    if (!wired || !PORTED.has(node.kind) || !(node.ports || node.sfp)) return '';
    const port = freePort(map, node, 'rj45');
    return port ? portLabel(map, node, port.kind, port.n) : '';
  });
  const link = store.addLink(a, b, { pa: ends[0], pb: ends[1] });
  if (!link) return;
  store.cut();
  store.select([link.id]);
  const said = (node, port) => `${node.name || 'un apparato'}${port ? ` (porta ${port})` : ''}`;
  hint(`Collegati: ${said(from, ends[0])} e ${said(to, ends[1])}.`, 'ok');
}

/**
 * «Collega tutti a…»: gli apparati scelti tutti verso uno (uno switch, di solito), in un passo
 * solo di Annulla. Le porte dello switch vanno in ordine, da sinistra a destra come stanno gli
 * apparati sulla mappa; chi e' gia' collegato a lui resta com'e'.
 */
function connectMany(ids, target) {
  const map = store.map;
  const hub = store.node(target);
  if (!hub) return;
  const linked = (node) => map.links.some((l) => (l.a === node.id && l.b === hub.id) || (l.b === node.id && l.a === hub.id));
  const sources = ids.map((id) => store.node(id))
    .filter((node) => node && node.id !== hub.id && !linked(node))
    .sort((p, q) => centerOf(p).x - centerOf(q).x || centerOf(p).y - centerOf(q).y);
  const ported = (node) => PORTED.has(node.kind) && (node.ports || node.sfp);
  const taken = new Set();
  const nextHubPort = () => {
    if (!ported(hub)) return '';
    for (let n = 1; n <= hub.ports; n++) {
      if (taken.has(n) || linkAtPort(map, hub.id, 'rj45', n)) continue;
      taken.add(n);
      return portLabel(map, hub, 'rj45', n);
    }
    return '';
  };
  const list = sources.map((node) => {
    const wired = physical({ kind: store.kindBetween(node, hub) });
    const own = wired && ported(node) ? freePort(map, node, 'rj45') : null;
    return { a: node.id, b: hub.id, extra: { pa: own ? portLabel(map, node, own.kind, own.n) : '', pb: wired ? nextHubPort() : '' } };
  });
  const links = store.addLinks(list);
  if (links.length === 0) {
    hint('Sono già tutti collegati a lui.', 'ok');
    return;
  }
  store.cut();
  store.select(links.map((link) => link.id));
  const ports = links.map((link) => link.pb).filter(Boolean);
  const many = links.length === 1 ? '1 apparato collegato' : `${links.length} apparati collegati`;
  hint(`${many} a ${hub.name || 'un apparato'}${ports.length ? ` (${ports.length === 1 ? `porta ${ports[0]}` : `porte ${ports[0]}–${ports[ports.length - 1]}`})` : ''}.`, 'ok');
}

// ------------------------------------------------------------------ completare dall'indirizzo

/**
 * Scritto l'indirizzo di un apparato, quello che la rete sa (MAC, marca e modello, tipo, sistema,
 * nome) entra da solo nei campi vuoti, mai sopra a quello scritto a mano. Se la rete non lo
 * conosce ancora, l'app lo controlla e i campi si riempiono quando arriva la risposta (entro
 * due minuti; la MAC a volte arriva una tornata dopo il ping).
 */
const pendingFill = new Map();

function autofill(id) {
  const node = store.node(id);
  if (!node?.host || store.readonly) return;
  const known = store.hostOf(node);
  if (known && (fillFrom(node, known) || known.mac)) return;
  pendingFill.set(id, { host: hostKey(node.host), until: Date.now() + 120000 });
  send({ t: 'check', host: node.host });
}

function fillFrom(node, host) {
  const more = fromNetwork(node, host);
  if (!more) return false;
  store.update(node.id, more.patch);
  store.cut();
  hint(`${node.name || 'Apparato'}: dalla rete ${more.said.join(', ')}.`, 'ok');
  return true;
}

function fillPending() {
  for (const [id, wait] of pendingFill) {
    const node = store.node(id);
    if (!node || hostKey(node.host) !== wait.host || Date.now() > wait.until || store.readonly) {
      pendingFill.delete(id);
      continue;
    }
    const known = store.hostOf(node);
    if (!known) continue;
    fillFrom(node, known);
    // si smette di aspettare quando si sa la MAC, o l'host ha risposto (o no) senza dirla
    if (known.mac || known.state === 'down' || (known.state === 'up' && known.type)) pendingFill.delete(id);
  }
}

function connectSelected() {
  const nodes = store.selected('node');
  if (nodes.length !== 2) return;
  const link = store.addLink(nodes[0].id, nodes[1].id);
  if (link) store.select([link.id]);
}

function reveal(id) {
  const item = store.find(id);
  if (!item) return;
  store.select([id]);
  scene.centerOn(store.typeOf(id) === 'node' ? centerOf(item) : { x: item.x + item.w / 2, y: item.y + item.h / 2 });
  viewChanged();
}

// ------------------------------------------------------------------ modificare

function removeSelection() {
  if (store.readonly || store.sel.size === 0) return;
  store.remove();
  focusSink();
}

function duplicate() {
  const fragment = store.fragment();
  if (!fragment || store.readonly) return;
  store.paste(fragment, 24, 24);
}

function undo() {
  if (store.undo()) focusSink();
}

function redo() {
  if (store.redo()) focusSink();
}

function align(how) {
  const nodes = store.selected('node');
  if (nodes.length < 2 || !store.begin()) return;
  const xs = nodes.map((n) => n.x);
  const ys = nodes.map((n) => n.y);
  const left = Math.min(...xs);
  const right = Math.max(...xs);
  const top = Math.min(...ys);
  const bottom = Math.max(...ys);
  const positions = new Map();
  for (const node of nodes) {
    const p = { x: node.x, y: node.y };
    if (how === 'left') p.x = left;
    if (how === 'right') p.x = right;
    if (how === 'center') p.x = snap((left + right) / 2);
    if (how === 'top') p.y = top;
    if (how === 'bottom') p.y = bottom;
    if (how === 'middle') p.y = snap((top + bottom) / 2);
    positions.set(node.id, p);
  }
  store.moveTo(positions);
  store.cut();
}

function spread(axis) {
  const nodes = store.selected('node').sort((a, b) => a[axis] - b[axis]);
  if (nodes.length < 3 || !store.begin()) return;
  const first = nodes[0][axis];
  const step = (nodes[nodes.length - 1][axis] - first) / (nodes.length - 1);
  const positions = new Map();
  nodes.forEach((node, index) => positions.set(node.id, { ...node, [axis]: snap(first + step * index) }));
  store.moveTo(positions);
  store.cut();
}

/** Disponi: tutta la mappa, o solo gli apparati selezionati (restano dov'erano, in ordine). */
function arrangeNow(selectionOnly = false) {
  if (store.readonly) return;
  const map = store.map;
  const chosen = store.selected('node').map((node) => node.id);
  const only = selectionOnly || chosen.length >= 2 ? new Set(chosen) : null;
  const positions = arrange(map, only);
  if (!positions || !store.begin()) return;
  // disposti gli apparati, i cavi che toccano tornano al percorso automatico
  for (const link of map.links) if (link.points?.length && (positions.has(link.a) || positions.has(link.b))) link.points = [];

  // le zone seguono i loro apparati: la zona si rifa' attorno a dove sono andati
  const zones = map.zones.map((zone) => ({ zone, members: map.nodes.filter((n) => positions.has(n.id) && centerOf(n).x >= zone.x && centerOf(n).x <= zone.x + zone.w && centerOf(n).y >= zone.y && centerOf(n).y <= zone.y + zone.h).map((n) => n.id) }));

  let dx = 0;
  let dy = 0;
  const before = boundsOf(map, only ?? new Set(map.nodes.map((n) => n.id)));
  const xs = [...positions.values()].map((p) => p.x);
  const ys = [...positions.values()].map((p) => p.y);
  if (before) {
    dx = snap(before.x - Math.min(...xs));
    dy = snap(before.y - Math.min(...ys));
  }
  const moved = new Map();
  for (const [id, p] of positions) moved.set(id, { x: snap(p.x + dx), y: snap(p.y + dy) });
  store.moveTo(moved);
  for (const { zone, members } of zones) {
    if (members.length === 0) continue;
    const box = boundsOf(map, new Set(members));
    Object.assign(zone, { x: box.x - 32, y: box.y - 56, w: box.w + 64, h: box.h + 88 });
  }
  map.zones.sort((p, q) => q.w * q.h - p.w * p.h);
  store.emit('map');
  store.cut();
  const box = boundsOf(map, only);
  if (box) scene.frameRect(box);
}

// ------------------------------------------------------------------ appunti

function copy(cut = false) {
  const fragment = store.fragment();
  if (!fragment) return null;
  clip = fragment;
  pasteCount = 0;
  if (cut) store.remove();
  return JSON.stringify(fragment);
}

/** Incolla: un pezzo di mappa copiato, oppure un elenco di indirizzi (uno per apparato). */
function pasteText(textValue) {
  if (store.readonly) return;
  let fragment = null;
  try {
    const parsed = JSON.parse(textValue);
    if (parsed?.ducknoteMap === 1) fragment = parsed;
  } catch { /* testo semplice */ }
  if (!fragment && clip && !textValue) fragment = clip;
  if (fragment) {
    pasteFragment(fragment);
    return;
  }
  const hosts = [...new Set((textValue.match(/\b(?:\d{1,3}\.){3}\d{1,3}\b|\b(?:[a-z0-9-]+\.)+[a-z]{2,}\b/gi) ?? []).map((v) => v.toLowerCase()))].slice(0, 200);
  if (hosts.length === 0) return;
  addHosts(hosts.map((host) => store.hosts.find((h2) => [h2.key, h2.ip, h2.name].some((v) => String(v ?? '').toLowerCase() === host)) ?? { key: host, ip: /^\d/.test(host) ? host : '', name: '' }));
}

function pasteFragment(fragment) {
  const box = boundsOf({ nodes: fragment.nodes ?? [], zones: fragment.zones ?? [] });
  if (!box) return;
  pasteCount++;
  const view = scene.middle();
  const visible = scene.toScreen(box.x, box.y);
  const { left, top, w, h: height } = scene.size;
  const onScreen = visible.x > left && visible.y > top && visible.x < left + w - 40 && visible.y < top + height - 40;
  const dx = onScreen ? 24 * pasteCount : snap(view.x - box.x - box.w / 2);
  const dy = onScreen ? 24 * pasteCount : snap(view.y - box.y - box.h / 2);
  store.paste(fragment, dx, dy);
}

document.addEventListener('copy', (event) => {
  if (typingIn(event.target)) return;
  const textValue = copy();
  if (textValue == null) return;
  event.preventDefault();
  event.clipboardData?.setData('text/plain', textValue);
});

document.addEventListener('cut', (event) => {
  if (typingIn(event.target) || store.readonly) return;
  const textValue = copy(true);
  if (textValue == null) return;
  event.preventDefault();
  event.clipboardData?.setData('text/plain', textValue);
});

document.addEventListener('paste', (event) => {
  if (typingIn(event.target)) return;
  event.preventDefault();
  pasteText(event.clipboardData?.getData('text/plain') ?? '');
  focusSink();
});

// ------------------------------------------------------------------ tastiera

let space = false;
let lastEdit = { action: '', at: 0 };

document.addEventListener('keydown', (event) => {
  activity();
  if (windowKey(event)) return;
  if (popups.isOpen) return;
  const mod = modKey(event);

  if (mod && !event.shiftKey && (event.key === 'f' || event.key === 'F')) {
    event.preventDefault();
    search.focus();
    search.select();
    return;
  }
  if (typingIn(event.target)) return;

  const key = event.key;
  const handled = (action) => {
    event.preventDefault();
    lastEdit = { action, at: Date.now() };
  };
  if (mod && (key === 'z' || key === 'Z')) {
    handled(event.shiftKey ? 'redo' : 'undo');
    if (event.shiftKey) redo();
    else undo();
  } else if (mod && (key === 'y' || key === 'Y') && !isMac()) {
    handled('redo');
    redo();
  } else if (mod && (key === 'a' || key === 'A')) {
    handled('selectAll');
    store.selectAll();
  } else if (mod && (key === 'd' || key === 'D')) {
    event.preventDefault();
    duplicate();
  } else if (mod && (key === '0' || key === ')')) {
    event.preventDefault();
    fitAll();
  } else if (mod && (key === '+' || key === '=')) {
    event.preventDefault();
    zoomBy(1.25);
  } else if (mod && (key === '-' || key === '_')) {
    event.preventDefault();
    zoomBy(1 / 1.25);
  } else if (mod) {
    // Cmd/Ctrl+C, X, V: li fa il sistema (sul Mac passando dal menu Modifica), qui arrivano
    // come eventi degli appunti
  } else if (key === 'Delete' || key === 'Backspace') {
    event.preventDefault();
    removeSelection();
  } else if (key === 'Escape') {
    if (mode === 'connect' || mode === 'zone') setMode('move');
    else if (scene.filter.text || scene.filter.vlan != null) clearFilters();
    else store.deselect();
  } else if (key.startsWith('Arrow')) {
    event.preventDefault();
    const step = event.shiftKey ? GRID * 2 : 1;
    store.nudge(key === 'ArrowLeft' ? -step : key === 'ArrowRight' ? step : 0, key === 'ArrowUp' ? -step : key === 'ArrowDown' ? step : 0);
  } else if (key === 'F2' || key === 'Enter') {
    if (store.sel.size === 1) {
      event.preventDefault();
      inspector.focus(store.typeOf([...store.sel][0]) === 'link' ? 'pa' : 'name');
    }
  } else if (key === ' ' && !event.repeat) {
    event.preventDefault();
    space = true;
    pointer.space = true;
    canvas.classList.add('grab');
  } else if (!event.altKey && !event.repeat) {
    // la lettera non deve finire nel campo che il comando apre (Z apre il nome della zona)
    const lower = key.toLowerCase();
    const run = { v: () => setMode('move'), c: () => setMode(mode === 'connect' ? 'move' : 'connect'), z: () => setMode(mode === 'zone' ? 'move' : 'zone'), e: () => setEditing(!editing), '+': () => zoomBy(1.25), '=': () => zoomBy(1.25), '-': () => zoomBy(1 / 1.25) }[lower];
    if (run) {
      event.preventDefault();
      run();
    }
  }
});

document.addEventListener('keyup', (event) => {
  if (event.key === ' ' && space) {
    space = false;
    pointer.space = false;
    canvas.classList.remove('grab');
  }
});

window.addEventListener('pointerdown', activity, true);
sink.addEventListener('input', () => {
  // quello che si scrive nel campo nascosto non resta: e' solo il fuoco della mappa
  sink.value = ' ';
  sink.select();
});

// ------------------------------------------------------------------ cercare e filtrare

function clearFilters() {
  search.value = '';
  scene.filter.text = '';
  setVlan(null);
  scene.invalidate();
}

let hits = [];
let hitIndex = -1;

const STATE_WORDS = { up: 'attivo', down: 'spento', wait: 'da verificare', unknown: 'mai controllato' };

/** "Switch core · attivo · 192.168.10.2": quello che si legge di un apparato. */
function describe(node) {
  return [node.name || KIND[node.kind]?.label || 'Apparato', STATE_WORDS[store.stateOf(node)] ?? '', node.host].filter(Boolean).join(' · ');
}

function say(text) {
  spoken.textContent = '';
  // un attimo dopo: lo stesso testo due volte di fila si legge di nuovo
  setTimeout(() => { spoken.textContent = text; }, 30);
}

function showResults() {
  const lit = scene.litSet(store.map);
  hits = lit && search.value.trim() ? store.map.nodes.filter((node) => lit.has(node.id)).slice(0, 50) : [];
  hitIndex = Math.min(hitIndex, hits.length - 1);
  const open = hits.length > 0 && document.activeElement === search;
  searchResults.hidden = !open;
  search.setAttribute('aria-expanded', String(open));
  fill(searchResults, hits.map((node, i) => h('div', {
    class: `dm-search-hit${i === hitIndex ? ' on' : ''}`, role: 'option', id: `dm-hit-${i}`, 'aria-selected': String(i === hitIndex),
    onpointerdown: (event) => { event.preventDefault(); hitIndex = i; goToHit(); },
  }, describe(node))));
  if (hitIndex >= 0) search.setAttribute('aria-activedescendant', `dm-hit-${hitIndex}`);
  else search.removeAttribute('aria-activedescendant');
}

function goToHit() {
  if (hitIndex < 0 || !hits[hitIndex]) return;
  reveal(hits[hitIndex].id);
  say(`${describe(hits[hitIndex])}. ${hitIndex + 1} di ${hits.length}. Esc due volte torna alla mappa intera.`);
  showResults();
}

search.addEventListener('input', () => {
  scene.filter.text = search.value;
  hits = [];
  hitIndex = -1;
  scene.invalidate();
  showResults();
  if (search.value.trim()) say(hits.length ? `${hits.length === 1 ? '1 apparato' : `${hits.length} apparati`}: frecce per scorrerli, Invio per andarci.` : 'Nessun apparato.');
});
search.addEventListener('focus', () => showResults());
search.addEventListener('blur', () => { searchResults.hidden = true; search.setAttribute('aria-expanded', 'false'); });
search.addEventListener('keydown', (event) => {
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    if (!hits.length) return;
    event.preventDefault();
    hitIndex = (hitIndex + (event.key === 'ArrowUp' ? -1 : 1) + hits.length) % hits.length;
    showResults();
    say(describe(hits[hitIndex]));
  } else if (event.key === 'Enter') {
    event.preventDefault();
    if (!hits.length) showResults();
    if (!hits.length) return;
    hitIndex = hitIndex < 0 ? 0 : event.shiftKey ? (hitIndex - 1 + hits.length) % hits.length : hitIndex;
    goToHit();
    if (!event.shiftKey) hitIndex = (hitIndex + 1) % hits.length;
  } else if (event.key === 'Escape') {
    event.preventDefault();
    if (!searchResults.hidden) {
      searchResults.hidden = true;
      search.setAttribute('aria-expanded', 'false');
      return;
    }
    // la seconda volta: niente filtri, la mappa intera, il fuoco alla mappa
    clearFilters();
    fitAll();
    say('Mappa intera.');
    focusSink();
  }
});

/** Le VLAN della mappa: quelle create nella scheda VLAN e quelle che cavi e zone usano. */
function vlanList() {
  return mapVlans(store.map).map((vlan) => vlan.id).slice(0, 200);
}

function setVlan(vlan) {
  scene.filter.vlan = vlan;
  vlanButton.classList.toggle('on', vlan != null);
  vlanButton.querySelector('span').textContent = vlan == null ? 'VLAN' : `VLAN ${vlan}`;
  scene.invalidate();
  overview?.render();
  library?.renderVlans();
}

function vlanMenu() {
  popups.menu(vlanButton, [
    { header: 'Mostra solo una VLAN' },
    { label: 'Tutte', checked: scene.filter.vlan == null, action: () => setVlan(null) },
    'sep',
    ...mapVlans(store.map).slice(0, 200).map((vlan) => ({ label: `VLAN ${vlan.id}`, hint: vlan.name, swatch: `var(--c-${vlan.tone})`, checked: scene.filter.vlan === vlan.id, action: () => setVlan(vlan.id) })),
  ], { width: 240 });
}

// ------------------------------------------------------------------ menu

function mapMenu(anchor = mapButton) {
  const map = store.map;
  popups.menu(anchor, [
    { header: 'Le mappe della nota' },
    ...store.doc.maps.map((item) => ({ label: item.name, hint: String(item.nodes.length), checked: item.id === map.id, action: () => switchMap(item.id) })),
    'sep',
    { label: 'Nuova mappa', icon: uiIcons.add, disabled: damaged, action: () => editThen(newMap) },
    { label: 'Rinomina...', icon: uiIcons.pen, disabled: damaged, action: () => editThen(renameMap) },
    { label: 'Duplica', icon: uiIcons.duplicate, disabled: damaged, action: () => editThen(duplicateMap) },
    'sep',
    { label: 'Elimina la mappa', icon: uiIcons.trash, danger: true, disabled: damaged || (store.doc.maps.length === 1 && map.nodes.length === 0 && map.zones.length === 0), action: () => editThen(deleteMap) },
  ], { width: 240 });
}

/** Un comando che cambia la mappa, dato dalla vista: prima si passa in modifica. */
function editThen(command) {
  if (!editing) setEditing(true);
  return command();
}

function switchMap(id) {
  rememberView();
  clearFilters();
  store.switchTo(id);
  showMap();
}

async function newMap() {
  const name = await popups.prompt(editing ? mapButton : mapTabs, { title: 'Nuova mappa', value: store.freeName('Mappa'), ok: 'Crea' });
  if (!name) return;
  rememberView();
  store.addMap(name);
  showMap();
}

async function renameMap() {
  const name = await popups.prompt(mapButton, { title: 'Nome della mappa', value: store.map.name, ok: 'Rinomina' });
  if (name) store.renameMap(name);
}

function duplicateMap() {
  rememberView();
  store.duplicateMap();
  showMap();
}

async function deleteMap() {
  const map = store.map;
  const count = map.nodes.length;
  const yes = await popups.confirm(mapButton, {
    title: `Eliminare «${map.name}»?`,
    text: count ? `La mappa e i suoi ${count === 1 ? 'un apparato' : `${count} apparati`} spariscono dalla nota. Non si può annullare.` : 'La mappa sparisce dalla nota.',
    ok: 'Elimina',
  });
  if (!yes) return;
  store.removeMap();
  showMap();
}

function exportMenu() {
  const map = store.map;
  const blank = map.nodes.length === 0 && map.zones.length === 0;
  popups.menu(exportButton, [
    { header: 'Esporta la mappa' },
    { label: 'Immagine PNG', icon: uiIcons.image, disabled: blank, action: () => exportPng() },
    { label: 'Disegno SVG', icon: uiIcons.pen, disabled: blank, action: () => exportSvg() },
    'sep',
    { label: 'Inventario apparati (CSV)', icon: uiIcons.table, disabled: map.nodes.length === 0, action: () => send({ t: 'export', format: 'csv', name: fileName(map, 'apparati', 'csv'), ...devicesTable(map, store) }) },
    { label: 'Elenco cavi (CSV)', icon: uiIcons.link, disabled: map.links.length === 0, action: () => send({ t: 'export', format: 'csv', name: fileName(map, 'cavi', 'csv'), ...linksTable(map) }) },
  ], { width: 240 });
}

async function exportPng() {
  try {
    send({ t: 'export', format: 'png', name: fileName(store.map, '', 'png'), data: await mapPng(store.map, store) });
  } catch (problem) {
    send({ t: 'error', text: `L'immagine non si è potuta creare: ${problem?.message ?? problem}` });
  }
}

function exportSvg() {
  send({ t: 'export', format: 'svg', name: fileName(store.map, '', 'svg'), text: mapSvg(store.map, store).svg });
}

function contextMenu(x, y, hit, world) {
  const ro = store.readonly;
  let items;
  if (hit.type === 'node') {
    const node = store.find(hit.id);
    items = [
      { label: 'Rinomina', icon: uiIcons.pen, disabled: ro, hint: 'F2', action: () => inspector.focus('name') },
      { label: 'Duplica', icon: uiIcons.duplicate, disabled: ro, hint: shortcut('D'), action: () => duplicate() },
      node?.host ? 'sep' : null,
      node?.host ? { label: 'Controlla adesso', icon: uiIcons.pulse, action: () => send({ t: 'check', host: node.host }) } : null,
      node?.host ? { label: 'Apri nella pagina Rete', icon: uiIcons.open, action: () => send({ t: 'reveal', host: node.host }) } : null,
      'sep',
      store.selected('node').length >= 1 ? { label: 'Raggruppa in una zona', icon: uiIcons.zone, disabled: ro, action: () => addZone() } : null,
      { label: 'Elimina', icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else if (hit.type === 'link') {
    items = [
      { label: 'Scambia i capi', icon: uiIcons.swap, disabled: ro, action: () => store.swapEnds(hit.id) },
      'sep',
      { label: 'Elimina il cavo', icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else if (hit.type === 'zone') {
    const zone = store.find(hit.id);
    items = [
      { label: 'Rinomina', icon: uiIcons.pen, disabled: ro, action: () => inspector.focus('name') },
      { label: 'Seleziona gli apparati', icon: uiIcons.pointer, action: () => store.select(store.map.nodes.filter((n) => centerOf(n).x >= zone.x && centerOf(n).x <= zone.x + zone.w && centerOf(n).y >= zone.y && centerOf(n).y <= zone.y + zone.h).map((n) => n.id)) },
      'sep',
      { label: 'Elimina la zona', icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else {
    items = [
      { label: 'Aggiungi un apparato...', icon: uiIcons.add, disabled: ro, action: () => kindPicker(popups, x, y, (kind) => {
        const node = store.addNode(kind, world.x - sizeOf({ kind }).w / 2, world.y - sizeOf({ kind }).h / 2);
        added(node);
      }) },
      { label: 'Incolla', icon: uiIcons.copy, disabled: ro || !clip, hint: shortcut('V'), action: () => pasteFragment(clip) },
      'sep',
      { label: 'Seleziona tutto', icon: uiIcons.pointer, hint: shortcut('A'), action: () => store.selectAll() },
      { label: 'Adatta alla finestra', icon: uiIcons.fit, hint: shortcut('0'), action: () => fitAll() },
      { label: 'Disponi', icon: uiIcons.layout, disabled: ro, action: () => arrangeNow() },
    ];
  }
  popups.menu({ x, y }, items, { width: 230 });
}

// ------------------------------------------------------------------ cosa chiede la finestra

window.dm = {
  /**
   * Le mappe della nota (il JSON di mappa.json, o null per una nota senza mappe). options:
   * readonly (la nota e' rovinata: solo vista), mode ('view' | 'edit'; di solito vista, una
   * mappa vuota in modifica), hosts e groups (come dm.hosts), focus.
   */
  load(doc, options = {}) {
    const raw = typeof doc === 'string' ? JSON.parse(doc || 'null') : doc;
    clearTimeout(saveTimer);
    saveTimer = 0;
    popups.close();
    pointer.cancel();
    damaged = !!options.readonly;
    store.readonly = true;
    editing = false;
    if (options.hosts) store.setHosts(options.hosts, options.groups);
    store.load(raw);
    clearFilters();
    const blank = store.map.nodes.length === 0 && store.map.zones.length === 0;
    editing = null;
    setEditing(options.mode === 'edit' || (options.mode !== 'view' && blank));
    setMode('move');
    showChrome();
    showMap();
    library.renderHosts();
    if (options.focus) focusSink();
    return true;
  },

  /**
   * La pagina torna in primo piano. fade: entra con una dissolvenza (sul Mac, dove la vista
   * nativa compare di colpo); la mappa aperta mentre era nascosta arriva adesso con la sua onda.
   */
  shown(fade = false) {
    front = true;
    pageArrive(app, fade);
    if (pendingEnter) {
      pendingEnter = false;
      scene.enter();
    }
    return true;
  },

  /** La finestra nasconde la pagina (un'altra pagina in primo piano). */
  hidden() {
    front = false;
    pageAway(app);
    pointer.cancel();
    popups.close();
    return true;
  },

  /** Le mappe adesso, subito, con la vista di quella aperta (per salvare prima di chiudere). */
  doc() {
    clearTimeout(saveTimer);
    saveTimer = 0;
    rememberView();
    return store.json();
  },

  /**
   * Gli host che la finestra conosce, col loro stato: [{ key, ip, name, mac, vendor, type, os,
   * state, rtt, groups }], e i gruppi di scansione della nota: [{ id, name, monitor }].
   */
  hosts(list, groups) {
    store.setHosts(list, groups);
    showEmpty();
    showStatus();
  },

  readonly(on) {
    damaged = !!on;
    editing = null;
    setEditing(!damaged && store.map.nodes.length === 0 && store.map.zones.length === 0);
  },

  /** 'view' o 'edit' (se la nota non e' rovinata): come il pulsante Modifica mappa. */
  mode(value) {
    setEditing(value === 'edit');
    return editing ? 'edit' : 'view';
  },

  /** Via tutto: la nota si chiude a chiave. */
  clear() {
    clearTimeout(saveTimer);
    saveTimer = 0;
    popups.close();
    pointer.cancel();
    clip = null;
    damaged = false;
    store.clear();
    clearFilters();
    editing = null;
    setEditing(false);
    scene.forget();
    showChrome();
    library.renderHosts();
    return true;
  },

  theme(vars, dark) {
    applyTheme(vars, dark);
    scene.invalidate();
  },

  /** Le voci del menu Modifica del Mac (Annulla, Ripeti, Seleziona tutto). */
  edit(action) {
    // se il tasto e' gia' arrivato alla pagina, il menu non lo rifa'
    const now = Date.now();
    if (lastEdit.action === action && now - lastEdit.at < 250) return true;
    lastEdit = { action, at: now };
    const typing = typingIn(document.activeElement);
    switch (action) {
      case 'undo':
      case 'redo':
        if (typing) document.execCommand(action);
        else if (action === 'undo') undo();
        else redo();
        return true;
      case 'selectAll':
        if (typing) document.activeElement.select?.();
        else store.selectAll();
        return true;
      case 'copy':
      case 'cut':
        if (!typing) copy(action === 'cut');
        return !typing;
      case 'delete':
        removeSelection();
        return true;
      default:
        return false;
    }
  },

  /** Incolla un testo (quando il sistema non manda l'evento degli appunti). */
  paste(textValue) {
    if (typingIn(document.activeElement)) return false;
    pasteText(textValue ?? '');
    return true;
  },

  focus() {
    focusSink();
  },

  /** Un apparato (per id o per indirizzo) al centro, selezionato. */
  /** Un apparato (per id o per indirizzo) al centro e scelto; se sta in un'altra mappa, si passa a quella. */
  reveal(what) {
    const key = String(what ?? '').toLowerCase();
    const match = (n) => n.id === what || n.host.toLowerCase() === key;
    const map = store.map.nodes.some(match) ? store.map : store.doc.maps.find((m) => m.nodes.some(match));
    if (!map) return false;
    if (map !== store.map) switchMap(map.id);
    reveal(store.map.nodes.find(match).id);
    return true;
  },

  // per le prove: i messaggi che sarebbero andati alla finestra, e lo stato
  outbox() { return takeOutbox(); },
  get store() { return store; },
  get scene() { return scene; },
  normalize: normalizeDoc,
};

// la libreria aperta o chiusa come la si era lasciata (finche' il WebView se lo ricorda)
try {
  setLibrary(localStorage.getItem('dm-library') !== '0');
} catch {
  setLibrary(true);
}

// finestre strette: la libreria non ruba posto alla mappa. Si apre sopra di lei col suo
// pulsante e si richiude con un clic sulla mappa; tornando larghi torna com'era
const narrow = window.matchMedia?.('(max-width: 960px)');
function openLibrary(open) {
  app.classList.toggle('library-open', open);
  libraryToggle.classList.toggle('on', open);
}
function fitWidth() {
  const tight = !!narrow?.matches;
  app.classList.toggle('narrow', tight);
  if (tight) openLibrary(false);
  else {
    app.classList.remove('library-open');
    libraryToggle.classList.toggle('on', !app.classList.contains('no-library'));
  }
}
narrow?.addEventListener?.('change', fitWidth);
stage.addEventListener('pointerdown', () => {
  if (app.classList.contains('library-open')) openLibrary(false);
}, true);
fitWidth();
editing = null;
setEditing(false);
setMode('move');
showChrome();
showMap();
library.renderHosts();
send({ t: 'ready' });
