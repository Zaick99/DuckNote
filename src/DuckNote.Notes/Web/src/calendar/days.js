// Quello che il mese e la settimana hanno in comune: le voci di un giorno (e le barre di piu'
// giorni), il clic che le apre, il trascinamento che le sposta di giorno, la scelta di piu'
// giorni dal vuoto. Un giorno e' ogni elemento con data-day dentro alla griglia.

import { h, icon, toggleClass } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import { addDays, longDay, dayNumber, daysOf, toneOf, rangeLabel, ageLabel } from './model.js';
import { holidayOf } from './holidays.js';
import { kindIcon } from './kinds.js';
import { L } from '../common/words.js';

/** Quanto ci si deve muovere perche' un clic diventi un trascinamento, in pixel. */
export const SLACK = 5;

/**
 * Segue il puntatore fino al rilascio, dovunque vada. Esc (o il sistema che si riprende il
 * puntatore) annulla: move, up e cancel sono di chi trascina.
 */
export function track({ move, up, cancel }) {
  const stop = () => {
    window.removeEventListener('pointermove', move, true);
    window.removeEventListener('pointerup', end, true);
    window.removeEventListener('pointercancel', away, true);
    window.removeEventListener('keydown', escape, true);
  };
  const end = (event) => {
    stop();
    up(event);
  };
  const away = () => {
    stop();
    cancel();
  };
  const escape = (event) => {
    if (event.key !== 'Escape') return;
    event.preventDefault();
    event.stopPropagation();
    away();
  };
  window.addEventListener('pointermove', move, true);
  window.addEventListener('pointerup', end, true);
  window.addEventListener('pointercancel', away, true);
  window.addEventListener('keydown', escape, true);
}

/** Il nome di un giorno per chi non lo vede: la data intera, oggi, la festa, le voci (le prime tre). */
export function dayLabel(day, list, state) {
  const holiday = holidayOf(state.holidays, day);
  const head = `${longDay(day)}${day === state.today ? L.T(', oggi') : ''}${holiday ? `, ${holiday}` : ''}`;
  if (!list.length) return L.T`${head}, nessuna voce`;
  const named = list.slice(0, 3).map((o) => `${o.item.time && o.date === day ? `${o.item.time} ` : ''}${o.item.title || L.T('Senza titolo')}${o.done ? L.T(' (fatta)') : ''}`);
  return `${head}, ${list.length === 1 ? L.T('1 voce') : L.T`${list.length} voci`}: ${named.join('; ')}${list.length > 3 ? L.T`; e altre ${list.length - 3}` : ''}`;
}

export class Days {
  /** actions: { pick(day), open(occurrence, day), create(day, seed), move(item, days) } */
  constructor(state, actions) {
    this.state = state;
    this.actions = actions;
  }

  /** Una voce si sposta trascinandola se e' una sola: non si ripete e non e' un certificato. */
  movable({ item }) {
    return !this.state.readonly && !item.cert && !item.repeat;
  }

  /** Una voce nel suo giorno; slot { from, to }: una barra dalla colonna from alla colonna to. */
  pill(occurrence, day, { from = 0, to = 0 } = {}) {
    const { item } = occurrence;
    const long = daysOf(item) > 1;
    const allDay = long || !item.time;
    const starts = occurrence.date === day;
    const ends = occurrence.end === addDays(day, to - from);
    const time = item.time && starts ? item.time : '';
    const says = `${time ? `${time} ` : ''}${item.title || L.T('Senza titolo')}`;
    const about = [long ? rangeLabel(occurrence.date, occurrence.end) : '', ageLabel(occurrence)].filter(Boolean).join(', ');
    const mark = item.cert ? uiIcons.lock : item.kind === 'leave' || item.kind === 'birthday' ? kindIcon(item.kind) : null;
    const pill = h('button', {
      class: `dc-pill${allDay ? ' allday' : ''}${long ? ' bar' : ''}${long && !starts ? ' before' : ''}${long && !ends ? ' after' : ''}${occurrence.done ? ' done' : ''}${item.cert ? ' cert' : ''}`,
      type: 'button',
      style: { '--tone': `var(--c-${toneOf(item)})`, '--tone-soft': `var(--t-${toneOf(item)}-soft)`, '--days': long ? String(to - from + 1) : null },
      title: about ? `${says}\n${about}` : says,
      'aria-label': `${says}${about ? `, ${about}` : ''}${occurrence.done ? L.T(', fatta') : ''}`,
      dataset: { key: occurrence.key },
    },
    allDay ? (mark ? icon(mark, item.cert ? 10 : 11) : null) : h('span', { class: 'dc-pill-dot' }),
    time ? h('span', { class: 'dc-pill-time' }, time) : null,
    h('span', { class: 'dc-pill-title' }, item.title || L.T('Senza titolo')),
    occurrence.age ? h('span', { class: 'dc-pill-age' }, String(occurrence.age)) : null);
    pill.addEventListener('pointerdown', (event) => this.press(event, occurrence, pill));
    // Tastiera e tecnologie assistive generano un click senza pressione del puntatore.
    pill.addEventListener('click', (event) => {
      if (event.detail === 0) this.actions.open(occurrence, day);
    });
    return pill;
  }

