// La mappa della rete dentro al WebView di DuckNote (WKWebView sul Mac, WebView2 su Windows).
// Tutto quello che la finestra chiede passa da window.dm (InvokeScript / ExecuteScriptAsync);
// tutto quello che la mappa dice alla finestra passa da send(): un messaggio JSON per volta.

import { h, icon, fill, typingIn, modKey, isMac, shortcut, focusByKey } from '../common/dom.js';
import { ui as uiIcons, kinds as kindIcons } from '../common/icons.js';
import { GRID, KIND, PORTED, BAY_KINDS, mapVlans, boundsOf, centerOf, normalizeDoc, sizeOf, kindFromScan, freePort, portLabel, physical, linkAtPort, hostKey } from './model.js';
import { Store, snap } from './store.js';
import { Scene } from './scene.js';
import { Pointer } from './interact.js';
import { Popups, showToast } from '../common/popups.js';
import { kindPicker } from './picker.js';
import { Library, segments, toolButton, textButton } from './panels.js';
import { Inspector, fromNetwork, knowRow } from './inspector.js';
import { Overview } from './overview.js';
import { PortTip } from './porttip.js';
import { arrange, under } from './layout.js';
import { Folds } from './fold.js';
import { countOf } from './warnings.js';
import { SNMP_KINDS, SNMP_EVERY, SNMP_LOST, WIRING_KINDS, NO_AUTO_WIRE, normalizeReport, proposalsFor, busiest, uplinkOf, macKey, snmpNames, diagnosticsText, autoWires, autoSpeeds } from './snmp.js';
import { explorePlan, pickPlan, summarize, placeExplored, knowledgeOf, knowledgeLines } from './explore.js';
import { mapPng, mapSvg, mapDrawio, mapJson, withoutHidden, devicesTable, linksTable, fileName } from './exporter.js';
import { ticketMap, ticketStore, ticketText } from './ticket.js';
import { pressable, stop, pageAway, pageArrive, pageWarm } from '../common/motion.js';
import { send, takeOutbox, activity, windowKey, applyTheme, painted } from '../common/bridge.js';
import { L } from '../common/words.js';

// ------------------------------------------------------------------ la pagina

const store = new Store();
const app = h('div', { class: 'dm-app' });
const popupLayer = h('div', { class: 'dm-popups' });
const toolbar = h('header', { class: 'dm-toolbar' });
const stage = h('div', { class: 'dm-stage' });
const canvas = h('div', { class: 'dm-canvas', tabindex: '-1' });
const sink = h('textarea', { class: 'dm-sink', 'aria-label': L.T('Mappa della rete'), tabindex: '0', spellcheck: 'false', autocomplete: 'off' });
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
/**
 * Gli apparati appena messi sulla mappa che aspettano il loro cavo (collegamento automatico): id ->
 * { since, sig } (sig: indirizzo e MAC, per riprovare quando li si scrive). Solo in questa
 * sessione: un cavo tolto con Annulla non torna, e dopo un'ora restano le proposte della scheda.
 */
const waitingWire = new Map();
const WIRE_WAIT = 3_600_000;
/** Quando si sono riletti l'ultima volta gli switch per un apparato nuovo (al piu' una volta al minuto). */
let wireAsked = 0;
let wireTimer = 0;
// la finestra dice quando la pagina si vede: l'onda dell'apertura aspetta che si veda
let front = true;
// il modo di lavorare dell'app: con i controlli a mano (o solo appunti) la mappa non rilegge da
// sola i suoi apparati; «Leggi l'apparato» e «Esplora la rete» restano a portata
let automatic = true;
let pendingEnter = false;

/** La tastiera alla mappa (e agli appunti): un campo nascosto, con un carattere selezionato. */
function focusSink() {
  if (document.activeElement !== sink) sink.focus({ preventScroll: true });
  sink.value = ' ';
  sink.select();
}

// cosa e' compresso in bolle: una scelta di chi guarda, ricordata in questo computer (fold.js)
const folds = new Folds();
scene.folds = folds;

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
  fold: (id, folded) => fold(id, folded),
});

// ------------------------------------------------------------------ barra in alto

const libraryToggle = toolButton(uiIcons.library, L.T('Mostra o nascondi la libreria'), () => (app.classList.contains('narrow') ? openLibrary(!app.classList.contains('library-open')) : setLibrary(app.classList.contains('no-library'))));
libraryToggle.setAttribute('aria-controls', 'dm-library');
// in vista le mappe della nota sono schede, come in Vantage; in modifica il menu col nome
const mapTabs = h('nav', { class: 'dm-map-tabs', 'aria-label': L.T('Le mappe della nota') });
mapTabs.addEventListener('keydown', (event) => {
  if (!event.target.classList.contains('add')) focusByKey(event, mapTabs.querySelectorAll('.dm-map-tab:not(.add)'), 'horizontal');
});
const mapButton = h('button', { class: 'dm-tool wide dm-map-button dm-press', type: 'button', title: L.T('Le mappe della nota') },
  icon(uiIcons.map, 15), h('span', { class: 'dm-map-name' }), icon(uiIcons.down, 12));
mapButton.addEventListener('click', () => (popups.current?.anchor === mapButton ? popups.close() : mapMenu()));

const modes = segments([
  { id: 'move', label: L.T('Sposta'), icon: uiIcons.pointer, title: L.T('Seleziona e sposta (V)') },
  { id: 'connect', label: L.T('Collega'), icon: uiIcons.link, title: L.T('Tira un cavo da un apparato all\'altro (C)') },
], (value) => setMode(value));

// lo strumento Zona: premuto, il prossimo trascinamento sulla mappa disegna una zona; finita
// la zona si spegne, per un'altra si ripreme (gli apparati scelti si raggruppano dal menu)
const zoneButton = textButton(uiIcons.zone, L.T('Zona'), L.T('Disegna una zona: premi e trascina sulla mappa (Z). Una alla volta'), () => setMode(mode === 'zone' ? 'move' : 'zone'), { 'aria-pressed': 'false' });
const undoButton = toolButton(uiIcons.undo, L.T`Annulla (${shortcut('Z')})`, () => undo());
const redoButton = toolButton(uiIcons.redo, L.T`Ripeti (${isMac() ? '⇧⌘Z' : 'Ctrl+Y'})`, () => redo());
const vlanButton = textButton(null, 'VLAN', L.T('Mostra solo una VLAN'), () => (popups.current?.anchor === vlanButton ? popups.close() : vlanMenu()));
vlanButton.dataset.menuAlign = 'right';
const search = h('input', {
  class: 'dm-field dm-search', type: 'search', placeholder: L.T('Cerca'), spellcheck: 'false', 'aria-label': L.T('Cerca un apparato'),
  role: 'combobox', 'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': 'dm-search-results',
});
// i risultati della ricerca: nome, stato e indirizzo, da scorrere con le frecce (e per chi usa un
// lettore di schermo l'elenco degli apparati che il disegno non sa dire)
const searchResults = h('div', { class: 'dm-search-results', id: 'dm-search-results', role: 'listbox', 'aria-label': L.T('Apparati trovati'), hidden: true });
const searchBox = h('label', { class: 'dm-search-box' }, icon(uiIcons.search, 13), search, searchResults);
// quello che si dice a chi non vede la mappa: l'apparato raggiunto, il ritorno alla vista intera
const spoken = h('div', { class: 'dm-sr', 'aria-live': 'polite', role: 'status' });
document.body.append(spoken);
const layoutButton = textButton(uiIcons.layout, L.T('Disponi'), L.T('Mette in ordine la mappa nel verso scelto: dall\'alto (Internet) in basso, o da sinistra a destra'), () => arrangeNow());
// accanto a Disponi: il verso, e le bolle e i nascosti (anche col destro sulla mappa vuota)
const layoutMenuButton = toolButton(uiIcons.down, L.T('Verso di Disponi, gruppi compressi e apparati nascosti'), () => (popups.current?.anchor === layoutMenuButton ? popups.close() : layoutMenu(layoutMenuButton)));
layoutMenuButton.classList.add('dm-split');
const exportButton = textButton(uiIcons.export, L.T('Esporta'), L.T('Immagine, disegno o inventario'), () => (popups.current?.anchor === exportButton ? popups.close() : exportMenu()));
exportButton.dataset.menuAlign = 'right';
const readonlyChip = h('span', { class: 'dm-chip tone-Orange', hidden: true }, L.T('Sola lettura'));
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
  vlanButton, searchBox, editOnly(layoutButton), editOnly(layoutMenuButton), exportButton, editButton);

// ------------------------------------------------------------------ libreria, scheda, zoom

const library = new Library(store, canvas, {
  addKind: (kind, x, y) => addKind(kind, x, y),
  addHost: (host, x, y) => addHost(host, x, y),
  addAll: (hosts) => addHosts(hosts ?? store.hosts),
  reveal: (id) => reveal(id),
  openNetwork: () => send({ t: 'network' }),
  vlan: () => scene.filter.vlan,
  pickVlan: (id) => setVlan(id),
  person: () => scene.filter.person,
  pickPerson: (id) => setPerson(id),
  stateOf: (node) => store.stateOf(node),
}, popups);

const inspector = new Inspector(store, {
  popups,
  focusMap: focusSink,
  check: (host) => send({ t: 'check', host }),
  reveal: (host) => send({ t: 'reveal', host }),
  open: (host, kind, label) => send({ t: 'open', host, kind, label }),
  // le bolle e i nascosti (fold.js): quanti ha sotto e se sono in una bolla
  below: (id) => {
    const seen = scene.visible();
    return { count: under(seen.tree, id).length, folded: seen.bubbles.some((bubble) => bubble.id === id) };
  },
  fold: (id, folded) => fold(id, folded),
  hide: (ids, hidden) => hideNodes(ids, hidden),
  // Wake-on-LAN: la pagina dice il MAC, l'app lo ricontrolla e manda il pacchetto magico
  wake: (node) => {
    if (!node?.mac) return;
    send({ t: 'wake', mac: node.mac, host: node.host, name: node.name || KIND[node.kind]?.label || '' });
    hint(L.T`Pacchetto di accensione mandato a ${node.name || L.T('l\'apparato')}: se lo accetta, fra poco risponde`);
  },
  // gli avvisi dell'apparato (warnings.js), per la sezione «Avvisi» della scheda
  warnings: (id) => scene.warnings().get(id) ?? [],
  // SNMP (snmp.js): la lettura con le sue proposte, leggere adesso, applicare le proposte
  snmp: (id) => snmpView(id),
  // solo com'e' andata la lettura (la sezione Lettura), e le porte con piu' traffico (Porte)
  reading: (id) => {
    const node = store.node(id);
    return node ? { report: store.snmpOf(node), busy: store.snmpWaiting(node, SNMP_LOST), filling: fillWanted.has(hostKey(node.host)) } : null;
  },
  traffic: (id) => {
    const node = store.node(id);
    const report = node ? store.snmpOf(node) : null;
    return report?.ok ? { top: busiest(report), uplink: uplinkOf(store.map, node, report, snmpContext())?.index ?? null } : null;
  },
  // «Copia diagnostica» della sezione «Salute»: quello che la lettura dice, in testo negli appunti
  copyDiagnostics: (id) => {
    const node = store.node(id);
    const report = node ? store.snmpOf(node) : null;
    if (!report?.ok) return;
    copyPlain(diagnosticsText(node, report, scene.liveOf(node))).then((ok) => {
      hint(ok ? L.T`Diagnostica di ${node.name || L.T('questo apparato')} copiata negli appunti` : L.T('Non sono riuscito a copiare negli appunti'), ok ? 'ok' : 'crit');
    });
  },
  // le prese lette via SNMP (accese, spente, disattivate, con errori), per la sezione «Porte»
  portStates: (id) => {
    const node = store.node(id);
    const live = node ? scene.liveOf(node) : null;
    return live?.size ? { live, window: store.snmpOf(node)?.errorWindow ?? 0 } : null;
  },
  snmpRead: (id) => {
    const node = store.node(id);
    if (node?.snmp && node.host) askSnmp(node, true);
  },
  // «Leggi l'apparato»: lo legge adesso e completa la scheda secondo il tipo (porte, dischi, modello...)
  snmpFill: (id) => readAndFill(id),
  snmpApply: (id, list) => applySnmp(id, list),
  // le proposte della scheda di un apparato, tutte insieme: la scansione, il nome, le letture sue e
  // degli altri apparati
  proposals: (id) => proposalsOf(id),
  // «Nuovo accesso…» dalla scheda: l'app apre la finestra dell'accesso (le credenziali restano li')
  newAccess: (id, kind, version) => askNewAccess(id, kind, version),
  // «Modifica «nome»…» e «Gestisci accessi…» dal menu accanto ad «Accesso»: le finestre dell'app
  editAccess: (id, name) => askEditAccess(id, name),
  manageAccess: () => send({ t: 'access-manage' }),
  // un NAS (o un server) letto: i dischi e i volumi, per la sezione «Dischi» della scheda
  storage: (id) => {
    const node = store.node(id);
    const report = node && BAY_KINDS.has(node.kind) ? store.snmpOf(node) : null;
    return report?.ok && (report.disks.length || report.volumes.length) ? { disks: report.disks, volumes: report.volumes, bays: report.bays } : null;
  },
  // un UPS letto: la batteria, la corrente, il carico, per la sezione «Batteria» della scheda
  power: (id) => {
    const node = store.node(id);
    const report = node?.kind === 'ups' ? store.snmpOf(node) : null;
    return report?.ok && report.ups ? report.ups : null;
  },
  // «Rinomina da SNMP» e «Collega da SNMP»: cosa farebbero (per i pulsanti), e farlo
  snmpRenames: (ids) => snmpRenames(ids),
  snmpCables: (ids) => {
    const { links, patches } = snmpCables(ids);
    return links.length + patches.length;
  },
  renameFromSnmp: (ids) => renameFromSnmp(ids),
  connectFromSnmp: (ids) => connectFromSnmp(ids),
  // piu' apparati insieme: la lettura accesa o spenta, lo stesso accesso (un passo di Annulla)
  setRead: (ids, on) => setRead(ids, on),
  setAccess: (ids, name) => setAccess(ids, name),
  // l'esplorazione a cascata (explore.js): com'e' per questo apparato, partire, rivedere
  explore: (id) => exploreView(id),
  snmpExplore: (id) => exploreStart(id),
  exploreReview: (anchor) => exploreReview(anchor),
  // quello che sa un apparato letto (dalla sua lettura, o dall'esplorazione partita da li')
  knowledge: (id) => knowledgeView(id),
  // le persone della mappa, per la voce «Di chi» della scheda
  addPerson: (name) => {
    const person = store.addPerson(name);
    store.cut();
    return person;
  },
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
  intervention: (node) => {
    if (node) send({ t: 'intervention', map: store.map.id, node: node.id, name: node.name, host: node.host });
  },
  openSheet: (sheet) => {
    if (sheet) send({ t: 'sheet', id: sheet });
  },
});

