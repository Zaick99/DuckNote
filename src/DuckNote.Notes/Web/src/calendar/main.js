// Il calendario della nota dentro al WebView di DuckNote (WKWebView sul Mac, WebView2 su
// Windows). Tutto quello che la finestra chiede passa da window.dc; quello che la pagina dice
// alla finestra passa da send(): i cambiamenti come op (la finestra tiene il calendario vero e
// lo rimanda con dc.data), un host da vedere in Rete, un apparato da vedere sulla mappa.

import { h, icon, fill, typingIn, modKey } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import { Popups, showToast } from '../common/popups.js';
import { segments } from '../common/segments.js';
import { show as appear, tween, pageAway, pageArrive, pageWarm, still, cascade, pressable } from '../common/motion.js';
import { send, takeOutbox, activity, windowKey, applyTheme, painted } from '../common/bridge.js';
import {
  normalizeDoc, applyOp, writeItem, normalizeItem, localToday, parseDay, addDays, addMonths, partsOf,
  parseTime, makeDay, daysIn, MONTHS, newId, allItems, occurrences, shortDay, dates, nextDate, longDay, repeatLabel,
  KIND, covers, rangeLabel, daysOf, weekLabel, touched, MOST_ITEMS,
} from './model.js';
import { Month } from './month.js';
import { Week } from './hours.js';
import { REGIONS, isRegion } from './holidays.js';
import { editor, linkPicker, DEFAULT_REMIND } from './editor.js';
import { dayView, searchView, certView, certSettings, detailView, trashView } from './panel.js';
import { L } from '../common/words.js';

// ------------------------------------------------------------------ lo stato

const firstToday = localToday();
const state = {
  doc: normalizeDoc(null),
  today: firstToday,
  fixedToday: false,
  month: firstToday.slice(0, 7),
  selected: firstToday,
  /** Come si guarda: month o week (la finestra lo ricorda). */
  mode: 'month',
  /** Il paese delle festivita' (vedi holidays.js); '' se non si vogliono. */
  holidays: '',
  /** I minuti dalla mezzanotte: la riga di adesso. */
  clock() {
    const now = new Date();
    return state.fixedClock ?? now.getHours() * 60 + now.getMinutes();
  },
  fixedClock: null,
  readonly: false,
  hosts: [],
  devices: [],
  /** I nomi dei fogli degli interventi, per id: { id: nome }. */
  sheets: {},
  query: '',
  /** day, search, detail, edit, cert */
  view: 'day',
  editing: null,
  cert: '',
  /** La volta mostrata nella scheda ("id@giorno"). */
  detail: '',
  /** Lo stato dell'host legato (up, down, wait, unknown), se DuckNote lo conosce. */
  hostState(link) {
    const key = String(link?.host ?? '').toLowerCase();
    if (!key) return null;
    const host = state.hosts.find((one) => [one.key, one.ip, one.name].some((value) => String(value ?? '').toLowerCase() === key));
    if (!host) return null;
    return ['up', 'down', 'wait'].includes(host.state) ? host.state : 'unknown';
  },
  /** Il nome di adesso del foglio di un intervento ('' se non c'e' piu'). */
  sheetName(id) {
    return typeof state.sheets[id] === 'string' ? state.sheets[id] : '';
  },
};

// ------------------------------------------------------------------ la pagina

// la finestra dice quando la pagina si vede: la cascata dell'apertura aspetta che si veda
let front = true;
let pendingEnter = false;

/**
 * Il calendario che arriva: i giorni salgono a onde, riga per riga, poi la colonna del giorno.
 * Breve: tutto e' al suo posto in circa 220 ms (prima 594), cosi' si legge subito.
 */
function enter() {
  if (!front) {
    pendingEnter = true;
    return;
  }
  cascade([panel], () => 40, { ms: 180 });
  if (state.mode === 'week') {
    cascade(week.parts(), (el) => week.delay(el), { ms: 180 });
    return;
  }
  const cells = [...app.querySelectorAll('.dc-grid .dc-cell')];
  cascade(cells, (cell, index) => Math.floor(index / 7) * 10 + (index % 7) * 4, { ms: 150 });
  // le linee fra i giorni sono il fondo della griglia: finche' le celle non ci sono sarebbe un
  // blocco grigio, quindi compaiono con loro
  const grid = app.querySelector('.dc-grid');
  if (!grid || !cells.length || still()) return;
  grid.classList.remove('entering');
  void grid.offsetWidth;
  grid.classList.add('entering');
  clearTimeout(gridIn);
  gridIn = setTimeout(() => grid.classList.remove('entering'), 420);
}
let gridIn;

const app = h('div', { class: 'dm-app dc-app' });
const popupLayer = h('div', { class: 'dm-popups' });
const toastLayer = h('div', { class: 'dm-toasts dc-toasts', role: 'status' });
document.body.append(app, popupLayer, toastLayer);
pressable(document.body);
const popups = new Popups(popupLayer);

