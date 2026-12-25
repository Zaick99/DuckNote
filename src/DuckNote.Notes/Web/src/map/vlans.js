// Le VLAN della mappa: la scheda VLAN della libreria (l'elenco, crearne di nuove, ritoccarle,
// eliminarle) e il menu a tendina con cui cavi e zone scelgono tra le VLAN della mappa. Le VLAN
// create stanno nella mappa (map.vlans: numero, nome, colore, sottorete); nell'elenco ci sono
// anche quelle che cavi e zone usano gia' senza essere state create, col nome della loro zona.

import { h, icon, fill } from '../common/dom.js';
import { ui as uiIcons } from '../common/icons.js';
import { shake } from '../common/motion.js';
import { TONES, FREE_TONES, mapVlans, nextVlanId, toggleVlan, vlanTokens, tidyVlans, parseVlans, parseCidr } from './model.js';
import { L } from '../common/words.js';

const TONE_NAMES = { Blue: L.T('Blu'), Teal: L.T('Verde acqua'), Green: L.T('Verde'), Yellow: L.T('Giallo'), Purple: L.T('Viola'), Pink: L.T('Rosa'), Red: L.T('Rosso'), Gray: L.T('Grigio') };
const toneVar = (tone) => `var(--c-${tone})`;
const plural = (n, one, many) => (n === 1 ? `1 ${one}` : `${n} ${many}`);

/** Un colore per una VLAN nuova: il primo che le altre VLAN non usano ancora. */
function freeTone(map) {
  const used = new Set(mapVlans(map).map((vlan) => vlan.tone));
  return FREE_TONES.find((tone) => !used.has(tone)) ?? FREE_TONES[(map.vlans?.length ?? 0) % FREE_TONES.length];
}

/** Perche' un numero non va bene per una VLAN (o null se va bene). from: il numero che aveva. */
function numberProblem(map, value, from = null) {
  const id = Number(value);
  if (!/^\d{1,4}$/.test(String(value).trim()) || id < 1 || id > 4094) return L.T('Il numero di una VLAN va da 1 a 4094.');
  if (id !== from && mapVlans(map).some((vlan) => vlan.id === id)) return L.T`La VLAN ${id} c'è già su questa mappa.`;
  return null;
}

/**
 * La finestrella "Nuova VLAN": numero (gia' proposto) e nome; Invio crea, Esc lascia stare. Si
 * risolve con la VLAN creata.
 */
export function newVlan(store, popups, where) {
  const map = store.map;
  const number = h('input', { class: 'dm-field mono', type: 'number', min: 1, max: 4094, value: String(nextVlanId(map) ?? ''), 'aria-label': L.T('Numero della VLAN'), 'data-field': 'vlan-id' });
  const name = h('input', { class: 'dm-field', placeholder: L.T('es. Uffici, Ospiti, Telecamere'), maxlength: 40, spellcheck: 'false', 'aria-label': L.T('Nome della VLAN'), 'data-field': 'vlan-name' });
  const error = h('div', { class: 'dm-pop-error', hidden: true });
  let done = () => {};
  const confirm = () => {
    const problem = numberProblem(store.map, number.value);
    if (problem) {
      error.textContent = problem;
      error.hidden = false;
      shake(number);
      return;
    }
    const vlan = store.saveVlan({ id: Number(number.value), name: name.value.trim(), tone: freeTone(store.map), cidr: '' });
    store.cut();
    popups.close();
    if (vlan) done(vlan);
  };
  const el = h('div', { class: 'dm-pop dm-ask dm-vlan-new' },
    h('div', { class: 'dm-pop-title' }, L.T('Nuova VLAN')),
    h('div', { class: 'dm-vlan-fields' },
      h('label', { class: 'dm-row narrow' }, h('span', { class: 'dm-label' }, L.T('Numero')), number),
      h('label', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Nome')), name)),
    error,
    h('div', { class: 'dm-pop-buttons' },
      h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => popups.close() }, L.T('Annulla')),
      h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: confirm }, L.T('Crea'))));
  for (const input of [number, name]) {
    input.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        confirm();
      }
    });
  }
  popups.open(el, where);
  name.focus();
  return new Promise((resolve) => {
    done = resolve;
  });
}

