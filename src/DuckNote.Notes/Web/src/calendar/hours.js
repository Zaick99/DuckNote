// La settimana con le ore: in cima i sette giorni e le voci di tutto il giorno (le barre di piu'
// giorni comprese), sotto le ventiquattr'ore con gli appuntamenti lunghi quanto durano, uno
// accanto all'altro quando si sovrappongono, e la riga di adesso. Trascinando nel vuoto si
// sceglie da che ora a che ora e nasce una voce; trascinando un appuntamento lo si sposta di ora
// e di giorno, dal bordo in basso lo si allunga. Si va di quarto d'ora in quarto d'ora.

import { h, icon, fill, toggleClass } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import {
  WEEKDAYS, WEEKDAYS_SHORT, addDays, partsOf, weekday, weekNumber, occurrences, longDay, daysOf, toneOf, endOf,
} from './model.js';
import { layoutWeek, layoutDay } from './week.js';
import { holidayOf } from './holidays.js';
import { kindIcon } from './kinds.js';
import { Days, dayLabel, track, SLACK } from './days.js';
import { L } from '../common/words.js';

const STEP = 15;
/** Quanto e' alta un'ora, in pixel. */
const HOUR = 46;
const DAY = 24 * 60;
/** Quanto occupa almeno un appuntamento: anche senza ora di fine si legge il titolo. */
const LEAST = 30;
/** Le righe delle voci di tutto il giorno, prima del "+N". */
const LINES = 4;
/** L'ora da cui si comincia a guardare. */
const MORNING = 7.5 * 60;

const minutesOf = (time) => Number(time.slice(0, 2)) * 60 + Number(time.slice(3));
/** I minuti come ora; la mezzanotte di fine giorno e' 23:59 (la voce finisce lo stesso giorno). */
const timeOf = (minutes) => {
  const at = Math.min(DAY - 1, Math.max(0, minutes));
  return `${String(Math.floor(at / 60)).padStart(2, '0')}:${String(at % 60).padStart(2, '0')}`;
};
const snap = (minutes, round = Math.round) => round(minutes / STEP) * STEP;
const timed = (occurrence) => !!occurrence.item.time && daysOf(occurrence.item) === 1;
const spanOf = (item) => {
  const from = minutesOf(item.time);
  return { from, to: Math.min(DAY, Math.max(from + LEAST, item.to ? minutesOf(item.to) : 0)) };
};

export class Week extends Days {
  /** actions, oltre a quelle del mese: { place(item, { days, time, to }) } */
  constructor(state, actions) {
    super(state, actions);
    this.top = h('div', { class: 'dc-wk-top' });
    this.body = h('div', { class: 'dc-wk-body' });
    this.grid = h('div', { class: 'dc-wk', role: 'group', 'aria-label': L.T('Settimana'), style: { '--hour': `${HOUR}px` } }, this.top, this.body);
    this.el = h('section', { class: 'dc-weekview', hidden: true }, this.grid);
    this.days = [];
    this.placed = false;
    new ResizeObserver(() => this.start()).observe(this.grid);

    this.grid.addEventListener('click', (event) => {
      const day = event.target.closest('[data-day]')?.dataset.day;
      if (day && !event.target.closest('.dc-pill, .dc-block')) actions.pick(day, !!event.target.closest('.dc-more'));
    });
    this.grid.addEventListener('dblclick', (event) => {
      const place = event.target.closest('[data-day]');
      if (!place || state.readonly || event.target.closest('.dc-pill, .dc-block, .dc-more')) return;
      if (place.classList.contains('dc-wk-col')) {
        const from = Math.min(DAY - 60, Math.floor(this.minuteAt(event.clientY) / 30) * 30);
        actions.create(place.dataset.day, { time: timeOf(from), to: timeOf(from + 60) });
      } else actions.create(place.dataset.day, { allDay: true });
    });
    this.grid.addEventListener('pointerdown', (event) => {
      if (event.target.closest('.dc-wk-col')) this.draw(event);
      else this.sweep(event);
    });
  }

  /** Il lunedi' della settimana del giorno scelto. */
  firstDay() {
    return addDays(this.state.selected, -weekday(this.state.selected));
  }

  // ------------------------------------------------------------------ il disegno