const tool = (path, title, onclick) => h('button', { class: 'dm-tool dm-press', type: 'button', title, 'aria-label': title, onclick }, icon(path, 16));
const prevButton = tool(uiIcons.left, '', () => go(-1));
const nextButton = tool(uiIcons.right, '', () => go(1));
const todayButton = h('button', { class: 'dm-tool wide dm-press', type: 'button', title: L.T('Torna a oggi (T)'), onclick: () => goToday() }, h('span', {}, L.T('Oggi')));
const title = h('h1', { class: 'dc-title' });
const modes = segments([
  { id: 'month', label: L.T('Mese'), title: L.T('Il mese (M)') },
  { id: 'week', label: L.T('Settimana'), title: L.T('La settimana con le ore (W)') },
], (id) => setMode(id));
const search = h('input', { class: 'dm-field dm-search', type: 'search', placeholder: L.T('Cerca'), spellcheck: 'false', 'aria-label': L.T('Cerca nel calendario') });
const searchBox = h('label', { class: 'dm-search-box' }, icon(uiIcons.search, 13), search);
const certButton = h('button', { class: 'dm-tool wide dm-press', type: 'button', 'aria-label': L.T('Certificati'), title: L.T('Le scadenze dei certificati viste dalle analisi'), onclick: () => toggleCertSettings() },
  icon(uiIcons.lock, 15), h('span', {}, L.T('Certificati')));
certButton.dataset.menuAlign = 'right';
// le festivita' e il calendario in un file .ics per un altro calendario
const optionsButton = h('button', { class: 'dm-tool dm-press', type: 'button', title: L.T('Festività, importa ed esporta, Cestino'), 'aria-label': L.T('Opzioni del calendario'), onclick: () => toggleOptions() },
  icon(uiIcons.sliders, 15));
optionsButton.dataset.menuAlign = 'right';
const newButton = h('button', { class: 'dm-button primary dm-press dc-new', type: 'button', title: L.T('Una voce nuova nel giorno scelto (N)'), 'aria-label': L.T('Nuovo'), onclick: () => create(state.selected) },
  icon(uiIcons.add, 13), h('span', {}, L.T('Nuovo')));
const readonlyChip = h('span', { class: 'dm-chip tone-Orange', title: L.T('Sola lettura'), hidden: true }, icon(uiIcons.lock, 11), h('span', {}, L.T('Sola lettura')));

// La preferenza riguarda solo il giorno: risultati, schede e bozze devono restare visibili.
let dayShown = true;
const dayToggle = tool('M2,2 H14 V14 H2 Z M9.5,2 V14', L.T('Pannello del giorno'), () => {
  dayShown = panel.hidden;
  if (state.view !== 'day') {
    search.value = state.query = '';
    back();
  } else syncPanel();
});
dayToggle.setAttribute('aria-controls', 'dc-day');
const toolbar = h('header', { class: 'dm-toolbar dc-toolbar' },
  prevButton, nextButton, todayButton, title, readonlyChip, h('span', { class: 'dm-spacer' }), modes.el, searchBox, optionsButton, certButton, dayToggle, newButton);

const panel = h('aside', { id: 'dc-day', class: 'dc-panel', 'aria-label': L.T('Giorno') });

function syncPanel() {
  const visible = dayShown || state.view !== 'day';
  dayToggle.disabled = state.view === 'edit';
  dayToggle.title = dayToggle.disabled ? L.T('Concludi la modifica prima di nascondere il pannello')
    : visible ? L.T('Nascondi il pannello del giorno') : L.T('Mostra il pannello del giorno');
  dayToggle.setAttribute('aria-label', dayToggle.title);
  dayToggle.setAttribute('aria-expanded', String(visible));
  dayToggle.classList.toggle('on', visible);
  panel.hidden = !visible;
}

const actions = {
  pick: (day, more) => {
    if (more) dayShown = true;
    pick(day);
    if (more) panel.scrollTop = 0;
  },
  open: (occurrence, day) => open(occurrence, day),
  create: (day, seed) => create(day, seed),
  move: (item, days) => actions.place(item, { days, time: item.time, to: item.to }),
  /** La voce a un'altra ora o in un altro giorno; dall'avviso si torna indietro. */
  place: (item, { days, time, to }) => {
    const day = addDays(item.date, days);
    const moved = { ...writeItem(item), date: day, time, to, done: item.done.length ? [day] : [] };
    if (item.end) moved.end = addDays(item.end, days);
    const step = change({ op: 'put', item: writeItem(normalizeItem(moved)) });
    if (!step) return;
    const name = item.title || L.T('Senza titolo');
    const where = shortDay(day, partsOf(state.today)[0]);
    toast(days ? time && time !== item.time ? L.T`«${name}» spostato al ${where}, ${time}` : L.T`«${name}» spostato al ${where}`
      : time !== item.time ? L.T`«${name}» spostato alle ${time}` : L.T`«${name}» finisce alle ${to}`, () => takeBack(step));
  },
  done: (occurrence, on) => change({ op: 'done', id: occurrence.item.id, date: occurrence.date, on }),
  edit: (occurrence) => editOccurrence(occurrence),
  remove: (occurrence, anchor) => {
    if (!state.readonly) remove(occurrence.item.id, occurrence.date, anchor);
  },
  reveal: (link) => reveal(link),
  intervention: (occurrence) => send({ t: 'intervention', id: occurrence.item.id, date: occurrence.date }),
  row: (occurrence) => send({ t: 'row', id: occurrence.item.id }),
  ignore: (host) => {
    if (change({ op: 'ignore', host, on: true })) {
      back();
      toast(L.T`I certificati di ${host} non compaiono più`, () => change({ op: 'ignore', host, on: false }));
    }
  },
  unignore: (host) => {
    change({ op: 'ignore', host, on: false });
    refreshCertSettings();
  },
  certs: (patch) => {
    change({ op: 'certs', ...patch });
    refreshCertSettings();
  },
  remind: (link, seen) => {
    const before = addDays(seen.date, -7);
    compose({ kind: 'todo', title: L.T`Rinnovare il certificato di ${seen.host}`, date: before >= state.today ? before : state.today, link });
  },
  back: () => back(),
  restore: (entry) => {
    const step = change({ op: 'restore', id: entry.item.id });
    if (step) toast(L.T`«${entry.item.title || L.T('Senza titolo')}» è di nuovo nel calendario, il ${shortDay(entry.item.date, partsOf(state.today)[0])}`, () => takeBack(step));
  },
  forget: async (entry, anchor) => {
    const name = entry.item.title || L.T('Senza titolo');
    if (await popups.confirm(anchor, { title: L.T`Eliminare «${name}» per sempre?`, text: L.T('Non si potrà più riprendere.') })) change({ op: 'forget', id: entry.item.id });
  },
  emptyTrash: async (anchor) => {
    const n = state.doc.trash.length;
    if (await popups.confirm(anchor, { title: L.T('Svuotare il Cestino?'), text: n === 1 ? L.T('La voce che contiene non si potrà più riprendere.') : L.T`Le ${n} voci che contiene non si potranno più riprendere.`, ok: L.T('Svuota') })) change({ op: 'forget' });
  },
};

