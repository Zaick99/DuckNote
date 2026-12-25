// Il pannello a destra: il giorno scelto con le sue voci, quello che e' rimasto indietro e quello
// che arriva; oppure i risultati della ricerca, la scheda di un certificato, l'editor.

import { h, icon, disclosure } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import {
  addDays, partsOf, occurrences, occurrenceOf, allItems, nextDate, longDay, shortDay, relative, repeatLabel,
  reminderLabel, MONTHS, WEEKDAYS, weekday, dayNumber, KIND, isTask, toneOf, daysOf, covers, rangeLabel,
  progressLabel, timeLabel, ageLabel, TRASH_DAYS,
} from './model.js';
import { holidayOf, lengthLabel } from './holidays.js';
import { kindIcon } from './kinds.js';
import { L } from '../common/words.js';

const UPCOMING_DAYS = 14;
const LATE_DAYS = 30;

/** Una riga di voce: la spunta (da fare e scadenze), l'ora, il titolo e cosa c'e' attorno. */
export function itemRow(occurrence, state, actions, { showDate = false } = {}) {
  const { item } = occurrence;
  const checkable = isTask(item);
  const thisYear = partsOf(state.today)[0];
  const host = item.link ? state.hostState(item.link) : null;
  const running = covers(occurrence, state.today) && occurrence.date < state.today;
  // nel giorno scelto una voce lunga dice a che punto e'; altrove, da quando a quando
  const span = daysOf(item) > 1 ? `${shortDay(occurrence.date, thisYear)} – ${shortDay(occurrence.end, thisYear)}` : shortDay(occurrence.date, thisYear);
  const bits = [
    showDate ? h('span', { class: 'dc-row-date' }, `${span} · ${running ? L.T('in corso') : relative(occurrence.date, state.today)}`)
      : daysOf(item) > 1 ? h('span', { class: 'dc-row-date' }, `${span} · ${progressLabel(occurrence, state.selected)}`) : null,
    showDate || daysOf(item) === 1 ? h('span', {}, timeLabel(item)) : null,
    occurrence.age ? h('span', { class: 'dc-row-bit' }, ageLabel(occurrence)) : null,
    item.repeat ? h('span', { class: 'dc-row-bit', title: repeatLabel(item, thisYear) }, icon(uiIcons.repeat, 11)) : null,
    item.remind.length ? h('span', { class: 'dc-row-bit', title: item.remind.map((m) => reminderLabel(m, !item.time)).join(', ') }, icon(uiIcons.bell, 11)) : null,
    item.link ? h('span', { class: 'dc-row-bit link' }, host ? h('span', { class: `dm-dot st-${host}` }) : icon(item.link.kind === 'node' ? uiIcons.map : uiIcons.network, 11), item.link.name || item.link.host) : null,
    item.sheet ? h('span', { class: 'dc-row-bit', title: item.row ? L.T('Nata da una riga di una pagina') : L.T('Ha la pagina dell\'intervento') }, icon(item.row ? uiIcons.todo : uiIcons.note, 11)) : null,
  ];
  const tone = toneOf(item);
  const row = h('div', {
    class: `dc-row${occurrence.done ? ' done' : ''}${occurrence.end < state.today && checkable && !occurrence.done ? ' late' : ''}`,
    role: 'listitem',
    dataset: { key: occurrence.key },
    style: { '--tone': `var(--c-${tone})`, '--tone-soft': `var(--t-${tone}-soft)` },
  },
  checkable
    ? h('button', {
      class: `dc-check${occurrence.done ? ' on' : ''}`,
      type: 'button',
      title: occurrence.done ? L.T('Da fare di nuovo') : item.cert ? L.T('Rinnovato') : L.T('Fatto'),
      'aria-label': occurrence.done ? L.T('Da fare di nuovo') : L.T('Fatto'),
      disabled: state.readonly,
      onclick: (event) => {
        event.stopPropagation();
        actions.done(occurrence, !occurrence.done);
      },
    }, occurrence.done ? icon(uiIcons.check, 11) : null)
    : h('span', { class: 'dc-row-icon' }, icon(item.cert ? uiIcons.lock : kindIcon(item.kind), 13)),
  // aprire e spuntare sono due tasti separati, ognuno raggiungibile con Tab
  h('button', {
    class: 'dc-row-open',
    type: 'button',
    'aria-label': L.T`${item.title || L.T('Senza titolo')}${item.time ? L.T`, alle ${item.time}` : ''}${occurrence.done ? L.T(', fatta') : ''}: apri`,
  },
  h('span', { class: 'dc-row-text' },
    h('span', { class: 'dc-row-title' }, item.title || L.T('Senza titolo')),
    h('span', { class: 'dc-row-sub' }, bits))));
  // col mouse vale tutta la riga, tranne la spunta (che ferma il suo clic)
  row.addEventListener('click', () => actions.open(occurrence));
  return row;
}