// ------------------------------------------------------------------ il menu a tendina di cavi e zone

/**
 * Il campo VLAN di un cavo o di una zona: le VLAN scelte come gettoni colorati (col nome) e un
 * menu a tendina con le VLAN della mappa. Un cavo ne porta quante vuole (trunk), una zona una
 * sola (single). "Scrivi a mano" apre il campo di testo per gli intervalli (10,20,30-35).
 * free: il campo di testo del dato (quello della scheda), ups: gli aggiornamenti della scheda.
 */
export function vlanPicker(store, popups, itemId, free, ups, { single = false } = {}) {
  const item = () => store.find(itemId);
  const chips = h('div', { class: 'dm-vlan-chips' });
  const add = h('button', {
    class: 'dm-vlan-add dm-press edit',
    type: 'button',
    title: single ? L.T('Scegli la VLAN tra quelle della mappa') : L.T('Scegli le VLAN tra quelle della mappa'),
    'aria-haspopup': 'menu',
    disabled: store.readonly,
  }, icon(uiIcons.add, 12), h('span', {}, 'VLAN'), icon(uiIcons.down, 10));
  const wrap = h('div', { class: 'dm-vlan-pick' }, chips, free);
  let typing = false;

  const set = (vlan) => store.update(itemId, { vlan }, `${itemId}:vlan`);
  const menu = () => {
    const current = item()?.vlan ?? '';
    const parsed = parseVlans(current);
    const vlans = mapVlans(store.map);
    const choose = (id) => {
      const now = item()?.vlan ?? '';
      if (single) set(parseVlans(now).ids.has(id) && parseVlans(now).ids.size === 1 ? '' : String(id));
      else set(toggleVlan(now, id));
    };
    popups.menu(add, [
      { header: vlans.length ? L.T('Le VLAN di questa mappa') : L.T('Nessuna VLAN sulla mappa, per ora') },
      ...vlans.map((vlan) => ({
        label: `VLAN ${vlan.id}`,
        hint: vlan.name,
        swatch: toneVar(vlan.tone),
        checked: !parsed.all && parsed.ids.has(vlan.id),
        keep: !single,
        action: () => choose(vlan.id),
      })),
      vlans.length ? 'sep' : null,
      single ? null : { label: L.T('Tutte le VLAN (trunk)'), checked: parsed.all, action: () => set(parsed.all ? '' : 'trunk') },
      current && single ? { label: L.T('Nessuna'), action: () => set('') } : null,
      { label: L.T('Nuova VLAN...'), icon: uiIcons.add, action: () => newVlan(store, popups, add).then((vlan) => (single ? set(String(vlan.id)) : set(toggleVlan(item()?.vlan ?? '', vlan.id)))) },
      { label: L.T('Scrivi a mano...'), icon: uiIcons.pen, title: L.T('Per gli intervalli: 10,20,30-35'), action: () => {
        typing = true;
        draw();
        free.focus();
      } },
    ], { width: 260 });
  };
  add.addEventListener('click', () => (popups.current?.anchor === add ? popups.close() : menu()));

  const draw = () => {
    const current = item()?.vlan ?? '';
    const names = new Map(mapVlans(store.map).map((vlan) => [vlan.id, vlan]));
    const tokens = vlanTokens(current);
    const drop = (token) => set(tidyVlans(vlanTokens(item()?.vlan ?? '').filter((one) => one.text !== token.text).map((one) => one.text)));
    fill(chips, ...tokens.map((token) => {
      const vlan = token.id != null ? names.get(token.id) : null;
      const label = token.id != null ? String(token.id) : token.all ? L.T('Tutte') : token.from != null ? `${token.from}-${token.to}` : token.text;
      return h('span', {
        class: `dm-vlan-chip${token.all ? ' all' : ''}`,
        style: { '--net': vlan ? toneVar(vlan.tone) : 'var(--c-LabelTertiary)' },
        title: token.all ? L.T('Tutte le VLAN (trunk)') : vlan?.name ? `VLAN ${token.id} · ${vlan.name}` : `VLAN ${label}`,
      },
      h('span', { class: 'dm-vlan-chip-dot' }),
      h('span', { class: 'dm-vlan-chip-id' }, label),
      vlan?.name ? h('span', { class: 'dm-vlan-chip-name' }, vlan.name) : null,
      store.readonly ? null : h('button', { class: 'dm-vlan-x edit', type: 'button', title: L.T('Togli'), 'aria-label': L.T`Togli la VLAN ${label}`, onclick: () => drop(token) }, icon(uiIcons.close, 9)));
    }), add);
    wrap.classList.toggle('empty', tokens.length === 0);
    // il testo a mano resta aperto mentre ci si scrive, o se c'e' qualcosa che i gettoni non dicono
    const odd = tokens.some((token) => token.id == null && !token.all && token.from == null);
    free.hidden = !(typing || odd || document.activeElement === free);
  };
  free.addEventListener('blur', () => {
    typing = false;
    setTimeout(draw, 0);
  });
  ups.push(draw);
  return wrap;
}