const month = new Month(state, actions);
const week = new Week(state, actions);
const view = () => (state.mode === 'week' ? week : month);
app.append(toolbar, h('div', { class: 'dm-main dc-body' }, month.el, week.el, panel));

// ------------------------------------------------------------------ disegno

function render() {
  const weekly = state.mode === 'week';
  const [y, m] = partsOf(`${state.month}-01`);
  const name = weekly ? weekLabel(week.firstDay()) : `${MONTHS[m - 1]} ${y}`;
  title.textContent = name.charAt(0).toUpperCase() + name.slice(1);
  title.title = title.textContent;
  readonlyChip.hidden = !state.readonly;
  newButton.disabled = state.readonly;
  say(prevButton, weekly ? L.T('Settimana prima (Pag su)') : L.T('Mese prima (Pag su)'));
  say(nextButton, weekly ? L.T('Settimana dopo (Pag giu)') : L.T('Mese dopo (Pag giu)'));
  month.el.hidden = weekly;
  week.el.hidden = !weekly;
  view().render();
  renderPanel();
}

function say(button, text) {
  button.title = text;
  button.setAttribute('aria-label', text);
}

/** Da mese a settimana e ritorno: resta il giorno scelto; la finestra ricorda la vista. */
function setMode(mode) {
  if (mode === state.mode) return;
  state.mode = mode;
  state.month = state.selected.slice(0, 7);
  modes.set(mode);
  render();
  appear(view().el, { dy: 6, ms: 200 });
  prefs();
}

const prefs = () => send({ t: 'prefs', view: state.mode, holidays: state.holidays || 'none' });

function renderPanel() {
  if (state.view !== 'day') syncPanel();
  if (state.view === 'edit' && state.editing) return;
  if (state.view === 'detail') {
    const occurrence = findOccurrence(state.detail);
    if (occurrence && !occurrence.item.cert) {
      fill(panel, detailView(state, occurrence, actions));
      return;
    }
    state.view = 'day';
  }
  if (state.view === 'cert') {
    const occurrence = findOccurrence(state.cert);
    if (occurrence?.item.cert) {
      fill(panel, certView(state, occurrence, actions));
      return;
    }
    state.view = 'day';
  }
  if (state.view === 'search' && state.query.trim()) {
    fill(panel, searchView(state, actions));
    return;
  }
  if (state.view === 'trash') {
    fill(panel, trashView(state, actions));
    return;
  }
  state.view = 'day';
  syncPanel();
  fill(panel, dayView(state, actions));
}

/** La volta "id@giorno" com'e' adesso nel calendario. */
function findOccurrence(key) {
  const at = key.lastIndexOf('@');
  const id = key.slice(0, at);
  const date = key.slice(at + 1);
  const item = allItems(state.doc).find((one) => one.id === id);
  if (!item || !parseDay(date)) return null;
  return occurrences(state.doc, date, date, [item]).find((one) => one.date === date) ?? null;
}

// ------------------------------------------------------------------ dove si guarda

function pick(day) {
  if (!parseDay(day)) return;
  state.selected = day;
  if (state.view === 'search' || ['cert', 'detail', 'trash'].includes(state.view)) state.view = 'day';
  if ((state.mode === 'week' || day.slice(0, 7) === state.month) && view().select(day)) {
    state.month = day.slice(0, 7);
    renderPanel();
    return;
  }
  state.month = day.slice(0, 7);
  render();
}

/** La settimana o il mese prima (-1) e dopo (1): il foglio nuovo arriva da quella parte. */
function go(delta) {
  if (state.mode === 'week') pick(addDays(state.selected, delta * 7));
  else goMonth(delta);
  const { grid } = view();
  tween(grid, 'turn', 0, 1, 200, (t) => {
    grid.style.opacity = t < 1 ? String(0.35 + 0.65 * t) : '';
    grid.style.transform = t < 1 ? `translateX(${delta * 14 * (1 - t)}px)` : '';
  });
}