/** Il giorno scelto, poi in ritardo e in arrivo. */
export function dayView(state, actions) {
  const day = state.selected;
  const [y, m, d] = partsOf(day);
  const list = occurrences(state.doc, day, day);
  const isToday = day === state.today;
  const holiday = holidayOf(state.holidays, day);

  const head = h('div', { class: 'dc-day-head' },
    h('div', { class: `dc-day-num${isToday ? ' today' : ''}` }, String(d)),
    h('div', { class: 'dc-day-titles' },
      h('div', { class: 'dc-day-name' }, WEEKDAYS[weekday(day)]),
      h('div', { class: 'dc-day-sub' }, `${MONTHS[m - 1]} ${y}`, h('span', { class: 'dc-relative' }, relative(day, state.today))),
      holiday ? h('div', { class: 'dc-day-holiday' }, holiday) : null),
    state.readonly ? null : h('button', { class: 'dm-button small dm-press', type: 'button', title: L.T('Una voce nuova in questo giorno (N)'), onclick: () => actions.create(day) },
      icon(uiIcons.add, 12), h('span', {}, L.T('Aggiungi'))));

  const body = list.length
    ? h('div', { class: 'dc-list', role: 'list' }, list.map((occurrence) => itemRow(occurrence, state, actions)))
    : h('div', { class: 'dc-empty' }, state.readonly ? L.T('Niente in questo giorno.') : L.T('Niente in questo giorno. Doppio clic su un giorno, o Aggiungi, per scrivere un appuntamento, le ferie, un compleanno, una cosa da fare o una scadenza; per più giorni, trascina dal primo all\'ultimo.'));

  // in ritardo: da fare e scadenze non fatte fino a 30 giorni fa
  const late = occurrences(state.doc, addDays(state.today, -LATE_DAYS), addDays(state.today, -1))
    .filter((o) => !o.done && o.end < state.today && isTask(o.item));
  // in arrivo quello che comincia da domani: quello che e' gia' in corso sta nel suo giorno
  const ahead = occurrences(state.doc, addDays(state.today, 1), addDays(state.today, UPCOMING_DAYS)).filter((o) => !o.done && o.date > state.today);

  const sections = [];
  if (late.length) {
    const overdue = h('div', { class: 'dc-list', role: 'list' }, late.map((o) => itemRow(o, state, actions, { showDate: true })));
    sections.push(disclosure('dc-overdue', overdue, 'dc-section-title late', L.T('In ritardo'), h('span', { class: 'dm-count' }, String(late.length))), overdue);
  }
  const upcoming = ahead.length
    ? h('div', { class: 'dc-list', role: 'list' }, ahead.slice(0, 60).map((o) => itemRow(o, state, actions, { showDate: true })))
    : h('div', { class: 'dc-empty small' }, L.T('Niente in arrivo.'));
  sections.push(disclosure('dc-upcoming', upcoming, 'dc-section-title', L.T`Prossimi ${UPCOMING_DAYS} giorni`,
    h('span', { class: 'dm-count' }, ahead.length ? String(ahead.length) : '')), upcoming);

  return h('div', { class: 'dc-view' }, head, body, h('div', { class: 'dc-sections' }, sections));
}

