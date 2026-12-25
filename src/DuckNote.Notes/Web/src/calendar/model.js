// Il calendario della nota, nel formato di Agenda.cs (calendario.json) e con le stesse regole:
// le ripetizioni, le scadenze dei certificati come voci virtuali, i cambiamenti (op). La finestra
// tiene il calendario vero e applica gli stessi cambiamenti; la pagina li applica subito anche
// per conto suo, per non aspettare, e poi riceve dalla finestra il calendario aggiornato.

import { L } from '../common/words.js';

export const KINDS = [
  { id: 'event', label: L.T('Appuntamento'), tone: 'Blue' },
  { id: 'leave', label: L.T('Ferie'), tone: 'Teal' },
  { id: 'birthday', label: L.T('Compleanno'), tone: 'Pink' },
  { id: 'todo', label: L.T('Da fare'), tone: 'Green' },
  { id: 'deadline', label: L.T('Scadenza'), tone: 'Red' },
  { id: 'note', label: L.T('Appunto'), tone: 'Purple' },
];
export const KIND = Object.fromEntries(KINDS.map((kind) => [kind.id, kind]));
/** Si spunta (e resta in ritardo se nessuno lo fa): da fare e scadenze. */
export const isTask = (item) => item.kind === 'todo' || item.kind === 'deadline';
/** I colori che una voce puo' prendere al posto di quello del suo tipo (i token del tema). */
export const COLORS = [
  { id: 'Blue', label: L.T('Blu') }, { id: 'Teal', label: L.T('Ottanio') }, { id: 'Green', label: L.T('Verde') },
  { id: 'Yellow', label: L.T('Giallo') }, { id: 'Orange', label: L.T('Arancio') }, { id: 'Red', label: L.T('Rosso') },
  { id: 'Pink', label: L.T('Rosa') }, { id: 'Purple', label: L.T('Viola') }, { id: 'Indigo', label: L.T('Indaco') },
];
export const toneOf = (item) => (item.cert ? 'Orange' : item.color || (KIND[item.kind]?.tone ?? 'Blue'));

export const CERT_PREFIX = 'cert:';
export const CERT_DEFAULTS = [43200, 10080, 1440];
/** I promemoria delle voci di tutto il giorno suonano alle 9. */
export const ALL_DAY_AT = '09:00';

export const MOST_ITEMS = 5000;
const MOST_CERTS = 500;
const MOST_DATES = 2000;
const MOST_REMINDERS = 8;
const LONGEST_REMINDER = 525600;
/** Quanto puo' durare una voce, in giorni. */
export const MOST_DAYS = 731;
/** Per quanti giorni una voce eliminata si puo' riprendere (come Agenda.KeepTrash). */
export const TRASH_DAYS = 30;
const MOST_TRASH = 500;

// ------------------------------------------------------------------ giorni (sempre "AAAA-MM-GG")

const DAY = /^(\d{4})-(\d{2})-(\d{2})$/;
const MS = 86400000;

/** Il giorno se e' scritto bene ed esiste (anni 1900-2200), altrimenti null. */
export function parseDay(text) {
  const m = DAY.exec(String(text ?? ''));
  if (!m) return null;
  const [y, mo, d] = [Number(m[1]), Number(m[2]), Number(m[3])];
  if (y < 1900 || y > 2200 || mo < 1 || mo > 12 || d < 1 || d > daysIn(y, mo)) return null;
  return `${m[1]}-${m[2]}-${m[3]}`;
}

const pad = (n, width = 2) => String(n).padStart(width, '0');
export const makeDay = (y, m, d) => `${pad(y, 4)}-${pad(m)}-${pad(d)}`;
export const partsOf = (day) => day.split('-').map(Number);
export const daysIn = (y, m) => new Date(Date.UTC(y, m, 0)).getUTCDate();
export const dayNumber = (day) => {
  const [y, m, d] = partsOf(day);
  return Math.floor(Date.UTC(y, m - 1, d) / MS);
};
const fromNumber = (n) => {
  const date = new Date(n * MS);
  return makeDay(date.getUTCFullYear(), date.getUTCMonth() + 1, date.getUTCDate());
};
export const addDays = (day, n) => fromNumber(dayNumber(day) + n);