function goMonth(delta) {
  state.month = addMonths(`${state.month}-01`, delta).slice(0, 7);
  // il giorno scelto segue il mese, se e' fuori: lo stesso numero, o l'ultimo del mese
  if (state.selected.slice(0, 7) !== state.month) {
    const [y, m] = partsOf(`${state.month}-01`);
    state.selected = makeDay(y, m, Math.min(partsOf(state.selected)[2], daysIn(y, m)));
  }
  render();
}

function goToday() {
  // pick confronta con il mese disegnato, anche quando oggi è nella settimana di confine.
  pick(state.today);
}

function back() {
  state.view = state.query.trim() ? 'search' : 'day';
  state.editing = null;
  state.cert = '';
  state.detail = '';
  render();
}

// ------------------------------------------------------------------ voci

// ------------------------------------------------------------------ la voce in modifica

/** La voce in modifica ha cambiamenti non salvati rispetto a com'era quando si e' aperta. */
function dirtyDraft() {
  const editing = state.view === 'edit' ? state.editing : null;
  return !!editing && !state.readonly && JSON.stringify(editing.draft) !== editing.initial;
}

/**
 * Lasciare una voce in modifica (per aprirne un'altra, per una voce nuova da Rete o dalla mappa,
 * per un avviso, con Esc) non la butta via in silenzio: con dei cambiamenti si chiede se
 * scartarli. Annulla lascia tutto com'e', e quello che si stava per fare non si fa.
 */
async function leaveDraft(proceed) {
  if (!dirtyDraft()) {
    proceed();
    return;
  }
  const { draft, isNew } = state.editing;
  const name = draft.title?.trim();
  const what = name ? L.quote(name) : isNew ? L.T('la voce nuova') : L.T('la voce');
  const anchor = panel.querySelector('.dc-editor-head') ?? panel;
  const asked = popups.confirm(anchor, {
    title: L.T('Scartare le modifiche?'),
    text: L.T`Le modifiche a ${what} non sono salvate. Annulla per continuare a scrivere, Scarta per perderle.`,
    ok: L.T('Scarta'),
  });
  // il fuoco su Annulla: un Invio di troppo non butta via niente
  popups.current?.el?.querySelector('.dm-button')?.focus();
  if (await asked) proceed();
}

function open(occurrence, day) {
  leaveDraft(() => openNow(occurrence, day));
}

/** Il giorno scelto quando si apre una volta: quello su cui si e' fatto clic, se ne fa parte, altrimenti il primo. */
function follow(occurrence, day = state.selected) {
  state.selected = covers(occurrence, day) ? day : occurrence.date;
  state.month = state.selected.slice(0, 7);
}

function openNow(occurrence, day) {
  follow(occurrence, day);
  if (occurrence.item.cert) {
    state.view = 'cert';
    state.cert = occurrence.key;
    state.editing = null;
    render();
    return;
  }
  showDetail(occurrence.item.id, occurrence.date, state.selected);
}

/** La scheda della volta "id@giorno"; se non c'e' piu', il giorno. */
function showDetail(id, date, day) {
  const occurrence = findOccurrence(`${id}@${date}`);
  if (!occurrence || occurrence.item.cert) {
    back();
    return;
  }
  popups.close();
  state.view = 'detail';
  state.detail = occurrence.key;
  state.editing = null;
  state.cert = '';
  follow(occurrence, day);
  render();
  panel.scrollTop = 0;
  appear(panel.firstElementChild, { dy: 6, ms: 200 });
}

/** La matita: la voce si apre per essere modificata. */
function editOccurrence(occurrence) {
  if (state.readonly) return;
  const item = state.doc.items.find((one) => one.id === occurrence.item.id);
  if (item) edit(structuredClone(item), false, occurrence.date);
}

/** Dopo una modifica: la volta che si guardava, se c'e' ancora, altrimenti la prossima. */
function dateAfterEdit(item, date) {
  if (!item.repeat) return item.date;
  return dates(item, date, date).length ? date : nextDate(item, state.today);
}

function blank(day, seed = {}) {
  const kind = KIND[seed.kind] ? seed.kind : 'event';
  const at = parseTime(seed.time);
  const date = parseDay(seed.date) ?? day;
  const end = parseDay(seed.end) > date ? seed.end : '';
  // piu' giorni scelti sulla griglia: un evento di giornate intere
  const timed = kind === 'event' && !end && !seed.allDay;
  return {
    id: newId(),
    kind,
    title: seed.title ?? '',
    date,
    end,
    time: at || (timed ? '09:00' : ''),
    to: at ? parseTime(seed.to) : timed ? '10:00' : '',
    born: 0,
    color: '',
    notes: seed.notes ?? '',
    remind: end || seed.allDay ? [] : [...DEFAULT_REMIND[kind]],
    repeat: kind === 'birthday' ? 'year' : '',
    every: 1,
    until: '',
    done: [],
    skip: [],
    link: seed.link ?? null,
  };
}

function create(day, seed) {
  if (state.readonly) return;
  leaveDraft(() => createNow(day, seed));
}

function createNow(day, seed) {
  const draft = blank(parseDay(day) ?? state.selected, seed);
  state.selected = draft.date;
  state.month = draft.date.slice(0, 7);
  edit(draft, true, draft.date, { timed: !!(seed?.time || seed?.allDay) });
}

function compose(seed = {}) {
  create(parseDay(seed.date) ?? state.selected, seed);
}

