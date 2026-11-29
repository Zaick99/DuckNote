// La scheda a destra: i dati di quello che e' selezionato. Un apparato (nome, tipo, indirizzo
// col suo stato, MAC, marca, posizione, porte, cavi, note), un cavo (tipo, velocita', porte ai
// due capi, VLAN), una zona (rete, VLAN, colore), o piu' oggetti insieme (allinea, distribuisci,
// raggruppa). Si ricostruisce quando cambia la selezione; quando cambia la mappa si aggiornano
// solo i valori, e mai il campo in cui si sta scrivendo.

import { VPNS, logoSvg } from './vpn.js';
import { h, icon, fill, shortcut } from '../common/dom.js';
import { ui as uiIcons, kinds as kindIcons } from '../common/icons.js';
import {
  KIND, PORTED, PORT_PRESETS, CABLES, SPEEDS, TONES, membersOf, parseCidr, inCidr, isIpv4, portOf, zeroBased, physical, hostKey,
  linkAtPort, portLabel, kindFromScan, nameFromScan, publicUrl,
} from './model.js';
import { show, hide } from '../common/motion.js';
import { vlanPicker } from './vlans.js';
import { kindPicker } from './picker.js';
import { PLATFORMS, OSES, OS_KINDS, brandSvg, osFromScan, platformFromScan } from './brands.js';

const TONE_NAMES = { Blue: 'Blu', Teal: 'Verde acqua', Green: 'Verde', Yellow: 'Giallo', Purple: 'Viola', Pink: 'Rosa', Red: 'Rosso', Gray: 'Grigio' };
const STATE = {
  up: { label: 'Attivo', tone: 'Green' },
  down: { label: 'Spento', tone: 'Red' },
  wait: { label: 'Da verificare', tone: 'Orange' },
  unknown: { label: 'Mai controllato', tone: 'Gray' },
};

/** Le aperture di un host (dalla scansione): l'icona e il nome breve sul pulsante. */
const DOORS = {
  web: { icon: uiIcons.network, box: 16 },
  share: { icon: kindIcons.nas, box: 24, label: 'Condivisioni' },
  ssh: { icon: uiIcons.terminal, box: 16, label: 'SSH' },
  rdp: { icon: kindIcons.pc, box: 24, label: 'Desktop remoto' },
};

/**
 * Quello che la scansione sa di un apparato e la sua scheda no: solo i campi vuoti (o il tipo
 * "altro", o un nome di serie come "Router 2"), mai sopra a cosa e' stato scritto a mano.
 */
export function fromNetwork(node, host) {
  if (!node || !host) return null;
  const patch = {};
  const said = [];
  const mac = String(host.mac ?? '').trim();
  if (!node.mac && mac) {
    patch.mac = mac;
    said.push('MAC');
  }
  const model = [host.vendor, host.model].map((part) => String(part ?? '').trim()).filter(Boolean)
    .filter((part, index, all) => all.indexOf(part) === index).join(' ');
  if (!node.model && model) {
    patch.model = model.slice(0, 160);
    said.push('marca e modello');
  }
  const kind = kindFromScan(host);
  if (node.kind === 'other' && kind && kind !== 'other') {
    patch.kind = kind;
    said.push('tipo');
  }
  const kindNow = patch.kind ?? node.kind;
  const os = OS_KINDS.has(kindNow) ? osFromScan(host.os) : '';
  if (!node.os && os) {
    patch.os = os;
    said.push('sistema');
  }
  const platform = kindNow === 'hypervisor' ? platformFromScan(host) : '';
  if (!node.platform && platform) {
    patch.platform = platform;
    said.push('piattaforma');
  }
  const name = nameFromScan(host);
  const plain = new RegExp(`^(Host|Apparato|${(KIND[node.kind]?.label ?? 'Altro').replace(/[.*+?^${}()|[\]\\]/g, '\\$&')})( \\d+)?$`, 'i');
  if (name && (!node.name || plain.test(node.name)) && name !== node.name) {
    patch.name = name;
    said.push('nome');
  }
  return said.length ? { patch, said } : null;
}

/** "https://192.168.1.1:8443/" diventa "https :8443": il resto si legge nel suggerimento. */
function doorText(door) {
  if (door.kind !== 'web') return DOORS[door.kind]?.label ?? String(door.label ?? '');
  try {
    const url = new URL(String(door.label));
    return `${url.protocol.replace(':', '')}${url.port ? ` :${url.port}` : ''}`;
  } catch {
    return 'Pagina web';
  }
}

export class Inspector {
  /**
   * actions: { focusMap(), check(host), reveal(host), open(host, kind, label), scan(cidr), duplicate(), remove(), align(mode),
   *            spread(axis), arrange(), zoneAround(), connectSelected(), addHosts(list), frame(id) }
   */
  constructor(store, actions) {
    this.store = store;
    this.actions = actions;
    this.key = null;
    this.visible = false;
    this.ups = [];
    this.body = h('div', { class: 'dm-insp-body' });
    this.el = h('aside', { class: 'dm-inspector', hidden: true, 'aria-label': 'Scheda' }, this.body);
  }

  refresh(what) {
    const ids = [...this.store.sel];
    if (ids.length === 0) {
      this.key = null;
      if (this.visible) {
        this.visible = false;
        hide(this.el, { dx: 10, dy: 0 });
      }
      return;
    }
    const key = ids.join(',') + (this.store.readonly ? '#ro' : '');
    if (key !== this.key || what === 'doc' || (what === 'map' && ids.some((id) => !this.store.find(id)))) {
      this.key = key;
      this.build(ids);
      // anche se stava ancora sparendo: la scheda torna (la nuova animazione ferma la vecchia)
      if (!this.visible) {
        this.visible = true;
        show(this.el, { dx: 10, dy: 0, ms: 240 });
      }
      return;
    }
    for (const up of this.ups) up();
  }

  /** Il cursore nel campo dato (doppio clic sulla mappa, F2). */
  focus(field) {
    const input = this.body.querySelector(`[data-field="${field}"]`);
    if (input) {
      input.focus();
      input.select?.();
    }
  }

  build(ids) {
    this.ups = [];
    const types = ids.map((id) => this.store.typeOf(id));
    let parts;
    if (ids.length === 1 && types[0] === 'node') parts = this.nodeView(ids[0]);
    else if (ids.length === 1 && types[0] === 'link') parts = this.linkView(ids[0]);
    else if (ids.length === 1 && types[0] === 'zone') parts = this.zoneView(ids[0]);
    else parts = this.manyView(ids);
    const focused = document.activeElement;
    fill(this.body, ...parts.flat().filter(Boolean));
    if (focused && !document.contains(focused)) this.actions.focusMap();
    for (const up of this.ups) up();
    if (this.store.readonly) for (const el of this.body.querySelectorAll('input, textarea, select, button.edit')) el.disabled = true;
  }