/** Come DateOnly.AddMonths: un giorno che non c'e' nel mese diventa l'ultimo del mese. */
export function addMonths(day, n) {
  const [y, m, d] = partsOf(day);
  const total = y * 12 + (m - 1) + n;
  const year = Math.floor(total / 12);
  const month = total - year * 12 + 1;
  return makeDay(year, month, Math.min(d, daysIn(year, month)));
}

/** 0 = lunedi' ... 6 = domenica. */
export const weekday = (day) => (((dayNumber(day) + 3) % 7) + 7) % 7;

/** Il numero della settimana dell'anno (ISO 8601: la prima e' quella del primo giovedi'). */
export function weekNumber(day) {
  const thursday = addDays(day, 3 - weekday(day));
  return Math.floor((dayNumber(thursday) - dayNumber(makeDay(partsOf(thursday)[0], 1, 1))) / 7) + 1;
}

/** Il giorno di oggi nel fuso del computer. */
export function localToday(now = new Date()) {
  return makeDay(now.getFullYear(), now.getMonth() + 1, now.getDate());
}

const TIME = /^([01]\d|2[0-3]):([0-5]\d)$/;
export const parseTime = (text) => (TIME.test(String(text ?? '')) ? String(text) : '');

// ------------------------------------------------------------------ lettura

const str = (value) => (typeof value === 'string' ? value : '');
const isId = (id) => /^[a-z0-9]{2,24}$/.test(id);

function clean(text, most) {
  const value = str(text).replace(/[\u0000-\u001f\u007f-\u009f]/g, '').trim();
  return value.length > most ? value.slice(0, most) : value;
}

function cleanNotes(text) {
  const value = str(text).replace(/\r\n/g, '\n').replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/g, '').trim();
  return value.length > 4000 ? value.slice(0, 4000) : value;
}

/** Come Agenda.Reminders: minuti fra 0 e un anno, senza doppi, dal piu' lontano. */
export function reminders(list) {
  if (!Array.isArray(list)) return [];
  const seen = new Set();
  for (const value of list) {
    if (Number.isInteger(value) && value >= 0 && value <= LONGEST_REMINDER) seen.add(value);
  }
  return [...seen].sort((a, b) => b - a).slice(0, MOST_REMINDERS);
}

export function newId() {
  const bytes = new Uint8Array(5);
  crypto.getRandomValues(bytes);
  return `e${[...bytes].map((b) => b.toString(16).padStart(2, '0')).join('')}`;
}

function readLink(link) {
  if (!link || typeof link !== 'object') return null;
  const host = clean(link.host, 253);
  const name = clean(link.name, 120);
  if (link.kind === 'node') {
    const node = clean(link.node, 40);
    return node ? { kind: 'node', host, map: clean(link.map, 40), node, name } : null;
  }
  return host ? { kind: 'host', host, map: '', node: '', name } : null;
}

/** Una voce dal file o dall'editor; null se non ha un giorno valido. */
export function normalizeItem(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const date = parseDay(raw.date);
  if (!date) return null;
  const repeat = ['day', 'week', 'month', 'year'].includes(raw.repeat) ? raw.repeat : '';
  const until = repeat ? parseDay(raw.until) : null;
  const kind = KIND[raw.kind] ? raw.kind : 'event';
  const birthday = kind === 'birthday';
  // un compleanno e' un giorno intero; le altre voci possono durare piu' giorni (end: l'ultimo)
  const time = birthday ? '' : parseTime(raw.time);
  const last = birthday ? null : parseDay(raw.end);
  const end = last && last > date && dayNumber(last) - dayNumber(date) < MOST_DAYS ? last : '';
  const to = time ? parseTime(raw.to) : '';
  const born = birthday && Number.isInteger(raw.born) && raw.born >= 1900 && raw.born <= partsOf(date)[0] ? raw.born : 0;
  const days = (list) => (Array.isArray(list) ? list.slice(0, MOST_DATES).map(parseDay).filter((day) => day && day >= date) : []);
  return {
    id: isId(str(raw.id)) ? raw.id : newId(),
    kind,
    title: clean(raw.title, 200),
    date,
    time,
    end,
    to: to && (end || to > time) ? to : '',
    born,
    color: COLORS.some((color) => color.id === raw.color) ? raw.color : '',
    notes: cleanNotes(raw.notes),
    remind: reminders(raw.remind),
    repeat,
    every: Number.isInteger(raw.every) ? Math.min(99, Math.max(1, raw.every)) : 1,
    until: until && until >= date ? until : '',
    done: [...new Set(days(raw.done))].sort(),
    skip: repeat ? [...new Set(days(raw.skip))].sort() : [],
    link: readLink(raw.link),
    // il foglio dell'intervento, per id (come PageIds.IsValid)
    sheet: /^[A-Za-z0-9]{1,32}$/.test(str(raw.sheet)) ? raw.sheet : '',
    // nata da una riga del foglio (la riga la indica con un collegamento)
    row: raw.row === true && /^[A-Za-z0-9]{1,32}$/.test(str(raw.sheet)),
  };
}