function edit(draft, isNew, date, { timed = false } = {}) {
  popups.close();
  const form = editor(draft, {
    isNew,
    readonly: state.readonly,
    // l'ora l'ha gia' scelta chi ha trascinato: cambiando tipo resta
    timed,
    holidays: state.holidays,
    changed: () => week.sketch(),
    pickLink: (anchor, choose) => linkPicker(popups, anchor, state, choose),
    reveal: (link) => reveal(link),
    // una voce gia' scritta torna alla sua scheda; una nuova al giorno
    cancel: () => (isNew ? back() : showDetail(draft.id, date)),
    save: (saved) => {
      const item = normalizeItem(writeItem(saved));
      if (!item) return;
      if (change({ op: 'put', item: writeItem(item) }) || !isNew) {
        if (isNew) {
          state.selected = item.date;
          state.month = item.date.slice(0, 7);
          back();
        } else {
          showDetail(item.id, dateAfterEdit(item, date));
        }
      }
    },
    remove: (anchor) => remove(draft.id, date, anchor),
  });
  state.view = 'edit';
  // com'era all'apertura: per sapere se andandosene si perde qualcosa
  state.editing = { id: draft.id, isNew, draft, initial: JSON.stringify(draft) };
  state.cert = '';
  render();
  fill(panel, form.el);
  panel.scrollTop = 0;
  appear(form.el, { dy: 6, ms: 220 });
  form.focus();
}

/**
 * Eliminare chiede sempre: una voce sola con Elimina, una che si ripete con la scelta fra
 * quella volta e tutte. Dopo, l'avviso in basso e Ctrl+Z tornano indietro, e la voce resta
 * nel cestino per 30 giorni.
 */
async function remove(id, date, anchor) {
  const item = state.doc.items.find((one) => one.id === id);
  if (!item) {
    back();
    return;
  }
  const name = item.title || L.T('Senza titolo');
  const thisYear = partsOf(state.today)[0];
  const day = shortDay(date, thisYear);
  const answer = await popups.confirm(anchor, item.repeat
    ? {
      title: L.T`Eliminare «${name}»?`,
      text: L.T`${repeatLabel(item, thisYear)}: si toglie solo la volta del ${day}, o tutte.`,
      choices: [
        { label: L.T`Solo il ${day}`, value: 'one', tone: '' },
        { label: L.T('Tutte le volte'), value: 'all', tone: 'danger' },
      ],
    }
    : { title: L.T`Eliminare «${name}»?`, text: L.T`${daysOf(item) > 1 ? rangeLabel(item.date, item.end) : longDay(item.date)}: la voce va nel Cestino, per 30 giorni.`, ok: L.T('Elimina') });

  if (answer === 'one') {
    const step = change({ op: 'skip', id, date });
    if (step) {
      back();
      toast(L.T`Tolta la volta del ${day}`, () => takeBack(step));
    }
  } else if (answer === true || answer === 'all') {
    const step = change({ op: 'remove', id });
    if (step) {
      back();
      toast(L.T`«${name}» è nel Cestino`, () => takeBack(step));
    }
  }
}

/**
 * Un cambiamento: si applica qui subito e si manda alla finestra, che lo applica al calendario
 * vero. Torna il passo fatto (per takeBack), o false se non e' cambiato niente.
 */
function change(op, { log = true } = {}) {
  if (state.readonly) return false;
  const ids = touched(op);
  const before = photo(ids);
  if (!applyOp(state.doc, op)) return false;
  const step = { before, after: photo(ids), trash: op.op === 'remove' || op.op === 'restore' };
  if (log && JSON.stringify(step.before) !== JSON.stringify(step.after)) {
    steps.push(step);
    if (steps.length > MOST_STEPS) steps.shift();
    undone.length = 0;
  }
  send({ t: 'op', op });
  activity();
  render();
  return step;
}

// ------------------------------------------------------------------ Annulla e Ripeti

const MOST_STEPS = 100;
const steps = [];
const undone = [];

/** Le voci date com'e' adesso ognuna; null per chi nel calendario non c'e'. */
function photo(ids) {
  const wanted = new Set(ids);
  const found = new Map(state.doc.items.filter((item) => wanted.has(item.id)).map((item) => [item.id, writeItem(item)]));
  return [...wanted].map((id) => ({ id, item: found.get(id) ?? null }));
}

/** Le voci di un passo com'erano (to), se intanto nessuno le ha cambiate da un'altra parte. */
function turn(from, to, trash) {
  const same = JSON.stringify(photo(from.map((one) => one.id))) === JSON.stringify(from);
  if (same && change({ op: 'back', items: to.map((one) => (one.item || !trash ? one : { ...one, trash: true })) }, { log: false })) return true;
  toast(L.T('Nel frattempo la voce è cambiata: resta com\'è adesso'));
  return false;
}

/** Torna indietro di un passo preciso (il pulsante di un avviso). */
function takeBack(step) {
  const at = steps.indexOf(step);
  if (at < 0) return;
  steps.splice(at, 1);
  if (turn(step.after, step.before, step.trash)) undone.push(step);
}

function undoRedo(redo) {
  const step = (redo ? undone : steps).pop();
  if (!step) {
    toast(redo ? L.T('Niente da ripetere') : L.T('Niente da annullare'));
    return;
  }
  const [from, to] = redo ? [step.before, step.after] : [step.after, step.before];
  if (!turn(from, to, step.trash)) return;
  (redo ? steps : undone).push(step);
  const names = [...step.before, ...step.after].map((one) => one.item).filter(Boolean);
  const what = step.before.length === 1 ? L.quote(names[0]?.title || L.T('Senza titolo')) : L.T`${step.before.length} voci`;
  toast(redo ? L.T`Ripetuto: ${what}` : L.T`Annullato: ${what}`);
}