  // ------------------------------------------------------------------ campi

  head(title, sub, tile) {
    const close = h('button', { class: 'dm-tool small dm-press', type: 'button', title: 'Chiudi la scheda (Esc)', onclick: () => {
      this.store.deselect();
      this.actions.focusMap();
    } }, icon(uiIcons.close, 13));
    return h('div', { class: 'dm-insp-head' }, tile ?? null, h('div', { class: 'dm-insp-titles' }, title, sub ?? null), close);
  }

  label(textValue, control, hint) {
    return h('label', { class: 'dm-row' }, h('span', { class: 'dm-label' }, textValue), control, hint ?? null);
  }

  /** Una riga a due colonne: l'etichetta a sinistra, il campo a destra; below va sotto il campo. */
  field(textValue, control, below) {
    return h('label', { class: 'dm-frow' }, h('span', { class: 'dm-flabel' }, textValue), control, below ? h('div', { class: 'dm-fbelow' }, below) : null);
  }

  /** Un gruppo della scheda: il titolo (con quello che va a destra, aside) e le sue righe. */
  section(title, aside, ...rows) {
    return h('section', { class: 'dm-sect' }, h('div', { class: 'dm-sect-head' }, h('span', {}, title), aside ?? null), ...rows);
  }

  input(id, field, { placeholder = '', mono = false, big = false, settle = false, type = 'text', max = 160, min, step, after = null } = {}) {
    const el = h('input', {
      class: `dm-field${mono ? ' mono' : ''}${big ? ' big' : ''}`,
      type,
      placeholder,
      spellcheck: 'false',
      autocomplete: 'off',
      maxlength: type === 'number' ? null : max,
      min,
      max: type === 'number' ? max : null,
      step,
      'data-field': field,
    });
    const value = () => this.store.find(id)?.[field] ?? '';
    let timer = 0;
    const commit = () => {
      clearTimeout(timer);
      const raw = type === 'number' ? Number.parseInt(el.value || '0', 10) || 0 : el.value;
      const before = this.store.find(id)?.[field];
      this.store.update(id, { [field]: raw }, `${id}:${field}`);
      if (after && before !== this.store.find(id)?.[field]) after();
    };
    el.addEventListener('input', () => {
      clearTimeout(timer);
      // l'indirizzo entra quando ci si ferma: "192.168.1." sulla strada di "192.168.1.10" non e' un host
      if (settle) timer = setTimeout(commit, 1500);
      else commit();
    });
    el.addEventListener('change', commit);
    el.addEventListener('blur', () => {
      if (settle) commit();
      this.store.cut();
    });
    el.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        commit();
        this.actions.focusMap();
      } else if (event.key === 'Escape') {
        event.preventDefault();
        clearTimeout(timer);
        el.value = value();
        this.actions.focusMap();
      }
    });
    this.ups.push(() => {
      if (document.activeElement === el) return;
      const v = String(value());
      if (el.value !== v) el.value = v;
    });
    return el;
  }

  notes(id, bare = false) {
    const el = h('textarea', { class: 'dm-field notes', rows: 3, placeholder: 'Note: credenziali no, ma tutto il resto si', spellcheck: 'true', 'data-field': 'notes', maxlength: 4000 });
    el.addEventListener('input', () => this.store.update(id, { notes: el.value }, `${id}:notes`));
    el.addEventListener('blur', () => this.store.cut());
    el.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        this.actions.focusMap();
      }
    });
    this.ups.push(() => {
      if (document.activeElement === el) return;
      const v = this.store.find(id)?.notes ?? '';
      if (el.value !== v) el.value = v;
    });
    return bare ? el : this.label('Note', el);
  }

  buttons(...items) {
    return h('div', { class: 'dm-insp-actions' }, ...items);
  }

  /** Le scelte rapide di un numero (le porte): un clic lo scrive, quello in uso e' acceso. */
  picks(id, field, current, values) {
    return [0, ...values].map((value) => h('button', {
      class: `dm-pick dm-press edit${current === value ? ' on' : ''}`,
      type: 'button',
      'data-pick': `${field}-${value}`,
      disabled: this.store.readonly,
      title: value === 0 ? (field === 'sfp' ? 'Nessuna porta SFP' : 'Nessuna porta') : `${value} ${field === 'sfp' ? (value === 1 ? 'porta SFP' : 'porte SFP') : (value === 1 ? 'porta' : 'porte')}`,
      onclick: () => this.store.update(id, { [field]: value }),
    }, value === 0 ? '–' : String(value)));
  }

  /** keep: un comando che non cambia la mappa (il Promemoria), attivo anche in sola lettura. */
  button(path, label, onclick, { danger = false, primary = false, title, keep = false } = {}) {
    return h('button', { class: `dm-button small dm-press${keep ? ' keep' : ' edit'}${danger ? ' danger' : ''}${primary ? ' primary' : ''}`, type: 'button', title, onclick }, path ? icon(path, 13) : null, h('span', {}, label));
  }

  // ------------------------------------------------------------------ un apparato

  /**
   * La scheda di un apparato, a gruppi: in alto nome e tipo, poi Rete (indirizzo, stato, MAC),
   * Apparato (modello, posizione), Porte (quante, e il pannello con le occupate), i cavi e le
   * note; i comandi restano in fondo, sempre a portata. Le etichette stanno a sinistra dei campi:
   * righe basse e allineate, meno da scorrere.
   */
  nodeView(id) {
    const get = () => this.store.find(id);
    const tile = h('span', { class: 'dm-insp-tile' }, icon(kindIcons.other, 22, 24));
    const name = this.input(id, 'name', { placeholder: 'Nome dell\'apparato', big: true, max: 160 });

    // il tipo: il suo nome, e un clic apre la griglia dei tipi (con i nomi, non solo le icone)
    const kindIcon = h('span', { class: 'dm-kind-button-icon' }, icon(kindIcons.other, 14, 24));
    const kindName = h('span', { class: 'dm-kind-button-label' });
    const kindButton = h('button', {
      class: 'dm-kind-button dm-press edit',
      type: 'button',
      title: 'Cambia il tipo dell\'apparato',
      'aria-haspopup': 'dialog',
      onclick: () => kindPicker(this.actions.popups, kindButton, null, (kind) => this.store.update(id, { kind }), 'Tipo dell\'apparato', get()?.kind),
    }, kindIcon, kindName, h('span', { class: 'dm-kind-chevron' }, icon(uiIcons.down, 11)));
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      const kind = KIND[node.kind] ?? KIND.other;
      for (const el of [tile, kindButton]) {
        el.style.setProperty('--tone', `var(--c-${kind.tone})`);
        el.style.setProperty('--tone-soft', `var(--t-${kind.tone}-soft)`);
      }
      tile.querySelector('path').setAttribute('d', kindIcons[node.kind] ?? kindIcons.other);
      kindIcon.querySelector('path').setAttribute('d', kindIcons[node.kind] ?? kindIcons.other);
      kindName.textContent = kind.label;
    });

    // rete: l'indirizzo (lo stato e i comandi sotto), il MAC
    // scritto l'indirizzo, la rete completa da sola i campi vuoti (o lo controlla e li completa poi)
    const host = this.input(id, 'host', { placeholder: '192.168.1.10 o nas.casa.lan', mono: true, settle: true, max: 253, after: () => this.actions.autofill?.(id) });
    const status = h('div', { class: 'dm-status' });
    this.ups.push(() => fill(status, ...this.status(get())));
    // le aperture che la scansione ha trovato (pagina web, condivisioni, SSH, desktop remoto):
    // un clic e l'app apre quella, ricalcolata da lei
    const doors = h('div', { class: 'dm-doors' });
    const doorsRow = this.field('Apri', doors);
    this.ups.push(() => {
      const node = get();
      const known = node?.host ? this.store.hostOf(node) : null;
      const list = Array.isArray(known?.doors) ? known.doors.filter((door) => DOORS[door?.kind]) : [];
      doorsRow.hidden = list.length === 0;
      fill(doors, ...list.slice(0, 6).map((door) => h('button', {
        class: 'dm-door dm-press keep',
        type: 'button',
        'data-door': door.kind,
        title: `Apri ${door.label}`,
        onclick: () => this.actions.open?.(node.host, door.kind, String(door.label ?? '')),
      }, icon(DOORS[door.kind].icon, 13, DOORS[door.kind].box), h('span', {}, doorText(door)))));
    });
    // la scansione sa di piu' (MAC, marca e modello, tipo, nome): un clic e i campi vuoti si riempiono
    const offerText = h('span', { class: 'dm-offer-text' });
    const offer = h('div', { class: 'dm-offer edit' },
      icon(uiIcons.pulse, 13),
      offerText,
      h('button', { class: 'dm-button small dm-press edit', type: 'button', title: 'Riempie solo i campi vuoti; si annulla con Annulla', onclick: () => {
        const node = get();
        const more = fromNetwork(node, node?.host ? this.store.hostOf(node) : null);
        if (more) this.store.update(id, more.patch);
      } }, h('span', {}, 'Completa')));
    this.ups.push(() => {
      const node = get();
      const more = fromNetwork(node, node?.host ? this.store.hostOf(node) : null);
      offer.hidden = !more || this.store.readonly;
      offerText.textContent = more ? `Dalla rete: ${more.said.join(', ')}` : '';
    });
    const network = this.section('Rete', null,
      this.field('Indirizzo', host, status),
      doorsRow,
      this.field('MAC', this.input(id, 'mac', { placeholder: '00:11:22:33:44:55', mono: true, max: 40 })),
      offer);

    // esposto su Internet: l'interruttore, poi le porte aperte verso fuori e l'indirizzo pubblico
    // (un clic lo apre nel browser). Internet stesso non si espone
    const exposeSwitch = h('button', {
      class: 'dm-switch dm-press edit',
      type: 'button',
      role: 'switch',
      'aria-label': 'Esposto su Internet',
      title: 'Raggiungibile da Internet: porte inoltrate dal router, un proxy, un tunnel',
      onclick: () => this.store.update(id, { exposed: !get()?.exposed }),
    }, h('span', { class: 'dm-switch-knob' }));
    const urlOpen = h('button', {
      class: 'dm-tool small dm-press keep',
      type: 'button',
      title: 'Apri l\'indirizzo pubblico nel browser',
      'aria-label': 'Apri l\'indirizzo pubblico',
      onclick: () => {
        const href = publicUrl(get()?.url);
        if (href) this.actions.openUrl?.(href);
      },
    }, icon(uiIcons.open, 13));
    const exposeRows = [
      this.field('Porte', this.input(id, 'expose', { placeholder: '443, 8443/tcp, 51820/udp', mono: true, max: 160 })),
      this.field('URL', h('div', { class: 'dm-unit' }, this.input(id, 'url', { placeholder: 'https://nas.example.com', mono: true, max: 200 }), urlOpen)),
    ];
    const exposeSection = this.section('Esposto su Internet', exposeSwitch, ...exposeRows);
    exposeSection.classList.add('dm-expose');
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      exposeSection.hidden = node.kind === 'internet';
      exposeSwitch.classList.toggle('on', node.exposed);
      exposeSwitch.setAttribute('aria-checked', String(node.exposed));
      for (const row of exposeRows) row.hidden = !node.exposed;
      urlOpen.disabled = !publicUrl(node.url);
      exposeSection.classList.toggle('blank', !node.exposed);
    });

    const device = this.section('Apparato', null,
      this.field('Modello', this.input(id, 'model', { placeholder: 'Marca e modello' })),
      this.field('Posizione', this.input(id, 'place', { placeholder: 'es. sala server, rack 1, U12' })));

    // le porte di ogni apparato (tranne Internet): un numero scritto o una scelta rapida per il
    // tipo; le gabbie SFP (fibra, uplink) stanno sul pannello in un gruppo a parte
    const ports = this.input(id, 'ports', { type: 'number', min: 0, max: 128, step: 1, mono: true });
    const portPicks = h('div', { class: 'dm-picks' });
    const sfp = this.input(id, 'sfp', { type: 'number', min: 0, max: 16, step: 1, mono: true });
    const sfpPicks = h('div', { class: 'dm-picks' });
    const panel = h('div', { class: 'dm-ports' });
    const free = h('span', { class: 'dm-sect-aside' });
    const portSection = this.section('Porte', free,
      this.field('Rame', h('div', { class: 'dm-port-count' }, ports, portPicks)),
      this.field('SFP', h('div', { class: 'dm-port-count' }, sfp, sfpPicks)),
      panel);

    const notes = this.section('Note', null, this.notes(id, true));

    // il virtualizzatore: la sua piattaforma (logo sulla scheda e sui collegamenti verso le VM)
    const platformGrid = this.brandGrid(id, 'platform', PLATFORMS, 'Piattaforma di virtualizzazione');
    const platformSection = this.section('Virtualizzazione', null, platformGrid);
    // computer, telefoni, server, VM: il sistema operativo (un distintivo col suo logo)
    const osGrid = this.brandGrid(id, 'os', OSES, 'Sistema operativo', 'Nessuno');
    const osSection = this.section('Sistema', null, osGrid);
    // Internet: la velocita' della linea e chi la da'
    const lineSection = this.section('Linea', null,
      this.field('Download', h('div', { class: 'dm-unit' }, this.input(id, 'down', { type: 'number', min: 0, max: 100000, step: 1, mono: true }), h('span', {}, 'Mbit/s'))),
      this.field('Upload', h('div', { class: 'dm-unit' }, this.input(id, 'up', { type: 'number', min: 0, max: 100000, step: 1, mono: true }), h('span', {}, 'Mbit/s'))),
      this.field('Operatore', this.input(id, 'isp', { placeholder: 'es. fibra FTTH, 4G di scorta', max: 60 })));
    // un UPS: quanto regge
    const powerSection = this.section('Alimentazione', null,
      this.field('Potenza', h('div', { class: 'dm-unit' }, this.input(id, 'va', { type: 'number', min: 0, max: 100000, step: 50, mono: true }), h('span', {}, 'VA'))),
      this.field('Autonomia', h('div', { class: 'dm-unit' }, this.input(id, 'runtime', { type: 'number', min: 0, max: 10000, step: 1, mono: true }), h('span', {}, 'min'))));

    this.ups.push(() => {
      const node = get();
      if (!node) return;
      platformSection.hidden = node.kind !== 'hypervisor';
      osSection.hidden = !OS_KINDS.has(node.kind);
      lineSection.hidden = node.kind !== 'internet';
      powerSection.hidden = node.kind !== 'ups';
      platformSection.classList.toggle('blank', !node.platform);
      osSection.classList.toggle('blank', !node.os);
      lineSection.classList.toggle('blank', !node.down && !node.up && !node.isp);
      powerSection.classList.toggle('blank', !node.va && !node.runtime);
      network.classList.toggle('blank', !node.host && !node.mac);
      device.classList.toggle('blank', !node.model && !node.place);
      notes.classList.toggle('blank', !node.notes);
      const has = PORTED.has(node.kind);
      portSection.hidden = !has;
      if (!has) return;
      const presets = PORT_PRESETS[node.kind] ?? PORT_PRESETS.other;
      fill(portPicks, ...this.picks(id, 'ports', node.ports, presets.ports));
      fill(sfpPicks, ...this.picks(id, 'sfp', node.sfp, presets.sfp));
      panel.hidden = !node.ports && !node.sfp;
      portSection.classList.toggle('blank', !node.ports && !node.sfp);
      if (node.ports || node.sfp) {
        const { cells, total, used } = this.panel(node);
        fill(panel, ...cells);
        free.textContent = `${total - used} libere su ${total}`;
      } else {
        free.textContent = '';
      }
    });

    const cables = h('div', { class: 'dm-cables' });
    this.ups.push(() => fill(cables, ...this.cables(get())));

    return [
      this.head(h('div', { class: 'dm-insp-name' }, name, kindButton), null, tile),
      network,
      exposeSection,
      lineSection,
      platformSection,
      osSection,
      device,
      powerSection,
      portSection,
      cables,
      notes,
      this.buttons(
        this.button(uiIcons.bell, 'Promemoria', () => this.actions.remind(get()), { keep: true, title: 'Una voce nel calendario legata a questo apparato (una scadenza, un intervento)' }),
        this.button(uiIcons.duplicate, 'Duplica', () => this.actions.duplicate(), { title: `Duplica (${shortcut('D')})` }),
        this.button(uiIcons.trash, 'Elimina', () => this.actions.remove(), { danger: true, title: 'Elimina (Canc)' })),
    ];
  }

  /**
   * Una griglia di scelte col logo (le piattaforme di un virtualizzatore, i sistemi operativi):
   * un clic sceglie, quella in uso e' accesa; none, se c'e', toglie la scelta.
   */
  brandGrid(id, field, brands, label, none = null) {
    const grid = h('div', { class: 'dm-vpns dm-brands', role: 'radiogroup', 'aria-label': label });
    const choices = [...brands, ...(none ? [null] : [])];
    for (const brand of choices) {
      const chip = h('button', {
        class: `dm-vpn dm-press edit${brand ? '' : ' none'}`,
        type: 'button',
        role: 'radio',
        'data-brand': brand?.id ?? '',
        title: brand ? brand.label : none,
        style: brand ? { '--vpn': brand.color } : null,
        onclick: () => this.store.update(id, { [field]: brand?.id ?? '' }),
      }, brand ? brandSvg(brand, 15) : null, h('span', {}, brand ? brand.short ?? brand.label : none));
      grid.append(chip);
      this.ups.push(() => {
        const on = (this.store.find(id)?.[field] ?? '') === (brand?.id ?? '');
        chip.classList.toggle('on', on);
        chip.setAttribute('aria-checked', String(on));
      });
    }
    return grid;
  }

  /** Lo stato dell'indirizzo, con i pulsanti per controllarlo e per vederlo nella pagina Rete. */
  status(node) {
    if (!node?.host) return [h('span', { class: 'dm-hint' }, 'Con un indirizzo DuckNote controlla l\'apparato e lo colora col suo stato.')];
    const host = this.store.hostOf(node);
    const state = this.store.stateOf(node);
    const look = STATE[state] ?? STATE.unknown;
    const details = [];
    if (state === 'up' && host?.rtt) details.push(host.rtt);
    if (host?.ip && hostKey(host.ip) !== hostKey(node.host)) details.push(host.ip);
    return [
      h('span', { class: `dm-chip tone-${look.tone}` }, h('span', { class: `dm-dot st-${state}` }), look.label, details.length ? h('span', { class: 'dm-chip-sub' }, details.join(' · ')) : null),
      h('span', { class: 'dm-spacer' }),
      h('button', { class: 'dm-tool small dm-press', type: 'button', title: 'Controlla adesso', onclick: () => this.actions.check(node.host) }, icon(uiIcons.pulse, 14)),
      h('button', { class: 'dm-tool small dm-press', type: 'button', title: 'Apri nella pagina Rete', onclick: () => this.actions.reveal(node.host) }, icon(uiIcons.open, 14)),
    ];
  }

  /** Il pannello frontale: una casella per porta, piena se un cavo la usa. */
  panel(node) {
    const zero = zeroBased(this.store.map).get(node.id);
    const used = new Map();
    for (const link of this.store.map.links) {
      if (!physical(link)) continue;
      const mine = link.a === node.id ? link.pa : link.b === node.id ? link.pb : null;
      const port = mine == null ? null : portOf(node, mine, zero);
      if (port) used.set(`${port.kind}:${port.n}`, link);
    }
    const nodes = new Map(this.store.map.nodes.map((n) => [n.id, n]));
    const cells = [];
    const cell = (kind, n) => {
      const link = used.get(`${kind}:${n}`);
      const other = link ? nodes.get(link.a === node.id ? link.b : link.a) : null;
      const name = kind === 'cage' ? `SFP ${n}` : `Porta ${n}`;
      cells.push(h('button', {
        class: `dm-port-cell${kind === 'cage' ? ' sfp' : ''}${link ? ` on k-${link.kind}` : ''}`,
        type: 'button',
        title: link ? `${name}: ${other?.name ?? ''}${link.vlan ? ` · VLAN ${link.vlan}` : ''}${link.speed ? ` · ${link.speed}` : ''}` : `${name}: libera`,
        onclick: () => {
          if (link) this.store.select([link.id]);
        },
      }, kind === 'cage' ? `S${n}` : String(n)));
    };
    for (let n = 1; n <= node.ports; n++) cell('rj45', n);
    for (let n = 1; n <= node.sfp; n++) cell('cage', n);
    const total = node.ports + node.sfp;
    const named = node.kind === 'switch' || node.kind === 'router' || node.kind === 'firewall'
      ? 'Gi1/0/12 è la 12; quelle in fibra (Te1/0/1, sfp-sfpplus1) vanno nelle SFP'
      : 'LAN2 è la 2, eth0 la prima';
    return {
      total,
      used: used.size,
      cells: [h('div', { class: 'dm-ports-grid', style: { gridTemplateColumns: `repeat(${Math.min(12, Math.max(4, Math.ceil(total / 2)))}, 1fr)` } }, ...cells),
        h('div', { class: 'dm-hint', title: `La porta di un cavo si conta dal numero in fondo al nome: ${named}.` }, `Il numero in fondo al nome è la porta (${named.split(';')[0]}).`)],
    };
  }

  /**
   * I cavi dell'apparato (un clic li seleziona) e «Collega a…»: un altro apparato scelto da un
   * elenco, senza trascinare (comodo sulle mappe grandi).
   */
  cables(node) {
    if (!node) return [];
    const nodes = new Map(this.store.map.nodes.map((n) => [n.id, n]));
    const links = this.store.map.links.filter((l) => l.a === node.id || l.b === node.id);
    const add = this.store.readonly || this.store.map.nodes.length < 2 ? null : this.button(uiIcons.link, 'Collega a…', null, { title: 'Un cavo verso un altro apparato della mappa, scelto da un elenco' });
    if (add) add.onclick = () => this.connectTo(add, node.id);
    const head = h('div', { class: 'dm-sect-head' }, h('span', {}, 'Cavi'), h('span', { class: 'dm-sect-aside dm-cables-aside' }, links.length ? h('span', {}, String(links.length)) : null, add));
    if (links.length === 0) return add ? [head, h('div', { class: 'dm-hint' }, 'Nessun cavo: «Collega a…», o trascina dal pallino sul bordo dell\'apparato.')] : [];
    const rows = links.map((link) => {
      const mine = link.a === node.id;
      const other = nodes.get(mine ? link.b : link.a);
      const ports = [mine ? link.pa : link.pb, mine ? link.pb : link.pa];
      const detail = [ports[0] || ports[1] ? `${ports[0] || '?'} → ${ports[1] || '?'}` : '', link.speed, link.vlan ? `VLAN ${link.vlan}` : ''].filter(Boolean).join(' · ');
      return h('button', { class: `dm-cable k-${link.kind}`, type: 'button', onclick: () => this.store.select([link.id]) },
        h('span', { class: 'dm-cable-line' }),
        h('span', { class: 'dm-cable-text' }, h('span', { class: 'dm-cable-name' }, other?.name || 'Apparato'), detail ? h('span', { class: 'dm-cable-sub' }, detail) : null));
    });
    return [head, ...rows];
  }

  /**
   * «Collega a…»: gli altri apparati della mappa in un elenco da cercare (nome, tipo, indirizzo);
   * frecce e Invio per sceglierne uno, e il cavo c'e'.
   */
  connectTo(anchor, id) {
    // piu' apparati scelti: «Collega tutti a…», tutti verso quello che si sceglie
    const ids = Array.isArray(id) ? id : [id];
    const me = this.store.node(ids[0]);
    if (!me) return;
    const mine = new Set(ids);
    const others = this.store.map.nodes.filter((n) => !mine.has(n.id))
      .sort((p, q) => (p.name || '').localeCompare(q.name || '', 'it', { sensitivity: 'base' }));
    const field = h('input', { class: 'dm-field', type: 'search', placeholder: 'Cerca: nome, tipo o indirizzo', spellcheck: 'false', autocomplete: 'off', 'aria-label': 'Cerca l\'apparato da collegare' });
    const list = h('div', { class: 'dm-connect-list', role: 'listbox', 'aria-label': 'Apparati' });
    let shown = [];
    let at = 0;
    const pick = (node) => {
      this.actions.popups.close();
      if (ids.length > 1) this.actions.connectMany(ids, node.id);
      else this.actions.connectTo(ids[0], node.id);
    };
    const render = () => {
      const wanted = field.value.trim().toLowerCase();
      shown = others.filter((n) => !wanted || `${n.name} ${n.host} ${KIND[n.kind]?.label ?? ''}`.toLowerCase().includes(wanted)).slice(0, 80);
      at = Math.min(at, Math.max(0, shown.length - 1));
      fill(list, ...(shown.length ? shown.map((n, index) => {
        const kind = KIND[n.kind] ?? KIND.other;
        return h('button', {
          class: `dm-connect-item${index === at ? ' on' : ''}`,
          type: 'button',
          role: 'option',
          'aria-selected': String(index === at),
          'data-id': n.id,
          onclick: () => pick(n),
        }, h('span', { class: 'dm-connect-icon', style: { '--tone': `var(--c-${kind.tone})`, '--tone-soft': `var(--t-${kind.tone}-soft)` } }, icon(kindIcons[n.kind] ?? kindIcons.other, 14, 24)),
        h('span', { class: 'dm-connect-name' }, n.name || kind.label),
        h('span', { class: 'dm-connect-host' }, n.host || kind.label));
      }) : [h('div', { class: 'dm-hint dm-connect-none' }, 'Nessun apparato con questo nome.')]));
      list.querySelector('.on')?.scrollIntoView({ block: 'nearest' });
    };
    field.addEventListener('input', () => {
      at = 0;
      render();
    });
    field.addEventListener('keydown', (event) => {
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        at = Math.max(0, Math.min(shown.length - 1, at + (event.key === 'ArrowDown' ? 1 : -1)));
        render();
      } else if (event.key === 'Enter') {
        if (shown[at]) pick(shown[at]);
      } else if (event.key === 'Escape') {
        this.actions.popups.close();
      } else {
        return;
      }
      event.preventDefault();
    });
    render();
    const title = ids.length > 1 ? `Collega i ${ids.length} apparati a…` : `Collega ${me.name || 'l\'apparato'} a…`;
    const el = h('div', { class: 'dm-pop dm-connect-pop', role: 'dialog', 'aria-label': title }, h('div', { class: 'dm-pop-title' }, title), field, list);
    this.actions.popups.open(el, anchor);
    field.focus({ preventScroll: true });
  }

  // ------------------------------------------------------------------ un cavo

  /**
   * La scheda di un cavo, a gruppi come quella degli apparati: Collegamento (tipo, servizio,
   * velocita'), Capi (per ciascun apparato la porta e il lato: libero o fissato, come su
   * draw.io), VLAN, Percorso e Note; in fondo Elimina.
   */
  linkView(id) {
    const get = () => this.store.find(id);
    const ends = h('div', { class: 'dm-insp-sub' });
    const labelA = h('span', { class: 'dm-flabel' });
    const labelB = h('span', { class: 'dm-flabel' });
    // il nome di un capo porta al suo apparato (lo sceglie e lo mostra)
    const nameA = h('button', { class: 'dm-end-name', type: 'button', title: 'Vai all\'apparato', onclick: () => this.actions.show?.(get()?.a) });
    const nameB = h('button', { class: 'dm-end-name', type: 'button', title: 'Vai all\'apparato', onclick: () => this.actions.show?.(get()?.b) });
    const nodeName = (nodeId) => this.store.node(nodeId)?.name || 'Apparato';
    this.ups.push(() => {
      const link = get();
      if (!link) return;
      ends.textContent = `${nodeName(link.a)} ⟷ ${nodeName(link.b)}`;
      nameA.textContent = nodeName(link.a);
      nameB.textContent = nodeName(link.b);
    });

    const kinds = h('div', { class: 'dm-chips', role: 'radiogroup', 'aria-label': 'Tipo di cavo' });
    for (const cable of CABLES) {
      const chip = h('button', { class: `dm-choice dm-press edit k-${cable.id}`, type: 'button', role: 'radio', onclick: () => this.store.update(id, { kind: cable.id }) },
        h('span', { class: 'dm-choice-line' }), cable.label);
      kinds.append(chip);
      this.ups.push(() => {
        const on = get()?.kind === cable.id;
        chip.classList.toggle('on', on);
        chip.setAttribute('aria-checked', String(on));
      });
    }

    // il servizio di un collegamento VPN: il logo sul collegamento e il colore del logo
    const services = h('div', { class: 'dm-vpns', role: 'radiogroup', 'aria-label': 'Servizio VPN' });
    for (const vpn of [...VPNS, null]) {
      const chip = h('button', {
        class: `dm-vpn dm-press edit${vpn ? '' : ' none'}`,
        type: 'button',
        role: 'radio',
        'data-vpn': vpn?.id ?? '',
        title: vpn ? `${vpn.label} · ${vpn.kind}` : 'Una VPN qualsiasi, senza logo',
        style: vpn ? { '--vpn': `var(--vpn-${vpn.id})` } : null,
        onclick: () => this.store.update(id, { vpn: vpn?.id ?? '' }),
      }, vpn ? logoSvg(vpn, 16) : null, h('span', {}, vpn ? vpn.short ?? vpn.label : 'Altra'));
      services.append(chip);
      this.ups.push(() => {
        const on = (get()?.vpn ?? '') === (vpn?.id ?? '') || (!vpn && !VPNS.some((one) => one.id === get()?.vpn));
        chip.classList.toggle('on', on);
        chip.setAttribute('aria-checked', String(on));
      });
    }
    const servicesRow = this.field('Servizio', services);
    this.ups.push(() => {
      servicesRow.hidden = get()?.kind !== 'vpn';
    });

    const speed = h('select', { class: 'dm-field', 'data-field': 'speed' }, ...SPEEDS.map((value) => h('option', { value }, value || 'Non indicata')));
    speed.addEventListener('change', () => this.store.update(id, { speed: speed.value }));
    this.ups.push(() => {
      const v = get()?.speed ?? '';
      if (speed.value !== v) speed.value = v;
    });

    const swap = h('button', { class: 'dm-tool small dm-press edit', type: 'button', title: 'Scambia i due capi', onclick: () => this.store.swapEnds(id) }, icon(uiIcons.swap, 14));
    // il percorso: automatico, o disegnato a mano trascinando le maniglie dei tratti
    const routeHint = h('div', { class: 'dm-hint' });
    const routeReset = this.button(uiIcons.undo, 'Percorso automatico', () => this.store.update(id, { points: [] }), { title: 'Torna al percorso che sceglie la mappa' });
    const routeRow = h('div', { class: 'dm-route' }, routeHint, routeReset);
    this.ups.push(() => {
      const manual = (get()?.points?.length ?? 0) > 0;
      routeHint.textContent = manual
        ? 'Percorso disegnato a mano: trascina le maniglie dei tratti per sistemarlo.'
        : 'Percorso automatico: trascina le maniglie sui tratti per spostarli.';
      routeReset.hidden = !manual;
    });
    const title = h('div', { class: 'dm-insp-title' }, 'Cavo');
    const portA = this.input(id, 'pa', { placeholder: 'es. Gi1/0/12, eth0, porta 5', mono: true, max: 40 });
    const portB = this.input(id, 'pb', { placeholder: 'es. LAN1', mono: true, max: 40 });
    // un collegamento VPN o Wi-Fi non passa da una presa: ai capi c'e' un'interfaccia (wg0, tailscale0)
    this.ups.push(() => {
      const link = get();
      if (!link) return;
      const wire = link.kind === 'vpn' || link.kind === 'wifi';
      title.textContent = link.kind === 'vpn' ? 'Collegamento VPN' : link.kind === 'wifi' ? 'Collegamento Wi-Fi' : 'Cavo';
      labelA.textContent = wire ? 'Interfaccia' : 'Porta';
      labelB.textContent = wire ? 'Interfaccia' : 'Porta';
      portA.placeholder = link.kind === 'vpn' ? 'es. wg0, tailscale0' : link.kind === 'wifi' ? 'es. wlan0' : 'es. Gi1/0/12, eth0, porta 5';
      portB.placeholder = link.kind === 'vpn' ? 'es. wg0' : link.kind === 'wifi' ? 'es. SSID Ufficio' : 'es. LAN1';
    });
    // i capi: per ciascuno la porta e il lato, libero (quello rivolto all'altro apparato) o fissato
    const SIDE_SAID = { top: 'in alto', right: 'a destra', bottom: 'in basso', left: 'a sinistra' };
    const sideChip = (field) => {
      const chip = h('span', { class: 'dm-side-chip' });
      this.ups.push(() => {
        const side = get()?.[field] ?? '';
        chip.classList.toggle('fixed', !!side);
        fill(chip, side
          ? [h('span', {}, `Fissato ${SIDE_SAID[side]}`), h('button', { class: 'dm-side-free dm-press edit', type: 'button', title: 'Libera il capo: torna sul lato rivolto all\'altro apparato', 'aria-label': 'Libera il capo', onclick: () => this.store.update(id, { [field]: '' }) }, icon(uiIcons.close, 10))]
          : [h('span', {}, 'Lato più vicino')]);
        chip.title = side ? 'Il capo resta su questo lato anche se gli apparati si spostano' : 'Il capo esce dal lato rivolto all\'altro apparato; trascinalo sul bordo di un apparato per fissarlo';
      });
      return chip;
    };
    // la porta si scrive, o si sceglie sul pannello dell'apparato (le libere; le occupate dicono di chi sono)
    const portPick = (end) => {
      const pick = h('button', {
        class: 'dm-tool small dm-press edit dm-port-open',
        type: 'button',
        title: 'Scegli la porta sul pannello dell\'apparato',
        'aria-label': 'Scegli la porta',
        'data-end': end,
        onclick: (event) => this.portGrid(event.currentTarget, id, end),
      }, icon(uiIcons.down, 12));
      this.ups.push(() => {
        const link = get();
        const node = link ? this.store.node(link[end]) : null;
        pick.hidden = !link || !physical(link) || !node || !PORTED.has(node.kind) || !(node.ports || node.sfp);
      });
      return pick;
    };
    const endBlock = (nameEl, field, label, port, end) => h('div', { class: 'dm-end-block' },
      h('div', { class: 'dm-end-head' }, nameEl, sideChip(field)),
      this.field(label, h('div', { class: 'dm-port-pick' }, port, portPick(end))));
    const freeAll = this.button(uiIcons.undo, 'Capi liberi', () => this.store.update(id, { sa: '', sb: '' }), { title: 'Tutti e due i capi tornano sul lato rivolto all\'altro apparato' });
    this.ups.push(() => {
      const link = get();
      freeAll.hidden = !link?.sa && !link?.sb;
    });

    return [
      this.head(h('div', { class: 'dm-insp-title-row' }, title, swap), ends, h('span', { class: 'dm-insp-tile line' }, icon(uiIcons.link, 18))),
      this.section('Collegamento', null,
        this.field('Tipo', kinds),
        servicesRow,
        this.field('Velocità', speed)),
      this.section('Capi', freeAll,
        endBlock(nameA, 'sa', labelA, portA, 'a'),
        endBlock(nameB, 'sb', labelB, portB, 'b')),
      this.section('VLAN', null, vlanPicker(this.store, this.actions.popups, id, this.input(id, 'vlan', { placeholder: '10, oppure 10,20,30-35, oppure trunk', mono: true, max: 120 }), this.ups)),
      this.section('Percorso', null, routeRow),
      this.section('Note', null, this.notes(id, true)),
      this.buttons(this.button(uiIcons.trash, 'Elimina il cavo', () => this.actions.remove(), { danger: true })),
    ];
  }

  /**
   * Il pannello di un capo del cavo, in un popup: le porte dell'apparato come nella sua scheda.
   * Una libera si sceglie con un clic e il cavo la occupa (col nome nello stile dell'apparato);
   * le occupate da un altro cavo non si scelgono e dicono dove vanno; quella del cavo e' accesa.
   */
  portGrid(anchor, linkId, end) {
    const map = this.store.map;
    const link = this.store.find(linkId);
    const node = link ? this.store.node(link[end]) : null;
    if (!node) return;
    const zero = zeroBased(map).get(node.id);
    const mine = portOf(node, end === 'a' ? link.pa : link.pb, zero);
    const nodes = new Map(map.nodes.map((one) => [one.id, one]));
    const cells = [];
    const cell = (kind, n) => {
      const taken = linkAtPort(map, node.id, kind, n);
      const other = taken && taken.link.id !== linkId ? taken.link : null;
      const here = !!mine && mine.kind === kind && mine.n === n;
      const far = other ? nodes.get(other.a === node.id ? other.b : other.a) : null;
      const name = kind === 'cage' ? `SFP ${n}` : `Porta ${n}`;
      cells.push(h('button', {
        class: `dm-port-cell${kind === 'cage' ? ' sfp' : ''}${other ? ` on taken k-${other.kind}` : ''}${here ? ' here' : ''}`,
        type: 'button',
        disabled: !!other,
        'data-kind': kind,
        'data-port': String(n),
        title: other ? `${name}: già collegata a ${far?.name || 'un apparato'}` : here ? `${name}: questo cavo` : `${name}: libera`,
        onclick: () => {
          this.actions.popups.close();
          this.store.update(linkId, { [end === 'a' ? 'pa' : 'pb']: portLabel(map, node, kind, n) });
        },
      }, kind === 'cage' ? `S${n}` : String(n)));
    };
    for (let n = 1; n <= node.ports; n++) cell('rj45', n);
    for (let n = 1; n <= node.sfp; n++) cell('cage', n);
    const total = node.ports + node.sfp;
    const free = cells.filter((one) => !one.disabled).length;
    const el = h('div', { class: 'dm-pop dm-port-pop', role: 'dialog', 'aria-label': `Porte di ${node.name || 'apparato'}` },
      h('div', { class: 'dm-pop-title' }, `Porta su ${node.name || 'apparato'}`, h('span', { class: 'dm-pop-sub' }, `${free} libere su ${total}`)),
      h('div', { class: 'dm-ports-grid', style: { gridTemplateColumns: `repeat(${Math.min(12, Math.max(4, Math.ceil(total / 2)))}, 1fr)` } }, ...cells));
    this.actions.popups.open(el, anchor);
    (el.querySelector('.dm-port-cell.here') ?? el.querySelector('.dm-port-cell:not(:disabled)'))?.focus({ preventScroll: true });
  }

  // ------------------------------------------------------------------ una zona

  zoneView(id) {
    const get = () => this.store.find(id);
    const tile = h('span', { class: 'dm-insp-tile zone' }, icon(uiIcons.zone, 18));
    this.ups.push(() => {
      const zone = get();
      if (zone) tile.style.setProperty('--tone', `var(--c-${zone.tone})`);
    });
    const name = this.input(id, 'name', { placeholder: 'Nome della zona', big: true, max: 60 });
    const cidr = this.input(id, 'cidr', { placeholder: '192.168.1.0/24', mono: true, max: 64 });
    const cidrHint = h('div', { class: 'dm-hint' });
    this.ups.push(() => {
      const zone = get();
      const net = parseCidr(zone?.cidr);
      cidrHint.textContent = !zone?.cidr ? 'La sottorete: chi la scansione trova lì dentro finisce in questa zona.'
        : net ? `${net.usable.toLocaleString('it-IT')} indirizzi utili.` : 'Si scrive come 192.168.1.0/24.';
    });

    const tones = h('div', { class: 'dm-tones', role: 'radiogroup', 'aria-label': 'Colore' });
    for (const tone of TONES) {
      const dot = h('button', { class: 'dm-tone dm-press edit', type: 'button', role: 'radio', title: TONE_NAMES[tone], style: { '--tone': `var(--c-${tone})` }, onclick: () => this.store.update(id, { tone }) });
      tones.append(dot);
      this.ups.push(() => {
        const on = get()?.tone === tone;
        dot.classList.toggle('on', on);
        dot.setAttribute('aria-checked', String(on));
      });
    }

    const members = h('div', { class: 'dm-members' });
    this.ups.push(() => {
      const zone = get();
      if (!zone) return;
      const inside = membersOf(this.store.map, zone);
      const net = parseCidr(zone.cidr);
      const placed = this.store.placedHosts();
      const waiting = net ? this.store.hosts.filter((host) => {
        const ip = isIpv4(host.ip) ? host.ip : host.key;
        return inCidr(ip, net) && !placed.has(hostKey(host.key || host.ip));
      }) : [];
      fill(members, 
        h('span', {}, inside.length === 1 ? '1 apparato nella zona' : `${inside.length} apparati nella zona`),
        h('span', { class: 'dm-spacer' }),
        inside.length ? h('button', { class: 'dm-link-button', type: 'button', onclick: () => this.store.select(inside.map((n) => n.id)) }, 'Seleziona') : null,
        waiting.length && !this.store.readonly ? h('button', { class: 'dm-link-button', type: 'button', title: 'Gli host della scansione in questa rete che non sono ancora sulla mappa', onclick: () => this.actions.addHosts(waiting) }, `+${waiting.length} dalla rete`) : null);
    });

    // la sottorete si analizza da qui: gli host trovati arrivano nel «+N dalla rete» qui sotto
    const scan = this.button(uiIcons.pulse, 'Analizza la rete', () => {
      const zone = get();
      if (zone?.cidr) this.actions.scan?.(zone.cidr.trim());
    }, { title: 'Cerca gli host di questa sottorete, come Analizza intervallo nella pagina Rete' });
    this.ups.push(() => {
      const net = parseCidr(get()?.cidr);
      scan.hidden = !net || net.prefix < 16 || this.store.readonly;
    });
    const network = this.section('Rete', null,
      this.field('Sottorete', cidr, h('div', { class: 'dm-subnet-below' }, cidrHint, scan)),
      this.field('VLAN', vlanPicker(this.store, this.actions.popups, id, this.input(id, 'vlan', { placeholder: 'es. 10', mono: true, max: 60 }), this.ups, { single: true })));
    const notes = this.section('Note', null, this.notes(id, true));
    this.ups.push(() => {
      const zone = get();
      network.classList.toggle('blank', !zone?.cidr && !zone?.vlan);
      notes.classList.toggle('blank', !zone?.notes);
    });

    return [
      this.head(name, h('div', { class: 'dm-insp-sub' }, 'Zona'), tile),
      network,
      this.section('Aspetto', null, this.field('Colore', tones)),
      this.section('Apparati', null, members),
      notes,
      this.buttons(this.button(uiIcons.trash, 'Elimina la zona', () => this.actions.remove(), { danger: true, title: 'Gli apparati restano dove sono' })),
    ];
  }

  // ------------------------------------------------------------------ piu' oggetti

  manyView(ids) {
    const nodes = ids.filter((id) => this.store.typeOf(id) === 'node');
    const links = ids.filter((id) => this.store.typeOf(id) === 'link');
    const zones = ids.filter((id) => this.store.typeOf(id) === 'zone');
    const parts = [];
    if (nodes.length) parts.push(nodes.length === 1 ? '1 apparato' : `${nodes.length} apparati`);
    if (links.length) parts.push(links.length === 1 ? '1 cavo' : `${links.length} cavi`);
    if (zones.length) parts.push(zones.length === 1 ? '1 zona' : `${zones.length} zone`);
    const title = h('div', { class: 'dm-insp-title' }, parts.join(', '));
    const out = [this.head(title, h('div', { class: 'dm-insp-sub' }, 'Selezionati'), h('span', { class: 'dm-insp-tile line' }, icon(uiIcons.pointer, 17)))];

    if (nodes.length >= 2 && !this.store.readonly) {
      const align = (path, mode, label) => h('button', { class: 'dm-tool dm-press', type: 'button', title: label, onclick: () => this.actions.align(mode) }, icon(path, 16));
      out.push(this.section('Allinea', null, h('div', { class: 'dm-tool-row' },
        align(uiIcons.alignLeft, 'left', 'A sinistra'), align(uiIcons.alignCenter, 'center', 'Al centro'), align(uiIcons.alignRight, 'right', 'A destra'),
        h('span', { class: 'dm-tool-gap' }),
        align(uiIcons.alignTop, 'top', 'In alto'), align(uiIcons.alignMiddle, 'middle', 'A metà'), align(uiIcons.alignBottom, 'bottom', 'In basso'))));
    }
    if (nodes.length >= 3 && !this.store.readonly) {
      out.push(this.section('Distribuisci', null, h('div', { class: 'dm-tool-row' },
        h('button', { class: 'dm-tool dm-press', type: 'button', title: 'Stessa distanza in orizzontale', onclick: () => this.actions.spread('x') }, icon(uiIcons.spreadH, 16)),
        h('button', { class: 'dm-tool dm-press', type: 'button', title: 'Stessa distanza in verticale', onclick: () => this.actions.spread('y') }, icon(uiIcons.spreadV, 16)))));
    }
    const actions = [];
    if (nodes.length === 2) actions.push(this.button(uiIcons.link, 'Collega', () => this.actions.connectSelected(), { primary: true }));
    if (nodes.length >= 2 && !this.store.readonly) {
      // tutti verso uno (uno switch): i cavi sulle sue porte libere, in ordine, un passo di Annulla
      const all = this.button(uiIcons.link, 'Collega tutti a…', null, { title: 'Un cavo da ognuno degli apparati scelti verso un altro, scelto da un elenco' });
      all.onclick = () => this.connectTo(all, nodes);
      actions.push(all);
    }
    if (nodes.length >= 1) actions.push(this.button(uiIcons.zone, 'Raggruppa in una zona', () => this.actions.zoneAround(), { title: 'Una zona attorno agli apparati selezionati' }));
    if (nodes.length >= 2) actions.push(this.button(uiIcons.layout, 'Disponi', () => this.actions.arrange(), { title: 'Mette in ordine solo gli apparati selezionati' }));
    actions.push(this.button(uiIcons.trash, 'Elimina', () => this.actions.remove(), { danger: true }));
    out.push(this.buttons(...actions));
    return out;
  }
}