/** Il calendario come lo manda la finestra (o rovinato: allora vuoto). */
export function normalizeDoc(raw) {
  const doc = { items: [], trash: [], certs: { off: false, remind: [...CERT_DEFAULTS], known: [], ignored: [], done: [] } };
  if (!raw || typeof raw !== 'object') return doc;
  const ids = new Set();
  for (const value of Array.isArray(raw.items) ? raw.items.slice(0, MOST_ITEMS) : []) {
    const item = normalizeItem(value);
    if (!item) continue;
    if (ids.has(item.id)) item.id = newId();
    ids.add(item.id);
    doc.items.push(item);
  }
  for (const value of Array.isArray(raw.trash) ? raw.trash.slice(0, MOST_TRASH) : []) {
    const item = normalizeItem(value);
    const at = Date.parse(value?.deleted);
    if (!item || ids.has(item.id) || Number.isNaN(at)) continue;
    ids.add(item.id);
    doc.trash.push({ item, deleted: new Date(at).toISOString() });
  }
  trimTrash(doc);
  const certs = raw.certs && typeof raw.certs === 'object' ? raw.certs : {};
  doc.certs.off = certs.off === true;
  if (Array.isArray(certs.remind)) doc.certs.remind = reminders(certs.remind);
  const hosts = new Set();
  for (const seen of Array.isArray(certs.known) ? certs.known.slice(0, MOST_CERTS) : []) {
    const host = clean(seen?.host, 253);
    const date = parseDay(seen?.date);
    if (!host || !date || hosts.has(host.toLowerCase())) continue;
    hosts.add(host.toLowerCase());
    doc.certs.known.push({ host, date, subject: clean(seen.subject, 300), issuer: clean(seen.issuer, 300), name: clean(seen.name, 120) });
  }
  doc.certs.ignored = [...new Set((Array.isArray(certs.ignored) ? certs.ignored : []).map((host) => clean(host, 253)).filter(Boolean))];
  doc.certs.done = [...new Set((Array.isArray(certs.done) ? certs.done : []).filter((key) => typeof key === 'string' && key.includes('@') && key.length <= 270))];
  return doc;
}

/** Via dal cestino quello che c'e' da piu' di 30 giorni. */
function trimTrash(doc) {
  const since = Date.now() - TRASH_DAYS * 86400000;
  doc.trash = doc.trash.filter((entry) => Date.parse(entry.deleted) >= since).slice(0, MOST_TRASH);
}

/** La voce come va nel file e alla finestra (i campi vuoti non si scrivono, come in Agenda.cs). */
export function writeItem(item) {
  const out = { id: item.id, kind: item.kind, title: item.title, date: item.date };
  if (item.time) out.time = item.time;
  if (item.end) out.end = item.end;
  if (item.to) out.to = item.to;
  if (item.born) out.born = item.born;
  if (item.color) out.color = item.color;
  if (item.notes) out.notes = item.notes;
  if (item.remind.length) out.remind = [...item.remind];
  if (item.repeat) {
    out.repeat = item.repeat;
    if (item.every > 1) out.every = item.every;
    if (item.until) out.until = item.until;
    if (item.skip.length) out.skip = [...item.skip];
  }
  if (item.done.length) out.done = [...item.done];
  if (item.link) {
    const link = { kind: item.link.kind };
    for (const key of ['host', 'map', 'node', 'name']) if (item.link[key]) link[key] = item.link[key];
    out.link = link;
  }
  if (item.sheet) out.sheet = item.sheet;
  if (item.row && item.sheet) out.row = true;
  return out;
}