/** I risultati della ricerca: ogni voce con la sua prossima volta. */
export function searchView(state, actions) {
  const q = state.query.trim().toLowerCase();
  const items = allItems(state.doc).filter((item) => [item.title, item.notes, item.link?.host, item.link?.name]
    .some((value) => String(value ?? '').toLowerCase().includes(q)));
  const found = items.map((item) => occurrenceOf(item, nextDate(item, state.today))).sort((a, b) => Math.abs(dayNumber(a.date) - dayNumber(state.today)) - Math.abs(dayNumber(b.date) - dayNumber(state.today)));

  return h('div', { class: 'dc-view' },
    h('div', { class: 'dc-section-title' }, h('span', {}, L.T`Ricerca «${state.query.trim()}»`), h('span', { class: 'dm-count' }, String(found.length))),
    found.length
      ? h('div', { class: 'dc-list', role: 'list' }, found.slice(0, 200).map((o) => itemRow(o, state, actions, { showDate: true })))
      : h('div', { class: 'dc-empty' }, L.T('Nessuna voce corrisponde.')));
}

/** Il cestino: le voci eliminate negli ultimi 30 giorni, da riprendere com'erano. */
export function trashView(state, actions) {
  const entries = state.doc.trash;
  const thisYear = partsOf(state.today)[0];
  const left = (entry) => Math.max(1, TRASH_DAYS - Math.floor((Date.now() - Date.parse(entry.deleted)) / 86400000));
  return h('div', { class: 'dc-view dc-trash' },
    h('div', { class: 'dc-section-title' }, h('span', {}, L.T('Cestino')), h('span', { class: 'dm-count' }, entries.length ? String(entries.length) : '')),
    entries.length
      ? h('div', { class: 'dc-list', role: 'list' }, entries.map((entry) => {
        const { item } = entry;
        const tone = toneOf(item);
        const name = item.title || L.T('Senza titolo');
        const days = left(entry);
        return h('div', { class: 'dc-row', role: 'listitem', style: { '--tone': `var(--c-${tone})`, '--tone-soft': `var(--t-${tone}-soft)` } },
          h('span', { class: 'dc-row-icon' }, icon(kindIcon(item.kind), 13)),
          h('span', { class: 'dc-row-text' },
            h('span', { class: 'dc-row-title', title: name }, name),
            h('span', { class: 'dc-row-sub' },
              h('span', { class: 'dc-row-date' }, daysOf(item) > 1 ? rangeLabel(item.date, item.end) : shortDay(item.date, thisYear)),
              h('span', {}, days === 1 ? L.T('ancora 1 giorno') : L.T`ancora ${days} giorni`))),
          state.readonly ? null : h('button', { class: 'dm-tool small dm-press dc-restore', type: 'button', title: L.T('Riprendi'), 'aria-label': L.T`Riprendi «${name}»`, onclick: () => actions.restore(entry) }, icon(uiIcons.undo, 13)),
          state.readonly ? null : h('button', { class: 'dm-tool small dm-press dc-forget', type: 'button', title: L.T('Elimina per sempre'), 'aria-label': L.T`Elimina per sempre «${name}»`, onclick: (event) => actions.forget(entry, event.currentTarget) }, icon(uiIcons.trash, 13)));
      }))
      : h('div', { class: 'dc-empty' }, L.T('Il Cestino è vuoto.')),
    h('div', { class: 'dm-hint' }, L.T('Le voci eliminate restano qui 30 giorni, poi se ne vanno da sole.')),
    h('div', { class: 'dc-editor-buttons' },
      state.readonly || !entries.length ? null : h('button', { class: 'dm-button small danger', type: 'button', onclick: (event) => actions.emptyTrash(event.currentTarget) }, icon(uiIcons.trash, 12), h('span', {}, L.T('Svuota'))),
      h('span', { class: 'dm-spacer' }),
      h('button', { class: 'dm-button small', type: 'button', onclick: () => actions.back() }, L.T('Chiudi'))));
}

