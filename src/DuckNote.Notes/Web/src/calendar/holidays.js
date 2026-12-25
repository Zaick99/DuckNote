// Le festivita' nazionali, calcolate: non sono voci del calendario, sono il numero rosso del
// giorno. Per ogni paese le regole: un giorno fisso, un giorno contato dalla Pasqua, o il primo,
// l'ennesimo o l'ultimo giorno della settimana di un mese.

import { addDays, makeDay, daysIn, partsOf, weekday, dayNumber, daysOf } from './model.js';
import { L } from '../common/words.js';

/** Il giorno di Pasqua (calendario gregoriano, formula di Meeus). */
export function easter(year) {
  const a = year % 19;
  const b = Math.floor(year / 100);
  const c = year % 100;
  const g = Math.floor((8 * b + 13) / 25);
  const h = (19 * a + b - Math.floor(b / 4) - g + 15) % 30;
  const l = (32 + 2 * (b % 4) + 2 * Math.floor(c / 4) - h - (c % 4)) % 7;
  const m = Math.floor((a + 11 * h + 22 * l) / 451);
  const n = h + l - 7 * m + 114;
  return makeDay(year, Math.floor(n / 31), (n % 31) + 1);
}

const on = (month, day, name, since = 0) => (year) => (year >= since ? [makeDay(year, month, day), name] : null);
const afterEaster = (days, name) => (year) => [addDays(easter(year), days), name];
/** L'ennesimo giorno della settimana del mese (0 = lunedi'); nth -1: l'ultimo. */
const nth = (month, count, day, name) => (year) => {
  if (count > 0) {
    const first = makeDay(year, month, 1);
    return [addDays(first, ((day - weekday(first) + 7) % 7) + (count - 1) * 7), name];
  }
  const last = makeDay(year, month, daysIn(year, month));
  return [addDays(last, -((weekday(last) - day + 7) % 7)), name];
};
/** Inghilterra e Galles: una festa che cade di sabato o domenica passa al lunedi'. */
const moved = (month, day, name) => (year) => {
  const date = makeDay(year, month, day);
  const at = weekday(date);
  if (at < 5) return [date, name];
  return [addDays(date, 7 - at), name];
};

const newYear = L.T('Capodanno');
const epiphany = L.T('Epifania');
const goodFriday = L.T('Venerdì santo');
const easterMonday = L.T('Lunedì dell\'Angelo');
const labour = L.T('Festa dei lavoratori');
const ascension = L.T('Ascensione');
const whitMonday = L.T('Lunedì di Pentecoste');
const assumption = L.T('Assunzione');
const allSaints = L.T('Ognissanti');
const immaculate = L.T('Immacolata Concezione');
const christmas = L.T('Natale');
const saintStephen = L.T('Santo Stefano');
const boxing = L.In('Regno Unito', 'Santo Stefano');