// ------------------------------------------------------------------ le volte

/** I giorni di una voce fra from e to (compresi), senza quelli tolti: le stesse regole di Agenda.Dates. */
export function dates(item, from, to) {
  const out = [];
  const start = item.date;
  const last = item.until && item.until < to ? item.until : to;
  if (last < from || start > last) return out;
  const every = Math.min(99, Math.max(1, item.every || 1));
  const skip = new Set(item.skip);
  const guard = MOST_DATES * 4;

  if (item.repeat === 'day' || item.repeat === 'week') {
    const step = every * (item.repeat === 'week' ? 7 : 1);
    const startN = dayNumber(start);
    let k = start >= from ? 0 : Math.ceil((dayNumber(from) - startN) / step);
    for (let i = 0; i < guard; i++, k++) {
      const day = fromNumber(startN + k * step);
      if (day > last) break;
      if (!skip.has(day)) out.push(day);
    }
    return out;
  }

  if (item.repeat === 'month' || item.repeat === 'year') {
    const months = every * (item.repeat === 'year' ? 12 : 1);
    const [fy, fm] = partsOf(from);
    const [sy, sm] = partsOf(start);
    const gap = (fy - sy) * 12 + fm - sm;
    let k = Math.max(0, Math.trunc(gap / months) - 1);
    for (let i = 0; i < guard; i++, k++) {
      const day = addMonths(start, k * months);
      if (day > last) break;
      if (day >= from && !skip.has(day)) out.push(day);
    }
    return out;
  }

  if (start >= from && start <= last) out.push(start);
  return out;
}

/** Quanti giorni dura ogni volta. */
export const daysOf = (item) => (item.end && item.end > item.date ? dayNumber(item.end) - dayNumber(item.date) + 1 : 1);
/** L'ultimo giorno di una volta che comincia il giorno date. */
export const endOf = (item, date) => (daysOf(item) > 1 ? addDays(date, daysOf(item) - 1) : date);

/** Una volta di una voce: il primo giorno, l'ultimo, la chiave (id@giorno), quanti anni compie. */
export function occurrenceOf(item, date) {
  const age = item.kind === 'birthday' && item.born ? partsOf(date)[0] - item.born : 0;
  return { item, date, end: endOf(item, date), key: `${item.id}@${date}`, done: item.done.includes(date), age: Math.max(0, age) };
}
export const covers = (occurrence, day) => occurrence.date <= day && day <= occurrence.end;

export const certKey = (host, day) => `${host.toLowerCase()}@${day}`;

/** Le scadenze dei certificati come voci (tutto il giorno, coi promemoria dei certificati, legate all'host). */
export function certItems(doc) {
  if (doc.certs.off) return [];
  const ignored = new Set(doc.certs.ignored.map((host) => host.toLowerCase()));
  const done = new Set(doc.certs.done.map((key) => key.toLowerCase()));
  return doc.certs.known.filter((seen) => !ignored.has(seen.host.toLowerCase())).map((seen) => ({
    id: CERT_PREFIX + seen.host.toLowerCase(),
    kind: 'deadline',
    title: L.T`Scade il certificato di ${seen.host}`,
    date: seen.date,
    time: '',
    end: '',
    to: '',
    born: 0,
    color: '',
    notes: [seen.subject, seen.issuer ? L.T`Emesso da ${seen.issuer}` : ''].filter(Boolean).join('\n'),
    remind: [...doc.certs.remind],
    repeat: '',
    every: 1,
    until: '',
    done: done.has(certKey(seen.host, seen.date)) ? [seen.date] : [],
    skip: [],
    link: { kind: 'host', host: seen.host, map: '', node: '', name: seen.name },
    cert: seen,
  }));
}