  /** Il giorno sotto al puntatore, anche quando sopra c'e' una barra che comincia altrove. */
  static dayAt(x, y) {
    return document.elementsFromPoint(x, y).find((el) => el.matches('[data-day]')) ?? null;
  }

  /** Dal vuoto di un giorno a un altro: i giorni coperti si accendono, al rilascio nasce la voce. */
  sweep(event) {
    if (event.button !== 0 || event.pointerType === 'touch' || this.state.readonly || event.target.closest('button')) return;
    const start = event.target.closest('.dc-cell')?.dataset.day;
    if (!start) return;
    let last = start;
    const paint = () => {
      const [a, b] = start <= last ? [start, last] : [last, start];
      for (const cell of this.grid.querySelectorAll('.dc-cell')) {
        toggleClass(cell, 'range', start !== last && cell.dataset.day >= a && cell.dataset.day <= b);
      }
    };
    const cancel = () => {
      last = start;
      paint();
    };
    track({
      move: (e) => {
        const day = Days.dayAt(e.clientX, e.clientY)?.dataset.day;
        if (!day || day === last) return;
        last = day;
        paint();
      },
      cancel,
      up: () => {
        const [a, b] = start <= last ? [start, last] : [last, start];
        cancel();
        if (a !== b) this.actions.create(a, { end: b });
      },
    });
  }

  /** Un clic apre la voce; trascinata (se si puo' spostare) cambia giorno. */
  press(event, occurrence, pill) {
    if (event.button !== 0) return;
    const movable = this.movable(occurrence);
    const x0 = event.clientX;
    const y0 = event.clientY;
    // il giorno preso della barra: e' quello che finisce dove si lascia
    const held = Days.dayAt(x0, y0)?.dataset.day ?? occurrence.date;
    let ghost = null;
    let target = null;
    const drop = () => {
      ghost?.remove();
      pill.classList.remove('dragging');
      target?.classList.remove('drop');
    };

    track({
      move: (e) => {
        if (!movable) return;
        if (!ghost && Math.hypot(e.clientX - x0, e.clientY - y0) < SLACK) return;
        if (!ghost) {
          ghost = pill.cloneNode(true);
          ghost.classList.add('dc-ghost');
          ghost.classList.remove('bar', 'before', 'after');
          ghost.style.width = `${Math.min(pill.offsetWidth, 260)}px`;
          document.body.append(ghost);
          pill.classList.add('dragging');
        }
        ghost.style.transform = `translate(${e.clientX + 8}px, ${e.clientY - 9}px)`;
        const cell = Days.dayAt(e.clientX, e.clientY);
        if (target && target !== cell) target.classList.remove('drop');
        target = cell;
        target?.classList.add('drop');
      },
      cancel: drop,
      up: (e) => {
        drop();
        if (!ghost) {
          if (Math.hypot(e.clientX - x0, e.clientY - y0) < SLACK) this.actions.open(occurrence, held);
          return;
        }
        const day = target?.dataset.day;
        if (day && day !== held) this.actions.move(occurrence.item, dayNumber(day) - dayNumber(held));
      },
    });
    event.preventDefault();
  }
}