const zoomLabel = h('button', { class: 'dm-zoom-value', type: 'button', title: L.T('Zoom al 100%'), onclick: () => zoomTo(1) });
const zoom = h('div', { class: 'dm-zoom' },
  toolButton(uiIcons.minus, L.T`Riduci (${shortcut('-')})`, () => zoomBy(1 / 1.25)),
  zoomLabel,
  toolButton(uiIcons.add, L.T`Ingrandisci (${shortcut('+')})`, () => zoomBy(1.25)),
  textButton(null, L.T('Adatta'), L.T`Adatta alla finestra (${shortcut('0')})`, () => fitAll(), { class: 'dm-tool wide dm-press dm-fit' }));

const statusLine = h('div', { class: 'dm-statusbar' });
const toastLayer = h('div', { class: 'dm-toasts', role: 'status' });

const emptyAdd = h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: () => addHosts(store.hosts) });
const emptyScan = h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => send({ t: 'network' }) }, icon(uiIcons.network, 14), h('span', {}, L.T('Analizza la rete')));
const empty = h('div', { class: 'dm-empty', hidden: true },
  h('div', { class: 'dm-empty-art' }),
  h('div', { class: 'dm-empty-title' }, L.T('Disegna la tua rete')),
  h('div', { class: 'dm-empty-text' }, L.T('Trascina un apparato dalla libreria, oppure parti dagli host che DuckNote ha già trovato. Per collegare due apparati tira un cavo dal bordo dell\'uno all\'altro.')),
  h('div', { class: 'dm-empty-buttons' }, emptyAdd, emptyScan));

const overview = new Overview(store, {
  vlan: () => scene.filter.vlan,
  pickVlan: (id) => setVlan(id),
  person: () => scene.filter.person,
  pickPerson: (id) => setPerson(id),
  frameZone: (zone) => scene.frameRect(zone, { maxZoom: 1.15, right: covered() }),
  stateOf: (node) => store.stateOf(node),
});

/** Quanto della tela coprono a destra i riquadri delle reti e della legenda (in vista). */
function covered() {
  return !editing && !overview.el.hidden && !app.classList.contains('inspecting') ? overview.el.getBoundingClientRect().width + 24 : 0;
}

/** Quanto della tela copre a destra quello che c'e' adesso: la scheda aperta, o i riquadri della vista. */
function sideRoom() {
  return app.classList.contains('inspecting') ? inspector.el.offsetWidth + 24 : covered();
}

// La scheda si apre sopra la destra della tela. Se l'apparato scelto finisce li' sotto la mappa si
// fa da parte quanto basta, e chiusa la scheda torna dov'era, se intanto nessuno l'ha mossa.
let aside = null;
let asideTimer = 0;

/** Non subito: un doppio clic deve trovare l'apparato dov'era. */
function stepAsideSoon() {
  clearTimeout(asideTimer);
  asideTimer = setTimeout(stepAside, 260);
}

function stepAside() {
  if (pointer.drag) return;
  const [id] = store.sel;
  if (store.sel.size === 0) {
    if (aside) scene.animateTo(aside.from.x, aside.from.y, aside.from.k);
    aside = null;
    return;
  }
  const node = store.sel.size === 1 ? store.node(id) : null;
  if (!node || inspector.el.hidden) return;
  const { left, top, w } = scene.size;
  const size = sizeOf(node);
  const from = scene.toScreen(node.x, node.y);
  const to = scene.toScreen(node.x + size.w, node.y + size.h);
  const panel = inspector.el;
  if (to.y < top + panel.offsetTop || from.y > top + panel.offsetTop + panel.offsetHeight) return;
  // mai tanto da far uscire l'apparato dall'altra parte
  const over = Math.min(to.x + 16 - (left + w - 12 - panel.offsetWidth), from.x - left - 12);
  if (over < 4) return;
  const { x, y, k } = scene.view;
  aside ??= { from: { x, y, k } };
  scene.animateTo(x - over, y, k);
}

canvas.addEventListener('pointerdown', () => clearTimeout(asideTimer), true);
canvas.addEventListener('pointerup', stepAsideSoon);

stage.append(empty, overview.el, inspector.el, zoom, h('div', { class: 'dm-statusline' }, statusLine, toastLayer));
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

// la mappa e' tutta inquadrata e nessuno l'ha spostata: se cambia la finestra si inquadra di nuovo
let fitted = false;

function rememberView() {
  // spostata solo per lasciare posto alla scheda: si ricorda dov'era
  const { x, y, k } = aside?.from ?? scene.view;
  store.map.view = { x: Math.round(x), y: Math.round(y), k: Math.round(k * 1000) / 1000, ...(fitted ? { fit: 1 } : {}) };
}

let viewTimer = 0;
function viewChanged() {
  fitted = false;
  aside = null;
  // la vista si ricorda col prossimo salvataggio: scorrere da sola non riscrive la nota
  clearTimeout(viewTimer);
  viewTimer = setTimeout(rememberView, 400);
}

scene.onView((view) => {
  zoomLabel.textContent = `${Math.round(view.k * 100)}%`;
});