export const allItems = (doc) => doc.items.concat(certItems(doc));

/**
 * Tutte le volte che toccano i giorni fra from e to, anche cominciate prima: per primo giorno,
 * poi quelle di tutto il giorno, poi per ora e titolo.
 */
export function occurrences(doc, from, to, items = allItems(doc)) {
  const out = [];
  for (const item of items) {
    const span = daysOf(item) - 1;
    for (const date of dates(item, span ? addDays(from, -span) : from, to)) out.push(occurrenceOf(item, date));
  }
  return out.sort((a, b) => (a.date < b.date ? -1 : a.date > b.date ? 1 : 0)
    || (a.item.time ? 1 : 0) - (b.item.time ? 1 : 0)
    || a.item.time.localeCompare(b.item.time)
    || a.item.title.localeCompare(b.item.title, 'it', { sensitivity: 'base' }));
}

/** La volta in corso o la prossima di una voce da un giorno in poi (o l'ultima, se e' tutto passato). */
export function nextDate(item, from) {
  const ahead = dates(item, addDays(from, 1 - daysOf(item)), addDays(from, 3660));
  if (ahead.length) return ahead[0];
  const before = dates(item, item.date, addDays(from, -1));
  return before.length ? before[before.length - 1] : item.date;
}

// ------------------------------------------------------------------ cambiamenti

/** Una voce nuova, o al posto di quella con lo stesso id; se era nel cestino ne esce. */
function putItem(doc, item) {
  const at = doc.items.findIndex((other) => other.id === item.id);
  if (at >= 0) doc.items[at] = item;
  else if (doc.items.length < MOST_ITEMS) doc.items.push(item);
  else return false;
  doc.trash = doc.trash.filter((entry) => entry.item.id !== item.id);
  return true;
}

function removeItem(doc, id, trashed) {
  const item = doc.items.find((other) => other.id === id);
  if (!item) return false;
  doc.items = doc.items.filter((other) => other !== item);
  if (trashed) {
    doc.trash = [{ item, deleted: new Date().toISOString() }, ...doc.trash.filter((entry) => entry.item.id !== id)];
    trimTrash(doc);
  }
  return true;
}

/** Le voci che un cambiamento tocca (per Annulla). */
export function touched(op) {
  if (op.op === 'put') return [op.item?.id];
  if (op.op === 'import' || op.op === 'back') return op.items.map((one) => one.id);
  return ['remove', 'restore', 'skip', 'done'].includes(op.op) ? [op.id] : [];
}

/** Lo stesso di Agenda.Apply: torna true se il calendario e' cambiato. */
export function applyOp(doc, op) {
  switch (op?.op) {
    case 'put': {
      if (str(op.item?.id).startsWith(CERT_PREFIX)) return false;
      const item = normalizeItem(op.item);
      if (!item) return false;
      return putItem(doc, item);
    }
    case 'remove':
      return removeItem(doc, op.id, true);
    case 'restore': {
      const entry = doc.trash.find((one) => one.item.id === op.id);
      return entry ? putItem(doc, entry.item) : false;
    }
    case 'forget': {
      const before = doc.trash.length;
      doc.trash = op.id ? doc.trash.filter((entry) => entry.item.id !== op.id) : [];
      return doc.trash.length !== before;
    }
    case 'import': {
      const known = new Set(doc.items.map((item) => item.id));
      let added = false;
      for (const raw of op.items) {
        const item = normalizeItem(raw);
        if (!item || known.has(item.id)) continue;
        known.add(item.id);
        added = putItem(doc, item) || added;
      }
      return added;
    }
    case 'back': {
      let changed = false;
      for (const { id, item, trash } of op.items) {
        const was = item ? normalizeItem(item) : null;
        changed = (was ? putItem(doc, was) : removeItem(doc, id, trash === true)) || changed;
      }
      return changed;
    }
    case 'skip': {
      const item = doc.items.find((other) => other.id === op.id);
      const day = parseDay(op.date);
      if (!item?.repeat || !day || item.skip.includes(day)) return false;
      item.done = item.done.filter((d) => d !== day);
      item.skip = [...item.skip, day].sort();
      return true;
    }
    case 'done': {
      const day = parseDay(op.date);
      return day ? setDone(doc, str(op.id), day, op.on === true) : false;
    }
    case 'ignore': {
      const host = clean(op.host, 253);
      if (!host) return false;
      const has = doc.certs.ignored.some((h) => h.toLowerCase() === host.toLowerCase());
      if (op.on === true) {
        if (has) return false;
        doc.certs.ignored.push(host);
        return true;
      }
      if (!has) return false;
      doc.certs.ignored = doc.certs.ignored.filter((h) => h.toLowerCase() !== host.toLowerCase());
      return true;
    }
    case 'certs': {
      let changed = false;
      if (typeof op.off === 'boolean' && op.off !== doc.certs.off) {
        doc.certs.off = op.off;
        changed = true;
      }
      if (Array.isArray(op.remind)) {
        const minutes = reminders(op.remind);
        if (minutes.join() !== doc.certs.remind.join()) {
          doc.certs.remind = minutes;
          changed = true;
        }
      }
      return changed;
    }
    default:
      return false;
  }
}

