// Il riquadro di una porta col mouse sopra, come in Vantage: il numero e il nome della porta, lo
// stato del collegamento con la velocita', chi c'e' dall'altra parte del cavo e le VLAN (la non
// taggata e le taggate, col nome della zona che le porta). Se l'apparato si legge via SNMP, com'e'
// davvero la porta: accesa, spenta o disattivata e da quando, velocita' e duplex, PoE, errori e
// scarti, e i problemi (o «Nessun problema»). Lo stesso per i cassetti dei dischi di un NAS: il
// disco, lo stato, la temperatura, i dati SMART e i problemi. Sta sotto la presa, allineato a
// destra se la presa e' nella meta' destra del pannello; sparisce appena si preme, si trascina o
// si zooma.

import { h, fill } from '../common/dom.js';
import { mapVlans } from './model.js';
import { PORT_STATES, durationText, mbpsText, wattsText, bytesText, diskProblems, diskOtherProblems, diskHealthText, diskHeat, levelOf } from './snmp.js';
import { L } from '../common/words.js';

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
    this.bay = null;
    const svg = scene.svg;
    svg.addEventListener('pointerover', (event) => this.over(event));
    svg.addEventListener('pointerout', (event) => {
      const at = this.jack ?? this.bay;
      if (at && !at.contains(event.relatedTarget)) this.hide();
    });
    svg.addEventListener('pointerdown', () => this.hide(), true);
    svg.addEventListener('wheel', () => this.hide(), { passive: true });
  }

  over(event) {
    if (event.pointerType === 'touch') return;
    const jack = event.target.closest?.('.dm-jack');
    const bay = jack ? null : event.target.closest?.('.dm-bay');
    if ((!jack && !bay) || (jack && jack === this.jack) || (bay && bay === this.bay)) return;
    if (['dragging', 'panning', 'plugging'].some((name) => this.scene.host.classList.contains(name))) return;
    const node = this.store.find((jack ?? bay).closest('[data-id]')?.dataset.id);
    if (!node) return;
    this.jack = jack;
    this.bay = bay;
    if (jack) this.show(jack, node);
    else this.showBay(bay, node);
  }

  show(jack, node) {
    const kind = jack.dataset.kind;
    const n = Number(jack.dataset.port);
    const key = `${kind}:${n}`;
    const used = this.scene.layout?.ports?.get(node.id)?.get(key) ?? null;
    // la porta letta via SNMP, se l'apparato si legge: com'e' davvero
    const live = this.scene.liveOf?.(node)?.get(key) ?? null;
    const name = `${kind === 'cage' ? 'SFP' : L.T('Porta')} ${n}`;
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
      lines.push(h('span', { class: 'dm-tip-line' }, L.T('Collegata a '), h('b', {}, used.other || L.T('un apparato')), used.otherPort ? h('span', { class: 'dm-tip-port' }, ` · ${used.otherPort}`) : null));
      const names = vlanNames(this.store.map);
      const vlan = (id) => (names.has(id) ? `${id} · ${names.get(id)}` : String(id));
      const text = used.vlans.all ? L.T('Tutte le VLAN (trunk)')
        : `${used.vlans.untagged != null ? L.T`Non taggata VLAN ${vlan(used.vlans.untagged)}` : L.T('Nessuna VLAN non taggata')}${used.vlans.tagged.length ? L.T` · taggate ${used.vlans.tagged.join(', ')}` : ''}`;
      lines.push(h('span', { class: 'dm-tip-line muted' }, text));
    } else {
      lines.push(h('span', { class: 'dm-tip-line muted' }, live?.state === 'up' ? L.T('Collegata, ma sulla mappa non c\'è il cavo') : L.T('Libera')));
    }
    if (live) lines.push(...this.liveLines(live, this.store.snmpOf?.(node)?.errorWindow ?? 0));
    this.place(jack, lines);
  }

  /** Il riquadro sotto la presa (o il cassetto); a destra del pannello si allinea a destra, perche' non esca dalla scheda. */
  place(target, lines) {
    fill(this.el, ...lines);
    this.el.hidden = false;
    const host = this.scene.host.getBoundingClientRect();
    const at = target.getBoundingClientRect();
    const panel = target.parentNode.getBoundingClientRect();
    const right = at.left + at.width / 2 > panel.left + panel.width / 2;
    const width = this.el.offsetWidth;
    let left = right ? at.right - width : at.left;
    left = Math.max(host.left + 6, Math.min(host.right - width - 6, left));
    let top = at.bottom + 6;
    if (top + this.el.offsetHeight > host.bottom - 6) top = at.top - 6 - this.el.offsetHeight;
    this.el.style.transform = `translate(${Math.round(left - host.left)}px, ${Math.round(top - host.top)}px)`;
  }

  /**
   * Le righe della lettura: da quando e' cosi', velocita' e duplex, il PoE, i problemi della
   * porta (snmp.js portProblems) dal piu' grave, o «Nessun problema»; gli errori contati in tutto.
   */
  liveLines(live, window) {
    const { iface } = live;
    const out = [];
    if (live.state === 'absent') return [h('span', { class: 'dm-tip-line' }, L.T('Nessun modulo nella gabbia'))];
    const since = iface.since != null ? L.T` da ${durationText(iface.since)}` : '';
    const said = live.state === 'disabled' ? L.T(' (spenta da chi gestisce l\'apparato)') : '';
    out.push(h('span', { class: 'dm-tip-line' }, `${capital(PORT_STATES[live.state])}${since}${said}`));
    if (live.state === 'up' && (iface.speed || iface.duplex)) {
      // la velocita' in giallo se e' un problema (10 Mbit/s, una porta Gigabit ferma a 100, ...)
      const slow = (live.problems ?? []).some((one) => one.rule === 'port-slow' && one.level !== 'info');
      out.push(h('span', { class: 'dm-tip-line' }, h('span', { class: slow || iface.speed === 10 ? 'warn' : '' }, mbpsText(iface.speed) || L.T('Velocità non detta')),
        iface.duplex ? h('span', { class: iface.duplex === 'half' ? 'warn' : '' }, L.T` · ${iface.duplex} duplex`) : null));
    }
    if (iface.poe === 'on' || iface.poe === 'searching') {
      out.push(h('span', { class: 'dm-tip-line' }, iface.poe === 'on' ? L.T`PoE: dà corrente${iface.poeWatts ? ` (${wattsText(iface.poeWatts)})` : ''}` : L.T('PoE: aspetta un apparato da alimentare')));
    }
    // i problemi, dal piu' grave (errori, PoE, Spanning Tree, velocita', scarti, cadute); il cavo su
    // una porta spenta, l'half duplex e i 10 Mbit/s (detti cosi') li dicono gia' le righe di sopra, colorate
    for (const problem of live.problems ?? []) {
      if (['port-half', 'port-down', 'port-disabled'].includes(problem.rule) || (problem.rule === 'port-slow' && problem.text === L.T('collegata a 10 Mbit/s'))) continue;
      out.push(h('span', { class: `dm-tip-line wrap ${problem.level === 'info' ? 'muted' : problem.level}` }, capital(problem.text)));
    }
    const total = (iface.inErrors ?? 0) + (iface.outErrors ?? 0);
    if (live.errors === 0 && total > 0) {
      out.push(h('span', { class: 'dm-tip-line muted' }, L.T`Nessun errore nuovo (${whole(total)} in tutto)`));
    } else if (live.errors === null && total > 0) {
      out.push(h('span', { class: 'dm-tip-line muted' }, L.T`${whole(total)} errori contati dall'apparato`));
    }
    if (!live.level) out.push(h('span', { class: 'dm-tip-line ok', dataset: { verdict: 'ok' } }, L.T('Nessun problema')));
    return out;
  }

  /**
   * Il riquadro di un cassetto del NAS: il disco (modello, misura, tipo), lo stato, la
   * temperatura, la salute SMART, i settori danneggiati, i tentativi di lettura, la vita residua,
   * e i problemi (snmp.js diskProblems) o «Nessun problema».
   */
  showBay(bay, node) {
    const n = Number(bay.dataset.bay);
    const report = this.store.snmpOf?.(node);
    const disks = report?.ok ? report.disks ?? [] : [];
    const disk = disks.find((one) => one.slot === n) ?? null;
    const lines = [];
    if (!disk || disk.state === 'empty') {
      // vuoto solo se la lettura elenca i dischi (come il cassetto tratteggiato sulla scheda)
      const said = disks.length ? L.T('Nessun disco nell\'alloggiamento')
        : report?.ok ? L.T('La lettura non dice quali dischi ci sono')
          : L.T('Non è letto: accendi la lettura dalla scheda per vedere i dischi');
      lines.push(h('span', { class: 'dm-tip-head' }, L.T`Alloggiamento ${n}`, disks.length ? h('span', { class: 'muted' }, L.T(' · vuoto')) : null));
      lines.push(h('span', { class: 'dm-tip-line muted' }, said));
      this.place(bay, lines);
      return;
    }
    const problems = diskProblems(disk);
    const level = levelOf(problems);
    const STATE = { ok: ['ok', L.T('funziona')], warning: ['warn', L.T('da controllare')], failed: ['crit', L.T('guasto')] };
    const [tone, said] = STATE[disk.state] ?? ['muted', ''];
    lines.push(h('span', { class: 'dm-tip-head' }, L.T`Alloggiamento ${n}`, said ? h('span', { class: tone }, ` · ${said}`) : null));
    lines.push(h('span', { class: 'dm-tip-line' }, h('b', {}, disk.model || disk.name || L.T('Disco'))));
    const kind = { hdd: 'HDD', ssd: 'SSD', nvme: 'NVMe' }[disk.kind] ?? '';
    const role = { spare: L.T('di riserva'), cache: 'cache' }[disk.role] ?? '';
    const size = [disk.bytes ? bytesText(disk.bytes) : '', kind, role].filter(Boolean).join(' · ');
    if (size) lines.push(h('span', { class: 'dm-tip-line muted' }, size));
    if (disk.celsius) lines.push(h('span', { class: `dm-tip-line ${diskHeat(disk)}` }, L.T`Temperatura ${disk.celsius} °C`));
    if (disk.health) lines.push(h('span', { class: `dm-tip-line ${disk.health === 'ok' ? '' : disk.health === 'warning' ? 'warn' : 'crit'}` }, L.T`Salute SMART: ${diskHealthText(disk)}`));
    if (disk.badSectors != null) {
      const fresh = disk.newBadSectors ? ` (${whole(disk.newBadSectors)} ${disk.newBadSectors === 1 ? L.T('nuovo') : L.T('nuovi')})` : '';
      lines.push(h('span', { class: `dm-tip-line ${disk.newBadSectors ? 'crit' : disk.badSectors ? 'warn' : ''}` }, L.T`Settori danneggiati: ${whole(disk.badSectors)}${fresh}`));
    }
    if (disk.retries != null) {
      const fresh = disk.newRetries ? ` (${whole(disk.newRetries)} ${disk.newRetries === 1 ? L.T('nuovo') : L.T('nuovi')})` : '';
      lines.push(h('span', { class: `dm-tip-line ${disk.newRetries ? 'warn' : 'muted'}` }, L.T`Tentativi di lettura: ${whole(disk.retries)}${fresh}`));
    }
    if (disk.life != null) lines.push(h('span', { class: `dm-tip-line ${disk.life <= 5 ? 'crit' : disk.life <= 20 ? 'warn' : ''}` }, L.T`Vita residua: ${disk.life}%`));
    if (disk.detail && !['normal', 'good', 'ready', 'ok'].includes(disk.detail.toLowerCase())) lines.push(h('span', { class: 'dm-tip-line muted' }, L.T`Il NAS dice: ${disk.detail}`));
    // l'intestazione dice gia' se e' guasto o da controllare: sotto gli altri problemi
    const others = diskOtherProblems(problems);
    if (others.length) {
      lines.push(h('span', { class: `dm-tip-line wrap ${levelOf(others)}` }, `${others.length === 1 ? L.T('Un problema') : L.T`${others.length} problemi`}: ${others.map((one) => one.text).join(', ')}`));
    } else if (!level) {
      lines.push(h('span', { class: 'dm-tip-line ok', dataset: { verdict: 'ok' } }, L.T('Nessun problema')));
    }
    this.place(bay, lines);
  }

  hide() {
    this.jack = null;
    this.bay = null;
    this.el.hidden = true;
  }
}
