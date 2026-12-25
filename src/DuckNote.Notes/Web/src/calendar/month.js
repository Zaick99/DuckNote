// La griglia del mese: sei settimane da lunedi' a domenica, in ogni giorno le voci che ci stanno
// (prima quelle di tutto il giorno, poi per ora) e "+N" per le altre; quelle che durano piu'
// giorni sono barre che li attraversano. Un clic sceglie il giorno, un doppio clic ci aggiunge
// una voce, trascinando dal vuoto di un giorno a un altro se ne aggiunge una che li copre tutti;
// una voce che non si ripete si sposta trascinandola.

import { h, fill, toggleClass } from '../common/dom.js';
import { WEEKDAYS_SHORT, addDays, partsOf, makeDay, weekday, occurrences, longDay } from './model.js';
import { layoutWeek } from './week.js';
import { holidayOf } from './holidays.js';
import { Days, dayLabel } from './days.js';
import { L } from '../common/words.js';

const PILL = 19;
const HEAD = 27;

export class Month extends Days {
  constructor(state, actions) {
    super(state, actions);
    this.grid = h('div', { class: 'dc-grid', role: 'grid', 'aria-label': L.T('Mese') });
    this.el = h('section', { class: 'dc-month' },
      h('div', { class: 'dc-weekdays', 'aria-hidden': 'true' }, WEEKDAYS_SHORT.map((name, i) => h('span', { class: i >= 5 ? 'weekend' : '' }, name))),
      this.grid);
    this.lines = 3;
    this.lastDay = null;
    new ResizeObserver(() => {
      const lines = this.fitLines();
      if (lines !== this.lines) {
        this.lines = lines;
        this.render(true);
      }
      this.reveal(false, this.grid.contains(document.activeElement) ? document.activeElement : undefined);
    }).observe(this.grid);

    this.grid.addEventListener('click', (event) => {
      const cell = event.target.closest('.dc-cell');
      if (cell && !event.target.closest('.dc-pill')) actions.pick(cell.dataset.day, !!event.target.closest('.dc-more'));
    });
    this.grid.addEventListener('dblclick', (event) => {
      const cell = event.target.closest('.dc-cell');
      if (cell && !event.target.closest('button') && !state.readonly) actions.create(cell.dataset.day);
    });
    this.grid.addEventListener('pointerdown', (event) => this.sweep(event));
  }

  /**
   * Sposta la scelta su un giorno gia' in griglia senza rifarla (un doppio clic deve trovare la
   * stessa cella del primo clic); false se il giorno non c'e'.
   */
  select(day) {
    const target = this.grid.querySelector(`.dc-cell[data-day="${day}"]`);
    if (!target) return false;
    const focused = this.grid.contains(document.activeElement);
    for (const cell of this.grid.querySelectorAll('.dc-cell.selected')) {
      cell.classList.remove('selected');
      cell.setAttribute('aria-selected', 'false');
      cell.tabIndex = -1;
    }
    target.classList.add('selected');
    target.setAttribute('aria-selected', 'true');
    target.tabIndex = 0;
    // da tastiera il fuoco segue il giorno: il lettore di schermo legge data e voci
    this.lastDay = day;
    this.reveal(focused);
    return true;
  }

  /** Nelle finestre basse il mese scorre: selezione e fuoco non devono finire sotto il bordo. */
  reveal(focus = false, target = this.grid.querySelector('.dc-cell.selected')) {
    if (!target) return;
    if (focus) target.focus({ preventScroll: true });
    if (this.grid.scrollHeight > this.grid.clientHeight) target.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  }

  /** Quante voci entrano in un giorno, con la misura di adesso. */
  fitLines() {
    const height = this.grid.clientHeight / 6;
    return Math.max(1, Math.floor((height - HEAD) / PILL));
  }

  /** Il primo giorno della griglia: il lunedi' della settimana del primo del mese. */
  firstDay() {
    const [y, m] = partsOf(`${this.state.month}-01`);
    const first = makeDay(y, m, 1);
    return addDays(first, -weekday(first));
  }

  render(resizing = false) {
    const { state } = this;
    const first = this.firstDay();
    const last = addDays(first, 41);
    const every = occurrences(state.doc, first, last);
    const plan = [];
    for (let row = 0; row < 6; row++) {
      const days = Array.from({ length: 7 }, (_, i) => addDays(first, row * 7 + i));
      plan.push(...layoutWeek(days, every.filter((o) => o.date <= days[6] && o.end >= days[0]), this.lines));
    }

    const cells = [];
    for (let i = 0; i < 42; i++) {
      const day = addDays(first, i);
      const { list, slots, more, beside } = plan[i];
      const rest = more > 0 ? h('button', { class: `dc-more${beside ? ' beside' : ''}`, type: 'button', 'aria-label': L.T`+${more}, mostra ${longDay(day)}` }, `+${more}`) : null;
      const d = partsOf(day)[2];
      const holiday = holidayOf(state.holidays, day);
      const cell = h('div', {
        class: 'dc-cell',
        role: 'gridcell',
        dataset: { day },
        'aria-label': dayLabel(day, list, state),
        'aria-selected': String(day === state.selected),
        tabindex: day === state.selected ? '0' : '-1',
      },
      h('div', { class: 'dc-cell-head' }, h('span', { class: 'dc-num' }, String(d)),
        holiday ? h('span', { class: 'dc-holiday', title: holiday }, holiday) : null, beside ? rest : null),
      h('div', { class: 'dc-items' },
        slots.map((slot) => (slot ? this.pill(slot.occurrence, day, slot) : h('span', { class: 'dc-slot', 'aria-hidden': 'true' }))),
        beside ? null : rest));
      toggleClass(cell, 'other', `${day.slice(0, 7)}` !== state.month);
      toggleClass(cell, 'today', day === state.today);
      toggleClass(cell, 'selected', day === state.selected);
      toggleClass(cell, 'weekend', i % 7 >= 5);
      toggleClass(cell, 'past', day < state.today);
      toggleClass(cell, 'holiday', !!holiday);
      cells.push(cell);
    }
    const active = document.activeElement;
    const focused = this.grid.contains(active);
    // le celle stanno in righe, una per settimana (per i lettori di schermo una griglia vera); le
    // righe non si vedono: per il disegno contano solo le celle
    const weeks = [];
    for (let row = 0; row < 6; row++) weeks.push(h('div', { class: 'dc-week', role: 'row' }, cells.slice(row * 7, row * 7 + 7)));
    fill(this.grid, weeks);
    // Solo un ridimensionamento ricrea le stesse voci: conserva il fuoco, anche su un
    // giorno diverso da quello selezionato. Se la voce non entra più, passa al suo +N.
    if (resizing && focused && active.matches('button')) {
      const cell = cells.find((el) => el.dataset.day === active.closest('.dc-cell')?.dataset.day);
      const buttons = Array.from(cell?.querySelectorAll('button') ?? []);
      const next = buttons.find((el) => el.dataset.key === active.dataset.key) ?? buttons.at(-1);
      if (next) next.focus({ preventScroll: true });
      else this.reveal(true);
    } else if (focused || this.lastDay !== state.selected) this.reveal(focused);
    this.lastDay = state.selected;
  }
}