  render() {
    const { state } = this;
    const first = this.firstDay();
    const days = Array.from({ length: 7 }, (_, i) => addDays(first, i));
    const every = occurrences(state.doc, days[0], days[6]);
    const whole = every.filter((o) => !timed(o));
    const needed = Math.max(...layoutWeek(days, whole, 99).map((day) => day.slots.length));
    const plan = layoutWeek(days, whole, Math.min(LINES, Math.max(1, needed)));
    const focused = this.grid.contains(document.activeElement);
    const scrolled = this.grid.scrollTop;
    this.days = days;

    const mark = (el, day) => {
      toggleClass(el, 'today', day === state.today);
      toggleClass(el, 'selected', day === state.selected);
      toggleClass(el, 'weekend', weekday(day) >= 5);
      toggleClass(el, 'past', day < state.today);
      toggleClass(el, 'holiday', !!holidayOf(state.holidays, day));
      return el;
    };

    const heads = days.map((day, i) => {
      const holiday = holidayOf(state.holidays, day);
      return mark(h('button', {
        class: 'dc-wk-day',
        type: 'button',
        dataset: { day },
        tabindex: day === state.selected ? '0' : '-1',
        'aria-pressed': String(day === state.selected),
        'aria-label': dayLabel(day, every.filter((o) => o.date <= day && day <= o.end), state),
        title: holiday || null,
      },
      h('span', { class: 'dc-wk-name' }, WEEKDAYS_SHORT[i]),
      h('span', { class: 'dc-num' }, String(partsOf(day)[2])),
      holiday ? h('span', { class: 'dc-holiday' }, holiday) : null), day);
    });
    const cells = days.map((day, i) => {
      const { slots, more } = plan[i];
      return mark(h('div', { class: 'dc-cell dc-wk-all', dataset: { day } },
        h('div', { class: 'dc-items' },
          slots.map((slot) => (slot ? this.pill(slot.occurrence, day, slot) : h('span', { class: 'dc-slot', 'aria-hidden': 'true' }))),
          more > 0 ? h('button', { class: 'dc-more', type: 'button', 'aria-label': L.T`+${more}, mostra ${longDay(day)}` }, `+${more}`) : null)), day);
    });
    const week = weekNumber(first);
    fill(this.top,
      h('div', { class: 'dc-wk-corner', title: L.T`Settimana ${week} dell'anno` }, L.T`S${week}`), heads,
      h('div', { class: 'dc-wk-side' }, h('span', {}, L.T('giornata'))), cells);

    this.columns = days.map((day, i) => mark(h('div', { class: 'dc-wk-col', dataset: { day }, role: 'group', 'aria-label': WEEKDAYS[i] },
      layoutDay(every.filter((o) => timed(o) && o.date === day).map((occurrence) => ({ occurrence, ...spanOf(occurrence.item) })))
        .map((span) => this.block(span))), day));
    fill(this.body,
      h('div', { class: 'dc-wk-hours', 'aria-hidden': 'true' }, Array.from({ length: 23 }, (_, i) => h('span', { style: { '--at': String((i + 1) * 60) } }, timeOf((i + 1) * 60)))),
      this.columns);

    this.now = null;
    this.tick();
    this.sketch();
    this.grid.scrollTop = scrolled;
    this.start();
    if (focused) this.reveal(true);
    this.follow();
  }

  /**
   * Un appuntamento, lungo quanto dura; { occurrence, from, to, column, left, width }. Quelli
   * affiancati si allargano un poco sotto al successivo: il titolo si legge anche in tre.
   */
  block({ occurrence, from, to, column, left, width }) {
    const { item } = occurrence;
    const name = item.title || L.T('Senza titolo');
    const hours = item.to ? `${item.time} – ${item.to}` : item.time;
    const tall = to - from;
    const where = tall >= 75 && item.link ? item.link.name || item.link.host : '';
    // quante righe restano al titolo, tolte quelle dell'ora e del legame
    const lines = Math.max(1, Math.floor((tall / 60 * HOUR - 8) / 14.5) - (where ? 2 : 1));
    const block = h('button', {
      class: `dc-block${tall < 45 ? ' low' : tall >= 60 ? ' tall' : ''}${occurrence.done ? ' done' : ''}${this.movable(occurrence) ? ' movable' : ''}`,
      type: 'button',
      style: {
        '--tone': `var(--c-${toneOf(item)})`, '--from': String(from), '--long': String(tall), '--left': String(left), '--wide': String(Math.min(1 - left, width * 1.6)), '--over': String(column + 1), '--lines': String(lines),
      },
      title: [name, hours, item.link?.name || item.link?.host].filter(Boolean).join('\n'),
      'aria-label': `${name}, ${hours}${occurrence.done ? L.T(', fatta') : ''}`,
      dataset: { key: occurrence.key },
    },
    h('span', { class: 'dc-block-title' }, item.kind === 'event' ? null : icon(kindIcon(item.kind), 11), h('span', {}, name)),
    h('span', { class: 'dc-block-time' }, item.time, item.to ? h('span', { class: 'dc-block-to' }, ` – ${item.to}`) : null),
    where ? h('span', { class: 'dc-block-where' }, icon(item.link.kind === 'node' ? uiIcons.map : uiIcons.network, 10), h('span', {}, where)) : null,
    this.movable(occurrence) ? h('span', { class: 'dc-block-edge' }) : null);
    block.addEventListener('pointerdown', (event) => this.grab(event, occurrence, block));
    block.addEventListener('click', (event) => {
      if (event.detail === 0) this.actions.open(occurrence, occurrence.date);
    });
    return block;
  }