/**
 * La scheda di una voce, da leggere: quando, ogni quanto, i promemoria, a cosa e' legata, gli
 * appunti. Si modifica solo dalla matita.
 */
export function detailView(state, occurrence, actions) {
  const { item } = occurrence;
  const tone = toneOf(item);
  const checkable = isTask(item);
  const thisYear = partsOf(state.today)[0];
  const host = item.link ? state.hostState(item.link) : null;
  const late = checkable && !occurrence.done && occurrence.end < state.today;
  const long = daysOf(item) > 1;

  const hours = item.to ? L.T`, dalle ${item.time} alle ${item.to}` : item.time ? `, ${long ? L.T('dalle') : L.T('alle')} ${item.time}` : long ? '' : L.T(', tutto il giorno');
  const when = `${long ? rangeLabel(occurrence.date, occurrence.end) : longDay(occurrence.date)}${hours}`;
  const now = occurrence.date < state.today && covers(occurrence, state.today)
    ? L.T`in corso, ${progressLabel(occurrence, state.today)}`
    : relative(occurrence.date, state.today);
  const facts = [
    [L.T('Quando'), h('span', {}, when, h('span', { class: `dc-detail-when${late ? ' late' : ''}` }, ` · ${now}`))],
    long ? [L.T('Durata'), lengthLabel(item, state.holidays)] : null,
    item.born ? [L.T('Nato nel'), `${item.born}${occurrence.age ? ` · ${ageLabel(occurrence)}` : ''}`] : null,
    item.repeat ? [L.T('Ripete'), repeatLabel(item, thisYear)] : null,
    [L.T('Promemoria'), item.remind.length ? item.remind.map((m) => reminderLabel(m, !item.time)).join(', ') : L.T('nessuno')],
    item.link ? [L.T('Collegato a'), h('button', {
      class: 'dc-detail-link',
      type: 'button',
      title: item.link.kind === 'node' ? L.T('Mostralo sulla mappa') : L.T('Mostralo nella pagina Rete'),
      onclick: () => actions.reveal(item.link),
    },
    host ? h('span', { class: `dm-dot st-${host}` }) : icon(item.link.kind === 'node' ? uiIcons.map : uiIcons.network, 12),
    h('span', { class: 'dc-link-name' }, item.link.name || item.link.host),
    item.link.name && item.link.host ? h('span', { class: 'dc-link-host' }, item.link.host) : null)] : null,
    // il foglio dell'intervento: si apre nella nota (il legame e' per id, il nome lo dice la finestra)
    item.sheet && !item.row ? [L.T('Intervento'), h('button', {
      class: 'dc-detail-link',
      type: 'button',
      title: L.T('Apri la pagina dell\'intervento nella nota'),
      onclick: () => actions.intervention(occurrence),
    }, icon(uiIcons.note, 12), h('span', { class: 'dc-link-name' }, state.sheetName?.(item.sheet) || L.T('Pagina dell\'intervento')))] : null,
    // nata da una riga: il foglio (col nome di adesso) e la riga, col cursore sopra
    item.sheet && item.row ? [L.T('Dalla pagina'), h('button', {
      class: 'dc-detail-link',
      type: 'button',
      title: L.T('Apri la pagina sulla riga da cui è nata'),
      onclick: () => actions.row(occurrence),
    }, icon(uiIcons.todo, 12), h('span', { class: 'dc-link-name' }, state.sheetName?.(item.sheet) || L.T('Pagina non trovata')))] : null,
  ].filter(Boolean);

  return h('div', { class: 'dc-view dc-detail' },
    h('div', { class: 'dc-detail-head' },
      h('div', { class: 'dc-detail-tile', style: { '--tone': `var(--c-${tone})`, '--tone-soft': `var(--t-${tone}-soft)` } }, icon(kindIcon(item.kind), 20)),
      h('div', { class: 'dc-detail-titles' },
        h('div', { class: `dc-detail-title${occurrence.done ? ' done' : ''}` }, item.title || L.T('Senza titolo')),
        h('div', { class: 'dc-detail-sub' }, KIND[item.kind]?.label ?? L.T('Appuntamento'), occurrence.done ? L.T(' · fatto') : '')),
      state.readonly ? null : h('button', {
        class: 'dm-tool dm-press dc-edit',
        type: 'button',
        title: L.T('Modifica (E)'),
        'aria-label': L.T('Modifica'),
        onclick: () => actions.edit(occurrence),
      }, icon(uiIcons.pen, 15))),
    h('dl', { class: 'dc-facts' }, facts.map(([label, value]) => [h('dt', {}, label), h('dd', {}, value)])),
    item.notes ? h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Appunti')), h('div', { class: 'dc-notes' }, item.notes)) : null,
    h('div', { class: 'dc-editor-buttons' },
      checkable && !state.readonly ? h('button', {
        class: `dm-button small${occurrence.done ? '' : ' primary'}`,
        type: 'button',
        onclick: () => actions.done(occurrence, !occurrence.done),
      }, icon(uiIcons.check, 12), h('span', {}, occurrence.done ? L.T('Da fare di nuovo') : L.T('Fatto'))) : null,
      // l'intervento: un foglio da modello nella nota, legato a questa voce (e al suo apparato)
      state.readonly || item.cert || item.sheet || item.kind === 'leave' || item.kind === 'birthday' ? null : h('button', {
        class: 'dm-button small dc-intervention',
        type: 'button',
        title: L.T('Una pagina nel libro «Interventi»: data, motivo, procedura, esito, prossimo controllo'),
        onclick: () => actions.intervention(occurrence),
      }, icon(uiIcons.note, 12), h('span', {}, L.T('Apri intervento'))),
      state.readonly ? null : h('button', {
        class: 'dm-button small danger dc-delete',
        type: 'button',
        title: L.T('Elimina (chiede conferma)'),
        onclick: (event) => actions.remove(occurrence, event.currentTarget),
      }, icon(uiIcons.trash, 12), h('span', {}, L.T('Elimina'))),
      h('span', { class: 'dm-spacer' }),
      h('button', { class: 'dm-button small', type: 'button', onclick: () => actions.back() }, L.T('Chiudi'))));
}