const RULES = {
  IT: [
    on(1, 1, newYear), on(1, 6, epiphany), afterEaster(0, L.T('Pasqua')), afterEaster(1, easterMonday),
    on(4, 25, L.T('Festa della Liberazione')), on(5, 1, labour), on(6, 2, L.T('Festa della Repubblica')),
    on(8, 15, L.T('Ferragosto')), on(10, 4, L.T('San Francesco d\'Assisi'), 2026), on(11, 1, allSaints),
    on(12, 8, immaculate), on(12, 25, christmas), on(12, 26, saintStephen),
  ],
  AT: [
    on(1, 1, newYear), on(1, 6, epiphany), afterEaster(1, easterMonday), on(5, 1, labour), afterEaster(39, ascension),
    afterEaster(50, whitMonday), afterEaster(60, L.T('Corpus Domini')), on(8, 15, assumption),
    on(10, 26, L.T('Festa nazionale')), on(11, 1, allSaints), on(12, 8, immaculate), on(12, 25, christmas), on(12, 26, saintStephen),
  ],
  FR: [
    on(1, 1, newYear), afterEaster(1, easterMonday), on(5, 1, labour), on(5, 8, L.T('Vittoria del 1945')),
    afterEaster(39, ascension), afterEaster(50, whitMonday), on(7, 14, L.T('Festa nazionale')), on(8, 15, assumption),
    on(11, 1, allSaints), on(11, 11, L.T('Armistizio')), on(12, 25, christmas),
  ],
  DE: [
    on(1, 1, newYear), afterEaster(-2, goodFriday), afterEaster(1, easterMonday), on(5, 1, labour), afterEaster(39, ascension),
    afterEaster(50, whitMonday), on(10, 3, L.T('Unità tedesca')), on(12, 25, christmas), on(12, 26, saintStephen),
  ],
  ES: [
    on(1, 1, newYear), on(1, 6, epiphany), afterEaster(-2, goodFriday), on(5, 1, labour), on(8, 15, assumption),
    on(10, 12, L.T('Festa nazionale')), on(11, 1, allSaints), on(12, 6, L.T('Giorno della Costituzione')),
    on(12, 8, immaculate), on(12, 25, christmas),
  ],
  GB: [
    moved(1, 1, newYear), afterEaster(-2, goodFriday), afterEaster(1, easterMonday),
    nth(5, 1, 0, L.T('Festa di maggio')), nth(5, -1, 0, L.T('Festa di primavera')), nth(8, -1, 0, L.T('Festa d\'estate')),
    // nel fine settimana Natale passa al 27 e Santo Stefano al 28
    (year) => [makeDay(year, 12, weekday(makeDay(year, 12, 25)) >= 5 ? 27 : 25), christmas],
    (year) => [makeDay(year, 12, weekday(makeDay(year, 12, 26)) >= 5 ? 28 : 26), boxing],
  ],
  US: [
    on(1, 1, newYear), nth(1, 3, 0, L.T('Martin Luther King')), nth(2, 3, 0, L.T('Giorno dei presidenti')),
    nth(5, -1, 0, L.T('Giorno della memoria')), on(6, 19, L.T('Juneteenth'), 2021), on(7, 4, L.T('Giorno dell\'Indipendenza')),
    nth(9, 1, 0, labour), nth(10, 2, 0, L.T('Giorno di Colombo')), on(11, 11, L.T('Giorno dei veterani')),
    nth(11, 4, 3, L.T('Giorno del Ringraziamento')), on(12, 25, christmas),
  ],
};

export const REGIONS = [
  { id: 'IT', label: L.T('Italia') }, { id: 'AT', label: L.T('Austria') }, { id: 'FR', label: L.T('Francia') },
  { id: 'DE', label: L.T('Germania') }, { id: 'GB', label: L.T('Inghilterra e Galles') }, { id: 'ES', label: L.T('Spagna') },
  { id: 'US', label: L.T('Stati Uniti') },
];

export const isRegion = (region) => Object.hasOwn(RULES, String(region ?? ''));

const years = new Map();

/** Le feste di un anno: Map giorno -> nome. */
function yearOf(region, year) {
  const key = `${region}${year}`;
  let found = years.get(key);
  if (!found) {
    found = new Map(RULES[region].map((rule) => rule(year)).filter(Boolean));
    years.set(key, found);
  }
  return found;
}

/** Il nome della festa di un giorno; "" se non e' festa (o se le feste sono spente). */
export function holidayOf(region, day) {
  return isRegion(region) ? yearOf(region, partsOf(day)[0]).get(day) ?? '' : '';
}

/** I giorni lavorativi fra due giorni compresi: dal lunedi' al venerdi', senza le feste. */
export function workDays(region, from, to) {
  let count = 0;
  for (let n = 0, all = dayNumber(to) - dayNumber(from); n <= all; n++) {
    const day = addDays(from, n);
    if (weekday(day) < 5 && !holidayOf(region, day)) count++;
  }
  return count;
}

/** Quanto dura una voce di piu' giorni: "14 giorni"; delle ferie anche quanti sono lavorativi. */
export function lengthLabel(item, region) {
  const days = L.T`${daysOf(item)} giorni`;
  if (item.kind !== 'leave') return days;
  const work = workDays(region, item.date, item.end);
  return work === 1 ? L.T`${days}, 1 lavorativo` : L.T`${days}, ${work} lavorativi`;
}