function forgetSteps() {
  steps.length = 0;
  undone.length = 0;
}

function reveal(link) {
  if (!link) return;
  if (link.kind === 'node') send({ t: 'node', map: link.map, node: link.node, host: link.host });
  else send({ t: 'reveal', host: link.host });
}

// ------------------------------------------------------------------ esportazione

/**
 * Il calendario in un file .ics: la finestra lo scrive e chiede dove salvarlo. Riservato vuol
 * dire che nel file ci sono date, ore, ripetizioni e promemoria, e al posto del titolo il tipo
 * della voce: niente nomi di apparati, indirizzi o appunti. Con i dettagli ci sono anche quelli.
 */
async function exportCalendar() {
  const choice = await popups.confirm(optionsButton, {
    title: L.T('Esportare il calendario?'),
    text: L.T('Un file .ics da aprire in un altro calendario. Riservato: solo date, ore e tipi, senza titoli né appunti.'),
    choices: [
      { label: L.T('Con titoli e appunti'), value: 'details', tone: '' },
      { label: L.T('Riservato'), value: 'private', tone: 'primary' },
    ],
  });
  if (choice) send({ t: 'export', format: 'ics', details: choice === 'details' });
}

/**
 * Le voci lette da un file .ics: prima si dice cosa entra, poi si chiede. Quelle che ci sono
 * gia' (lo stesso file importato un'altra volta) non raddoppiano.
 */
async function importRead({ file = '', items = [], simplified = 0, unread = 0, beyond = 0 }) {
  if (state.readonly) return;
  const known = new Set(state.doc.items.map((item) => item.id));
  const all = items.map(normalizeItem).filter(Boolean);
  const fresh = all.filter((item) => !known.has(item.id));
  const already = all.length - fresh.length;
  // quello che non ci sta si dice prima, non sparisce dopo
  beyond += fresh.splice(Math.max(0, MOST_ITEMS - state.doc.items.length)).length;
  if (!fresh.length) {
    toast(beyond ? L.T('Il calendario è pieno: tiene al massimo 5000 voci') : already ? L.T`Le voci di «${file}» sono già tutte nel calendario` : L.T`In «${file}» non c'è nessuna voce`);
    return;
  }
  const thisYear = partsOf(state.today)[0];
  const notes = [
    already ? (already === 1 ? L.T('1 voce c\'è già e resta com\'è.') : L.T`${already} voci ci sono già e restano come sono.`) : '',
    simplified ? (simplified === 1 ? L.T('1 voce si ripete in un modo che DuckNote non ha: entra solo la prima volta.') : L.T`${simplified} voci si ripetono in un modo che DuckNote non ha: entra solo la prima volta.`) : '',
    unread ? (unread === 1 ? L.T('1 voce senza un giorno valido resta fuori.') : L.T`${unread} voci senza un giorno valido restano fuori.`) : '',
    beyond ? (beyond === 1 ? L.T('1 voce resta fuori: il calendario è pieno.') : L.T`${beyond} voci restano fuori: il calendario ne tiene al massimo 5000.`) : '',
  ].filter(Boolean);
  const next = fresh.map((item) => ({ item, date: nextDate(item, state.today) })).sort((a, b) => (a.date < b.date ? -1 : 1));
  const ahead = next.filter((one) => one.date >= state.today);
  const shown = (ahead.length ? ahead : next).slice(0, 5);
  const answer = await popups.confirm(optionsButton, {
    title: fresh.length === 1 ? L.T`Importare 1 voce da «${file}»?` : L.T`Importare ${fresh.length} voci da «${file}»?`,
    text: [
      h('div', { class: 'dc-import' }, shown.map(({ item, date }) => h('div', { class: 'dc-import-row' },
        h('span', { class: 'dc-import-date' }, shortDay(date, thisYear)), h('span', { class: 'dc-import-title' }, item.title || L.T('Senza titolo')))),
      fresh.length > shown.length ? h('div', { class: 'dc-import-more' }, fresh.length - shown.length === 1 ? L.T('e un\'altra') : L.T`e altre ${fresh.length - shown.length}`) : null),
      notes.map((note) => h('div', { class: 'dm-hint' }, note)),
    ],
    ok: L.T('Importa'),
    danger: false,
  });
  if (!answer) return;
  const step = change({ op: 'import', items: fresh.map(writeItem) });
  if (!step) return;
  pick(shown[0].date);
  toast(fresh.length === 1 ? L.T('1 voce importata') : L.T`${fresh.length} voci importate`, () => takeBack(step));
}

// ------------------------------------------------------------------ opzioni

