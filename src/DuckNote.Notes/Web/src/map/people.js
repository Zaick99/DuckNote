// Le persone della mappa (come in Omini): chi ha quali apparati. Ognuna ha un pallino verde quando
// e' "a casa" (uno dei suoi telefoni risponde) e il numero dei suoi apparati; un clic accende sulla
// mappa solo i suoi e ne mostra l'elenco. Si aggiungono, si rinominano e si tolgono nella libreria
// (in modifica); un apparato si da' a una persona dalla sua scheda, alla voce «Di chi».

import { h, icon, fill } from '../common/dom.js';
import { ui as uiIcons, kinds as kindIcons } from '../common/icons.js';
import { shake } from '../common/motion.js';
import { KIND } from './model.js';
import { L } from '../common/words.js';

const plural = (n, one, many) => (n === 1 ? `1 ${one}` : `${n} ${many}`);

/** Le persone col loro stato: gli apparati, quanti attivi, i telefoni, se e' a casa (un telefono risponde). */
export function peopleOf(map, stateOf) {
  return (map.people ?? []).map((person) => {
    const devices = map.nodes.filter((node) => node.owner === person.id)
      .sort((a, b) => (a.name || '').localeCompare(b.name || '', 'it', { numeric: true }));
    const phones = devices.filter((node) => node.kind === 'phone');
    return {
      ...person,
      devices,
      up: devices.filter((node) => stateOf(node) === 'up').length,
      phones: phones.length,
      home: phones.some((node) => stateOf(node) === 'up'),
    };
  });
}

/** Il pallino di una persona: verde a casa, grigio fuori, vuoto se non ha telefoni (non si sa). */
export function homeDot(person) {
  const look = person.home ? 'home' : person.phones ? 'away' : 'unknown';
  const said = person.home ? L.T('A casa: un suo telefono risponde') : person.phones ? L.T('Fuori casa: nessun suo telefono risponde') : L.T('Nessun telefono: non si sa se è a casa');
  return h('span', { class: `dm-person-dot ${look}`, title: said, 'aria-label': said, role: 'img' });
}

export function devicesText(person) {
  if (person.devices.length === 0) return L.T('nessun apparato');
  return `${plural(person.devices.length, L.T('apparato'), L.T('apparati'))}${person.up ? ` · ${person.up === 1 ? L.T('1 attivo') : L.T`${person.up} attivi`}` : ''}`;
}