/** La scheda di un certificato: quando scade, chi e', e cosa farne. */
export function certView(state, occurrence, actions) {
  const { item } = occurrence;
  const seen = item.cert;
  const days = dayNumber(item.date) - dayNumber(state.today);
  const when = days < 0 ? L.T`scaduto da ${-days} ${-days === 1 ? L.T('giorno') : L.T('giorni')}` : days === 0 ? L.T('scade oggi') : L.T`fra ${days} ${days === 1 ? L.T('giorno') : L.T('giorni')}`;
  const tone = days < 0 ? 'Red' : days <= 30 ? 'Orange' : 'Green';
  const host = state.hostState(item.link);
  const thisYear = partsOf(state.today)[0];

  const facts = [
    [L.T('Scadenza'), `${longDay(item.date)}`],
    [L.T('Soggetto'), seen.subject],
    [L.T('Emesso da'), seen.issuer],
    [L.T('Avvisi'), state.doc.certs.remind.length ? state.doc.certs.remind.map((m) => reminderLabel(m, true)).join(', ') : L.T('nessuno')],
  ].filter(([, value]) => value);

  return h('div', { class: 'dc-view' },
    h('div', { class: 'dc-cert-head' },
      h('div', { class: 'dc-cert-tile', style: { '--tone': `var(--c-${tone})`, '--tone-soft': `var(--t-${tone}-soft)` } }, icon(uiIcons.lock, 20)),
      h('div', { class: 'dc-cert-titles' },
        h('div', { class: 'dc-cert-title' }, L.T`Certificato di ${seen.host}`),
        h('div', { class: 'dc-cert-sub' }, host ? h('span', { class: `dm-dot st-${host}` }) : null, h('span', {}, `${shortDay(item.date, thisYear)} · ${when}`)))),
    h('dl', { class: 'dc-facts' }, facts.map(([label, value]) => [h('dt', {}, label), h('dd', {}, value)])),
    h('div', { class: 'dm-insp-actions' },
      h('button', {
        class: `dm-button small${occurrence.done ? '' : ' primary'}`,
        type: 'button',
        disabled: state.readonly,
        onclick: () => actions.done(occurrence, !occurrence.done),
      }, icon(uiIcons.check, 12), h('span', {}, occurrence.done ? L.T('Non ancora rinnovato') : L.T('Rinnovato'))),
      h('button', { class: 'dm-button small', type: 'button', onclick: () => actions.reveal(item.link) }, icon(uiIcons.network, 12), h('span', {}, L.T('Apri in Rete'))),
      h('button', { class: 'dm-button small', type: 'button', onclick: () => actions.remind(item.link, seen) }, icon(uiIcons.add, 12), h('span', {}, L.T('Promemoria mio'))),
      h('button', { class: 'dm-button small danger', type: 'button', disabled: state.readonly, onclick: () => actions.ignore(seen.host) }, h('span', {}, L.T('Ignora questo host')))),
    h('div', { class: 'dm-hint' }, L.T('La data arriva dall\'ultima analisi di DuckNote: quando il certificato viene rinnovato, la prossima analisi la sposta da sola.')),
    h('div', { class: 'dc-editor-buttons' }, h('span', { class: 'dm-spacer' }), h('button', { class: 'dm-button', type: 'button', onclick: () => actions.back() }, L.T('Chiudi'))));
}