/** Le festivita' (di quale paese, o nessuna), i file .ics e il cestino. */
function toggleOptions() {
  if (popups.current?.anchor === optionsButton) {
    popups.close();
    return;
  }
  const region = h('select', { class: 'dm-field', 'aria-label': L.T('Festività') },
    [{ id: '', label: L.In('festività', 'Nessuna') }, ...REGIONS].map((one) => h('option', { value: one.id, selected: one.id === state.holidays }, one.label)));
  region.addEventListener('change', () => {
    state.holidays = region.value;
    if (state.view === 'edit') view().render();
    else render();
    prefs();
  });
  popups.open(h('div', { class: 'dm-pop dc-options' },
    h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Festività')), region,
      h('div', { class: 'dm-hint' }, L.T('Il giorno di festa ha il numero rosso e il suo nome; non è una voce e non avvisa.'))),
    h('div', { class: 'dc-options-list' },
      optionsRow(uiIcons.import, L.T('Importa un file .ics…'), () => {
        popups.close();
        send({ t: 'import', format: 'ics' });
      }, state.readonly),
      optionsRow(uiIcons.export, L.T('Esporta in un file .ics'), () => exportCalendar()),
      optionsRow(uiIcons.trash, L.T('Cestino'), () => {
        popups.close();
        leaveDraft(() => {
          state.view = 'trash';
          state.editing = null;
          renderPanel();
          panel.scrollTop = 0;
        });
      }, false, state.doc.trash.length))), optionsButton);
}

function optionsRow(glyph, label, action, disabled = false, count = 0) {
  return h('button', { class: 'dm-button dm-press', type: 'button', disabled, onclick: action },
    icon(glyph, 13), h('span', {}, label), count ? h('span', { class: 'dm-count' }, String(count)) : null);
}

// ------------------------------------------------------------------ certificati

let certPop = null;

function toggleCertSettings() {
  if (popups.current?.anchor === certButton) {
    popups.close();
    return;
  }
  certPop = certSettings(state, actions);
  popups.open(certPop, certButton);
}

function refreshCertSettings() {
  if (!certPop || popups.current?.el !== certPop) return;
  const fresh = certSettings(state, actions);
  certPop.replaceChildren(...fresh.childNodes);
}

// ------------------------------------------------------------------ avvisi della pagina

function toast(text, undo) {
  showToast(toastLayer, text, { className: 'dc-toast', undo });
}

// ------------------------------------------------------------------ ricerca e tastiera

search.addEventListener('input', () => {
  state.query = search.value;
  if (state.view !== 'edit') state.view = state.query.trim() ? 'search' : 'day';
  renderPanel();
});
search.addEventListener('keydown', (event) => {
  if (event.key === 'Escape') {
    event.preventDefault();
    search.value = '';
    state.query = '';
    if (state.view === 'search') state.view = 'day';
    renderPanel();
    search.blur();
  }
});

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
  if (typingIn(event.target) || event.target?.closest?.('.dc-editor')) return;
  if (mod && !event.altKey && state.view !== 'edit' && ['z', 'Z', 'y', 'Y'].includes(event.key)) {
    event.preventDefault();
    undoRedo(event.shiftKey || event.key.toLowerCase() === 'y');
    return;
  }
  if (mod || event.altKey) return;
  if (event.key === 'Enter' && event.target.closest?.('button')) return;

  const weekly = state.mode === 'week';
  const moveBy = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: weekly ? 0 : -7, ArrowDown: weekly ? 0 : 7 }[event.key];
  if (weekly && (event.key === 'ArrowUp' || event.key === 'ArrowDown')) {
    event.preventDefault();
    week.scroll(event.key === 'ArrowUp' ? -1 : 1);
  } else if (event.key === 'm' || event.key === 'M' || event.key === 'w' || event.key === 'W') {
    event.preventDefault();
    setMode(event.key.toLowerCase() === 'w' ? 'week' : 'month');
  } else if (moveBy) {
    event.preventDefault();
    pick(addDays(state.selected, moveBy));
  } else if (event.key === 'PageUp' || event.key === 'PageDown') {
    event.preventDefault();
    go(event.key === 'PageUp' ? -1 : 1);
  } else if (event.key === 't' || event.key === 'T') {
    event.preventDefault();
    goToday();
  } else if ((event.key === 'n' || event.key === 'N') && !state.readonly) {
    event.preventDefault();
    create(state.selected);
  } else if ((event.key === 'e' || event.key === 'E' || event.key === 'Enter') && state.view === 'detail' && !state.readonly) {
    event.preventDefault();
    const occurrence = findOccurrence(state.detail);
    if (occurrence) editOccurrence(occurrence);
  } else if ((event.key === 'Delete' || event.key === 'Backspace') && state.view === 'detail' && !state.readonly) {
    // la voce aperta: chiede, come il pulsante, e poi e' nel Cestino
    event.preventDefault();
    const occurrence = findOccurrence(state.detail);
    if (occurrence) remove(occurrence.item.id, occurrence.date, document.querySelector('.dc-delete') ?? event.target);
  } else if (event.key === 'Escape' && state.view !== 'day') {
    event.preventDefault();
    if (state.view === 'edit') leaveDraft(back);
    else back();
  }
});

document.addEventListener('pointerdown', () => activity(), true);

// a mezzanotte "oggi" cambia anche se la pagina resta aperta
setInterval(() => {
  if (state.fixedToday) return;
  const today = localToday();
  if (today !== state.today) {
    const followed = state.selected === state.today;
    state.today = today;
    if (followed) {
      state.selected = today;
      state.month = today.slice(0, 7);
    }
    if (state.view !== 'edit') render();
    else view().render();
  } else if (state.mode === 'week') week.tick();
}, 30000);

// ------------------------------------------------------------------ cosa chiede la finestra

/** Il calendario come arriva (testo JSON o oggetto); un testo rovinato e' un calendario vuoto. */
function parse(doc) {
  if (typeof doc !== 'string') return doc;
  try {
    return JSON.parse(doc || 'null');
  } catch {
    return null;
  }
}