export class PeoplePanel {
  /** actions: { person(): la persona accesa (o null), pickPerson(id | null), reveal(nodeId), stateOf(node) } */
  constructor(store, popups, actions) {
    this.store = store;
    this.popups = popups;
    this.actions = actions;
    this.editing = null;
    this.count = h('span', { class: 'dm-count' });
    this.name = h('input', { class: 'dm-field', placeholder: L.T('Nuova persona'), maxlength: 40, spellcheck: 'false', autocomplete: 'off', 'aria-label': L.T('Nome della persona nuova'), 'data-field': 'person-name' });
    this.name.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        this.add();
      }
    });
    this.addButton = h('button', { class: 'dm-button small primary dm-press', type: 'button', onclick: () => this.add() }, icon(uiIcons.add, 13), h('span', {}, L.T('Aggiungi')));
    this.form = h('div', { class: 'dm-person-new' }, this.name, this.addButton);
    this.list = h('div', { class: 'dm-people', role: 'list' });
    this.empty = h('div', { class: 'dm-hosts-empty' },
      h('div', {}, L.T('Nessuna persona su questa mappa, per ora.')),
      h('div', {}, L.T('Aggiungile qui; poi nella scheda di un apparato, alla voce «Di chi», scegli di chi è. Chi ha un telefono acceso risulta a casa.')));
    this.el = h('div', { class: 'dm-section grow dm-people-panel' },
      h('div', { class: 'dm-section-title' }, h('span', {}, L.T('Persone della mappa')), this.count, h('span', { class: 'dm-spacer' })),
      this.form,
      this.list,
      this.empty);
  }

  add() {
    if (this.store.readonly) return;
    const value = this.name.value.trim();
    if (!value) {
      shake(this.name);
      return;
    }
    this.store.addPerson(value);
    this.store.cut();
    this.name.value = '';
    this.render();
  }

  async remove(person, anchor) {
    const answer = await this.popups.confirm(anchor, {
      title: L.T`Togliere ${person.name}?`,
      text: person.devices.length ? L.T`I suoi ${plural(person.devices.length, L.T('apparato'), L.T('apparati'))} restano sulla mappa, di nessuno.` : L.T('Non ha apparati.'),
      ok: L.T('Togli'),
    });
    if (!answer) return;
    if (this.actions.person?.() === person.id) this.actions.pickPerson?.(null);
    this.store.removePerson(person.id);
  }

  render() {
    const readonly = this.store.readonly;
    const people = peopleOf(this.store.map, (node) => this.actions.stateOf(node));
    this.count.textContent = people.length ? String(people.length) : '';
    this.empty.hidden = people.length > 0;
    this.form.hidden = readonly;
    const lit = this.actions.person?.() ?? null;
    fill(this.list, ...people.map((person) => this.row(person, lit === person.id, readonly)));
  }

  row(person, lit, readonly) {
    const editing = this.editing === person.id && !readonly;
    let label;
    if (editing) {
      label = h('input', { class: 'dm-field small', value: person.name, maxlength: 40, spellcheck: 'false', 'aria-label': L.T('Nome'), 'data-field': 'person-rename' });
      const done = (save) => {
        if (save && !this.store.renamePerson(person.id, label.value)) {
          if (label.value.trim() && label.value.trim() !== person.name) {
            shake(label);
            return;
          }
        }
        this.store.cut();
        this.editing = null;
        this.render();
      };
      label.addEventListener('keydown', (event) => {
        if (event.key === 'Enter') done(true);
        else if (event.key === 'Escape') done(false);
        else return;
        event.preventDefault();
      });
      label.addEventListener('blur', () => done(true));
      queueMicrotask(() => {
        label.focus();
        label.select();
      });
    } else {
      label = h('span', { class: 'dm-person-name' }, person.name);
    }
    const head = h('button', {
      class: `dm-person-head${lit ? ' on' : ''}`,
      type: 'button',
      'aria-pressed': String(lit),
      title: lit ? L.T('Torna a vedere tutta la mappa') : L.T`Accende sulla mappa solo gli apparati di ${person.name}`,
      onclick: () => this.actions.pickPerson?.(lit ? null : person.id),
    }, homeDot(person), h('span', { class: 'dm-person-text' }, editing ? null : label, h('span', { class: 'dm-person-count' }, devicesText(person))));
    const tools = readonly ? null : h('span', { class: 'dm-person-tools' },
      h('button', { class: 'dm-tool small dm-press', type: 'button', title: L.T('Rinomina'), 'aria-label': L.T`Rinomina ${person.name}`, onclick: () => {
        this.editing = person.id;
        this.render();
      } }, icon(uiIcons.pen, 12)),
      h('button', { class: 'dm-tool small dm-press danger', type: 'button', title: L.T('Togli la persona (i suoi apparati restano)'), 'aria-label': L.T`Togli ${person.name}`, onclick: (event) => this.remove(person, event.currentTarget) }, icon(uiIcons.trash, 12)));
    const devices = lit && person.devices.length
      ? h('div', { class: 'dm-person-devices', role: 'list' }, ...person.devices.map((node) => {
        const kind = KIND[node.kind] ?? KIND.other;
        const state = this.actions.stateOf(node);
        return h('button', { class: 'dm-person-device', type: 'button', role: 'listitem', title: L.T('Mostralo sulla mappa'), onclick: () => this.actions.reveal?.(node.id) },
          h('span', { class: `dm-dot st-${state}` }),
          icon(kindIcons[node.kind] ?? kindIcons.other, 13, 24),
          h('span', { class: 'dm-person-device-text' },
            h('span', { class: 'dm-person-device-name' }, node.name || kind.label),
            node.host ? h('span', { class: 'dm-person-device-host' }, node.host) : null));
      }))
      : null;
    return h('div', { class: `dm-person${lit ? ' on' : ''}`, role: 'listitem', 'data-person': person.id },
      h('div', { class: 'dm-person-line' }, editing ? h('span', { class: 'dm-person-edit' }, homeDot(person), label) : head, tools),
      devices);
  }
}
