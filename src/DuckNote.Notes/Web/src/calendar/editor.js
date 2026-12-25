// La scheda di una voce: tipo, titolo, inizio e fine (con le ore, o giornate intere), colore,
// ripetizione, promemoria, legame con un host o un apparato della mappa, appunti. Si lavora su una copia: la voce cambia
// solo con Salva.

import { h, icon, fill, focusByKey } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import { shake } from '../common/motion.js';
import {
  KINDS, COLORS, MOST_DAYS, reminderLabel, parseDay, parseTime, longDay, addDays, daysOf, partsOf, toneOf, rangeLabel,
} from './model.js';
import { lengthLabel } from './holidays.js';
import { kindIcon } from './kinds.js';
import { L } from '../common/words.js';

/** I promemoria che si offrono: con l'ora, e per le voci di tutto il giorno (alle 9). */
const TIMED = [0, 5, 15, 60, 1440, 10080];
const ALL_DAY = [0, 1440, 10080, 43200];

/** I promemoria di serie per una voce nuova. */
export const DEFAULT_REMIND = { event: [15], leave: [], birthday: [1440, 0], todo: [0], deadline: [10080, 1440], note: [] };

const REPEATS = [
  { id: '', label: L.T('Mai') },
  { id: 'day:1', label: L.T('Ogni giorno') },
  { id: 'week:1', label: L.T('Ogni settimana') },
  { id: 'week:2', label: L.T('Ogni 2 settimane') },
  { id: 'month:1', label: L.T('Ogni mese') },
  { id: 'month:3', label: L.T('Ogni 3 mesi') },
  { id: 'month:6', label: L.T('Ogni 6 mesi') },
  { id: 'year:1', label: L.T('Ogni anno') },
];
/** Le durate pronte per le ferie, in giorni. */
const LENGTHS = [
  { days: 1, label: L.T('1 giorno') }, { days: 7, label: L.T('1 settimana') }, { days: 14, label: L.T('2 settimane') }, { days: 21, label: L.T('3 settimane') },
];
const UNITS = { day: L.T('giorni'), week: L.T('settimane'), month: L.T('mesi'), year: L.T('anni') };

/**
 * La scheda. draft: la copia della voce; options: { isNew, readonly, pickLink(anchor, choose),
 * save(item), cancel(), remove(anchor), reveal(link), timed (l'ora e' gia' scelta), changed() }.
 */