store.on((what) => {
  if (what === 'map') {
    mapRev++;
    scene.invalidate();
    scheduleSave();
    showChrome();
    // gli apparati appena messi aspettano il loro cavo; chi aspetta riprova se gli si scrive indirizzo o MAC
    if (store.fresh.length) waitWire(store.fresh.splice(0));
    else if (waitingWire.size) scheduleWire();
  } else if (what === 'select') {
    scene.invalidate();
  } else if (what === 'hosts') {
    scene.invalidate();
    fillPending();
  } else if (what === 'snmp') {
    // una lettura SNMP: il traffico sui cavi, la scheda dell'apparato e quanti avvisi ci sono; il resto non cambia
    scene.invalidate();
    inspector.refresh(what);
    statusSoon();
    return;
  } else if (what === 'access') {
    // gli accessi delle Impostazioni: solo il menu della scheda
    inspector.refresh(what);
    return;
  } else if (what === 'doc') {
    showChrome();
  }
  // la scheda di un apparato si apre a destra, dove stanno i riquadri: per il tempo che serve li copre
  app.classList.toggle('inspecting', store.sel.size > 0);
  inspector.refresh(what);
  if (what === 'select') stepAsideSoon();
  if (what !== 'select') {
    library.renderHosts();
    library.renderVlans();
    library.renderPeople();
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
  fill(editButton, icon(editing ? uiIcons.check : uiIcons.pen, 13), h('span', {}, editing ? L.In('modifica', 'Fine') : L.T('Modifica mappa')));
  editButton.disabled = damaged;
  editButton.title = damaged
    ? L.T('La nota non si è letta per intero: la mappa si può solo guardare')
    : editing ? L.T('Torna a guardare la mappa (E)') : L.T('Sposta, collega, aggiungi apparati e zone (E)');
  showEmpty();
  showStatus();
}

/** Le schede delle mappe (in vista): una per mappa, poi "Nuova mappa" e il menu delle altre azioni. */
function showTabs() {
  const focused = mapTabs.contains(document.activeElement);
  const maps = store.doc.maps;
  const current = store.map.id;
  fill(mapTabs,
    ...maps.map((item) => h('button', {
      class: `dm-map-tab${item.id === current ? ' on' : ''}`,
      type: 'button',
      'aria-current': item.id === current ? 'page' : null,
      title: item.id === current ? L.T('La mappa aperta') : L.T`Apri «${item.name}»`,
      onclick: () => {
        if (item.id !== store.map.id) switchMap(item.id);
      },
      oncontextmenu: (event) => {
        event.preventDefault();
        if (item.id !== store.map.id) switchMap(item.id);
        // switchMap ricrea i pulsanti: il menu e il ritorno con Esc seguono quello nuovo.
        mapMenu(mapTabs.querySelector('.on'));
      },
    }, item.name)),
    damaged ? null : h('button', { class: 'dm-map-tab add', type: 'button', title: L.T('Una mappa nuova nella nota'), onclick: () => editThen(newMap) }, L.T('+ Nuova mappa')));
  if (editing) return;
  if (focused) mapTabs.querySelector('.on')?.focus({ preventScroll: true });
  revealTab();
}

// Anche con molte mappe resta visibile la scheda aperta, senza spostare il fuoco dalla ricerca.
function revealTab() {
  const tab = mapTabs.querySelector(':focus') ?? mapTabs.querySelector('.on');
  if (tab && mapTabs.scrollWidth > mapTabs.clientWidth) tab.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}
new ResizeObserver(revealTab).observe(mapTabs);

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
  if (!editing && app.classList.contains('library-open')) openLibrary(false);
  app.classList.toggle('viewing', !editing);
  if (editing) toolbar.append(editButton);
  else zoom.append(editButton);
  // in vista gli apparati nuovi aspettano: tornando in modifica prendono il loro cavo
  if (editing && waitingWire.size) scheduleWire(0);
  showChrome();
  inspector.refresh('doc');
  overview.render();
  scene.invalidate();
}

function showEmpty() {
  const blank = store.map.nodes.length === 0 && store.map.zones.length === 0;
  const count = store.hosts.length;
  fill(emptyAdd, icon(uiIcons.add, 14), h('span', {}, count === 1 ? L.T('Aggiungi l\'host trovato') : L.T`Aggiungi i ${count} host trovati`));
  emptyAdd.hidden = count === 0 || damaged;
  emptyScan.hidden = count > 0;
  empty.hidden = !blank;
}

// Un avviso che passa: separato dai contatori che si aggiornano anche mentre lo si legge.
// Nella parte libera della tela: a destra la scheda aperta (o la legenda) lo coprirebbe a meta'.
function hint(text, tone = 'ok') {
  const side = scene.size.w - sideRoom() > 260 ? sideRoom() : 0;
  toastLayer.style.left = side ? `calc((100% - ${side}px) / 2)` : '';
  toastLayer.style.maxWidth = side ? `min(460px, 100% - ${side + 24}px)` : '';
  showToast(toastLayer, text, { className: 'dm-status-pass', tone, duration: 3600 });
  showStatus();
}

/** La barra in basso al prossimo fotogramma: tante letture di fila (un'esplorazione) la rifanno una volta sola. */
let statusAsked = false;
function statusSoon() {
  if (statusAsked) return;
  statusAsked = true;
  requestAnimationFrame(() => {
    statusAsked = false;
    showStatus();
  });
}

function showStatus() {
  const map = store.map;
  const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
  const parts = [plural(map.nodes.length, L.T('apparato'), L.T('apparati')), plural(map.links.length, L.T('cavo'), L.T('cavi'))];
  if (map.zones.length) parts.push(map.zones.length === 1 ? `1 ${L.T('zona')}` : L.T`${map.zones.length} zone`);
  const down = map.nodes.filter((node) => store.stateOf(node) === 'down').length;
  const sel = store.sel.size;
  const seen = scene.visible();
  const hidden = seen.hidden.size;
  const personOn = scene.filter.person ? (map.people ?? []).find((one) => one.id === scene.filter.person) : null;
  // gli avvisi delle schede: quanti (gli ignorati e i nascosti non contano); un clic li elenca
  const warned = countOf(scene.warnings(), seen.hidden);
  const level = warned.red ? 'red' : 'yellow';
  fill(statusLine,
    h('span', {}, parts.join(' · ')),
    down ? h('span', { class: 'dm-status-down' }, h('span', { class: 'dm-dot st-down' }), plural(down, L.T('spento'), L.T('spenti'))) : null,
    warned.total ? h('button', {
      class: `dm-status-link dm-status-warn ${level}`,
      type: 'button',
      title: warned.red ? L.T`${plural(warned.red, L.T('rosso'), L.T('rossi'))}, ${plural(warned.yellow, L.T('giallo'), L.T('gialli'))}: l'elenco, un clic porta all'apparato` : L.T('L\'elenco degli avvisi: un clic porta all\'apparato'),
      'aria-haspopup': 'dialog',
      onclick: (event) => warningsPop(event.currentTarget),
    }, h('span', { class: `dm-warn-dot ${level}` }), plural(warned.total, L.T('avviso'), L.T('avvisi'))) : null,
    hidden ? h('button', { class: 'dm-status-link', type: 'button', title: scene.showHidden ? L.T('Toglie di nuovo dalla mappa gli apparati nascosti') : L.T('Rimette sulla mappa, sbiaditi, gli apparati nascosti'), onclick: () => toggleHidden() },
      scene.showHidden ? L.T`Nascondi di nuovo (${hidden})` : plural(hidden, L.T('nascosto'), L.T('nascosti'))) : null,
    seen.bubbles.length ? h('button', { class: 'dm-status-link', type: 'button', title: L.T('Riapre tutte le bolle'), onclick: () => openAll() }, plural(seen.bubbles.length, L.T('bolla'), L.T('bolle'))) : null,
    personOn ? h('button', { class: 'dm-status-link', type: 'button', title: L.T('Torna a vedere tutta la mappa'), onclick: () => setPerson(null) }, L.T`Solo di ${personOn.name} ×`) : null,
    // l'esplorazione SNMP: mentre gira (un clic porta all'apparato da cui parte) e finita da rivedere
    exploring && exploring.mapId === map.id ? h('button', {
      class: 'dm-status-link dm-status-explore',
      type: 'button',
      title: L.T('L\'apparato da cui parte l\'esplorazione'),
      onclick: () => reveal(exploring.seedId),
    }, h('span', { class: 'dm-explore-spin', 'aria-hidden': 'true' }), L.T`Esplorazione SNMP: ${plural(exploring.done, L.T('letto'), L.T('letti'))}…`) : null,
    !exploring && explored?.pending && explored.mapId === map.id ? h('button', {
      class: 'dm-status-link dm-status-explore',
      type: 'button',
      title: L.T('Quello che l\'esplorazione ha trovato e alla mappa manca'),
      'aria-haspopup': 'dialog',
      onclick: (event) => exploreReview(event.currentTarget),
    }, h('span', { class: 'dm-explore-ready', 'aria-hidden': 'true' }), L.T('Esplorazione finita: rivedi')) : null,
    sel > 1 ? h('span', {}, L.T`${sel} selezionati`) : null,
    mode === 'connect' ? h('span', { class: 'dm-status-hint' }, L.T('Trascina da un apparato all\'altro per collegarli. Esc per tornare a Sposta.')) : null,
    mode === 'zone' ? h('span', { class: 'dm-status-hint' }, L.T('Trascina sulla mappa per disegnare la zona. Esc per annullare.')) : null);
}

/**
 * Un riquadro nella forma degli avvisi di DuckNote (e delle schede della mappa): la linguetta col
 * tipo e l'ora, il corpo con la riga d'accento nel tono, la tessera dell'icona, il titolo e il
 * testo, la X che chiude; sotto, quello che segue (body: un elenco, i pulsanti).
 */
function noticePop({ kind, at = Date.now(), tone = 'blue', glyph, grid = 16, title, text = '', label = kind, extra = '' }, ...body) {
  const time = new Date(at).toLocaleTimeString(L.locale, { hour: '2-digit', minute: '2-digit' });
  return h('div', { class: `dm-pop dm-notice tone-${tone}${extra ? ` ${extra}` : ''}`, role: 'dialog', 'aria-label': label },
    h('div', { class: 'dm-notice-tab' }, h('span', { class: 'dm-notice-kind' }, kind), h('span', { class: 'dm-notice-time' }, time)),
    h('div', { class: 'dm-notice-face' },
      h('div', { class: 'dm-notice-head' },
        h('span', { class: 'dm-notice-tile' }, icon(glyph, grid === 24 ? 20 : 17, grid)),
        h('div', { class: 'dm-notice-text' },
          h('div', { class: 'dm-notice-title' }, title),
          text ? h('div', { class: 'dm-notice-said' }, text) : null),
        h('button', { class: 'dm-notice-close dm-press', type: 'button', title: L.T('Chiudi'), 'aria-label': L.T('Chiudi'), onclick: () => popups.close() }, icon(uiIcons.close, 10))),
      h('div', { class: 'dm-notice-body' }, ...body.filter(Boolean))));
}

/** L'icona di ogni gruppo dell'esplorazione: [disegno, griglia]. */
const EXPLORE_ICONS = {
  devices: [kindIcons.switch, 24],
  links: [uiIcons.link, 16],
  hosts: [kindIcons.pc, 24],
  unmanaged: [kindIcons.switch, 24],
  wifi: [kindIcons.ap, 24],
  quiet: [kindIcons.other, 24],
  fill: [uiIcons.pen, 16],
  vlans: [uiIcons.group, 16],
};

/** L'elenco degli avvisi della mappa, i rossi prima: un clic porta all'apparato e ne apre la scheda. */
function warningsPop(anchor) {
  const seen = scene.visible();
  const rows = [];
  for (const [id, list] of scene.warnings()) {
    const node = store.node(id);
    if (!node || seen.hidden.has(id)) continue;
    for (const one of list) if (!one.muted) rows.push({ node, one });
  }
  rows.sort((a, b) => (a.one.level === b.one.level ? 0 : a.one.level === 'red' ? -1 : 1)
    || (a.node.name || '').localeCompare(b.node.name || '', 'it', { numeric: true }));
  if (!rows.length) return;
  const list = h('div', { class: 'dm-warn-list', role: 'list' }, ...rows.slice(0, 200).map(({ node, one }) => h('button', {
    class: `dm-warn-row ${one.level}`,
    type: 'button',
    role: 'listitem',
    title: one.hint,
    onclick: () => {
      popups.close();
      reveal(node.id);
    },
  },
  h('span', { class: 'dm-warn-icon' }, icon(kindIcons[node.kind] ?? kindIcons.other, 15, 24)),
  h('span', { class: 'dm-warn-text' },
    h('span', { class: 'dm-warn-name' }, node.name || KIND[node.kind]?.label || L.T('Apparato')),
    h('span', { class: 'dm-warn-title' }, one.title)),
  h('span', { class: 'dm-warn-go', 'aria-hidden': 'true' }, icon(uiIcons.right, 12)))));
  const red = rows.filter((row) => row.one.level === 'red').length;
  const yellow = rows.length - red;
  const said = [red ? `${red} ${red === 1 ? L.T('rosso') : L.T('rossi')}` : '', yellow ? `${yellow} ${yellow === 1 ? L.T('giallo') : L.T('gialli')}` : ''].filter(Boolean).join(', ');
  const el = noticePop({
    kind: L.T('Avvisi'),
    tone: red ? 'red' : 'yellow',
    glyph: uiIcons.warn,
    title: rows.length === 1 ? L.T('1 avviso sulla mappa') : L.T`${rows.length} avvisi sulla mappa`,
    text: L.T`${said}. Un clic porta all'apparato e ne apre la scheda; dalla scheda un avviso si ignora.`,
    label: L.T('Avvisi della mappa'),
    extra: 'dm-warn-pop',
  }, list);
  popups.open(el, anchor);
  list.querySelector('button')?.focus({ preventScroll: true });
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

function markLibrary(shown) {
  libraryToggle.classList.toggle('on', shown);
  libraryToggle.setAttribute('aria-expanded', String(shown));
}

function setLibrary(shown) {
  app.classList.toggle('no-library', !shown);
  markLibrary(shown);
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
  const box = boundsOf(scene.visible().shown);
  // in vista i riquadri delle reti e della legenda stanno a destra: la mappa si inquadra accanto
  if (box) scene.frameRect(box, { animate, right: covered() });
  else {
    const { w, h: height } = scene.size;
    scene.setView(w / 2, height / 3, 1);
  }
  viewChanged();
  fitted = true;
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
  fitted = false;
  aside = null;
  if (view && !view.fit) scene.setView(view.x, view.y, view.k);
  else if (scene.size.w < 10 || scene.size.h < 10) needsFit = true;
  else fitAll(false);
  if (front) scene.enter();
  else pendingEnter = true;
}

// La finestra (o la libreria che si apre) cambia lo spazio: una mappa tutta inquadrata resta tutta
// inquadrata; una spostata a mano sta dove l'hanno messa.
let lastSize = null;
new ResizeObserver(() => {
  const { w, h: height } = scene.size;
  if (w < 10 || height < 10) return;
  const before = lastSize;
  lastSize = { w, h: height };
  if (needsFit) {
    needsFit = false;
    fitAll(false);
  } else if (fitted && before && (before.w !== w || before.h !== height)) {
    stop(scene, 'view');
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
  // al centro di quello che resta libero accanto alla scheda, che si apre appena l'apparato c'e'
  const { left, top, w, h: height } = scene.size;
  const side = Math.max(sideRoom(), w > 760 ? inspector.el.offsetWidth + 24 || 344 : 0);
  const middle = scene.toWorld(left + (w - side) / 2, top + height / 2);
  return freeSpot(snap(middle.x - size.w / 2), snap(middle.y - size.h / 2), size);
}

/** Il posto libero piu' vicino a quello dato: gli apparati nuovi si affiancano, non si ammucchiano. */
function freeSpot(x, y, size) {
  const taken = store.map.nodes.map((node) => ({ x: node.x, y: node.y, ...sizeOf(node) }));
  const free = (px, py) => !taken.some((box) => px < box.x + box.w + 16 && px + size.w + 16 > box.x && py < box.y + box.h + 16 && py + size.h + 16 > box.y);
  const [across, down] = [snap(size.w + 40), snap(size.h + 48)];
  for (let ring = 0; ring < 24; ring++) {
    const around = [];
    for (let i = -ring; i <= ring; i++) {
      for (let j = -ring; j <= ring; j++) if (Math.max(Math.abs(i), Math.abs(j)) === ring) around.push({ x: x + i * across, y: y + j * down });
    }
    const near = (p) => Math.hypot(p.x - x, p.y - y) + (p.y < y ? 1 : 0) + (p.x < x ? 0.5 : 0);
    const spot = around.filter((p) => free(p.x, p.y)).sort((p, q) => near(p) - near(q))[0];
    if (spot) return spot;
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

/**
 * Un host trovato lasciato sopra un apparato gia' disegnato: e' lui, e prende quell'indirizzo. Se
 * ne ha gia' un altro si chiede; il resto della scheda si completa, non si riscrive.
 */
function giveHost(node, host, clientX, clientY) {
  const address = host.key || host.ip;
  const named = node.name || KIND[node.kind]?.label || L.T('Apparato');
  if (hostKey(node.host || '') === hostKey(address)) {
    store.select([node.id]);
    return;
  }
  const give = () => {
    store.cut();
    store.update(node.id, { host: address, ...(host.mac && (!node.mac || node.host) ? { mac: host.mac } : {}), ...(host.vendor && !node.model ? { model: host.vendor } : {}) });
    store.cut();
    scene.pulse.add(node.id);
    store.select([node.id]);
    hint(L.T`${named} ora ha l'indirizzo ${address}. Si annulla con Annulla`);
  };
  if (!node.host) {
    give();
    return;
  }
  popups.menu({ x: clientX, y: clientY }, [
    { header: L.T`${named} ha già l'indirizzo ${node.host}` },
    { label: L.T`Cambialo in ${address}`, icon: uiIcons.pen, action: give },
    {
      label: L.T('Un apparato nuovo, qui accanto'),
      icon: uiIcons.add,
      action: () => {
        const at = freeSpot(node.x, node.y, sizeOf({ kind: kindFromScan(host) }));
        added(store.nodeFromHost(host, at.x, at.y));
      },
    },
  ], { width: 270 });
}

function addHost(host, clientX, clientY) {
  const under = clientX != null ? store.node(pointer.nodeAt(clientX, clientY)) : null;
  if (under && !store.readonly) {
    giveHost(under, host, clientX, clientY);
    return;
  }
  const at = spot(clientX, clientY, kindFromScan(host));
  added(store.nodeFromHost(host, at.x, at.y));
}

function addHosts(list) {
  if (!editing) setEditing(true);
  const ids = store.addHosts(list, scene.middle());
  if (ids.length === 0) return;
  for (const id of ids) scene.pulse.add(id);
  scene.render();
  const box = boundsOf(scene.visible().shown);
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
  const said = (node, port) => `${node.name || L.T('un apparato')}${port ? L.T` (porta ${port})` : ''}`;
  hint(L.T`Collegati: ${said(from, ends[0])} e ${said(to, ends[1])}.`, 'ok');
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
    hint(L.T('Sono già tutti collegati a lui.'), 'ok');
    return;
  }
  store.cut();
  store.select(links.map((link) => link.id));
  const ports = links.map((link) => link.pb).filter(Boolean);
  const many = links.length === 1 ? L.T('1 apparato collegato') : L.T`${links.length} apparati collegati`;
  hint(L.T`${many} a ${hub.name || L.T('un apparato')}${ports.length ? ` (${ports.length === 1 ? L.T`porta ${ports[0]}` : L.T`porte ${ports[0]}–${ports[ports.length - 1]}`})` : ''}.`, 'ok');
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
  hint(L.T`${node.name || L.T('Apparato')}: dalla rete ${more.said.join(', ')}.`, 'ok');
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
  if (store.typeOf(id) === 'node') showNode(id);
  store.select([id]);
  scene.centerOn(store.typeOf(id) === 'node' ? centerOf(item) : { x: item.x + item.w / 2, y: item.y + item.h / 2 });
  viewChanged();
}

// ------------------------------------------------------------------ bolle e nascosti

/** Un apparato da raggiungere (ricerca, pagina Rete): si aprono le bolle sopra di lui e, se e' nascosto, si mostrano i nascosti. */
function showNode(id) {
  const seen = scene.visible();
  if (seen.ids.has(id)) return;
  if (seen.hidden.has(id)) scene.showHidden = true;
  for (let up = seen.tree.parent.get(id); up; up = seen.tree.parent.get(up)) {
    if (seen.bubbles.some((bubble) => bubble.id === up) || seen.folded.has(up)) folds.set(store.map.id, up, false);
  }
  folds.set(store.map.id, id, false);
  afterFold();
}

/** I figli di un apparato in una bolla, o di nuovo sulla mappa (senza folded si alterna). Anche in sola vista. */
function fold(id, folded = null) {
  const seen = scene.visible();
  if (!store.find(id) || (seen.tree.children.get(id) ?? []).length === 0) return;
  const now = seen.bubbles.some((bubble) => bubble.id === id);
  const next = folded == null ? !now : folded;
  if (next === now) return;
  folds.set(store.map.id, id, next);
  if (next) {
    // chi finisce nella bolla non resta scelto
    const inside = new Set(under(seen.tree, id));
    const keep = [...store.sel].filter((one) => !inside.has(one));
    if (keep.length !== store.sel.size) store.select(keep);
  }
  afterFold();
}

/** Tutte le bolle riaperte (anche quelle della soglia automatica). */
function openAll() {
  folds.openAll(store.map.id, scene.visible().bubbles.map((bubble) => bubble.id));
  afterFold();
}

function setAutoFold(on) {
  folds.setAuto(on);
  afterFold();
  hint(on ? L.T`Gli apparati con più di 8 apparati finali sotto si comprimono in una bolla` : L.T('Le bolle automatiche sono spente: restano solo quelle fatte a mano'));
}

function afterFold() {
  scene.invalidate();
  showStatus();
  inspector.refresh('select');
}

/** Nasconde (o rimette sulla mappa) gli apparati, con tutto quello che hanno sotto. Si scrive nella mappa: in modifica. */
function hideNodes(ids, hide = true) {
  if (store.readonly || ids.length === 0) return;
  const key = `hide:${Date.now()}`;
  for (const id of ids) store.update(id, { hide }, key);
  store.cut();
  if (hide && !scene.showHidden) {
    const seen = scene.visible();
    const keep = [...store.sel].filter((one) => seen.ids.has(one) || store.typeOf(one) !== 'node');
    store.select(keep);
    const count = seen.hidden.size;
    hint(L.T`${count === 1 ? L.T('1 apparato nascosto') : L.T`${count} apparati nascosti`}: si rivedono da «Mostra i nascosti», in basso`);
  }
  showStatus();
}

function toggleHidden(on = !scene.showHidden) {
  scene.showHidden = on;
  if (!on) {
    const seen = scene.visible();
    const keep = [...store.sel].filter((one) => seen.ids.has(one) || store.typeOf(one) !== 'node');
    if (keep.length !== store.sel.size) store.select(keep);
  }
  scene.invalidate();
  showStatus();
}

/** Il verso di Disponi (scritto nella mappa) e subito una nuova disposizione. */
function setOrient(orient) {
  if (store.readonly) return;
  if (store.map.orient !== orient) {
    store.map.orient = orient;
    store.emit('map');
  }
  arrangeNow();
}

/** Il menu accanto a Disponi (e quello del destro sulla mappa vuota): verso, bolle, nascosti. */
function layoutItems() {
  const seen = scene.visible();
  const ro = store.readonly;
  const hidden = seen.hidden.size;
  return [
    ro ? null : { header: L.T('Disponi') },
    ro ? null : { label: L.T('Dall\'alto in basso'), icon: uiIcons.layout, checked: store.map.orient !== 'right', action: () => setOrient('down') },
    ro ? null : { label: L.T('Da sinistra a destra'), icon: uiIcons.layoutRight, checked: store.map.orient === 'right', action: () => setOrient('right') },
    ro ? null : 'sep',
    { label: L.T('Comprimi i gruppi grandi'), icon: uiIcons.group, checked: folds.auto, title: L.T('Più di 8 apparati finali sotto lo stesso apparato vanno in una bolla'), action: () => setAutoFold(!folds.auto) },
    { label: L.T('Espandi tutti i gruppi'), icon: uiIcons.fit, disabled: seen.bubbles.length === 0, action: () => openAll() },
    hidden ? { label: scene.showHidden ? L.T('Nascondi di nuovo i nascosti') : L.T`Mostra i nascosti (${hidden})`, icon: scene.showHidden ? uiIcons.eyeOff : uiIcons.eye, action: () => toggleHidden() } : null,
  ];
}

function layoutMenu(anchor) {
  popups.menu(anchor, layoutItems(), { width: 250 });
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
  const positions = arrange(map, only, map.orient);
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

/**
 * Un testo negli appunti: con l'API degli appunti se la pagina puo', se no col comando «copia»
 * del documento (il testo lo mette un ascoltatore di una volta, prima di quello della mappa).
 */
async function copyPlain(textValue) {
  try {
    await navigator.clipboard.writeText(textValue);
    return true;
  } catch {
    // la WebView non lo permette: si passa dal comando copia
  }
  let done = false;
  const once = (event) => {
    event.clipboardData?.setData('text/plain', textValue);
    event.preventDefault();
    event.stopImmediatePropagation();
    done = !!event.clipboardData;
  };
  document.addEventListener('copy', once, true);
  try {
    document.execCommand('copy');
  } catch {
    done = false;
  }
  document.removeEventListener('copy', once, true);
  return done;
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
  // Sui pulsanti Invio e Spazio azionano il comando, non la tela sottostante.
  if ((key === ' ' || key === 'Enter') && event.target.closest?.('button')) return;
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
    if (app.classList.contains('library-open')) {
      openLibrary(false);
      libraryToggle.focus();
    } else if (mode === 'connect' || mode === 'zone') setMode('move');
    else if (scene.filter.text || scene.filter.vlan != null || scene.filter.person) clearFilters();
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
  setPerson(null);
  scene.invalidate();
}

/** Solo gli apparati di una persona accesi sulla mappa (null: tutta la mappa), inquadrati. */
function setPerson(id) {
  const person = id ? (store.map.people ?? []).find((one) => one.id === id) : null;
  scene.filter.person = person?.id ?? null;
  scene.invalidate();
  overview?.render();
  library?.renderPeople();
  showStatus();
  if (!person) return;
  const mine = new Set(store.map.nodes.filter((node) => node.owner === person.id && scene.isShown(node.id)).map((node) => node.id));
  const box = mine.size ? boundsOf(store.map, mine) : null;
  if (box) scene.frameRect(box, { maxZoom: 1.15, right: covered() });
}

let hits = [];
let hitIndex = -1;

const STATE_WORDS = { up: L.T('attivo'), down: L.T('spento'), wait: L.T('da verificare'), unknown: L.T('mai controllato') };

/** "Switch core · attivo · 192.168.10.2": quello che si legge di un apparato. */
function describe(node) {
  return [node.name || KIND[node.kind]?.label || L.T('Apparato'), STATE_WORDS[store.stateOf(node)] ?? '', node.host].filter(Boolean).join(' · ');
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
  say(L.T`${describe(hits[hitIndex])}. ${hitIndex + 1} di ${hits.length}. Esc due volte torna alla mappa intera.`);
  showResults();
}

search.addEventListener('input', () => {
  scene.filter.text = search.value;
  hits = [];
  hitIndex = -1;
  scene.invalidate();
  showResults();
  if (search.value.trim()) say(hits.length ? L.T`${hits.length === 1 ? L.T('1 apparato') : L.T`${hits.length} apparati`}: frecce per scorrerli, Invio per andarci.` : L.T('Nessun apparato.'));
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
    say(L.T('Mappa intera.'));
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
    { header: L.T('Mostra solo una VLAN') },
    { label: L.T('Tutte'), checked: scene.filter.vlan == null, action: () => setVlan(null) },
    'sep',
    ...mapVlans(store.map).slice(0, 200).map((vlan) => ({ label: `VLAN ${vlan.id}`, hint: vlan.name, swatch: `var(--c-${vlan.tone})`, checked: scene.filter.vlan === vlan.id, action: () => setVlan(vlan.id) })),
  ], { width: 240 });
}

// ------------------------------------------------------------------ menu

function mapMenu(anchor = mapButton) {
  const map = store.map;
  popups.menu(anchor, [
    { header: L.T('Le mappe della nota') },
    ...store.doc.maps.map((item) => ({ label: item.name, hint: String(item.nodes.length), checked: item.id === map.id, action: () => switchMap(item.id) })),
    'sep',
    { label: L.T('Nuova mappa'), icon: uiIcons.add, disabled: damaged, action: () => editThen(newMap) },
    { label: L.T('Rinomina...'), icon: uiIcons.pen, disabled: damaged, action: () => editThen(renameMap) },
    { label: L.T('Duplica'), icon: uiIcons.duplicate, disabled: damaged, action: () => editThen(duplicateMap) },
    'sep',
    { label: L.T('Elimina la mappa'), icon: uiIcons.trash, danger: true, disabled: damaged || (store.doc.maps.length === 1 && map.nodes.length === 0 && map.zones.length === 0), action: () => editThen(deleteMap) },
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
  const name = await popups.prompt(editing ? mapButton : mapTabs, { title: L.T('Nuova mappa'), value: store.freeName(L.T('Mappa')), ok: L.T('Crea') });
  if (!name) return;
  rememberView();
  store.addMap(name);
  showMap();
}

async function renameMap() {
  const name = await popups.prompt(mapButton, { title: L.T('Nome della mappa'), value: store.map.name, ok: L.T('Rinomina') });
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
    title: L.T`Eliminare «${map.name}»?`,
    text: count ? L.T`La mappa e i suoi ${count === 1 ? L.T('un apparato') : L.T`${count} apparati`} spariscono dalla nota. Non si può annullare.` : L.T('La mappa sparisce dalla nota.'),
    ok: L.T('Elimina'),
  });
  if (!yes) return;
  store.removeMap();
  showMap();
}

function exportMenu() {
  const map = store.map;
  const blank = map.nodes.length === 0 && map.zones.length === 0;
  popups.menu(exportButton, [
    { header: L.T('Esporta la mappa') },
    { label: L.T('Per ticket…'), icon: uiIcons.shield, disabled: blank && !(map.vlans?.length), title: L.T('Una copia senza dati riservati: nomi, indirizzi e MAC diventano alias, persone e note restano fuori'), action: () => ticketPanel() },
    'sep',
    { label: L.T('Immagine PNG'), icon: uiIcons.image, disabled: blank, action: () => exportPng() },
    { label: L.T('Disegno SVG'), icon: uiIcons.pen, disabled: blank, action: () => exportSvg() },
    { label: L.T('Diagramma draw.io'), icon: uiIcons.layout, disabled: blank, title: L.T('Si apre e si modifica in draw.io (diagrams.net)'), action: () => send({ t: 'export', format: 'drawio', name: fileName(map, '', 'drawio'), text: mapDrawio(map, store, { hidden: scene.showHidden ? null : scene.visible().hidden }) }) },
    'sep',
    { label: L.T('Inventario apparati (CSV)'), icon: uiIcons.table, disabled: map.nodes.length === 0, action: () => send({ t: 'export', format: 'csv', name: fileName(map, L.T('apparati'), 'csv'), ...devicesTable(map, store) }) },
    { label: L.T('Elenco cavi (CSV)'), icon: uiIcons.link, disabled: map.links.length === 0, action: () => send({ t: 'export', format: 'csv', name: fileName(map, L.T('cavi'), 'csv'), ...linksTable(map) }) },
    { label: L.T('Dati della mappa (JSON)'), icon: uiIcons.copy, disabled: blank && !(map.vlans?.length || map.people?.length), title: L.T('Apparati, cavi, zone e VLAN di questa mappa'), action: () => send({ t: 'export', format: 'json', name: fileName(map, '', 'json'), text: mapJson(map) }) },
  ], { width: 250 });
}

/**
 * «Per ticket»: l'anteprima di cosa cambia (alias di esempio, quanti indirizzi e MAC, cosa resta
 * fuori), il consenso per il testo libero e i formati. Ogni file (e il testo copiato) nasce dalla
 * copia ripulita, mai dalla mappa: la mappa non cambia.
 */
function ticketPanel() {
  let text = false;
  const summary = h('ul', { class: 'dm-ticket-list' });
  const paint = () => {
    const { report } = ticketMap(exportable(), { text });
    const d = report.dropped;
    const out = [
      [L.T('Lasciati fuori'), d.people, L.T('persone')], ['', d.owners, L.T('proprietari')], ['', d.serials, L.T('seriali')], ['', d.places, L.T('posizioni')],
      ['', d.access, L.T('accessi')], ['', d.urls, L.T('indirizzi pubblici')], ['', d.notes, 'note'],
    ].filter(([, n]) => n > 0).map(([, n, what]) => `${n} ${what}`);
    summary.replaceChildren(
      h('li', {}, L.T`${report.names} apparati con un alias`, report.examples.length ? h('span', { class: 'dm-ticket-eg' }, ` (${report.examples.map(([from, to]) => `«${from}» → «${to}»`).join(', ')}…)`) : null),
      report.hosts ? h('li', {}, L.T`${report.hosts} indirizzi in 10.99.x.y, le stesse ${report.nets === 1 ? L.T('sottorete') : L.T`${report.nets} sottoreti`}`) : null,
      report.macs ? h('li', {}, L.T`${report.macs} MAC → indirizzi di documentazione`) : null,
      report.ssids ? h('li', {}, L.T`${report.ssids} reti Wi-Fi → «Wi-Fi 1», «Wi-Fi 2»…`) : null,
      out.length ? h('li', {}, L.T`Lasciati fuori: ${out.join(', ')}`) : null,
      h('li', {}, text ? L.T('Note, nomi delle zone e delle VLAN inclusi') : L.T('Zone e VLAN col solo numero, niente note')));
  };
  const consent = h('input', { type: 'checkbox', class: 'dm-check', 'aria-label': L.T('Includi il testo libero') });
  consent.addEventListener('change', () => {
    text = consent.checked;
    paint();
  });
  const make = () => {
    const original = exportable();
    const clean = ticketMap(original, { text }).map;
    return { clean, quiet: ticketStore(store, original) };
  };
  const formats = [
    [L.T('Immagine PNG'), uiIcons.image, async () => {
      const { clean, quiet } = make();
      try {
        send({ t: 'export', format: 'png', name: fileName(clean, 'ticket', 'png'), data: await mapPng(clean, quiet) });
      } catch (problem) {
        send({ t: 'error', text: L.T`L'immagine non si è potuta creare: ${problem?.message ?? problem}` });
      }
    }],
    [L.T('Disegno SVG'), uiIcons.pen, () => {
      const { clean, quiet } = make();
      send({ t: 'export', format: 'svg', name: fileName(clean, 'ticket', 'svg'), text: mapSvg(clean, quiet).svg });
    }],
    [L.T('Apparati (CSV)'), uiIcons.table, () => {
      const { clean, quiet } = make();
      send({ t: 'export', format: 'csv', name: fileName(clean, L.T('ticket apparati'), 'csv'), ...devicesTable(clean, quiet) });
    }],
    [L.T('Cavi (CSV)'), uiIcons.link, () => {
      const { clean } = make();
      send({ t: 'export', format: 'csv', name: fileName(clean, L.T('ticket cavi'), 'csv'), ...linksTable(clean) });
    }],
    [L.T('Dati (JSON)'), uiIcons.copy, () => {
      const { clean } = make();
      send({ t: 'export', format: 'json', name: fileName(clean, 'ticket', 'json'), text: mapJson(clean) });
    }],
    [L.T('Copia come testo'), uiIcons.copy, async () => {
      const { clean, quiet } = make();
      const done = await copyPlain(ticketText(clean, quiet.stateOf));
      hint(done ? L.T('Copiato per il ticket: apparati e collegamenti, con gli alias') : L.T('Gli appunti non rispondono: prova con un file'));
    }],
  ];
  const el = h('div', { class: 'dm-pop dm-ticket', role: 'dialog', 'aria-label': L.T('Esporta per ticket') },
    h('div', { class: 'dm-pop-title' }, L.T('Esporta per ticket')),
    h('div', { class: 'dm-pop-text' }, L.T('Una copia da mandare al supporto: la mappa resta com\'è.')),
    summary,
    h('label', { class: 'dm-ticket-consent' }, consent, h('span', {}, L.T('Includi note e nomi di zone e VLAN (testo libero)'))),
    h('div', { class: 'dm-ticket-formats' }, formats.map(([label, path, run]) => h('button', {
      class: 'dm-button small dm-press',
      type: 'button',
      onclick: async () => {
        popups.close();
        await run();
      },
    }, icon(path, 13), h('span', {}, label)))));
  paint();
  popups.open(el, exportButton);
  el.querySelector('.dm-ticket-formats .dm-button')?.focus();
}

/** Quello che si esporta come immagine: tutta la mappa, bolle aperte, senza i nascosti (a meno che si stiano mostrando). */
function exportable() {
  return scene.showHidden ? store.map : withoutHidden(store.map, scene.visible().hidden);
}

async function exportPng() {
  try {
    send({ t: 'export', format: 'png', name: fileName(store.map, '', 'png'), data: await mapPng(exportable(), store) });
  } catch (problem) {
    send({ t: 'error', text: L.T`L'immagine non si è potuta creare: ${problem?.message ?? problem}` });
  }
}

function exportSvg() {
  send({ t: 'export', format: 'svg', name: fileName(store.map, '', 'svg'), text: mapSvg(exportable(), store).svg });
}

function contextMenu(x, y, hit, world) {
  const ro = store.readonly;
  let items;
  if (hit.type === 'node') {
    const node = store.find(hit.id);
    // da SNMP: gli apparati scelti (o quello sotto il mouse), solo se c'e' qualche lettura
    const ids = store.sel.has(hit.id) ? store.selected('node').map((one) => one.id) : [hit.id];
    const known = !ro && [...store.snmp.values()].some((one) => one?.ok);
    const renames = known ? snmpRenames(ids) : [];
    const cables = known ? snmpCables(ids) : null;
    items = [
      { label: L.T('Rinomina'), icon: uiIcons.pen, disabled: ro, hint: 'F2', action: () => inspector.focus('name') },
      { label: L.T('Duplica'), icon: uiIcons.duplicate, disabled: ro, hint: shortcut('D'), action: () => duplicate() },
      known ? 'sep' : null,
      known ? { label: L.T('Rinomina da SNMP'), icon: uiIcons.pen, disabled: renames.length === 0, title: renameTitle(renames), action: () => renameFromSnmp(ids) } : null,
      known ? { label: L.T('Collega da SNMP'), icon: uiIcons.link, disabled: cables.links.length + cables.patches.length === 0, title: cableTitle(cables.links.length + cables.patches.length), action: () => connectFromSnmp(ids) } : null,
      node?.host ? 'sep' : null,
      node?.host ? { label: L.T('Controlla adesso'), icon: uiIcons.pulse, action: () => send({ t: 'check', host: node.host }) } : null,
      node?.host ? { label: L.T('Apri nella pagina Rete'), icon: uiIcons.open, action: () => send({ t: 'reveal', host: node.host }) } : null,
      'sep',
      ...foldItems(hit.id),
      store.selected('node').length >= 1 ? { label: L.T('Raggruppa in una zona'), icon: uiIcons.zone, disabled: ro, action: () => addZone() } : null,
      ro ? null : { label: node?.hide ? L.T('Rimetti sulla mappa') : L.T('Nascondi'), icon: node?.hide ? uiIcons.eye : uiIcons.eyeOff, title: L.T('Con tutto quello che ha sotto; si rivede da «Mostra i nascosti»'), action: () => hideNodes(store.selected('node').map((one) => one.id), !node?.hide) },
      { label: L.T('Elimina'), icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else if (hit.type === 'link') {
    items = [
      { label: L.T('Scambia i capi'), icon: uiIcons.swap, disabled: ro, action: () => store.swapEnds(hit.id) },
      'sep',
      { label: L.T('Elimina il cavo'), icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else if (hit.type === 'zone') {
    const zone = store.find(hit.id);
    items = [
      { label: L.T('Rinomina'), icon: uiIcons.pen, disabled: ro, action: () => inspector.focus('name') },
      { label: L.T('Seleziona gli apparati'), icon: uiIcons.pointer, action: () => store.select(store.map.nodes.filter((n) => centerOf(n).x >= zone.x && centerOf(n).x <= zone.x + zone.w && centerOf(n).y >= zone.y && centerOf(n).y <= zone.y + zone.h).map((n) => n.id)) },
      'sep',
      { label: L.T('Elimina la zona'), icon: uiIcons.trash, danger: true, disabled: ro, action: () => removeSelection() },
    ];
  } else {
    items = [
      { label: L.T('Aggiungi un apparato...'), icon: uiIcons.add, disabled: ro, action: () => kindPicker(popups, x, y, (kind) => {
        const node = store.addNode(kind, world.x - sizeOf({ kind }).w / 2, world.y - sizeOf({ kind }).h / 2);
        added(node);
      }) },
      { label: L.T('Incolla'), icon: uiIcons.copy, disabled: ro || !clip, hint: shortcut('V'), action: () => pasteFragment(clip) },
      'sep',
      { label: L.T('Seleziona tutto'), icon: uiIcons.pointer, hint: shortcut('A'), action: () => store.selectAll() },
      { label: L.T('Adatta alla finestra'), icon: uiIcons.fit, hint: shortcut('0'), action: () => fitAll() },
      { label: L.T('Disponi'), icon: uiIcons.layout, disabled: ro, action: () => arrangeNow() },
      'sep',
      ...layoutItems().filter((item) => item && typeof item === 'object' && !item.header && item.icon !== uiIcons.layout && item.icon !== uiIcons.layoutRight),
    ];
  }
  popups.menu({ x, y }, items, { width: 240 });
}

/** Comprimi o espandi i figli di un apparato (se ne ha), nel menu del destro. */
function foldItems(id) {
  const seen = scene.visible();
  const kids = under(seen.tree, id).length;
  if (kids === 0) return [];
  const folded = seen.bubbles.some((bubble) => bubble.id === id);
  return [{
    label: folded ? L.T`Espandi i figli (${kids})` : L.T`Comprimi i figli (${kids})`,
    icon: uiIcons.group,
    hint: L.T('clic centrale'),
    action: () => fold(id, !folded),
  }];
}

// ------------------------------------------------------------------ SNMP

/** Gli apparati da leggere via SNMP: l'interruttore acceso, un indirizzo, un tipo che lo prevede. */
const snmpNodes = () => store.map.nodes.filter((node) => node.snmp && node.host && SNMP_KINDS.has(node.kind));

/** Con quale accesso e' partita l'ultima lettura di ogni indirizzo, e quelle da rifare appena tornano. */
const askedWith = new Map();
const askAgain = new Set();
/** «Leggi l'apparato»: gli indirizzi la cui scheda si completa quando torna la lettura ({ id, at }). */
const fillWanted = new Map();

/**
 * Chiede all'app la lettura di un apparato (torna con dm.snmp). Non se ce n'e' gia' una in giro;
 * non se l'ultima e' di meno di 10 minuti fa, a meno di force (il pulsante «Leggi ora»).
 */
function askSnmp(node, force = false) {
  const key = hostKey(node.host);
  if (!key) return;
  const want = node.access ?? '';
  if (store.snmpWaiting(node, SNMP_LOST)) {
    // ce n'e' gia' una in giro (l'app non ne fa due insieme): se era con un altro accesso, se ne
    // rifa' una appena torna quella
    if ((askedWith.get(key) ?? '') !== want) askAgain.add(key);
    return;
  }
  const last = store.snmp.get(key);
  if (!force && last && Date.now() - last.seenAt < SNMP_EVERY - 5000) return;
  store.snmpBusy.set(key, Date.now());
  askedWith.set(key, want);
  askAgain.delete(key);
  send(snmpAsk('snmp', node));
  inspector.refresh('snmp');
}

/**
 * La domanda all'app per un apparato: l'indirizzo, il modello scritto sulla scheda (aiuta a
 * riconoscere quello vero: le console UniFi non lo dicono), l'accesso scelto (solo il nome: le
 * credenziali stanno nell'app) e il MAC (sulla console UniFi distingue gli apparati).
 */
function snmpAsk(t, node) {
  const ask = { t, host: node.host.trim() };
  if (node.model) ask.model = node.model;
  if (node.access) ask.access = node.access;
  const mac = macKey(node.mac);
  if (mac) ask.mac = mac;
  if (t === 'snmp' && !node.access) {
    const consoles = mapConsoles(node);
    if (consoles.length) ask.consoles = consoles;
  }
  return ask;
}

/**
 * Le console UniFi della mappa, per un apparato in «Automatico»: gli altri apparati che si leggono
 * con un accesso API UniFi, col nome dell'accesso e il loro indirizzo (prima quelli che l'ultima
 * volta hanno risposto). Se l'apparato in SNMP non risponde, l'app lo chiede a loro: la chiave va
 * dove va gia' quando si leggono. Al massimo 4.
 */
function mapConsoles(node) {
  const own = hostKey(node.host);
  const found = [];
  for (const one of store.map.nodes) {
    const name = String(one.access ?? '').trim().toLowerCase();
    const access = name ? store.access.find((item) => item.name.toLowerCase() === name) : null;
    const host = String(one.host ?? '').trim();
    const key = hostKey(host);
    if (access?.kind !== 'unifi' || !key || key === own || found.some((seen) => seen.access === access.name && seen.key === key)) continue;
    found.push({ access: access.name, host, key, ok: store.snmp.get(key)?.ok ? 1 : 0 });
  }
  return found.sort((a, b) => b.ok - a.ok).slice(0, 4).map(({ access, host }) => ({ access, host }));
}

// ------------------------------------------------------------------ collegamento automatico

const wireSig = (node) => `${hostKey(node.host)}|${macKey(node.mac)}`;

/** Gli apparati appena messi dalla persona: il cavo, se una lettura li vede gia' su una porta. */
function waitWire(ids) {
  for (const id of ids) {
    const node = store.node(id);
    if (node && !NO_AUTO_WIRE.has(node.kind)) waitingWire.set(id, { since: Date.now(), sig: wireSig(node) });
  }
  // dopo il gesto che li ha messi: chi tira un cavo dalla porta lo collega lui
  scheduleWire(0);
}

function scheduleWire(delay = 700) {
  clearTimeout(wireTimer);
  wireTimer = setTimeout(() => autoWire(), delay);
}

/**
 * Il collegamento automatico: chi aspetta il cavo e una lettura vede su una porta (LLDP, CDP,
 * MNDP o la tabella MAC di uno switch) lo prende, con porta e velocita', in un passo solo di
 * Annulla. Solo in modifica: in vista aspetta. Per chi e' nuovo o ha appena avuto indirizzo o MAC
 * e non si trova, gli switch letti si rileggono (al piu' una volta al minuto).
 */
function autoWire() {
  if (store.readonly || damaged || waitingWire.size === 0) return;
  const now = Date.now();
  const readings = snmpNodes().map((one) => ({ node: one, report: store.snmpOf(one) })).filter((one) => one.report?.ok);
  const context = { ...snmpContext(), readings };
  const links = [];
  const wired = [];
  let changed = false;
  for (const [id, wait] of waitingWire) {
    const node = store.node(id);
    // su un'altra mappa della nota: aspetta che si torni li'
    if (!node && now - wait.since <= WIRE_WAIT && store.doc.maps.some((one) => one !== store.map && one.nodes.some((other) => other.id === id))) continue;
    // sparito (Annulla), diventato VM o container, gia' collegato a mano, o in attesa da troppo: non aspetta piu'
    if (!node || NO_AUTO_WIRE.has(node.kind) || now - wait.since > WIRE_WAIT || store.map.links.some((link) => link.a === id || link.b === id)) {
      waitingWire.delete(id);
      continue;
    }
    const sig = wireSig(node);
    if (sig !== wait.sig) {
      wait.sig = sig;
      wait.fresh = true;
    }
    const wires = autoWires(store.map, node, context);
    if (wires.length === 0) {
      if (wait.fresh !== false && sig !== '|') changed = true;
      wait.fresh = false;
      continue;
    }
    waitingWire.delete(id);
    links.push(...wires.map(({ a, b, extra }) => ({ a, b, extra })));
    wired.push({ node, wires });
  }
  if (links.length) {
    store.cut();
    store.applyAll({ links });
    store.cut();
    hint(wiredText(wired));
  }
  if (changed) askWiring();
}

/** Gli switch (router, firewall, AP) letti da piu' di un minuto si rileggono: forse il nuovo e' appena arrivato. */
function askWiring() {
  if (!front || Date.now() - wireAsked < 60_000) return;
  wireAsked = Date.now();
  for (const node of snmpNodes()) {
    const last = store.snmp.get(hostKey(node.host));
    if (WIRING_KINDS.has(node.kind) && (!last || Date.now() - last.seenAt > 60_000)) askSnmp(node, true);
  }
}

/** Cosa si e' collegato da solo, in una riga: «AP» alla porta 5 di «Switch» · 1G · tabella MAC; piu' d'uno, i nomi. */
function wiredText(wired) {
  const nameOf = (node) => node.name || KIND[node.kind]?.label || L.T('apparato');
  const via = { lldp: 'LLDP', cdp: 'CDP', mndp: 'MNDP', mac: L.T('tabella MAC') };
  if (wired.length === 1 && wired[0].wires.length === 1) {
    const { node, wires: [wire] } = wired[0];
    const where = wire.extra.kind === 'wifi' ? L.T`in Wi-Fi su «${nameOf(wire.owner)}»`
      : wire.label ? L.T`alla porta ${wire.label} di «${nameOf(wire.owner)}»`
        : wire.behind ? L.T`dietro «${nameOf(wire.owner)}»` : L.T`a «${nameOf(wire.owner)}»`;
    const parts = [L.T`Collegato da solo: «${nameOf(node)}» ${where}`, wire.extra.speed, via[wire.via]].filter(Boolean);
    return L.T`${parts.join(' · ')}. Si annulla con Annulla`;
  }
  const names = wired.map(({ node }) => L.quote(nameOf(node)));
  const shown = names.length > 4 ? [...names.slice(0, 3), L.T`altri ${names.length - 3}`] : names;
  const list = shown.length > 1 ? L.T`${shown.slice(0, -1).join(', ')} e ${shown[shown.length - 1]}` : shown[0];
  return L.T`Collegati da soli: ${list}. Si annulla con Annulla`;
}

/** Le velocita' dei cavi automatici come le dicono le porte lette: senza Annulla, anche in vista. */
function followSpeeds() {
  if (damaged) return;
  const list = autoSpeeds(store.map, (one) => store.snmpOf(one));
  if (list.length) store.followSpeeds(list);
}

/** Il giro delle letture: solo mentre la mappa si vede, ogni apparato ogni 10 minuti. */
function snmpTick() {
  // «Leggi l'apparato» senza risposta dall'app: non si aspetta piu'
  for (const [key, one] of fillWanted) {
    if (Date.now() - one.at > SNMP_LOST + 5000) {
      fillWanted.delete(key);
      inspector.refresh('snmp');
    }
  }
  if (!front || !automatic) return;
  for (const node of snmpNodes()) askSnmp(node);
}

/**
 * Quello che «Leggi l'apparato» mette da solo sulla scheda: quello che l'apparato dice di se'
 * secondo il suo tipo (il pannello delle porte e degli SFP, gli alloggiamenti dei dischi, modello,
 * firmware, seriale, tipo, posizione; di un UPS la potenza e l'autonomia). Solo i campi vuoti o
 * quelli che il modello dice per certo: i cavi, le VLAN e gli altri apparati li porta «Esplora la rete».
 */
const OWN_OFFERS = ['panel', 'bays', 'card'];

/** «Leggi l'apparato»: lo legge adesso e, quando la lettura torna, ne completa la scheda (in sola vista legge e basta). */
function readAndFill(id) {
  const node = store.node(id);
  if (!node?.snmp || !node.host) return;
  if (!store.readonly) fillWanted.set(hostKey(node.host), { id, at: Date.now() });
  askSnmp(node, true);
  inspector.refresh('snmp');
}

/** Le parti della scheda completate, in parole: «8 porte e 2 SFP», «4 alloggiamenti», «modello e firmware». */
function filledText(list) {
  const parts = [];
  for (const one of list) {
    const patch = one.apply.patches[0]?.patch ?? {};
    if (one.kind === 'panel') parts.push(`${plural(patch.ports ?? 0, L.T('porta'), L.T('porte'))}${patch.sfp ? L.T` e ${patch.sfp} SFP` : ''}`);
    else if (one.kind === 'bays') parts.push(plural(patch.bays ?? 0, L.T('alloggiamento per i dischi'), L.T('alloggiamenti per i dischi')));
    else parts.push(...(one.card?.said ?? []));
  }
  return parts.length > 1 ? L.T`${parts.slice(0, -1).join(', ')} e ${parts.at(-1)}` : parts[0] ?? '';
}

/** La lettura chiesta da «Leggi l'apparato» e' tornata: la scheda prende quello che dice (un passo di Annulla). */
function fillFromReading(id) {
  const node = store.node(id);
  if (!node || store.readonly || damaged) return;
  const report = store.snmpOf(node);
  const who = L.quote(node.name || KIND[node.kind]?.label || node.host);
  if (!report?.ok) {
    hint(L.T`${who} non si è fatto leggere: la scheda resta com'era (il motivo è nella linguetta Lettura)`, 'crit');
    return;
  }
  const own = (snmpView(id)?.proposals ?? [])
    .filter((one) => OWN_OFFERS.includes(one.kind) && one.other === id)
    .sort((a, b) => OWN_OFFERS.indexOf(a.kind) - OWN_OFFERS.indexOf(b.kind));
  if (own.length === 0) {
    hint(L.T`${who} letto: la scheda ha già tutto quello che dice`);
    return;
  }
  store.applyAll(mergeProposals(own.map((one) => ({ ...one, from: id }))));
  hint(L.T`${who} letto, scheda completata: ${filledText(own)}. Si annulla con Annulla`);
}

setInterval(snmpTick, 15_000);

/** Quello che serve alle proposte e al verso del traffico: gli host, l'albero della mappa, le letture buone. */
function snmpContext() {
  return {
    hostOf: (one) => store.hostOf(one),
    tree: scene.visible().tree,
    reports: snmpNodes().map((one) => store.snmpOf(one)).filter((one) => one?.ok),
    kindBetween: (a, b) => store.kindBetween(a, b),
  };
}

/** La lettura di un apparato per la sua scheda: com'e' andata, se e' in corso, le proposte, le porte piu' trafficate. */
function snmpView(id) {
  const node = store.node(id);
  if (!node) return null;
  const report = store.snmpOf(node);
  const busy = store.snmpWaiting(node, SNMP_LOST);
  if (!report?.ok) return { report, busy, proposals: [], top: [], uplink: null };
  const context = snmpContext();
  const proposals = store.readonly ? [] : proposalsFor(store.map, node, report, context);
  return { report, busy, proposals, top: busiest(report), uplink: uplinkOf(store.map, node, report, context)?.index ?? null };
}

/**
 * Applica le proposte della scheda di un apparato (tutte, se list e' null): un passo solo di
 * Annulla. I cavi uno per coppia, e sullo stesso cavo la porta di ogni capo la dice lui.
 */
function applySnmp(id, list) {
  if (store.readonly) return;
  const chosen = list ?? proposalsOf(id);
  if (chosen.length === 0) return;
  const before = store.map.links.length;
  const vlansBefore = store.map.vlans?.length ?? 0;
  store.applyAll(mergeProposals(chosen));
  const added = store.map.links.length - before;
  const vlans = (store.map.vlans?.length ?? 0) - vlansBefore;
  const fixed = chosen.filter((one) => one.kind !== 'link' && one.kind !== 'vlans').length;
  const said = [
    added ? (added === 1 ? L.T('1 cavo nuovo') : L.T`${added} cavi nuovi`) : '',
    vlans ? (vlans === 1 ? L.T('1 VLAN nuova') : L.T`${vlans} VLAN nuove`) : '',
    fixed ? (fixed === 1 ? L.T('1 correzione') : L.T`${fixed} correzioni`) : '',
  ].filter(Boolean).join(', ').replace(/, ([^,]*)$/, L.T(' e $1'));
  if (said) hint(L.T`Fatto: ${said}. Si annulla con Annulla`);
}

/**
 * Piu' proposte in un passo solo ({ links, patches, vlans } per store.applyAll): un cavo per coppia
 * di apparati; sullo stesso cavo la porta di ogni capo la dice chi lo legge (from), il resto il
 * primo che lo dice; sulla scheda di un apparato vale l'ultima (la sua lettura, dopo la scansione).
 */
function mergeProposals(list) {
  const links = new Map();
  const cables = new Map();
  const cards = new Map();
  const vlans = [];
  for (const one of list) {
    const from = one.from ?? '';
    for (const link of one.apply?.links ?? []) {
      const pair = [link.a, link.b].sort().join('|');
      const had = links.get(pair);
      if (!had) {
        links.set(pair, { a: link.a, b: link.b, extra: { ...link.extra } });
        continue;
      }
      const own = had.a === link.a ? 'pa' : 'pb';
      const other = own === 'pa' ? 'pb' : 'pa';
      if (link.extra?.pa) had.extra[own] = link.extra.pa;
      if (link.extra?.pb && !had.extra[other]) had.extra[other] = link.extra.pb;
      for (const field of ['speed', 'vlan', 'lag']) if (link.extra?.[field] && !had.extra[field]) had.extra[field] = link.extra[field];
    }
    for (const { id, patch } of one.apply?.patches ?? []) {
      const item = store.find(id);
      if (!item || !patch) continue;
      if (store.typeOf(id) !== 'link') {
        cards.set(id, { ...cards.get(id), ...patch });
        continue;
      }
      const own = item.a === from ? 'pa' : item.b === from ? 'pb' : '';
      if (!cables.has(id)) cables.set(id, {});
      const edit = cables.get(id);
      for (const [field, value] of Object.entries(patch)) if (field === own || !(field in edit)) edit[field] = value;
    }
    vlans.push(...(one.apply?.vlans ?? []));
  }
  const patches = [...cards, ...cables].map(([id, patch]) => ({ id, patch }));
  return { links: [...links.values()], patches, vlans };
}

/** Chi dice un nome: «SNMP», «LLDP», «l'API UniFi». */
const whoSays = (from) => (String(from).startsWith('API') ? `l'${from}` : String(from));

/**
 * Le proposte della scheda di un apparato, in un elenco solo: i campi vuoti che la scansione sa, il
 * nome che dicono le letture, quello che le letture degli altri apparati vedono di lui (i cavi verso
 * di lui, la sua scheda) e le proposte della sua lettura. Ognuna { key, kind, title, detail, hint,
 * from, apply: { links, patches, vlans } }; from e' chi la dice (per le porte dei cavi).
 */
function proposalsOf(id) {
  const node = store.node(id);
  if (!node || store.readonly) return [];
  const out = [];
  const renamed = snmpRenames([id])[0] ?? null;
  // il nome che dicono le letture vale piu' di quello della scansione: quello non si propone
  const net = fromNetwork(node, node.host ? store.hostOf(node) : null, renamed ? ['name'] : []);
  if (net) {
    out.push({
      key: 'net', kind: 'net', from: id, title: L.T`Dalla scansione: ${net.said.join(', ')}`, detail: net.shown.join(' · '), hint: '',
      apply: { links: [], patches: [{ id, patch: net.patch }] },
    });
  }
  if (renamed) {
    out.push({
      key: 'name', kind: 'name', from: id, title: L.T`Nome: «${renamed.name}»`, detail: L.T`Lo dice ${whoSays(renamed.from)}`, hint: '',
      apply: { links: [], patches: [{ id, patch: { name: renamed.name } }] },
    });
  }
  const own = snmpView(id)?.proposals ?? [];
  const rest = [...snmpFromOthers(node, own), ...own.map((one) => ({ ...one, from: id }))];
  // il nome lo propone gia' «Nome»: le schede di questo apparato non lo ripetono
  out.push(...(renamed ? rest.map((one) => (one.kind === 'card' && one.other === id ? withoutName(one) : one)).filter(Boolean) : rest));
  return out;
}

/** Una proposta della scheda senza il nome; null se non resta niente da proporre. */
function withoutName(proposal) {
  const at = proposal.card?.said.indexOf(L.T('nome')) ?? -1;
  if (at < 0) return proposal;
  const said = proposal.card.said.filter((_, i) => i !== at);
  const shown = proposal.card.shown.filter((_, i) => i !== at);
  if (said.length === 0) return null;
  const patches = proposal.apply.patches.map((one) => {
    const { name, ...patch } = one.patch;
    return { ...one, patch };
  });
  return {
    ...proposal,
    title: L.T`Scheda: ${said.join(', ')}`,
    detail: `${shown.join(' · ')} · ${proposal.card.via}`,
    card: { ...proposal.card, said, shown },
    apply: { ...proposal.apply, patches },
  };
}

/**
 * Quello che le letture degli altri apparati vedono di node, detto dalla sua parte: i cavi verso di
 * lui, le porte di quelli che ci sono, la sua scheda (LLDP-MED, CDP). Un cavo che propone gia' la
 * sua lettura (own) non si ripete.
 */
function snmpFromOthers(node, own) {
  const pairs = new Set(own.filter((one) => one.kind === 'link').map((one) => one.other));
  const out = [];
  for (const { from, proposal } of snmpKnowledge().about) {
    if (from === node.id || proposal.other !== node.id) continue;
    if (proposal.kind === 'link' && pairs.has(from)) continue;
    const reader = store.node(from);
    const who = L.quote(reader?.name || KIND[reader?.kind]?.label || L.T('Apparato'));
    const title = proposal.kind === 'link' ? L.T`Collega ${who}`
      : proposal.kind === 'ports' ? L.T`Cavo con ${who}`
        : proposal.card ? L.T`Scheda: ${proposal.card.said.join(', ')}` : proposal.title;
    out.push({ ...proposal, key: `${from}/${proposal.key}`, from, title, seen: L.T`Dalla lettura di ${who}` });
  }
  return out;
}

/** «Nuovo accesso…» dalla scheda: l'app apre la finestra dell'accesso col tipo e la versione scelti. */
function askNewAccess(id, kind, version) {
  const node = store.node(id);
  if (!node || store.readonly) return;
  send({ t: 'access-new', node: node.id, kind: ['unifi', 'mikrotik'].includes(kind) ? kind : 'snmp', version: ['1', '2c', '3'].includes(version) ? version : '', host: String(node.host ?? '').trim(), name: '' });
}

/**
 * «Modifica «nome»…»: la finestra dell'accesso nell'app (le credenziali restano li'). Se lo si
 * rinomina, gli apparati che lo usavano seguono il nome nuovo (dm.accessRenamed).
 */
function askEditAccess(id, name) {
  const node = store.node(id);
  const access = store.access.find((one) => one.name.toLowerCase() === String(name ?? '').trim().toLowerCase());
  if (!node || !access || store.readonly) return;
  send({ t: 'access-edit', node: node.id, name: access.name });
}

// ------------------------------------------------------------------ da SNMP: nomi e cavi

/**
 * Quello che le letture sanno della mappa, rifatto solo quando cambia qualcosa: i nomi
 * (snmpNames) e, per ogni apparato letto, i cavi che mancano e le porte di quelli che ci sono.
 * Serve a «Rinomina da SNMP» e «Collega da SNMP» (la scheda, il menu del destro, la selezione).
 */
let snmpMemo = { key: '', names: new Map(), cables: [], about: [] };
function snmpKnowledge() {
  const key = `${store.map.id}|${store.revision}|${store.snmpRevision}|${store.hostsRevision}|${store.readonly}`;
  if (snmpMemo.key === key) return snmpMemo;
  const reports = [...store.snmp.values()].filter((one) => one?.ok);
  const names = snmpNames(store.map, { hostOf: (one) => store.hostOf(one), reportOf: (one) => store.snmpOf(one), reports });
  const cables = [];
  // e quello che ogni lettura dice degli altri apparati (i cavi, la scheda dei vicini): per la
  // sezione Proposte della loro scheda
  const about = [];
  for (const node of snmpNodes()) {
    for (const proposal of snmpView(node.id)?.proposals ?? []) {
      if (proposal.kind === 'link' || proposal.kind === 'ports') cables.push({ from: node.id, proposal });
      if ((proposal.kind === 'link' || proposal.kind === 'ports' || proposal.kind === 'card') && proposal.other !== node.id) about.push({ from: node.id, proposal });
    }
  }
  snmpMemo = { key, names, cables, about };
  return snmpMemo;
}

/** I nomi nuovi per gli apparati ids: [{ id, name, from }], solo dove le letture ne sanno uno diverso. */
function snmpRenames(ids) {
  const { names } = snmpKnowledge();
  const out = [];
  for (const id of ids) {
    const node = store.node(id);
    const known = names.get(id);
    if (node && known && known.name.toLowerCase() !== String(node.name ?? '').trim().toLowerCase()) out.push({ id, name: known.name, from: known.from });
  }
  return out;
}

/**
 * I cavi che le letture vedono per gli apparati ids (anche dall'altra parte: un PC sta sulla
 * porta di uno switch letto). Un collegamento per coppia: se lo vedono tutti e due i capi, la
 * porta di ciascuno la dice lui. { links: [{ a, b, extra }], patches: [{ id, patch }] }.
 */
function snmpCables(ids) {
  const wanted = new Set(ids);
  const seen = snmpKnowledge().cables.filter(({ from, proposal }) => wanted.has(from) || wanted.has(proposal.other));
  const { links, patches } = mergeProposals(seen.map(({ from, proposal }) => ({ ...proposal, from })));
  return { links, patches };
}

function renameTitle(list) {
  if (list.length === 0) return L.T('Le letture SNMP non sanno nomi diversi');
  return list.length === 1 ? L.T`Diventa «${list[0].name}», il nome che dice ${list[0].from}` : L.T`${list.length} apparati prendono il nome che dicono SNMP e l'API della marca`;
}

function cableTitle(count) {
  if (count === 0) return L.T('Le letture SNMP non vedono cavi nuovi');
  return count === 1 ? L.T('Un cavo (o le sue porte) da quello che vedono le letture') : L.T`${count} cavi (o le loro porte) da quello che vedono le letture`;
}

/** «Rinomina da SNMP»: gli apparati ids prendono il nome che le letture sanno di loro; un passo di Annulla. */
function renameFromSnmp(ids) {
  if (store.readonly) return;
  const list = snmpRenames(ids);
  if (list.length === 0) {
    hint(ids.length === 1 ? L.T('Le letture SNMP non sanno un nome diverso per questo apparato') : L.T('Le letture SNMP non sanno nomi diversi per questi apparati'));
    return;
  }
  store.applyAll({ patches: list.map(({ id, name }) => ({ id, patch: { name } })) });
  hint(list.length === 1 ? L.T`Ora si chiama «${list[0].name}» (da ${list[0].from}). Si annulla con Annulla` : L.T`${list.length} apparati rinominati da SNMP. Si annulla con Annulla`);
}

/** «Collega da SNMP»: i cavi che le letture vedono per gli apparati ids, e le loro porte; un passo di Annulla. */
function connectFromSnmp(ids) {
  if (store.readonly) return;
  const { links, patches } = snmpCables(ids);
  if (links.length + patches.length === 0) {
    hint(ids.length === 1 ? L.T('Le letture SNMP non vedono cavi nuovi per questo apparato') : L.T('Le letture SNMP non vedono cavi nuovi per questi apparati'));
    return;
  }
  const added = store.applyAll({ links, patches }).length;
  const said = [added ? plural(added, L.T('cavo nuovo'), L.T('cavi nuovi')) : '', patches.length ? plural(patches.length, L.T('cavo sistemato'), L.T('cavi sistemati')) : ''].filter(Boolean).join(L.T(' e '));
  hint(L.T`Da SNMP: ${said}. Si annulla con Annulla`);
}

/** La lettura accesa (o spenta) per gli apparati ids che hanno un indirizzo; un passo di Annulla. */
function setRead(ids, on) {
  if (store.readonly) return;
  const going = ids.map((id) => store.node(id)).filter((node) => node?.host && SNMP_KINDS.has(node.kind) && node.snmp !== on);
  if (going.length === 0) return;
  store.applyAll({ patches: going.map((node) => ({ id: node.id, patch: { snmp: on } })) });
  if (on) for (const node of going) askSnmp(store.node(node.id), true);
  hint(L.T`${on ? L.T('Lettura accesa') : L.T('Lettura spenta')} per ${plural(going.length, L.T('apparato'), L.T('apparati'))}. Si annulla con Annulla`);
}

/** Lo stesso accesso (solo il nome; '' e' Automatico) per gli apparati ids; si rileggono con quello. */
function setAccess(ids, name) {
  if (store.readonly) return;
  const going = ids.map((id) => store.node(id)).filter((node) => node && SNMP_KINDS.has(node.kind) && (node.access ?? '') !== name);
  if (going.length === 0) return;
  store.applyAll({ patches: going.map((node) => ({ id: node.id, patch: { access: name } })) });
  for (const node of going) {
    const now = store.node(node.id);
    if (now?.snmp && now.host) askSnmp(now, true);
  }
  hint(L.T`Accesso ${name ? L.quote(name) : L.T('automatico')} per ${plural(going.length, L.T('apparato'), L.T('apparati'))}. Si annulla con Annulla`);
}

// ------------------------------------------------------------------ esplorazione SNMP

/**
 * L'esplorazione a cascata («Esplora la rete da qui», explore.js), una per volta. exploring,
 * mentre l'app legge: { seedId, mapId, host, done, waiting, silent, vendors, timer }; explored,
 * finita: { seedId, mapId, host, read, silent, cut, vendors, at }. Le letture arrivano con
 * dm.snmp e restano nello store per indirizzo: il piano si rifa' ogni volta che si rivede, sulla
 * mappa com'e' in quel momento (quello che c'e' gia' non si propone due volte).
 */
let exploring = null;
let explored = null;
/** L'app si ferma a cinque minuti: se per sette non dice niente, l'esplorazione e' persa. */
const EXPLORE_LOST = 7 * 60_000;
/** Le marche dei MAC che si tengono (l'app le manda con ogni lettura). */
const MOST_VENDORS = 16_384;

const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
const sameSeed = (one, id) => !!one && one.seedId === id && one.mapId === store.map.id;

/**
 * Parte dall'apparato id: l'app lo legge, poi i vicini a cascata (dm.snmpExplore dice come va).
 * auto: e' partita da sola, perche' il router e' appena stato inserito (autoExplore).
 */
function exploreStart(id, auto = false) {
  const node = store.node(id);
  const host = node?.host?.trim() ?? '';
  if (!node || store.readonly || !node.snmp || !host || !SNMP_KINDS.has(node.kind)) return;
  if (exploring) {
    hint(L.T('C\'è già un\'esplorazione in corso: si aspetta che finisca'), 'crit');
    return;
  }
  popups.close();
  exploring = { seedId: id, mapId: store.map.id, host, done: 0, waiting: 0, silent: 0, vendors: new Map(), timer: setTimeout(exploreLost, EXPLORE_LOST) };
  explored = null;
  send(snmpAsk('snmp-explore', node));
  hint(auto
    ? L.T`${node.name || host} risponde: DuckNote raccoglie tutto quello che sa (apparati, client, reti) e poi lo mostra`
    : L.T`Esplorazione da ${node.name || host}: DuckNote legge l'apparato e poi i vicini, a cascata`);
  inspector.refresh('snmp');
}

function exploreLost() {
  if (!exploring) return;
  exploring = null;
  hint(L.T('L\'esplorazione SNMP non ha più risposto'), 'crit');
  inspector.refresh('snmp');
}

/** Un passo o la fine dell'esplorazione, dall'app (MapFeed.ExploreStep, MapFeed.ExploreDone). */
function exploreStep(step) {
  const o = step && typeof step === 'object' ? step : {};
  if (!exploring || String(o.seed ?? '').trim().toLowerCase() !== exploring.host.toLowerCase()) return;
  const count = (value) => (Number.isInteger(value) && value >= 0 ? value : 0);
  if (o.vendors && typeof o.vendors === 'object') {
    for (const [mac, vendor] of Object.entries(o.vendors)) {
      const key = macKey(mac);
      if (exploring.vendors.size >= MOST_VENDORS) break;
      if (key && typeof vendor === 'string' && vendor.trim()) exploring.vendors.set(key, vendor.trim().slice(0, 60));
    }
  }
  if (o.state === 'running') {
    exploring.done = count(o.done);
    exploring.waiting = count(o.waiting);
    exploring.silent = count(o.silent);
  } else {
    const was = exploring;
    clearTimeout(was.timer);
    exploring = null;
    if (o.state === 'done') {
      const read = (Array.isArray(o.read) ? o.read : []).filter((one) => typeof one === 'string' && one.trim()).slice(0, 256);
      explored = { seedId: was.seedId, mapId: was.mapId, host: was.host, read, silent: count(o.silent), cut: o.cut === true, vendors: was.vendors, at: Date.now() };
      exploreFinished();
    } else if (o.state === 'busy') hint(L.T('C\'è già un\'esplorazione in corso: si aspetta che finisca'), 'crit');
    else hint(L.T`Esplorazione da ${was.host} non riuscita`, 'crit');
  }
  inspector.refresh('snmp');
  showStatus();
}

/** Finita: il riepilogo si apre da solo se si sta guardando quella mappa e si puo' modificare. */
function exploreFinished() {
  const seed = store.node(explored.seedId);
  if (!seed || explored.mapId !== store.map.id) return;
  if (explored.read.length === 0) {
    hint(L.T`${seed.name || explored.host} non ha risposto via SNMP: niente da esplorare`, 'crit');
    return;
  }
  if (!front || damaged || popups.isOpen) {
    explored.pending = true;
    hint(L.T('Esplorazione finita: «Rivedi» nella barra in basso o nella scheda dell\'apparato'));
    return;
  }
  exploreReview();
}

/** Le letture dell'esplorazione finita, ancora buone, con quella di partenza per prima. */
function exploreReports(one) {
  const reports = [];
  const seen = new Set();
  for (const address of one.read) {
    const report = store.snmp.get(hostKey(address));
    if (!report?.ok || seen.has(report)) continue;
    seen.add(report);
    reports.push({ address, report });
  }
  return reports;
}

/** I router e i firewall: appena inseriti (o letti per la prima volta da qui) mostrano tutto quello che sanno. */
const GATEWAYS = new Set(['router', 'firewall']);
/**
 * Come si leggeva ogni apparato quando la nota si e' aperta (indirizzo, interruttore, accesso): chi
 * adesso si legge in un altro modo (nuovo, indirizzo scritto, lettura accesa) e' stato «inserito».
 */
const bootKeys = new Map();
const autoTried = new Set();
const readKey = (node) => `${hostKey(node.host)}|${node.snmp ? 1 : 0}|${String(node.access ?? '').trim().toLowerCase()}`;
function rememberBoot() {
  bootKeys.clear();
  for (const map of store.doc?.maps ?? []) for (const node of map.nodes) bootKeys.set(node.id, readKey(node));
}

/**
 * Una lettura riuscita: se e' di un router (o firewall) appena inserito, l'esplorazione parte da
 * sola e alla fine mostra tutto quello che sa. Una volta per apparato e modo di leggerlo; non in
 * sola vista, non a pagina nascosta, non con un'altra esplorazione in corso.
 */
function autoExplore(key) {
  if (exploring || store.readonly || damaged || !front) return;
  for (const node of snmpNodes()) {
    if (hostKey(node.host) !== key || !GATEWAYS.has(node.kind)) continue;
    const now = readKey(node);
    if (bootKeys.get(node.id) === now || autoTried.has(`${node.id}|${now}`)) continue;
    autoTried.add(`${node.id}|${now}`);
    exploreStart(node.id, true);
    return;
  }
}

/** Quello che sa un insieme di letture, sulla mappa di adesso (vedi knowledgeOf). */
function knowledgeFor(reports, seed) {
  return knowledgeOf(store.map, reports, { hostOf: (one) => store.hostOf(one), seed });
}

let mapRev = 0;
let knownCache = { key: '', view: null };
/**
 * Quello che sa un apparato letto, per la sua scheda: dall'esplorazione finita da li' (tutte le
 * letture), o dalla sua lettura. { lines, from: 'explore' | 'read' }; null se non e' letto.
 */
function knowledgeView(id) {
  const node = store.node(id);
  const report = node?.snmp ? store.snmpOf(node) : null;
  if (!report?.ok) return null;
  const whole = sameSeed(explored, id) ? exploreReports(explored).map((one) => one.report) : [];
  const key = `${id}|${report.seenAt}|${whole.length ? explored.at : 0}|${store.map.id}|${mapRev}|${store.hosts.length}`;
  if (knownCache.key === key) return knownCache.view;
  const view = { lines: knowledgeLines(knowledgeFor(whole.length ? whole : [report], report)), from: whole.length ? 'explore' : 'read' };
  knownCache = { key, view };
  return view;
}

/** Il piano dell'esplorazione finita sulla mappa di adesso. */
function explorePlanNow() {
  if (!explored || explored.mapId !== store.map.id || !store.node(explored.seedId)) return null;
  return explorePlan(store.map, exploreReports(explored), {
    seedId: explored.seedId,
    hostOf: (one) => store.hostOf(one),
    vendors: explored.vendors,
    hosts: store.hosts,
    tree: scene.visible().tree,
    kindBetween: (a, b) => store.kindBetween(a, b),
  });
}

/** Com'e' l'esplorazione per la scheda di un apparato: { state: idle | running | other | done, text }. */
function exploreView(id) {
  if (exploring) {
    if (!sameSeed(exploring, id)) return { state: 'other', text: '' };
    const { done, waiting, silent } = exploring;
    const parts = [plural(done, L.T('apparato letto'), L.T('apparati letti'))];
    if (waiting) parts.push(L.T`${waiting} in coda`);
    if (silent) parts.push(L.T`${silent} non ${silent === 1 ? L.T('risponde') : L.T('rispondono')}`);
    return { state: 'running', text: L.T`Esplorazione in corso: ${parts.join(' · ')}…` };
  }
  if (!sameSeed(explored, id)) return { state: 'idle', text: '' };
  const when = new Date(explored.at).toLocaleTimeString(L.locale, { hour: '2-digit', minute: '2-digit' });
  const parts = [plural(explored.read.length, L.T('apparato letto'), L.T('apparati letti'))];
  if (explored.silent) parts.push(explored.silent === 1 ? L.T('1 non ha risposto') : L.T`${explored.silent} non hanno risposto`);
  if (explored.cut) parts.push(L.T('fermata prima della fine (64 apparati o 5 minuti al massimo)'));
  return { state: 'done', text: L.T`Esplorazione delle ${when}: ${parts.join(' · ')}.` };
}

/**
 * Il riepilogo dell'esplorazione: i gruppi di quello che manca alla mappa, ciascuno da scegliere,
 * e «Aggiungi» che mette tutto in un passo solo di Annulla.
 */
function exploreReview(anchor = null) {
  const plan = explorePlanNow();
  if (!plan) return;
  explored.pending = false;
  showStatus();
  const seed = store.node(explored.seedId);
  const groups = summarize(plan, store.map);
  // prima tutto quello che sanno le letture (anche quello che sulla mappa c'e' gia'), poi cosa manca
  const reports = exploreReports(explored).map((one) => one.report);
  const known = knowledgeLines(knowledgeFor(reports, reports[0] ?? null), { wans: true });
  const knownBlock = known.length ? h('div', { class: 'dm-know dm-know-pop' }, ...known.map(knowRow)) : null;
  if (groups.length === 0) {
    hint(L.T('La mappa ha già tutto quello che l\'esplorazione ha trovato'));
    if (!knownBlock) return;
    const close = h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: () => popups.close() }, L.T('Chiudi'));
    const done = noticePop({
      kind: L.T('Esplorazione SNMP'),
      at: explored.at,
      tone: 'green',
      glyph: uiIcons.explore,
      title: L.T`Quello che sa ${seed.name || explored.host}`,
      text: L.T('La mappa ha già tutto: niente da aggiungere.'),
      label: L.T('Esplorazione SNMP'),
      extra: 'dm-explore-pop',
    }, knownBlock, h('div', { class: 'dm-pop-buttons' }, close));
    popups.open(done, anchor instanceof Element && anchor.isConnected ? anchor : popWhere(), { band: popBand() });
    close.focus({ preventScroll: true });
    return;
  }
  const chosen = new Set(groups.filter((one) => one.on).map((one) => one.id));
  const go = h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: () => exploreApply(plan, chosen) });
  const update = () => {
    const picked = pickPlan(plan, chosen);
    const count = picked.nodes.length + picked.links.length + picked.patches.length + picked.vlans.length;
    fill(go, count ? L.T`Aggiungi (${count})` : L.T('Aggiungi'));
    go.disabled = count === 0;
  };
  const rows = groups.map((group) => {
    const check = h('span', { class: 'dm-explore-check' }, icon(uiIcons.check, 11));
    const [glyph, grid] = EXPLORE_ICONS[group.id] ?? [uiIcons.add, 16];
    const row = h('button', {
      class: `dm-explore-row${chosen.has(group.id) ? ' on' : ''}`,
      type: 'button',
      role: 'checkbox',
      'aria-checked': String(chosen.has(group.id)),
      onclick: () => {
        const on = !chosen.has(group.id);
        if (on) chosen.add(group.id);
        else chosen.delete(group.id);
        row.classList.toggle('on', on);
        row.setAttribute('aria-checked', String(on));
        update();
      },
    }, h('span', { class: 'dm-explore-icon' }, icon(glyph, grid === 24 ? 16 : 14, grid)), h('span', { class: 'dm-explore-text' },
      h('span', { class: 'dm-explore-title' }, group.title, h('span', { class: 'dm-explore-count' }, String(group.count))),
      h('span', { class: 'dm-explore-detail' }, group.detail)), check);
    return row;
  });
  const read = plan.read;
  const said = [plural(read, L.T('apparato letto'), L.T('apparati letti'))];
  if (explored.silent) said.push(explored.silent === 1 ? L.T('1 non ha risposto') : L.T`${explored.silent} non hanno risposto`);
  const el = noticePop({
    kind: L.T('Esplorazione SNMP'),
    at: explored.at,
    tone: explored.cut || explored.silent ? 'orange' : 'green',
    glyph: uiIcons.explore,
    title: L.T`Quello che sa ${seed.name || explored.host}`,
    text: L.T`${said.join(' · ')}. Scegli cosa aggiungere: va sulla mappa in un passo solo, che si annulla con Annulla.`,
    label: L.T('Esplorazione SNMP'),
    extra: 'dm-explore-pop',
  },
  explored.cut ? h('div', { class: 'dm-explore-cut' }, icon(uiIcons.warn, 13), h('span', {}, L.T('Fermata prima della fine (al massimo 64 apparati e 5 minuti): si può ripartire da un apparato più in là.'))) : null,
  knownBlock,
  knownBlock ? h('div', { class: 'dm-explore-head' }, L.T('Da aggiungere alla mappa')) : null,
  h('div', { class: 'dm-explore-list' }, ...rows),
  h('div', { class: 'dm-pop-buttons' },
    h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => popups.close() }, L.T('Annulla')),
    go));
  update();
  popups.open(el, anchor instanceof Element && anchor.isConnected ? anchor : popWhere(), { band: popBand() });
  go.focus({ preventScroll: true });
}

/** Senza un pulsante da cui scendere: in mezzo alla mappa, accanto alla scheda aperta (non sopra). */
function popWhere() {
  const { left, top, w, h: height } = scene.size;
  const side = app.classList.contains('inspecting') ? inspector.el.offsetWidth + 12 : covered();
  return { x: left + Math.max(16, (w - side) / 2 - 195), y: top + Math.max(16, height / 2 - 220) };
}

/** La fascia del riepilogo: sotto la barra degli strumenti, fino in fondo; se non ci sta, l'elenco si accorcia e scorre. */
function popBand() {
  return { top: scene.size.top + 8, bottom: innerHeight - 8 };
}

/** Aggiunge i gruppi scelti del piano: un passo solo di Annulla, i nuovi accanto a chi li ha visti. */
function exploreApply(plan, chosen) {
  popups.close();
  if (damaged || !explored) return;
  if (!editing) setEditing(true);
  const picked = pickPlan(plan, chosen);
  const before = store.map.nodes.length;
  const seedId = explored.seedId;
  const vlansBefore = store.map.vlans?.length ?? 0;
  const done = store.applyExplore(picked, (map, added) => placeExplored(map, added, { seedId, orient: map.orient, full: before <= 3 }));
  if (!done) {
    hint(L.T('Niente da aggiungere: la mappa ha già tutto'));
    return;
  }
  const vlans = (store.map.vlans?.length ?? 0) - vlansBefore;
  const edits = picked.patches.filter((one) => store.find(one.id)).length;
  const said = [
    done.nodes.length ? plural(done.nodes.length, L.T('apparato'), L.T('apparati')) : '',
    done.links.length ? plural(done.links.length, L.T('cavo'), L.T('cavi')) : '',
    vlans ? (vlans === 1 ? '1 VLAN' : L.T`${vlans} VLAN`) : '',
    edits ? plural(edits, L.T('scheda completata'), L.T('schede completate')) : '',
  ].filter(Boolean).join(', ').replace(/, ([^,]*)$/, L.T(' e $1'));
  for (const node of done.nodes) scene.pulse.add(node.id);
  scene.render();
  const ids = new Set([seedId, ...done.nodes.map((node) => node.id)]);
  const box = boundsOf(store.map, ids);
  if (box) scene.frameRect(box, { right: covered() });
  hint(L.T`Esplorazione: ${said || L.T('mappa aggiornata')}. Si annulla con Annulla`);
  // quelli aggiunti dall'esplorazione non sono «inseriti»: non ripartono da soli
  for (const node of store.map.nodes) if (!bootKeys.has(node.id)) bootKeys.set(node.id, readKey(node));
  // gli apparati di rete nuovi si leggono da soli, ogni 10 minuti, come quelli che c'erano
  setTimeout(snmpTick, 1200);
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
    toastLayer.replaceChildren();
    damaged = !!options.readonly;
    store.readonly = true;
    editing = false;
    // i nascosti si rivedono per un po': un'altra nota (o la stessa riaperta) riparte senza
    scene.showHidden = false;
    if (options.hosts) store.setHosts(options.hosts, options.groups);
    // le letture da sole solo se il modo di lavoro le consente (Monitoraggio); senza dirlo si', come prima
    automatic = options.automatic !== false;
    inspector.setInterventions(options.interventions);
    if (options.access) store.setAccess(options.access, options.snmpDefault);
    else if (options.snmpDefault) store.setSnmpDefault(options.snmpDefault);
    store.load(raw);
    rememberBoot();
    autoTried.clear();
    waitingWire.clear();
    clearFilters();
    const blank = store.map.nodes.length === 0 && store.map.zones.length === 0;
    editing = null;
    setEditing(options.mode === 'edit' || (options.mode !== 'view' && blank));
    setMode('move');
    showChrome();
    showMap();
    library.renderHosts();
    if (options.focus) focusSink();
    setTimeout(snmpTick, 1200);
    return true;
  },

  /**
   * La pagina torna in primo piano. fade: entra con una dissolvenza (sul Mac, dove la vista
   * nativa compare di colpo); la mappa aperta mentre era nascosta arriva adesso con la sua onda.
   */
  shown(fade = false) {
    front = true;
    pageArrive(app, fade);
    // tornando sulla mappa, le letture SNMP vecchie si rifanno subito
    setTimeout(snmpTick, 600);
    if (pendingEnter) {
      pendingEnter = false;
      scene.enter();
    }
    painted();
    return true;
  },

  /** Nascosta, si prepara: la finestra la disegna prima che la si apra. */
  warm() {
    pageWarm(app, () => send({ t: 'warm' }));
    return true;
  },

  /** La finestra nasconde la pagina (un'altra pagina in primo piano). */
  /** Il modo di lavorare e' cambiato: con false la mappa non rilegge piu' da sola i suoi apparati. */
  /** Una mappa per id (dalla palette dei comandi): diventa quella mostrata. */
  openMap(id) {
    if (!store.doc.maps.some((one) => one.id === id)) return false;
    if (id !== store.map.id) switchMap(id);
    return true;
  },

  /** I fogli degli interventi legati agli apparati: [{ map, node, sheet, name, date, done }]. */
  interventions(list) {
    inspector.setInterventions(list);
  },

  automatic(on) {
    automatic = !!on;
    if (automatic) setTimeout(snmpTick, 400);
    return true;
  },

  hidden() {
    front = false;
    pageAway(app);
    pointer.cancel();
    popups.close();
    return true;
  },

  /**
   * Una lettura SNMP chiesta con { t: 'snmp', host }: { ok, error, name, interfaces, neighbors,
   * macs, arp, window, ... } (MapFeed.Snmp). Si tiene per indirizzo, non si salva.
   */
  snmp(host, report) {
    store.setSnmp(host, normalizeReport(report));
    // i cavi automatici seguono la velocita' delle porte; chi aspetta il cavo forse adesso si vede
    followSpeeds();
    autoWire();
    // l'accesso e' cambiato mentre questa era in giro: adesso si rilegge con quello nuovo
    const key = hostKey(host);
    if (askAgain.delete(key)) {
      // («Leggi l'apparato» aspetta questa, con l'accesso nuovo)
      const node = snmpNodes().find((one) => hostKey(one.host) === key);
      if (node) askSnmp(node, true);
    } else {
      // «Leggi l'apparato»: la scheda prende quello che la lettura dice dell'apparato
      const fill = fillWanted.get(key);
      if (fill) {
        fillWanted.delete(key);
        fillFromReading(fill.id);
      }
      // un router appena inserito: mostra tutto quello che sa
      if (store.snmp.get(key)?.ok) autoExplore(key);
    }
    return true;
  },

  /**
   * L'esplorazione chiesta con { t: 'snmp-explore', host }: un passo per ogni apparato letto
   * ({ state: 'running', seed, address, done, waiting, silent, name, vendors }, dopo la sua
   * dm.snmp), poi la fine ({ state: 'done' | 'busy' | 'failed', seed, read, silent, cut }).
   */
  snmpExplore(step) {
    exploreStep(step);
    return true;
  },

  /**
   * Gli accessi delle Impostazioni, per il menu «Accesso» della scheda: [{ name, kind, version,
   * label }] (SNMP v1/v2c/v3, API UniFi o MikroTik), e l'SNMP predefinito ({ version, v3 }: se
   * c'e' l'utente v3). Solo nomi e riassunti: le credenziali restano all'app.
   */
  access(list, defaults) {
    store.setAccess(list, defaults);
    return true;
  },

  /**
   * L'accesso creato con «Nuovo accesso…» dalla scheda di un apparato (gia' nelle Impostazioni):
   * l'apparato lo prende, e si legge subito con quello (un passo di Annulla).
   */
  accessMade(id, name) {
    const node = store.node(String(id ?? ''));
    const wanted = String(name ?? '').trim().slice(0, 60);
    if (!node || !wanted || wanted.startsWith('@') || store.readonly) return false;
    const patch = { access: wanted };
    if (node.host && SNMP_KINDS.has(node.kind) && !node.snmp) patch.snmp = true;
    store.update(node.id, patch);
    store.cut();
    const now = store.node(node.id);
    if (now?.snmp && now.host) askSnmp(now, true);
    hint(L.T`«${wanted}» per ${now?.name || L.T('l\'apparato')}: si legge con questo accesso. Si annulla con Annulla`);
    return true;
  },

  /**
   * Un accesso rinominato (dalle Impostazioni o dalla scheda): gli apparati di tutte le mappe che
   * lo usavano prendono il nome nuovo, e si rileggono con quello.
   */
  accessRenamed(from, to) {
    // il nome l'ha cambiato chi usa le Impostazioni, non una modifica alla mappa: vale anche in
    // sola vista (l'app salva le mappe come sono nella pagina, e col nome vecchio lo perderebbe);
    // non in una mappa danneggiata, che non si scrive
    if (damaged) return 0;
    const viewing = store.readonly;
    store.readonly = false;
    let count = 0;
    try {
      count = store.renameAccess(from, to);
    } finally {
      store.readonly = viewing;
    }
    if (!count) return 0;
    const wanted = String(to ?? '').trim();
    for (const node of snmpNodes()) if (String(node.access ?? '').trim() === wanted) askSnmp(node, true);
    hint(L.T`«${wanted}»: ${count === 1 ? L.T('l\'apparato che usava l\'accesso lo segue') : L.T`i ${count} apparati che usavano l'accesso lo seguono`} col nome nuovo`);
    return count;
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
    toastLayer.replaceChildren();
    clip = null;
    damaged = false;
    clearTimeout(exploring?.timer);
    exploring = null;
    explored = null;
    bootKeys.clear();
    autoTried.clear();
    askedWith.clear();
    askAgain.clear();
    fillWanted.clear();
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
  markLibrary(open);
}
function fitWidth() {
  const tight = !!narrow?.matches;
  app.classList.toggle('narrow', tight);
  if (tight) openLibrary(false);
  else {
    app.classList.remove('library-open');
    markLibrary(!app.classList.contains('no-library'));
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