function setDone(doc, id, day, on) {
  if (id.startsWith(CERT_PREFIX)) {
    const host = id.slice(CERT_PREFIX.length);
    const seen = doc.certs.known.find((c) => c.host.toLowerCase() === host.toLowerCase());
    if (!seen) return false;
    const key = certKey(seen.host, day);
    const has = doc.certs.done.some((k) => k.toLowerCase() === key);
    if (on === has) return false;
    doc.certs.done = on ? [...doc.certs.done, key] : doc.certs.done.filter((k) => k.toLowerCase() !== key);
    return true;
  }
  const item = doc.items.find((other) => other.id === id);
  if (!item || item.done.includes(day) === on) return false;
  item.done = on ? [...item.done, day].sort() : item.done.filter((d) => d !== day);
  return true;
}

// ------------------------------------------------------------------ parole

export const MONTHS = [L.T('gennaio'), L.T('febbraio'), L.T('marzo'), L.T('aprile'), L.T('maggio'), L.T('giugno'), L.T('luglio'), L.T('agosto'), L.T('settembre'), L.T('ottobre'), L.T('novembre'), L.T('dicembre')];
export const WEEKDAYS = [L.T('lunedì'), L.T('martedì'), L.T('mercoledì'), L.T('giovedì'), L.T('venerdì'), L.T('sabato'), L.T('domenica')];
export const WEEKDAYS_SHORT = [L.T('lun'), L.In('giorno', 'mar'), L.T('mer'), L.T('gio'), L.T('ven'), L.T('sab'), L.T('dom')];

/** "mercoledì 14 aprile 2027" */
export function longDay(day) {
  const [y, m, d] = partsOf(day);
  return `${WEEKDAYS[weekday(day)]} ${d} ${MONTHS[m - 1]} ${y}`;
}

/** "14 apr", con l'anno se non e' quello di riferimento. */
export function shortDay(day, thisYear) {
  const [y, m, d] = partsOf(day);
  return `${d} ${MONTHS[m - 1].slice(0, 3)}${y !== thisYear ? ` ${y}` : ''}`;
}

/** "da lun 3 a dom 16 agosto 2027", "da ven 30 aprile a dom 2 maggio 2027". */
export function rangeLabel(from, to) {
  const [y1, m1, d1] = partsOf(from);
  const [y2, m2, d2] = partsOf(to);
  const name = (day) => WEEKDAYS_SHORT[weekday(day)];
  const first = y1 !== y2 ? ` ${MONTHS[m1 - 1]} ${y1}` : m1 !== m2 ? ` ${MONTHS[m1 - 1]}` : '';
  return L.T`da ${name(from)} ${d1}${first} a ${name(to)} ${d2} ${MONTHS[m2 - 1]} ${y2}`;
}

/** La settimana che comincia un lunedi': "12 – 18 aprile 2027", "29 mar – 4 apr 2027". */
export function weekLabel(first) {
  const last = addDays(first, 6);
  const [y1, m1, d1] = partsOf(first);
  const [y2, m2, d2] = partsOf(last);
  if (y1 === y2 && m1 === m2) return `${d1} – ${d2} ${MONTHS[m1 - 1]} ${y1}`;
  return `${shortDay(first, y2)} – ${d2} ${MONTHS[m2 - 1].slice(0, 3)} ${y2}`;
}

