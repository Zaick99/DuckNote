// Le voci di una settimana nelle loro righe: quelle che durano piu' giorni sono barre che
// attraversano i giorni e tengono la stessa riga dall'inizio alla fine; quelle di un giorno
// riempiono i posti liberi. Quando non ci stanno tutte, l'ultima riga del giorno e' il "+N".

import { covers, daysOf } from './model.js';

/**
 * days: i sette giorni; list: le volte che toccano la settimana, in ordine; lines: quante righe
 * entrano in un giorno. Torna un giorno per volta { list, more, beside, slots }: quante non ci
 * stanno, se il "+N" va accanto al numero del giorno, e i posti. Ogni posto e'
 * { occurrence, from, to } (una barra: le colonne che occupa, solo nel giorno dove comincia),
 * { occurrence } (una voce di un giorno), oppure null (un posto vuoto sotto una barra).
 */
export function layoutWeek(days, list, lines) {
  const bars = [];
  const singles = days.map(() => []);
  for (const occurrence of list) {
    if (daysOf(occurrence.item) > 1) {
      const from = days.findIndex((day) => day >= occurrence.date);
      const last = days.filter((day) => day <= occurrence.end).length - 1;
      if (from >= 0 && last >= from) bars.push({ occurrence, from, to: last });
    } else {
      const at = days.indexOf(occurrence.date);
      if (at >= 0) singles[at].push(occurrence);
    }
  }
  // prima quelle che cominciano prima, e fra queste le piu' lunghe: cosi' i buchi sono pochi
  bars.sort((a, b) => a.from - b.from || (b.to - b.from) - (a.to - a.from)
    || (a.occurrence.date < b.occurrence.date ? -1 : a.occurrence.date > b.occurrence.date ? 1 : 0));

  const lanes = [];
  for (const bar of bars) {
    let lane = 0;
    while (lanes[lane]?.some((other) => other.from <= bar.to && bar.from <= other.to)) lane++;
    (lanes[lane] ??= []).push(bar);
    bar.lane = lane;
    bar.shown = lane < lines;
  }

  return days.map((day, i) => {
    const here = bars.filter((bar) => bar.from <= i && i <= bar.to);
    const shown = here.filter((bar) => bar.shown);
    const over = here.length > shown.length || shown.length + singles[i].length > lines;
    // un giorno che trabocca tiene per il "+N" la sua ultima riga; se la occupa una barra (che
    // non si puo' togliere da un giorno solo) il "+N" va accanto al numero
    const beside = over && shown.some((bar) => bar.lane === lines - 1);
    const rows = over && !beside ? lines - 1 : lines;
    const slots = [];
    const left = [...singles[i]];
    const lowest = Math.max(-1, ...shown.map((bar) => bar.lane));
    for (let row = 0; row < rows && (row <= lowest || left.length); row++) {
      const bar = shown.find((one) => one.lane === row);
      if (bar) slots.push(bar.from === i ? { occurrence: bar.occurrence, from: bar.from, to: bar.to } : null);
      else slots.push(left.length ? { occurrence: left.shift() } : null);
    }
    const all = list.filter((occurrence) => covers(occurrence, day));
    return { list: all, slots, beside, more: all.length - shown.length - (singles[i].length - left.length) };
  });
}

/**
 * Le voci con l'ora di un giorno, affiancate quando si sovrappongono. spans: { from, to } in
 * minuti, da qui anche { left, width } in parti della colonna: ognuna sta nella prima colonnina
 * libera e si allarga fin dove a destra non ce n'e' un'altra alla stessa ora.
 */
export function layoutDay(spans) {
  const list = [...spans].sort((a, b) => a.from - b.from || b.to - a.to);
  let group = [];
  let until = -1;
  const meets = (a, b) => a.from < b.to && b.from < a.to;
  const close = () => {
    const columns = Math.max(0, ...group.map((one) => one.column + 1));
    for (const one of group) {
      let end = one.column + 1;
      while (end < columns && !group.some((other) => other.column === end && meets(one, other))) end++;
      one.left = one.column / columns;
      one.width = (end - one.column) / columns;
    }
    group = [];
  };
  for (const span of list) {
    if (span.from >= until) close();
    span.column = 0;
    while (group.some((other) => other.column === span.column && meets(span, other))) span.column++;
    group.push(span);
    until = Math.max(until, span.to);
  }
  close();
  return list;
}