window.dc = {
  /** Il calendario della nota (il JSON di calendario.json) e quello che serve per i legami. */
  load(doc, options = {}) {
    popups.close();
    toastLayer.replaceChildren();
    state.doc = normalizeDoc(parse(doc));
    forgetSteps();
    state.readonly = !!options.readonly;
    if (Array.isArray(options.hosts)) state.hosts = options.hosts;
    if (Array.isArray(options.devices)) state.devices = options.devices;
    if (options.sheets && typeof options.sheets === 'object') state.sheets = options.sheets;
    const today = parseDay(options.today);
    if (today) {
      state.today = today;
      state.fixedToday = true;
    }
    state.fixedClock = Number.isInteger(options.clock) ? options.clock : null;
    if (options.view) state.mode = options.view === 'week' ? 'week' : 'month';
    if (typeof options.holidays === 'string') state.holidays = isRegion(options.holidays) ? options.holidays : '';
    modes.set(state.mode, true);
    week.placed = false;
    state.month = state.today.slice(0, 7);
    state.selected = state.today;
    state.view = 'day';
    state.editing = null;
    state.cert = '';
    state.query = '';
    search.value = '';
    render();
    enter();
    return true;
  },

  /**
   * La pagina torna in primo piano. fade: entra con una dissolvenza (sul Mac, dove la vista
   * nativa compare di colpo); il calendario aperto mentre era nascosto arriva adesso.
   */
  shown(fade = false) {
    front = true;
    pageArrive(app, fade);
    if (pendingEnter) {
      pendingEnter = false;
      enter();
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
  hidden() {
    front = false;
    pageAway(app);
    popups.close();
    return true;
  },

  /** Il calendario aggiornato dalla finestra (dopo un cambiamento, o i certificati di un'analisi). */
  data(doc) {
    state.doc = normalizeDoc(parse(doc));
    if (state.view === 'edit' && state.editing && !state.editing.isNew && !state.doc.items.some((item) => item.id === state.editing.id)) {
      // la voce in modifica e' stata tolta altrove: lo si dice, non sparisce in silenzio
      const name = state.editing.draft?.title?.trim();
      back();
      toast(name ? L.T`«${name}» è stata eliminata altrove: la modifica si è chiusa` : L.T('La voce è stata eliminata altrove: la modifica si è chiusa'));
    } else render();
    refreshCertSettings();
    return true;
  },

  /** Gli host che DuckNote conosce: [{ key, ip, name, state }]. */
  hosts(list) {
    state.hosts = Array.isArray(list) ? list : [];
    renderPanel();
  },

  /** Gli apparati delle mappe: [{ map, mapName, node, name, host, kind }]. */
  devices(list) {
    state.devices = Array.isArray(list) ? list : [];
  },

  /** I nomi dei fogli degli interventi: { id: nome }. */
  sheets(names) {
    state.sheets = names && typeof names === 'object' ? names : {};
    renderPanel();
  },

  theme(vars, dark) {
    applyTheme(vars, dark);
  },

  readonly(on) {
    state.readonly = !!on;
    if (state.view === 'edit') back();
    else render();
  },

  /** Una voce nuova gia' avviata (da Rete o dalla mappa): { kind, title, date, link, notes }. */
  compose(seed) {
    compose(seed ?? {});
    return true;
  },

  /** Un giorno, e se c'e' la voce "id@giorno" aperta. */
  show(day, key) {
    if (key && findOccurrence(String(key))) open(findOccurrence(String(key)));
    else if (parseDay(day)) pick(day);
    return true;
  },

  /** Via tutto: la nota si chiude a chiave. */
  clear() {
    popups.close();
    state.doc = normalizeDoc(null);
    forgetSteps();
    state.hosts = [];
    state.devices = [];
    state.sheets = {};
    state.view = 'day';
    state.editing = null;
    state.query = '';
    search.value = '';
    toastLayer.replaceChildren();
    render();
    return true;
  },

  focus() {
    if (!typingIn(document.activeElement)) view().reveal(true);
  },

  /** Le voci lette da un file .ics: { file, items, simplified, unread, beyond }. */
  imported(reading) {
    importRead(reading ?? {});
    return true;
  },

  /** Le voci del menu Modifica del Mac: dentro ai campi, o sul calendario. */
  edit(action) {
    const field = document.activeElement;
    if (!typingIn(field)) {
      if ((action !== 'undo' && action !== 'redo') || state.view === 'edit') return false;
      undoRedo(action === 'redo');
      return true;
    }
    if (action === 'undo' || action === 'redo') document.execCommand(action);
    else if (action === 'selectAll') field.select?.();
    else return false;
    return true;
  },

  /** Incolla un testo nel campo che ha il cursore (quando il sistema non manda l'evento degli appunti). */
  paste(text) {
    if (!typingIn(document.activeElement)) return false;
    document.execCommand('insertText', false, String(text ?? ''));
    return true;
  },

  // per le prove
  outbox() { return takeOutbox(); },
  get state() { return state; },
  get doc() { return JSON.stringify({ v: 1, items: state.doc.items.map(writeItem), certs: state.doc.certs, ...(state.doc.trash.length ? { trash: state.doc.trash.map((entry) => ({ ...writeItem(entry.item), deleted: entry.deleted })) } : {}) }); },
};

month.grid.tabIndex = 0;
modes.set(state.mode, true);
render();
send({ t: 'ready' });