/** Come si legge una volta che dura piu' giorni, vista da oggi: "giorno 3 di 14", "finisce oggi"; "" se non e' in corso. */
export function progressLabel(occurrence, day) {
  const days = daysOf(occurrence.item);
  if (days === 1 || !covers(occurrence, day)) return '';
  return L.T`giorno ${dayNumber(day) - dayNumber(occurrence.date) + 1} di ${days}`;
}

/** L'ora di una voce: "09:30", "09:30 – 11:00"; di piu' giorni "3 giorni, dalle 09:30 alle 18:00"; di notte "22:00 – 01:00 del giorno dopo"; "tutto il giorno". */
export function timeLabel(item) {
  if (!item.time) return daysOf(item) > 1 ? L.T`${daysOf(item)} giorni` : L.T('tutto il giorno');
  // una notte (una finestra di manutenzione) tocca due giorni ma non ne dura due
  if (daysOf(item) === 2 && item.to && item.to <= item.time) return L.T`${item.time} – ${item.to} del giorno dopo`;
  if (daysOf(item) > 1) return item.to ? L.T`${daysOf(item)} giorni, dalle ${item.time} alle ${item.to}` : L.T`${daysOf(item)} giorni, dalle ${item.time}`;
  return item.to ? `${item.time} – ${item.to}` : item.time;
}

/** "compie 40 anni"; "" se non si sa. */
export const ageLabel = (occurrence) => (occurrence.age ? L.T`compie ${occurrence.age} ${occurrence.age === 1 ? L.T('anno') : L.T('anni')}` : '');

/** "oggi", "domani", "ieri", "fra 5 giorni", "3 giorni fa". */
export function relative(day, today) {
  const n = dayNumber(day) - dayNumber(today);
  if (n === 0) return L.T('oggi');
  if (n === 1) return L.T('domani');
  if (n === -1) return L.T('ieri');
  return n > 0 ? L.T`fra ${n} giorni` : L.T`${-n} giorni fa`;
}

/** "Al momento", "15 minuti prima", "1 giorno prima alle 9"... */
export function reminderLabel(minutes, allDay) {
  if (allDay) {
    if (minutes === 0) return L.T('Il giorno stesso, alle 9');
    if (minutes % 10080 === 0) return L.T`${minutes / 10080 === 1 ? L.T('1 settimana') : L.T`${minutes / 10080} settimane`} prima`;
    if (minutes % 1440 === 0) return L.T`${minutes / 1440 === 1 ? L.T('Il giorno prima') : L.T`${minutes / 1440} giorni prima`}, alle 9`;
  }
  if (minutes === 0) return L.T('Al momento');
  if (minutes % 10080 === 0) return L.T`${minutes / 10080 === 1 ? L.T('1 settimana') : L.T`${minutes / 10080} settimane`} prima`;
  if (minutes % 1440 === 0) return L.T`${minutes / 1440 === 1 ? L.T('1 giorno') : L.T`${minutes / 1440} giorni`} prima`;
  if (minutes % 60 === 0) return L.T`${minutes / 60 === 1 ? L.T('1 ora') : L.T`${minutes / 60} ore`} prima`;
  return minutes === 1 ? L.T('1 minuto prima') : L.T`${minutes} minuti prima`;
}

/** "Ogni 2 settimane, fino al 30 giu 2027" */
export function repeatLabel(item, thisYear) {
  if (!item.repeat) return '';
  const unit = { day: [L.T('giorno'), L.T('giorni')], week: [L.T('settimana'), L.T('settimane')], month: [L.T('mese'), L.T('mesi')], year: [L.T('anno'), L.T('anni')] }[item.repeat];
  const every = item.every > 1 ? L.T`Ogni ${item.every} ${unit[1]}` : L.T`Ogni ${unit[0]}`;
  return item.until ? L.T`${every}, fino al ${shortDay(item.until, thisYear)}` : every;
}