  /** La voce nuova che si sta scrivendo si vede gia' al suo posto. */
  sketch() {
    this.draft?.remove();
    this.draft = null;
    const { editing } = this.state;
    const draft = this.state.view === 'edit' && editing?.isNew ? editing.draft : null;
    if (!draft?.time || endOf(draft, draft.date) !== draft.date) return;
    const column = this.columns?.[this.days.indexOf(draft.date)];
    if (!column) return;
    const { from, to } = spanOf(draft);
    this.draft = this.shade(from, to, draft.title || L.T('Nuova voce'), toneOf(draft));
    column.append(this.draft);
  }

  /** Un riquadro provvisorio: dove finira' quello che si disegna o si scrive. */
  shade(from, to, title, tone = 'Blue') {
    const el = h('div', { class: 'dc-block draft', style: { '--tone': `var(--c-${tone})`, '--from': String(from), '--long': String(Math.max(STEP, to - from)), '--left': '0', '--wide': '1' } },
      h('span', { class: 'dc-block-title' }, h('span', {}, title)), h('span', { class: 'dc-block-time' }, `${timeOf(from)} – ${timeOf(to)}`));
    toggleClass(el, 'low', to - from < 45);
    return el;
  }

  /** La riga di adesso, nella colonna di oggi e con l'ora a lato. */
  tick() {
    const today = this.days.indexOf(this.state.today);
    this.now?.forEach((el) => el.remove());
    this.now = null;
    if (today < 0) return;
    const at = this.state.clock();
    const style = { '--at': String(at) };
    this.now = [h('span', { class: 'dc-wk-now', style, 'aria-hidden': 'true' }), h('span', { class: 'dc-wk-clock', style, 'aria-hidden': 'true' }, timeOf(at))];
    this.columns[today].append(this.now[0]);
    this.body.firstElementChild.append(this.now[1]);
  }

  // ------------------------------------------------------------------ dove si guarda

  /** I pezzi che entrano a cascata, col ritardo: da sinistra a destra. */
  parts() {
    return [...this.grid.querySelectorAll('.dc-wk-day, .dc-pill, .dc-block')];
  }
  delay(el) {
    return Math.max(0, this.days.indexOf(el.closest('[data-day]')?.dataset.day)) * 14;
  }

  select(day) {
    if (!this.days.includes(day)) return false;
    const focused = this.grid.contains(document.activeElement);
    for (const el of this.grid.querySelectorAll('[data-day]')) {
      const on = el.dataset.day === day;
      toggleClass(el, 'selected', on);
      if (el.matches('.dc-wk-day')) {
        el.tabIndex = on ? 0 : -1;
        el.setAttribute('aria-pressed', String(on));
      }
    }
    if (focused) this.reveal(true);
    return true;
  }

  reveal(focus = false) {
    if (focus) this.grid.querySelector('.dc-wk-day.selected')?.focus({ preventScroll: true });
  }

  /** La prima volta si parte dal mattino, da prima se c'e' qualcosa; se oggi e' gia' piu' tardi, da adesso. */
  start() {
    if (this.placed || !this.grid.clientHeight || !this.days.length) return;
    this.placed = true;
    const first = Math.min(MORNING, ...[...this.body.querySelectorAll('.dc-block')].map((el) => Number(el.style.getPropertyValue('--from')) - STEP * 2));
    const seen = (this.grid.clientHeight - this.top.offsetHeight) / this.scale;
    const now = this.days.includes(this.state.today) ? this.state.clock() : 0;
    this.grid.scrollTop = Math.max(first, now + 60 > first + seen ? now - seen / 2 : 0) * this.scale;
  }

  /** La voce aperta dal pannello si porta in vista, se e' fuori dalle ore che si vedono. */
  follow() {
    const key = this.state.view === 'detail' ? this.state.detail : '';
    for (const el of this.grid.querySelectorAll('.dc-block.open')) el.classList.remove('open');
    const block = key ? this.body.querySelector(`.dc-block[data-key="${key}"]`) : null;
    block?.classList.add('open');
    if (block && key !== this.followed) {
      const top = block.offsetTop - this.grid.scrollTop;
      const room = this.grid.clientHeight - this.top.offsetHeight;
      if (top < 0 || top + block.offsetHeight > room) this.grid.scrollTop = Math.max(0, block.offsetTop - room / 3);
    }
    this.followed = key;
  }

  /** Le frecce in su e in giu' scorrono le ore. */
  scroll(hours) {
    this.grid.scrollTop += hours * 60 * this.scale;
  }

