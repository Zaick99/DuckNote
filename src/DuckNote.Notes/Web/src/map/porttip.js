// Il riquadro di una porta col mouse sopra, come in Vantage: il numero e il nome della porta, lo
// stato del collegamento con la velocita', chi c'e' dall'altra parte del cavo e le VLAN (la non
// taggata e le taggate, col nome della zona che le porta). Se l'apparato si legge via SNMP, com'e'
// davvero la porta: accesa, spenta o disattivata e da quando, velocita' e duplex, gli errori. Sta
// sotto la presa, allineato a destra se la presa e' nella meta' destra del pannello; sparisce
// appena si preme, si trascina o si zooma.

import { h, fill } from '../common/dom.js';
import { mapVlans } from './model.js';
import { PORT_STATES, durationText, errorsText, mbpsText } from './snmp.js';

const capital = (text) => text.charAt(0).toUpperCase() + text.slice(1);
const whole = (n) => String(Math.round(n)).replace(/\B(?=(\d{3})+(?!\d))/g, '.');

/** Il nome di ogni VLAN: quello scelto nella scheda VLAN, o quello della zona che la porta. */
function vlanNames(map) {
  return new Map(mapVlans(map).filter((vlan) => vlan.name).map((vlan) => [vlan.id, vlan.name]));
}

export class PortTip {
  constructor(scene, store) {
    this.scene = scene;
    this.store = store;
    this.el = h('div', { class: 'dm-port-tip', role: 'tooltip', hidden: true });
    scene.host.append(this.el);
    this.jack = null;
    const svg = scene.svg;
    svg.addEventListener('pointerover', (event) => this.over(event));
    svg.addEventListener('pointerout', (event) => {
      if (this.jack && !this.jack.contains(event.relatedTarget)) this.hide();
    });
    svg.addEventListener('pointerdown', () => this.hide(), true);
    svg.addEventListener('wheel', () => this.hide(), { passive: true });
  }

  over(event) {
    if (event.pointerType === 'touch') return;
    const jack = event.target.closest?.('.dm-jack');
    if (!jack || jack === this.jack) return;
    if (['dragging', 'panning', 'plugging'].some((name) => this.scene.host.classList.contains(name))) return;
    const node = this.store.find(jack.closest('[data-id]')?.dataset.id);
    if (!node) return;
    this.jack = jack;
    this.show(jack, node);
  }

  show(jack, node) {
    const kind = jack.dataset.kind;
    const n = Number(jack.dataset.port);
    const key = `${kind}:${n}`;
    const used = this.scene.layout?.ports?.get(node.id)?.get(key) ?? null;
    // la porta letta via SNMP, se l'apparato si legge: com'e' davvero
    const live = this.scene.liveOf?.(node)?.get(key) ?? null;
    const name = `${kind === 'cage' ? 'SFP' : 'Porta'} ${n}`;
    const lines = [];
    let state;
    if (live) {
      const tone = live.state === 'up' ? 'ok' : live.state === 'down' && used ? 'crit' : 'muted';
      state = h('span', { class: tone }, ` · ${PORT_STATES[live.state]}`);
    } else {
      state = used?.link === 'up' ? h('span', { class: 'ok' }, ` · UP${used.speed ? ` · ${used.speed}` : ''}`)
        : used?.link === 'down' ? h('span', { class: 'crit' }, ' · DOWN')
          : used?.speed ? h('span', { class: 'muted' }, ` · ${used.speed}`) : null;
    }
    const label = used?.label || (live ? live.iface.name || live.iface.descr : '');
    lines.push(h('span', { class: 'dm-tip-head' }, name, label ? h('span', { class: 'dm-tip-port' }, ` · ${label}`) : null, state));
    if (used) {
      lines.push(h('span', { class: 'dm-tip-line' }, 'Collegata a ', h('b', {}, used.other || 'un apparato'), used.otherPort ? h('span', { class: 'dm-tip-port' }, ` · ${used.otherPort}`) : null));
      const names = vlanNames(this.store.map);
      const vlan = (id) => (names.has(id) ? `${id} · ${names.get(id)}` : String(id));
      const text = used.vlans.all ? 'Tutte le VLAN (trunk)'
        : `${used.vlans.untagged != null ? `Non taggata VLAN ${vlan(used.vlans.untagged)}` : 'Nessuna VLAN non taggata'}${used.vlans.tagged.length ? ` · taggate ${used.vlans.tagged.join(', ')}` : ''}`;
      lines.push(h('span', { class: 'dm-tip-line muted' }, text));
    } else {
      lines.push(h('span', { class: 'dm-tip-line muted' }, live?.state === 'up' ? 'Collegata, ma sulla mappa non c\'è il cavo' : 'Libera'));
    }
    if (live) lines.push(...this.liveLines(live, this.store.snmpOf?.(node)?.errorWindow ?? 0));
    fill(this.el, ...lines);
    this.el.hidden = false;
    // sotto la presa; a destra del pannello si allinea a destra, perche' non esca dalla scheda
    const host = this.scene.host.getBoundingClientRect();
    const at = jack.getBoundingClientRect();
    const panel = jack.parentNode.getBoundingClientRect();
    const right = at.left + at.width / 2 > panel.left + panel.width / 2;
    const width = this.el.offsetWidth;
    let left = right ? at.right - width : at.left;
    left = Math.max(host.left + 6, Math.min(host.right - width - 6, left));
    let top = at.bottom + 6;
    if (top + this.el.offsetHeight > host.bottom - 6) top = at.top - 6 - this.el.offsetHeight;
    this.el.style.transform = `translate(${Math.round(left - host.left)}px, ${Math.round(top - host.top)}px)`;
  }

  /** Le righe della lettura: da quando e' cosi', velocita' e duplex, gli errori. */
  liveLines(live, window) {
    const { iface } = live;
    const out = [];
    if (live.state === 'absent') return [h('span', { class: 'dm-tip-line' }, 'Nessun modulo nella gabbia')];
    const since = iface.since != null ? ` da ${durationText(iface.since)}` : '';
    const said = live.state === 'disabled' ? ' (spenta da chi gestisce l\'apparato)' : '';
    out.push(h('span', { class: 'dm-tip-line' }, `${capital(PORT_STATES[live.state])}${since}${said}`));
    if (live.state === 'up' && (iface.speed || iface.duplex)) {
      out.push(h('span', { class: 'dm-tip-line' }, mbpsText(iface.speed) || 'Velocità non detta',
        iface.duplex ? h('span', { class: iface.duplex === 'half' ? 'warn' : '' }, ` · ${iface.duplex} duplex`) : null));
    }
    const total = (iface.inErrors ?? 0) + (iface.outErrors ?? 0);
    if (live.errors) {
      out.push(h('span', { class: 'dm-tip-line crit' }, errorsText(live.errors, window)));
    } else if (live.errors === 0 && total > 0) {
      out.push(h('span', { class: 'dm-tip-line muted' }, `Nessun errore nuovo (${whole(total)} in tutto)`));
    } else if (live.errors === null && total > 0) {
      out.push(h('span', { class: 'dm-tip-line muted' }, `${whole(total)} errori contati dall'apparato`));
    }
    return out;
  }

  hide() {
    this.jack = null;
    this.el.hidden = true;
  }
}