// ------------------------------------------------------------------ la scheda VLAN della libreria

export class VlanPanel {
  /** actions: { vlan(): la VLAN accesa sulla mappa (o null), pickVlan(id | null) } */
  constructor(store, popups, actions) {
    this.store = store;
    this.popups = popups;
    this.actions = actions;
    this.open = null;
    this.signature = '';
    this.rows = new Map();
    this.count = h('span', { class: 'dm-count' });
    this.addButton = h('button', { class: 'dm-button small primary dm-press dm-vlan-create', type: 'button', onclick: () => this.create() }, icon(uiIcons.add, 13), h('span', {}, L.T('Nuova VLAN')));
    this.list = h('div', { class: 'dm-vlans', role: 'list' });
    this.empty = h('div', { class: 'dm-hosts-empty' },
      h('div', {}, L.T('Nessuna VLAN su questa mappa, per ora.')),
      h('div', {}, L.T('Creale qui (numero, nome, colore, rete): poi sui cavi e sulle zone si scelgono dal menu VLAN.')));
    this.el = h('div', { class: 'dm-section grow dm-vlan-panel' },
      h('div', { class: 'dm-section-title' }, h('span', {}, L.T('VLAN della mappa')), this.count, h('span', { class: 'dm-spacer' })),
      this.addButton,
      this.list,
      this.empty);
  }

  create() {
    if (this.store.readonly) return;
    const map = this.store.map;
    const id = nextVlanId(map);
    if (id == null) return;
    const vlan = this.store.saveVlan({ id, name: '', tone: freeTone(map), cidr: '' });
    this.store.cut();
    if (!vlan) return;
    this.open = vlan.id;
    this.render();
    const row = this.rows.get(vlan.id);
    row?.el.scrollIntoView({ block: 'nearest' });
    row?.name?.focus();
  }

  toggle(id) {
    this.open = this.open === id ? null : id;
    this.render();
  }

  async remove(vlan) {
    const uses = vlan.links + vlan.zones;
    const where = [vlan.links ? plural(vlan.links, L.T('cavo'), L.T('cavi')) : '', vlan.zones ? plural(vlan.zones, L.T('zona'), L.T('zone')) : ''].filter(Boolean).join(L.T(' e '));
    const button = this.rows.get(vlan.id)?.removeButton ?? this.addButton;
    if (!uses) {
      this.store.removeVlan(vlan.id);
      this.open = null;
      return;
    }
    const answer = await this.popups.confirm(button, vlan.own ? {
      title: L.T`Eliminare la VLAN ${vlan.id}?`,
      text: L.T`La usano ${where}.`,
      choices: [
        { label: L.T('Solo dall\'elenco'), value: 'list', tone: '' },
        { label: L.T('Anche da cavi e zone'), value: 'all', tone: 'danger' },
      ],
    } : {
      title: L.T`Togliere la VLAN ${vlan.id}?`,
      text: L.T`Non è nell'elenco: la usano ${where}, e da lì si toglie.`,
      ok: L.T('Togli'),
    });
    if (!answer) return;
    this.store.removeVlan(vlan.id, answer !== 'list');
    this.open = null;
  }