/** Le impostazioni dei certificati: accese o spente, quando avvisare, gli host ignorati. */
export function certSettings(state, actions) {
  const certs = state.doc.certs;
  const offered = [43200, 20160, 10080, 1440, 0];
  const on = h('input', { type: 'checkbox', class: 'dc-switch', checked: !certs.off, disabled: state.readonly });
  on.addEventListener('change', () => actions.certs({ off: !on.checked }));
  const chips = h('div', { class: 'dm-chips' }, offered.map((minutes) => h('button', {
    class: `dm-choice${certs.remind.includes(minutes) ? ' on' : ''}`,
    type: 'button',
    disabled: state.readonly || certs.off,
    onclick: () => {
      const next = certs.remind.includes(minutes) ? certs.remind.filter((m) => m !== minutes) : [...certs.remind, minutes];
      actions.certs({ remind: next });
    },
  }, minutes === 0 ? L.T('Il giorno stesso') : minutes % 10080 === 0 ? L.T`${minutes / 10080} ${minutes === 10080 ? L.T('settimana') : L.T('settimane')} prima` : minutes % 1440 === 0 ? L.T`${minutes / 1440} ${minutes === 1440 ? L.T('giorno') : L.T('giorni')} prima` : L.T`${minutes} minuti prima`)));
  const ignored = certs.ignored.length
    ? h('div', { class: 'dc-ignored' }, certs.ignored.map((host) => h('div', { class: 'dc-ignored-row' },
      h('span', { class: 'dc-ignored-host' }, host),
      h('button', { class: 'dm-link-button', type: 'button', disabled: state.readonly, onclick: () => actions.unignore(host) }, L.T('Riprendi')))))
    : h('div', { class: 'dm-hint' }, L.T('Nessuno.'));
  return h('div', { class: 'dm-pop dc-cert-settings' },
    h('label', { class: 'dc-switch-label strong' }, on, h('span', {}, L.T('Scadenze dei certificati dalle analisi'))),
    h('div', { class: 'dm-hint' }, L.T`${certs.known.length} ${certs.known.length === 1 ? L.T('certificato visto') : L.T('certificati visti')}. Le date arrivano dagli host con HTTPS analizzati da DuckNote.`),
    h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Avvisa')), chips),
    h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T`Host ignorati${certs.ignored.length ? ` (${certs.ignored.length})` : ''}`), ignored));
}

