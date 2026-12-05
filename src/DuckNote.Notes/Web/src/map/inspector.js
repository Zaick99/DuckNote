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
  linkAtPort, portLabel, kindFromScan, nameFromScan, publicUrl, BANDS,
} from './model.js';
import { show, hide } from '../common/motion.js';
import { vlanPicker } from './vlans.js';
import { kindPicker } from './picker.js';
import { PLATFORMS, OSES, OS_KINDS, brandSvg, osFromScan, platformFromScan } from './brands.js';
import { SNMP_KINDS, trafficText, modelText } from './snmp.js';

const TONE_NAMES = { Blue: 'Blu', Teal: 'Verde acqua', Green: 'Verde', Yellow: 'Giallo', Purple: 'Viola', Pink: 'Rosa', Red: 'Rosso', Gray: 'Grigio' };
/** Un MAC scritto in uno dei modi soliti (00:11:22:aa:bb:cc, 00-11-…, 0011.22aa.bbcc, tutto attaccato). */
const MAC = /^\s*(?:[0-9a-f]{2}([:-]?)[0-9a-f]{2}(?:\1[0-9a-f]{2}){4}|[0-9a-f]{4}\.[0-9a-f]{4}\.[0-9a-f]{4})\s*$/i;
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

/** La riga di stato della sezione SNMP: spento, in lettura, letto (quando, quanto) o perche' no. */
function snmpLine(node, view) {
  if (!node.snmp) {
    return node.host
      ? 'Acceso, DuckNote legge modello, porte, vicini (LLDP e CDP), tabella MAC, VLAN e traffico ogni due minuti, con la community o l\'utente v3 delle Impostazioni.'
      : 'Serve l\'indirizzo dell\'apparato.';
  }
  if (!node.host) return 'Serve l\'indirizzo dell\'apparato.';
  const report = view?.report ?? null;
  if (!report) return view?.busy ? 'Lettura in corso…' : 'In attesa della prima lettura.';
  if (!report.ok) return view?.busy ? 'Lettura in corso…' : report.error || 'Nessuna risposta SNMP.';
  const when = new Date(report.seenAt ?? Date.now()).toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
  const macs = [...report.macs.values()].reduce((sum, list) => sum + list.length, 0);
  const model = modelText(report.vendor, report.model);
  const parts = [
    report.name || report.address,
    model,
    `letto alle ${when}${report.version === 'v3' ? ' (SNMPv3)' : ''}`,
    report.ports?.length ? `${report.ports.length} ${report.ports.length === 1 ? 'porta' : 'porte'}` : '',
    `${report.interfaces.length} ${report.interfaces.length === 1 ? 'interfaccia' : 'interfacce'}`,
    `${report.neighbors.length} ${report.neighbors.length === 1 ? 'vicino' : 'vicini'}`,
    `${macs} MAC`,
  ];
  return `${parts.filter(Boolean).join(' · ')}${view?.busy ? ' · lettura in corso…' : ''}`;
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

  /** Nascondi (con quello che ha sotto) o Rimetti sulla mappa: si scrive nella mappa, in modifica. */
  hideButton(id) {
    const button = this.button(uiIcons.eyeOff, 'Nascondi', () => {
      const node = this.store.find(id);
      if (node) this.actions.hide?.([id], !node.hide);
    }, { title: 'Toglie dalla mappa l\'apparato e quello che ha sotto; si rivede da «Mostra i nascosti»' });
    this.ups.push(() => {
      const hidden = !!this.store.find(id)?.hide;
      button.lastChild.textContent = hidden ? 'Rimetti' : 'Nascondi';
      button.title = hidden ? 'Rimette l\'apparato sulla mappa, con quello che ha sotto' : 'Toglie dalla mappa l\'apparato e quello che ha sotto; si rivede da «Mostra i nascosti»';
    });
    return button;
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
    // accendere da lontano (Wake-on-LAN): per un apparato col MAC che non risponde
    const wake = h('button', {
      class: 'dm-tool small dm-press keep dm-wake',
      type: 'button',
      title: 'Accendi (Wake-on-LAN): manda il pacchetto di accensione al MAC. L\'apparato deve averlo attivo',
      'aria-label': 'Accendi con Wake-on-LAN',
      onclick: () => this.actions.wake?.(get()),
    }, icon(uiIcons.power, 13));
    this.ups.push(() => {
      const node = get();
      wake.hidden = !node || !MAC.test(node.mac ?? '') || this.store.stateOf(node) === 'up';
    });
    const network = this.section('Rete', null,
      this.field('Indirizzo', host, status),
      doorsRow,
      this.field('MAC', h('div', { class: 'dm-unit dm-mac' }, this.input(id, 'mac', { placeholder: '00:11:22:33:44:55', mono: true, max: 40 }), wake)),
      offer);

    // SNMP (snmp.js): l'interruttore, com'e' andata l'ultima lettura, le proposte (cavi che mancano,
    // porte da completare, il pannello) e le porte con piu' traffico
    const snmpSwitch = h('button', {
      class: 'dm-switch dm-press edit',
      type: 'button',
      role: 'switch',
      'aria-label': 'Leggi via SNMP',
      title: 'Legge interfacce, vicini (LLDP e CDP), tabella MAC, VLAN e traffico ogni due minuti, con la community o l\'utente SNMPv3 delle Impostazioni',
      onclick: () => {
        const on = !get()?.snmp;
        this.store.update(id, { snmp: on });
        this.store.cut();
        if (on) this.actions.snmpRead?.(id);
      },
    }, h('span', { class: 'dm-switch-knob' }));
    const snmpText = h('div', { class: 'dm-snmp-text' });
    const snmpRead = h('button', {
      class: 'dm-tool small dm-press keep',
      type: 'button',
      title: 'Leggi adesso via SNMP',
      'aria-label': 'Leggi adesso via SNMP',
      onclick: () => this.actions.snmpRead?.(id),
    }, icon(uiIcons.repeat, 13));
    const snmpState = h('div', { class: 'dm-snmp-state' }, snmpText, snmpRead);
    // l'esplorazione a cascata da qui (explore.js): il pulsante, come va, «Rivedi» quando e' finita
    const exploreTitle = 'Legge questo apparato e poi, a cascata, i vicini LLDP e CDP della rete locale (al massimo 64 apparati): si vede cosa manca alla mappa e si sceglie cosa aggiungere';
    const exploreGo = h('button', {
      class: 'dm-button small dm-press',
      type: 'button',
      title: exploreTitle,
      onclick: () => this.actions.snmpExplore?.(id),
    }, icon(uiIcons.network, 13), h('span', {}, 'Esplora la rete da qui'));
    const exploreText = h('span', { class: 'dm-snmp-explore-text', role: 'status' });
    const exploreSee = h('button', {
      class: 'dm-link-button',
      type: 'button',
      title: 'Quello che l\'esplorazione ha trovato e alla mappa manca',
      'aria-haspopup': 'dialog',
      onclick: (event) => this.actions.exploreReview?.(event.currentTarget),
    }, 'Rivedi');
    const exploreLine = h('div', { class: 'dm-snmp-explore-line' }, h('span', { class: 'dm-explore-spin', 'aria-hidden': 'true' }), exploreText, exploreSee);
    const exploreRow = h('div', { class: 'dm-snmp-explore' }, exploreGo, exploreLine);
    const snmpOffers = h('div', { class: 'dm-snmp-offers' });
    const snmpTop = h('div', { class: 'dm-snmp-top' });
    const snmpSection = this.section('SNMP', snmpSwitch, snmpState, exploreRow, snmpOffers, snmpTop);
    snmpSection.classList.add('dm-snmp');
    this.ups.push(() => {
      const node = get();
      const readonly = this.store.readonly;
      snmpSection.hidden = !node || !SNMP_KINDS.has(node.kind) || (readonly && !node.snmp);
      if (snmpSection.hidden) return;
      snmpSwitch.classList.toggle('on', node.snmp);
      snmpSwitch.setAttribute('aria-checked', String(node.snmp));
      snmpSwitch.disabled = readonly || (!node.host && !node.snmp);
      snmpSection.classList.toggle('blank', !node.snmp);
      const view = node.snmp ? this.actions.snmp?.(id) ?? null : null;
      const report = view?.report ?? null;
      snmpRead.hidden = !node.snmp || !node.host;
      snmpRead.disabled = !!view?.busy;
      snmpState.classList.toggle('bad', !!report && !report.ok && !view?.busy);
      snmpText.textContent = snmpLine(node, view);
      // in modifica, con l'interruttore acceso e l'indirizzo: da qui si esplora (una esplorazione per volta)
      const explore = !readonly && node.snmp && node.host ? this.actions.explore?.(id) ?? null : null;
      exploreRow.hidden = !explore;
      if (explore) {
        exploreRow.classList.toggle('running', explore.state === 'running');
        exploreGo.hidden = explore.state === 'running';
        exploreGo.disabled = explore.state === 'other';
        exploreGo.title = explore.state === 'other' ? 'C\'è già un\'esplorazione in corso, da un altro apparato' : exploreTitle;
        exploreText.textContent = explore.text;
        exploreLine.hidden = !explore.text;
        exploreSee.hidden = explore.state !== 'done';
      }
      // le proposte e le porte si rifanno solo se cambiano: un clic non perde il fuoco per niente
      const offers = readonly ? [] : view?.proposals ?? [];
      const top = report?.ok ? view?.top ?? [] : [];
      const uplink = view?.uplink ?? null;
      const sig = JSON.stringify([readonly, offers.map((one) => [one.key, one.title, one.detail, one.hint]), top.map((one) => [one.index, one.name, one.inBps, one.outBps]), uplink]);
      if (snmpSection.dataset.sig === sig) return;
      snmpSection.dataset.sig = sig;
      fill(snmpOffers, ...(offers.length ? [
        h('div', { class: 'dm-snmp-head' }, h('span', {}, offers.length === 1 ? '1 proposta' : `${offers.length} proposte`),
          offers.length > 1 ? h('button', {
            class: 'dm-link-button',
            type: 'button',
            title: 'Tutte insieme; si annullano con un Annulla solo',
            onclick: () => this.actions.snmpApply?.(id, null),
          }, 'Applica tutte') : null),
        ...offers.map((one) => this.offerRow(id, one)),
      ] : []));
      fill(snmpTop, ...(top.length ? [
        h('div', { class: 'dm-snmp-head' }, h('span', {}, 'Porte con più traffico')),
        // come sui cavi: ↓ verso chi sta sotto. Sulla porta verso chi sta sopra (l'uplink) ↓ e' quello che entra
        ...top.map((one) => {
          const up = one.index === uplink;
          const said = up ? 'verso chi sta sopra sulla mappa: ↓ entra in questo apparato, ↑ esce' : '↓ esce dalla porta verso chi c\'è collegato, ↑ entra';
          return h('div', { class: `dm-snmp-port${up ? ' uplink' : ''}`, title: `${one.descr || one.name}${one.alias ? ` · ${one.alias}` : ''}: ${said}` },
            h('span', { class: 'dm-snmp-port-name' }, one.name || one.descr, one.alias ? h('span', { class: 'dm-snmp-port-alias' }, one.alias) : null),
            h('span', { class: 'dm-snmp-port-rate' }, up ? trafficText(one.inBps, one.outBps) : trafficText(one.outBps, one.inBps)));
        }),
      ] : []));
    });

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

    // di chi e': una delle persone della mappa (si sceglie o si scrive da qui)
    const ownerName = h('span', { class: 'dm-owner-name' });
    const ownerMore = icon(uiIcons.down, 11);
    ownerMore.classList.add('dm-owner-more');
    const ownerButton = h('button', {
      class: 'dm-field dm-owner dm-press edit',
      type: 'button',
      'aria-haspopup': 'listbox',
      onclick: (event) => this.ownerPicker(event.currentTarget, id),
    }, icon(uiIcons.person, 13), ownerName, ownerMore);
    this.ups.push(() => {
      const node = get();
      const person = node?.owner ? (this.store.map.people ?? []).find((one) => one.id === node.owner) : null;
      ownerName.textContent = person ? person.name : 'Nessuno';
      ownerButton.classList.toggle('empty', !person);
      ownerButton.title = person ? `Di ${person.name}: cambia o togli` : 'Di nessuno: scegli una persona, o scrivine una nuova';
    });

    const device = this.section('Apparato', null,
      this.field('Di chi', ownerButton),
      this.field('Modello', this.input(id, 'model', { placeholder: 'Marca e modello' })),
      this.field('Posizione', this.input(id, 'place', { placeholder: 'es. sala server, rack 1, U12' })),
      this.field('Seriale', this.input(id, 'serial', { placeholder: 'Numero di serie', mono: true, max: 80 })),
      this.field('Firmware', this.input(id, 'firmware', { placeholder: 'Versione', mono: true, max: 80 })));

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
      device.classList.toggle('blank', !node.model && !node.place && !node.owner && !node.serial && !node.firmware);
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

    // quello che ha sotto (nell'albero di Disponi): in una bolla o sulla mappa; anche in sola vista
    const belowText = h('span', { class: 'dm-offer-text' });
    const belowButton = h('button', { class: 'dm-button small dm-press keep', type: 'button', title: 'Anche col clic centrale sull\'apparato', onclick: () => {
      const state = this.actions.below?.(id);
      if (state) this.actions.fold?.(id, !state.folded);
    } }, h('span', {}));
    const below = h('div', { class: 'dm-offer dm-below' }, icon(uiIcons.group, 13), belowText, belowButton);
    this.ups.push(() => {
      const state = this.actions.below?.(id);
      below.hidden = !state || state.count === 0;
      if (!state || state.count === 0) return;
      belowText.textContent = `${state.count === 1 ? '1 apparato' : `${state.count} apparati`} sotto${state.folded ? ', in una bolla' : ''}`;
      belowButton.lastChild.textContent = state.folded ? 'Espandi' : 'Comprimi';
    });

    // gli avvisi (warnings.js): il motivo e cosa fare; in modifica si ignorano, uno per uno
    const alertsList = h('div', { class: 'dm-alerts' });
    const alertsCount = h('span', { class: 'dm-alerts-count' });
    const alerts = this.section('Avvisi', alertsCount, alertsList);
    alerts.classList.add('dm-alerts-sect');
    this.ups.push(() => {
      const readonly = this.store.readonly;
      const list = (get() ? this.actions.warnings?.(id) ?? [] : []).filter((one) => !one.muted || !readonly);
      const live = list.filter((one) => !one.muted);
      alerts.hidden = list.length === 0;
      alerts.classList.toggle('red', live.some((one) => one.level === 'red'));
      alertsCount.textContent = live.length ? String(live.length) : '';
      // si rifa' solo se cambia qualcosa: un clic su «Ignora» non perde il fuoco per niente
      const sig = JSON.stringify([readonly, list.map((one) => [one.rule, one.level, one.title, one.muted, one.action?.label ?? ''])]);
      if (alertsList.dataset.sig === sig) return;
      alertsList.dataset.sig = sig;
      fill(alertsList, ...list.map((one) => this.alertRow(id, one, readonly)));
    });

    return [
      this.head(h('div', { class: 'dm-insp-name' }, name, kindButton), null, tile),
      alerts,
      network,
      exposeSection,
      snmpSection,
      lineSection,
      platformSection,
      osSection,
      device,
      powerSection,
      portSection,
      cables,
      below,
      notes,
      this.buttons(
        this.button(uiIcons.bell, 'Promemoria', () => this.actions.remind(get()), { keep: true, title: 'Una voce nel calendario legata a questo apparato (una scadenza, un intervento)' }),
        this.button(uiIcons.duplicate, 'Duplica', () => this.actions.duplicate(), { title: `Duplica (${shortcut('D')})` }),
        this.hideButton(id),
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

  /**
   * «Di chi»: le persone della mappa da cercare, «Nessuno» e, scritto un nome che non c'e',
   * «Aggiungi …» che la crea e le da' l'apparato.
   */
  /** Un avviso nella scheda: il segno, il motivo, cosa fare; in modifica l'azione e «Ignora». */
  alertRow(id, warning, readonly) {
    const mute = readonly ? null : h('button', {
      class: 'dm-link-button dm-alert-mute',
      type: 'button',
      title: warning.muted ? 'Torna a contare questo avviso' : 'Non conta più per questo apparato: niente segno sulla scheda (qui resta, sbiadito)',
      onclick: () => this.mute(id, warning.rule, !warning.muted),
    }, warning.muted ? 'Riattiva' : 'Ignora');
    const action = !readonly && warning.action && !warning.muted ? h('div', { class: 'dm-alert-tools' }, h('button', {
      class: 'dm-button small dm-press',
      type: 'button',
      title: 'Aggiorna la scheda; si annulla con Annulla',
      onclick: () => {
        this.store.update(id, warning.action.patch);
        this.store.cut();
      },
    }, h('span', {}, warning.action.label))) : null;
    return h('div', { class: `dm-alert ${warning.level}${warning.muted ? ' muted' : ''}`, 'data-rule': warning.rule },
      h('span', { class: 'dm-alert-icon' }, icon(uiIcons.warn, 14)),
      h('div', { class: 'dm-alert-text' },
        h('div', { class: 'dm-alert-line' },
          h('div', { class: 'dm-alert-title' }, warning.title, warning.muted ? h('span', { class: 'dm-alert-muted' }, ' · ignorato') : null),
          mute),
        h('div', { class: 'dm-alert-hint' }, warning.hint),
        action));
  }

  /** Una proposta SNMP: cosa, dove e da dove si sa, col pulsante che la applica (si annulla con Annulla). */
  offerRow(id, offer) {
    const label = offer.kind === 'link' ? 'Collega' : offer.kind === 'panel' ? 'Usa' : offer.kind === 'vlans' ? 'Aggiungi' : 'Completa';
    const glyph = { panel: uiIcons.table, card: uiIcons.pen, vlans: uiIcons.network, vlan: uiIcons.network }[offer.kind] ?? uiIcons.link;
    return h('div', { class: `dm-snmp-offer ${offer.kind}`, 'data-key': offer.key },
      h('span', { class: 'dm-snmp-offer-icon' }, icon(glyph, 13)),
      h('div', { class: 'dm-snmp-offer-text' },
        h('div', { class: 'dm-snmp-offer-title' }, offer.title),
        h('div', { class: 'dm-snmp-offer-detail' }, offer.detail),
        offer.hint ? h('div', { class: 'dm-snmp-offer-hint' }, offer.hint) : null),
      h('button', {
        class: 'dm-button small dm-press',
        type: 'button',
        title: 'Si annulla con Annulla',
        onclick: () => this.actions.snmpApply?.(id, [offer]),
      }, h('span', {}, label)));
  }

  /** Ignora (o torna a contare) un avviso di un apparato: resta scritto nella mappa. */
  mute(id, rule, on) {
    const node = this.store.find(id);
    if (!node || this.store.readonly) return;
    const mute = new Set(node.mute ?? []);
    if (on) mute.add(rule);
    else mute.delete(rule);
    this.store.update(id, { mute: [...mute] }, `${id}:mute:${rule}`);
    this.store.cut();
  }

  ownerPicker(anchor, id) {
    if (this.store.readonly) return;
    const field = h('input', { class: 'dm-field', type: 'search', placeholder: 'Cerca o scrivi un nome', spellcheck: 'false', autocomplete: 'off', maxlength: 40, 'aria-label': 'Di chi è', 'data-field': 'owner-search' });
    const list = h('div', { class: 'dm-connect-list', role: 'listbox', 'aria-label': 'Persone' });
    let shown = [];
    let at = 0;
    const choose = (choice) => {
      this.actions.popups.close();
      let owner = choice.id;
      if (choice.add) owner = this.actions.addPerson?.(choice.add)?.id ?? '';
      this.store.update(id, { owner });
      this.store.cut();
    };
    const render = () => {
      const typed = field.value.trim();
      const wanted = typed.toLowerCase();
      const people = (this.store.map.people ?? []).filter((one) => !wanted || one.name.toLowerCase().includes(wanted));
      const exact = (this.store.map.people ?? []).some((one) => one.name.toLowerCase() === wanted);
      // prima le persone che corrispondono (Invio sceglie la prima), poi «Aggiungi» per un nome nuovo
      shown = [
        ...people.map((one) => ({ id: one.id, label: one.name, icon: uiIcons.person })),
        ...(typed && !exact ? [{ add: typed, label: `Aggiungi «${typed}»`, icon: uiIcons.add }] : []),
        ...(wanted ? [] : [{ id: '', label: 'Nessuno', icon: uiIcons.close }]),
      ];
      at = Math.min(at, Math.max(0, shown.length - 1));
      const current = this.store.find(id)?.owner ?? '';
      fill(list, ...shown.map((choice, index) => h('button', {
        class: `dm-connect-item${index === at ? ' on' : ''}${!choice.add && choice.id === current ? ' current' : ''}`,
        type: 'button',
        role: 'option',
        'aria-selected': String(index === at),
        'data-owner': choice.add ? '+' : choice.id,
        onclick: () => choose(choice),
      }, h('span', { class: 'dm-connect-icon' }, icon(choice.icon, 13)), h('span', { class: 'dm-connect-name' }, choice.label))));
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
        if (shown[at]) choose(shown[at]);
      } else if (event.key === 'Escape') {
        this.actions.popups.close();
      } else {
        return;
      }
      event.preventDefault();
    });
    render();
    const el = h('div', { class: 'dm-pop dm-connect-pop dm-owner-pop', role: 'dialog', 'aria-label': 'Di chi è' }, h('div', { class: 'dm-pop-title' }, 'Di chi è'), field, list);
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

    // un Wi-Fi: la rete (SSID) e la banda, scritte sul collegamento («IOT · 5 GHz»)
    const ssidRow = this.field('Rete', this.input(id, 'ssid', { placeholder: 'es. Ufficio, IOT, Ospiti', max: 32 }));
    const bands = h('div', { class: 'dm-picks', role: 'radiogroup', 'aria-label': 'Banda Wi-Fi' });
    for (const band of ['', ...BANDS]) {
      const pick = h('button', { class: 'dm-pick dm-press edit', type: 'button', role: 'radio', 'data-band': band, title: band ? `${band} GHz` : 'Banda non indicata', onclick: () => this.store.update(id, { band }) }, band ? `${band} GHz` : '–');
      bands.append(pick);
      this.ups.push(() => {
        const on = (get()?.band ?? '') === band;
        pick.classList.toggle('on', on);
        pick.setAttribute('aria-checked', String(on));
      });
    }
    const bandRow = this.field('Banda', bands);
    // un aggregato (LAG, bond): piu' cavi uguali fanno un collegamento solo, «2 × 10G»
    const lags = h('div', { class: 'dm-picks', role: 'radiogroup', 'aria-label': 'Cavi aggregati' });
    for (const count of [1, 2, 4, 8]) {
      const pick = h('button', { class: 'dm-pick dm-press edit', type: 'button', role: 'radio', 'data-lag': String(count), title: count === 1 ? 'Un cavo solo' : `${count} cavi uguali aggregati (LAG, bond)`, onclick: () => this.store.update(id, { lag: count }) }, count === 1 ? '1' : `${count} ×`);
      lags.append(pick);
      this.ups.push(() => {
        const on = (get()?.lag ?? 1) === count;
        pick.classList.toggle('on', on);
        pick.setAttribute('aria-checked', String(on));
      });
    }
    const lagRow = this.field('Cavi', lags);
    this.ups.push(() => {
      const link = get();
      ssidRow.hidden = link?.kind !== 'wifi';
      bandRow.hidden = link?.kind !== 'wifi';
      lagRow.hidden = !link || !physical(link) || link.kind === 'wan';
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
      portB.placeholder = link.kind === 'vpn' ? 'es. wg0' : link.kind === 'wifi' ? 'es. wlan0' : 'es. LAN1';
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
        ssidRow,
        bandRow,
        this.field('Velocità', speed),
        lagRow),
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