  /** Quanti pixel e' alto un minuto. */
  get scale() {
    return HOUR / 60;
  }

  minuteAt(y) {
    return Math.min(DAY, Math.max(0, (y - this.body.getBoundingClientRect().top) / this.scale));
  }

  columnAt(x) {
    const at = this.columns.findIndex((column) => x < column.getBoundingClientRect().right);
    return at < 0 ? 6 : at;
  }

  // ------------------------------------------------------------------ il trascinamento

  /**
   * Segue il puntatore dentro alle ore: vicino al bordo di sopra o di sotto le ore scorrono da
   * sole. paint(event) disegna, done() conferma, drop() toglie il provvisorio; un movimento piu'
   * corto di un clic non e' un trascinamento e arriva a tap().
   */
  drag(event, { paint, done, drop, tap }) {
    const [x0, y0] = [event.clientX, event.clientY];
    let last = null;
    let frame = 0;
    const slide = () => {
      const box = this.grid.getBoundingClientRect();
      const above = box.top + this.top.offsetHeight + 24 - last.clientY;
      const below = last.clientY - (box.bottom - 24);
      const by = above > 0 ? -Math.min(12, above / 3) : below > 0 ? Math.min(12, below / 3) : 0;
      if (by) {
        this.grid.scrollTop += by;
        paint(last);
      }
      frame = requestAnimationFrame(slide);
    };
    const finish = () => {
      cancelAnimationFrame(frame);
      this.grid.classList.remove('busy');
      drop();
    };
    track({
      move: (e) => {
        if (!last && Math.hypot(e.clientX - x0, e.clientY - y0) < SLACK) return;
        if (!last) {
          this.grid.classList.add('busy');
          frame = requestAnimationFrame(slide);
        }
        last = e;
        paint(e);
      },
      cancel: finish,
      up: () => {
        finish();
        if (last) done();
        else tap?.();
      },
    });
  }

  /** Dal vuoto di una colonna: da che ora a che ora, e nasce la voce. */
  draw(event) {
    if (event.button !== 0 || event.pointerType === 'touch' || this.state.readonly || event.target.closest('button')) return;
    const column = event.target.closest('.dc-wk-col');
    const start = snap(this.minuteAt(event.clientY), Math.floor);
    let [from, to] = [start, start + STEP];
    let shade = null;
    this.drag(event, {
      paint: (e) => {
        const at = snap(this.minuteAt(e.clientY), Math.floor);
        from = Math.min(start, at);
        to = Math.min(DAY, Math.max(start, at) + STEP);
        shade?.remove();
        shade = this.shade(from, to, L.T('Nuova voce'));
        column.append(shade);
      },
      drop: () => shade?.remove(),
      done: () => this.actions.create(column.dataset.day, { time: timeOf(from), to: timeOf(to) }),
    });
  }

  /** Un appuntamento preso: si sposta di ora e di giorno, o dal bordo in basso si allunga. */
  grab(event, occurrence, block) {
    if (event.button !== 0) return;
    const { item } = occurrence;
    const movable = this.movable(occurrence);
    const edge = !!event.target.closest('.dc-block-edge');
    const home = this.days.indexOf(occurrence.date);
    const { from, to } = spanOf(item);
    const long = item.to ? minutesOf(item.to) - from : 0;
    const held = this.minuteAt(event.clientY) - from;
    let ghost = null;
    let goal = { days: 0, time: item.time, to: item.to };
    this.drag(event, {
      paint: (e) => {
        if (!movable) return;
        let column = home;
        let [a, b] = [from, to];
        if (edge) {
          b = Math.max(from + STEP, snap(this.minuteAt(e.clientY)));
          goal = { days: 0, time: item.time, to: timeOf(b) };
        } else {
          column = this.columnAt(e.clientX);
          a = Math.min(snap(DAY - 1 - Math.max(STEP, long), Math.floor), Math.max(0, snap(this.minuteAt(e.clientY) - held)));
          b = a + (to - from);
          goal = { days: column - home, time: timeOf(a), to: long ? timeOf(a + long) : '' };
        }
        ghost?.remove();
        ghost = this.shade(a, b, item.title || L.T('Senza titolo'), toneOf(item));
        ghost.classList.add('moving');
        ghost.lastElementChild.textContent = goal.to ? `${goal.time} – ${goal.to}` : goal.time;
        this.columns[column].append(ghost);
        block.classList.add('dragging');
      },
      drop: () => {
        ghost?.remove();
        block.classList.remove('dragging');
      },
      done: () => {
        if (ghost && (goal.days || goal.time !== item.time || goal.to !== item.to)) this.actions.place(item, goal);
      },
      tap: () => this.actions.open(occurrence, occurrence.date),
    });
    event.preventDefault();
  }
}