  render() {
    const map = this.store.map;
    const vlans = mapVlans(map);
    this.count.textContent = vlans.length ? String(vlans.length) : '';
    this.empty.hidden = vlans.length > 0;
    this.addButton.disabled = this.store.readonly;
    if (this.open != null && !vlans.some((vlan) => vlan.id === this.open)) this.open = null;
    const signature = `${map.id}|${vlans.map((vlan) => vlan.id).join(',')}|${this.open}|${this.store.readonly}`;
    if (signature !== this.signature) {
      this.signature = signature;
      this.rows.clear();
      fill(this.list, ...vlans.map((vlan) => this.row(vlan).el));
    }
    const lit = this.actions.vlan();
    for (const vlan of vlans) this.rows.get(vlan.id)?.update(vlan, lit);
  }

  row(vlan) {
    const id = vlan.id;
    const open = this.open === id;
    const stripe = h('span', { class: 'dm-vlan-stripe' });
    const number = h('span', { class: 'dm-vlan-id' }, String(id));
    const title = h('span', { class: 'dm-vlan-name' });
    const sub = h('span', { class: 'dm-vlan-sub' });
    const head = h('button', {
      class: 'dm-vlan-head',
      type: 'button',
      'aria-expanded': String(open),
      onclick: () => this.toggle(id),
    }, stripe, number, h('span', { class: 'dm-vlan-text' }, title, sub), icon(open ? uiIcons.down : uiIcons.right, 11));
    const el = h('div', { class: `dm-vlan${open ? ' open' : ''}`, role: 'listitem', 'data-vlan': String(id) }, head);
    const row = { el, update: null, name: null, removeButton: null };

    let editor = null;
    if (open) {
      const readonly = this.store.readonly;
      const current = () => mapVlans(this.store.map).find((one) => one.id === id);
      const save = (patch, key) => {
        const now = current();
        if (!now) return;
        this.store.saveVlan({ id, name: now.own?.name ?? '', tone: now.own?.tone ?? '', cidr: now.own?.cidr ?? '', ...patch }, id, key);
      };
      const numberField = h('input', { class: 'dm-field mono', type: 'number', min: 1, max: 4094, value: String(id), disabled: readonly, 'aria-label': L.T('Numero'), 'data-field': 'vlan-id' });
      const name = h('input', { class: 'dm-field', maxlength: 40, placeholder: vlan.zone?.name ? L.T`come la zona: ${vlan.zone.name}` : L.T('es. Uffici'), spellcheck: 'false', disabled: readonly, 'aria-label': L.T('Nome'), 'data-field': 'vlan-name' });
      const cidr = h('input', { class: 'dm-field mono', maxlength: 64, placeholder: vlan.zone?.cidr || '10.0.10.0/24', spellcheck: 'false', disabled: readonly, 'aria-label': L.T('Rete'), 'data-field': 'vlan-cidr' });
      const error = h('div', { class: 'dm-pop-error', hidden: true });
      name.addEventListener('input', () => save({ name: name.value }, `vlan:${id}:name`));
      cidr.addEventListener('input', () => save({ cidr: cidr.value }, `vlan:${id}:cidr`));
      for (const input of [name, cidr]) input.addEventListener('blur', () => this.store.cut());
      const renumber = () => {
        const value = numberField.value.trim();
        if (Number(value) === id) {
          error.hidden = true;
          return;
        }
        const problem = numberProblem(this.store.map, value, id);
        if (problem) {
          error.textContent = problem;
          error.hidden = false;
          shake(numberField);
          return;
        }
        error.hidden = true;
        const now = current();
        this.open = Number(value);
        this.store.saveVlan({ id: Number(value), name: now?.own?.name ?? '', tone: now?.own?.tone ?? '', cidr: now?.own?.cidr ?? '' }, id);
        this.store.cut();
      };
      numberField.addEventListener('change', renumber);
      numberField.addEventListener('keydown', (event) => {
        if (event.key === 'Enter') {
          event.preventDefault();
          renumber();
        }
      });

      const tones = h('div', { class: 'dm-tones', role: 'radiogroup', 'aria-label': L.T('Colore') });
      const dots = TONES.map((tone) => {
        const dot = h('button', { class: 'dm-tone dm-press', type: 'button', role: 'radio', title: TONE_NAMES[tone], disabled: readonly, style: { '--tone': toneVar(tone) }, onclick: () => {
          save({ tone });
          this.store.cut();
        } });
        tones.append(dot);
        return [tone, dot];
      });
      const show = h('button', { class: 'dm-link-button', type: 'button', onclick: () => this.actions.pickVlan(this.actions.vlan() === id ? null : id) });
      const removeButton = h('button', { class: 'dm-link-button danger', type: 'button', disabled: readonly, onclick: () => this.remove(current() ?? vlan) }, L.T('Elimina'));
      const hint = h('div', { class: 'dm-hint' });
      editor = h('div', { class: 'dm-vlan-edit' },
        h('div', { class: 'dm-vlan-fields' },
          h('label', { class: 'dm-row narrow' }, h('span', { class: 'dm-label' }, L.T('Numero')), numberField),
          h('label', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Nome')), name)),
        error,
        h('label', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Rete')), cidr),
        h('div', { class: 'dm-row' }, h('span', { class: 'dm-label' }, L.T('Colore')), tones),
        hint,
        h('div', { class: 'dm-vlan-actions' }, show, h('span', { class: 'dm-spacer' }), removeButton));
      el.append(editor);
      row.name = name;
      row.removeButton = removeButton;
      row.edit = (now, lit) => {
        if (document.activeElement !== name) name.value = now.own?.name ?? '';
        if (document.activeElement !== cidr) cidr.value = now.own?.cidr ?? '';
        for (const [tone, dot] of dots) {
          const on = now.tone === tone;
          dot.classList.toggle('on', on);
          dot.setAttribute('aria-checked', String(on));
        }
        show.textContent = lit === id ? L.T('Mostra tutte') : L.T('Mostra solo questa');
        show.title = lit === id ? L.T('Torna a vedere tutta la mappa') : L.T('Accende sulla mappa solo i cavi e le zone di questa VLAN');
        const net = parseCidr(now.cidr);
        hint.textContent = [
          now.links || now.zones ? L.T`La usano ${[now.links ? plural(now.links, L.T('cavo'), L.T('cavi')) : '', now.zones ? plural(now.zones, L.T('zona'), L.T('zone')) : ''].filter(Boolean).join(L.T(' e '))}.` : L.T('Nessun cavo la usa ancora: sceglila dal menu VLAN di un cavo.'),
          now.cidr && !net ? L.T('La rete si scrive come 10.0.10.0/24.') : '',
        ].filter(Boolean).join(' ');
      };
    }

    row.update = (now, lit) => {
      el.style.setProperty('--net', toneVar(now.tone));
      el.classList.toggle('lit', lit === id);
      title.textContent = now.name || L.T('senza nome');
      title.classList.toggle('none', !now.name);
      const uses = [now.links ? plural(now.links, L.T('cavo'), L.T('cavi')) : '', now.zones ? plural(now.zones, L.T('zona'), L.T('zone')) : ''].filter(Boolean).join(' · ');
      sub.textContent = now.cidr || uses || (now.own ? L.T('non usata') : '');
      head.title = `VLAN ${id}${now.name ? ` · ${now.name}` : ''}${now.cidr ? ` · ${now.cidr}` : ''}${uses ? ` · ${uses}` : ''}`;
      row.edit?.(now, lit);
    };
    this.rows.set(id, row);
    return row;
  }
}