export function editor(draft, options) {
  const readonly = !!options.readonly;
  let timeTouched = !options.isNew || !!options.timed;
  let remindTouched = !options.isNew;
  let repeatTouched = !options.isNew;

  const problem = h('div', { class: 'dc-problem', hidden: true });
  const say = (text, field) => {
    problem.textContent = text;
    problem.hidden = false;
    if (field) {
      field.focus();
      shake(field);
    }
  };

  // ------------------------------------------------ tipo e titolo
  const kindButtons = KINDS.map((kind) => h('button', {
    class: 'dc-kind',
    type: 'button',
    role: 'radio',
    disabled: readonly,
    style: { '--tone': `var(--c-${kind.tone})`, '--tone-soft': `var(--t-${kind.tone}-soft)` },
    onclick: () => chooseKind(kind.id),
  }, h('span', { class: 'dc-kind-icon' }, icon(kindIcon(kind.id), 14)), h('span', {}, kind.label)));
  const kinds = h('div', { class: 'dc-kinds', role: 'radiogroup', 'aria-label': L.T('Tipo') }, kindButtons);
  kinds.addEventListener('keydown', (event) => focusByKey(event, kindButtons, 'both')?.click());
  const markKind = () => kindButtons.forEach((button, i) => {
    button.tabIndex = KINDS[i].id === draft.kind ? 0 : -1;
    button.classList.toggle('on', KINDS[i].id === draft.kind);
    button.setAttribute('aria-checked', String(KINDS[i].id === draft.kind));
  });
  const chooseKind = (id) => {
    if (draft.kind === id) return;
    draft.kind = id;
    markKind();
    if (options.isNew) {
      // una voce nuova prende i promemoria, l'ora e la ripetizione del suo tipo, finche' nessuno li ha toccati
      if (!remindTouched) draft.remind = [...DEFAULT_REMIND[id]];
      if (!timeTouched) {
        draft.time = id === 'event' && !draft.end ? draft.time || '09:00' : '';
        draft.to = draft.time ? draft.to || later(draft.time) : '';
      }
      if (!repeatTouched) draft.repeat = id === 'birthday' ? 'year' : '';
    }
    if (id === 'birthday') {
      // un compleanno e' un giorno intero
      draft.time = draft.to = draft.end = '';
    }
    syncTime();
    syncRepeat();
    syncShape();
    renderReminders();
    renderColors();
  };
  markKind();

  const title = h('input', { class: 'dm-field big', value: draft.title, placeholder: L.T('Titolo'), maxlength: 200, spellcheck: 'true', 'aria-label': L.T('Titolo') });
  title.addEventListener('input', () => {
    draft.title = title.value;
    problem.hidden = true;
  });

  // ------------------------------------------------ quando
  /** Un'ora dopo (le 23:00 diventano le 23:59: finisce lo stesso giorno). */
  const later = (from) => {
    const [hour, minute] = from.split(':');
    return Number(hour) >= 23 ? '23:59' : `${String(Number(hour) + 1).padStart(2, '0')}:${minute}`;
  };
  const date = h('input', { class: 'dm-field', type: 'date', value: draft.date, 'aria-label': L.T('Inizio') });
  const end = h('input', { class: 'dm-field', type: 'date', value: draft.end || draft.date, 'aria-label': L.T('Fine') });
  const time = h('input', { class: 'dm-field dc-time', type: 'time', value: draft.time || '09:00', 'aria-label': L.T('Ora di inizio') });
  const to = h('input', { class: 'dm-field dc-time', type: 'time', value: draft.to, 'aria-label': L.T('Ora di fine') });
  const allDay = h('input', { type: 'checkbox', class: 'dc-switch', checked: !draft.time, 'aria-label': L.T('Tutto il giorno') });
  const born = h('input', { class: 'dm-field dc-born', type: 'number', inputmode: 'numeric', min: 1900, max: 2200, value: draft.born || '', placeholder: L.T('es. 1985'), 'aria-label': L.T('Anno di nascita') });
  const dateHint = h('div', { class: 'dm-hint' });
  const startLabel = h('label', { class: 'dm-label' }, L.T('Inizio'));
  const endRow = h('div', { class: 'dc-when' }, h('label', { class: 'dm-label' }, L.T('Fine')), end, to);
  const dayRow = h('label', { class: 'dc-switch-label' }, allDay, h('span', {}, L.T('Tutto il giorno')));
  const bornRow = h('div', { class: 'dm-row' }, h('label', { class: 'dm-label' }, L.T('Anno di nascita (facoltativo)')), born,
    h('div', { class: 'dm-hint' }, L.T('Se c\'è, ogni anno il calendario dice quanti anni compie.')));
  const lengths = h('div', { class: 'dm-chips' });

  const syncDates = () => {
    date.value = draft.date;
    end.value = draft.end || draft.date;
    end.min = draft.date;
    const days = daysOf(draft);
    dateHint.textContent = days > 1 ? `${rangeLabel(draft.date, draft.end)} · ${lengthLabel(draft, options.holidays)}` : longDay(draft.date);
    fill(lengths, LENGTHS.map((one) => h('button', {
      class: `dm-choice${one.days === days ? ' on' : ''}`,
      type: 'button',
      disabled: readonly,
      'aria-pressed': String(one.days === days),
      onclick: () => {
        draft.end = one.days > 1 ? addDays(draft.date, one.days - 1) : '';
        syncDates();
      },
    }, one.label)));
  };
  date.addEventListener('change', () => {
    const day = parseDay(date.value);
    if (!day) {
      dateHint.textContent = '';
      return;
    }
    // la fine segue l'inizio: la voce dura quanto prima
    const days = daysOf(draft);
    draft.date = day;
    draft.end = days > 1 ? addDays(day, days - 1) : '';
    problem.hidden = true;
    syncDates();
  });
  end.addEventListener('change', () => {
    const day = parseDay(end.value);
    if (!day) return;
    draft.end = day > draft.date ? day : '';
    problem.hidden = true;
    syncDates();
  });
  time.addEventListener('change', () => {
    const before = draft.time;
    draft.time = parseTime(time.value) || draft.time;
    // l'ora di fine si sposta con quella di inizio
    if (before && draft.to && !draft.end) {
      const minutes = (text) => Number(text.slice(0, 2)) * 60 + Number(text.slice(3));
      const goal = Math.min(23 * 60 + 59, minutes(draft.time) + minutes(draft.to) - minutes(before));
      draft.to = `${String(Math.floor(goal / 60)).padStart(2, '0')}:${String(goal % 60).padStart(2, '0')}`;
      to.value = draft.to;
    }
    timeTouched = true;
  });
  to.addEventListener('change', () => {
    draft.to = parseTime(to.value);
    timeTouched = true;
    problem.hidden = true;
  });
  allDay.addEventListener('change', () => {
    timeTouched = true;
    draft.time = allDay.checked ? '' : parseTime(time.value) || '09:00';
    draft.to = allDay.checked ? '' : parseTime(to.value) || later(draft.time);
    syncTime();
    renderReminders();
  });
  born.addEventListener('input', () => {
    draft.born = Number(born.value) || 0;
    problem.hidden = true;
  });
  const syncTime = () => {
    allDay.checked = !draft.time;
    time.disabled = to.disabled = !draft.time || readonly;
    time.hidden = to.hidden = !draft.time;
    if (draft.time) {
      time.value = draft.time;
      to.value = draft.to;
    }
  };
  /** Cosa si chiede dipende dal tipo: di un compleanno il giorno e l'anno di nascita, delle ferie quanto durano. */
  const syncShape = () => {
    const birthday = draft.kind === 'birthday';
    startLabel.textContent = birthday ? L.T('Giorno') : L.T('Inizio');
    date.setAttribute('aria-label', startLabel.textContent);
    endRow.hidden = dayRow.hidden = birthday;
    bornRow.hidden = !birthday;
    lengths.hidden = draft.kind !== 'leave';
    title.placeholder = birthday ? L.T('Di chi è il compleanno') : draft.kind === 'leave' ? L.T('Ferie, permesso, chiusura...') : L.T('Titolo');
    syncDates();
  };
  syncTime();

  // ------------------------------------------------ colore
  const colors = h('div', { class: 'dc-colors', role: 'radiogroup', 'aria-label': L.T('Colore') });
  const renderColors = () => {
    const now = toneOf(draft);
    const buttons = COLORS.map((color) => h('button', {
      class: `dc-color${color.id === now ? ' on' : ''}`,
      type: 'button',
      role: 'radio',
      title: color.label,
      'aria-label': color.label,
      'aria-checked': String(color.id === now),
      tabindex: color.id === now ? '0' : '-1',
      disabled: readonly,
      style: { '--tone': `var(--c-${color.id})` },
      onclick: () => {
        // il colore del tipo non si scrive: cambiando tipo la voce prende quello nuovo
        draft.color = color.id === toneOf({ kind: draft.kind }) ? '' : color.id;
        renderColors();
        if (colors.dataset.keys) colors.querySelector('.on')?.focus();
      },
    }));
    fill(colors, buttons);
  };
  colors.addEventListener('keydown', (event) => {
    colors.dataset.keys = '1';
    focusByKey(event, [...colors.children], 'both')?.click();
    delete colors.dataset.keys;
  });
  renderColors();

  // ------------------------------------------------ ripetizione
  const repeatId = draft.repeat ? `${draft.repeat}:${draft.every}` : '';
  const choices = REPEATS.some((r) => r.id === repeatId) ? REPEATS : [...REPEATS, { id: repeatId, label: L.T`Ogni ${draft.every} ${UNITS[draft.repeat]}` }];
  const repeat = h('select', { class: 'dm-field', 'aria-label': L.In('calendario', 'Ripeti') }, choices.map((r) => h('option', { value: r.id, selected: r.id === repeatId }, r.label)));
  const until = h('input', { class: 'dm-field', type: 'date', value: draft.until, 'aria-label': L.T('Fino al') });
  const untilRow = h('div', { class: 'dm-row', hidden: !draft.repeat }, h('label', { class: 'dm-label' }, L.T('Fino al (facoltativo)')), until);
  const syncRepeat = () => {
    repeat.value = draft.repeat ? `${draft.repeat}:${draft.every}` : '';
    untilRow.hidden = !draft.repeat;
  };
  repeat.addEventListener('change', () => {
    const [unit, every] = repeat.value.split(':');
    repeatTouched = true;
    draft.repeat = unit || '';
    draft.every = Number(every) || 1;
    untilRow.hidden = !draft.repeat;
  });
  until.addEventListener('change', () => {
    draft.until = parseDay(until.value) ?? '';
  });
  syncShape();

  // ------------------------------------------------ promemoria
  const reminders = h('div', { class: 'dm-chips' });
  const renderReminders = () => {
    const offered = [...new Set([...(draft.time ? TIMED : ALL_DAY), ...draft.remind])].sort((a, b) => a - b);
    fill(reminders, offered.map((minutes) => h('button', {
      class: `dm-choice${draft.remind.includes(minutes) ? ' on' : ''}`,
      type: 'button',
      disabled: readonly,
      onclick: () => {
        remindTouched = true;
        draft.remind = draft.remind.includes(minutes) ? draft.remind.filter((m) => m !== minutes) : [...draft.remind, minutes].sort((a, b) => b - a);
        renderReminders();
      },
    }, reminderLabel(minutes, !draft.time))));
  };
  renderReminders();

  // ------------------------------------------------ legame
  const linkBox = h('div', { class: 'dc-link-box' });
  const renderLink = () => {
    const link = draft.link;
    if (!link) {
      fill(linkBox, h('button', {
        class: 'dm-button small',
        type: 'button',
        disabled: readonly,
        onclick: (event) => options.pickLink(event.currentTarget, (chosen) => {
          draft.link = chosen;
          renderLink();
        }),
      }, icon(uiIcons.link, 13), h('span', {}, L.T('Collega a un host o a un apparato'))));
      return;
    }
    fill(linkBox, h('div', { class: 'dc-link' },
      h('span', { class: 'dc-link-icon' }, icon(link.kind === 'node' ? uiIcons.map : uiIcons.network, 13)),
      h('button', { class: 'dc-link-text', type: 'button', title: L.T('Mostralo'), onclick: () => options.reveal(link) },
        h('span', { class: 'dc-link-name' }, link.name || link.host),
        link.name && link.host ? h('span', { class: 'dc-link-host' }, link.host) : null),
      readonly ? null : h('button', {
        class: 'dm-tool small',
        type: 'button',
        title: L.T('Togli il legame'),
        'aria-label': L.T('Togli il legame'),
        onclick: () => {
          draft.link = null;
          renderLink();
        },
      }, icon(uiIcons.close, 11))));
  };
  renderLink();

  // ------------------------------------------------ appunti
  const notes = h('textarea', { class: 'dm-field notes', rows: 4, placeholder: L.T('Appunti, cose da portare, numeri utili...'), 'aria-label': L.T('Appunti'), spellcheck: 'true' });
  notes.value = draft.notes;
  notes.addEventListener('input', () => {
    draft.notes = notes.value;
  });

  // ------------------------------------------------ pulsanti
  const save = () => {
    draft.title = title.value.trim();
    if (!draft.title) {
      say(L.T('Scrivi un titolo.'), title);
      return;
    }
    if (!parseDay(date.value)) {
      say(L.T('Scegli un giorno.'), date);
      return;
    }
    draft.date = parseDay(date.value);
    if (!endRow.hidden && end.value && parseDay(end.value) < draft.date) {
      say(L.T('La fine viene prima dell\'inizio.'), end);
      return;
    }
    if (daysOf(draft) > MOST_DAYS) {
      say(L.T('Al massimo due anni.'), end);
      return;
    }
    if (draft.time && draft.to && !draft.end && draft.to <= draft.time) {
      say(L.T('L\'ora di fine viene prima di quella di inizio.'), to);
      return;
    }
    if (draft.kind === 'birthday' && draft.born && !(draft.born >= 1900 && draft.born <= partsOf(draft.date)[0])) {
      say(L.T`L'anno di nascita va dal 1900 al ${partsOf(draft.date)[0]}.`, born);
      return;
    }
    if (draft.repeat && draft.until && draft.until < draft.date) {
      say(L.T('La ripetizione deve finire dopo il primo giorno.'), until);
      return;
    }
    options.save(draft);
  };

  const buttons = h('div', { class: 'dc-editor-buttons' },
    !options.isNew && !readonly ? h('button', { class: 'dm-button danger', type: 'button', onclick: (event) => options.remove(event.currentTarget) }, icon(uiIcons.trash, 13), h('span', {}, L.T('Elimina'))) : null,
    h('span', { class: 'dm-spacer' }),
    h('button', { class: 'dm-button', type: 'button', onclick: () => options.cancel() }, readonly ? L.T('Chiudi') : L.T('Annulla')),
    readonly ? null : h('button', { class: 'dm-button primary', type: 'button', onclick: save }, options.isNew ? L.T('Aggiungi') : L.T('Salva')));

  for (const field of [title, date, end, time, to, allDay, born, repeat, until, notes]) field.disabled = field.disabled || readonly;

  const form = h('form', { class: 'dc-editor', onsubmit: (event) => { event.preventDefault(); save(); } },
    h('div', { class: 'dc-editor-head' }, h('span', { class: 'dc-editor-title' }, options.isNew ? L.T('Nuova voce') : L.T('Modifica')), h('span', { class: 'dm-spacer' })),
    kinds,
    title,
    h('div', { class: 'dc-dates' },
      dayRow,
      h('div', { class: 'dc-when' }, startLabel, date, time),
      endRow,
      lengths,
      dateHint),
    bornRow,
    h('div', { class: 'dm-row' }, h('label', { class: 'dm-label' }, L.In('calendario', 'Ripeti')), repeat),
    untilRow,
    draft.repeat && !options.isNew ? h('div', { class: 'dm-hint' }, L.T('Le modifiche valgono per tutte le volte.')) : null,
    h('div', { class: 'dm-row' }, h('label', { class: 'dm-label' }, h('span', { class: 'dc-label-icon' }, icon(uiIcons.bell, 11)), L.T('Promemoria')), reminders,
      h('div', { class: 'dm-hint' }, L.T('Con DuckNote aperto: un avviso nella finestra, e il Dock o la barra delle applicazioni se è dietro.'))),
    h('div', { class: 'dm-row' }, h('label', { class: 'dm-label' }, L.T('Collegato a')), linkBox),
    h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Colore')), colors),
    h('div', { class: 'dm-row' }, h('label', { class: 'dm-label' }, L.T('Appunti')), notes),
    problem,
    buttons);

  form.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      options.cancel();
    } else if (event.key === 'Enter' && (event.metaKey || event.ctrlKey)) {
      event.preventDefault();
      save();
    } else if (event.key === 'Enter' && event.target === title) {
      event.preventDefault();
      save();
    }
  });

  // quello che si scrive si vede gia' nella settimana
  for (const name of ['input', 'change', 'click']) form.addEventListener(name, () => options.changed?.());

  // una voce nuova: il titolo, col cursore all'inizio se e' gia' scritto (da Rete o dalla mappa)
  const focus = () => {
    if (!options.isNew) return;
    title.focus();
    if (title.value) {
      title.setSelectionRange(0, 0);
      title.scrollLeft = 0;
    }
  };
  return { el: form, focus, title };
}

/**
 * La scelta del legame: gli host che DuckNote conosce e gli apparati delle mappe, con un campo
 * per cercare. choose(link) riceve { kind: 'host'|'node', host, map, node, name }.
 */
export function linkPicker(popups, anchor, { hosts, devices }, choose) {
  const field = h('input', { class: 'dm-field small', type: 'search', placeholder: L.T('Cerca un host o un apparato'), spellcheck: 'false', 'aria-label': L.T('Cerca') });
  const list = h('div', { class: 'dc-pick-list', role: 'listbox' });
  const el = h('div', { class: 'dm-pop dc-pick' }, field, list);

  const render = () => {
    const q = field.value.trim().toLowerCase();
    const match = (...values) => !q || values.some((value) => String(value ?? '').toLowerCase().includes(q));
    const shownHosts = hosts.filter((host) => match(host.key, host.ip, host.name)).slice(0, 150);
    const shownDevices = devices.filter((device) => match(device.name, device.host, device.mapName)).slice(0, 150);
    const rows = [];
    if (shownDevices.length) {
      rows.push(h('div', { class: 'dm-menu-head' }, L.T('Apparati della mappa')));
      for (const device of shownDevices) {
        rows.push(h('button', {
          class: 'dc-pick-row',
          type: 'button',
          onclick: () => {
            popups.close();
            choose({ kind: 'node', host: device.host ?? '', map: device.map, node: device.node, name: device.name ?? '' });
          },
        }, icon(uiIcons.map, 13), h('span', { class: 'dc-pick-name' }, device.name || device.host || L.T('Apparato')),
        h('span', { class: 'dc-pick-sub' }, [device.host, device.mapName].filter(Boolean).join(' · '))));
      }
    }
    if (shownHosts.length) {
      rows.push(h('div', { class: 'dm-menu-head' }, L.T('Host')));
      for (const host of shownHosts) {
        const key = host.key || host.ip;
        rows.push(h('button', {
          class: 'dc-pick-row',
          type: 'button',
          onclick: () => {
            popups.close();
            choose({ kind: 'host', host: key, map: '', node: '', name: host.name && host.name !== key ? host.name : '' });
          },
        }, h('span', { class: `dm-dot st-${host.state ?? 'unknown'}` }), h('span', { class: 'dc-pick-name' }, host.name || key),
        h('span', { class: 'dc-pick-sub' }, host.name ? key : host.ip !== key ? host.ip : '')));
      }
    }
    if (!rows.length) {
      const typed = field.value.trim();
      rows.push(h('div', { class: 'dc-pick-empty' }, hosts.length || devices.length ? L.T('Niente che corrisponda.') : L.T('Nessun host ancora: scrivili nella nota o analizza la rete.')));
      if (typed) {
        rows.push(h('button', {
          class: 'dc-pick-row',
          type: 'button',
          onclick: () => {
            popups.close();
            choose({ kind: 'host', host: typed, map: '', node: '', name: '' });
          },
        }, icon(uiIcons.add, 13), h('span', { class: 'dc-pick-name' }, L.T`Usa «${typed}»`)));
      }
    }
    fill(list, rows);
  };
  field.addEventListener('input', render);
  el.addEventListener('keydown', (event) => {
    // Inizio e Fine restano al cursore mentre si scrive nel campo.
    if (event.target !== field || event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      focusByKey(event, list.querySelectorAll('button'));
    }
  });
  field.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      list.querySelector('.dc-pick-row')?.click();
    }
  });
  render();
  popups.open(el, anchor);
  field.focus();
}
