// SNMP sulla mappa. Gli apparati con l'interruttore SNMP acceso si fanno leggere dall'app
// (dm.snmp): interfacce coi contatori, vicini LLDP e CDP, MAC imparati su ogni porta, tabella
// ARP. Da qui vengono le proposte di collegamento (chi sta su quale porta) e il traffico sui cavi,
// visto da chi sta sotto: ↓ verso di lui, ↑ da lui.

import { KINDS, SPEEDS, isIpv4, physical } from './model.js';

/** Gli apparati che si leggono via SNMP: la rete, i server, le stampanti; non i PC o le VM. */
export const SNMP_KINDS = new Set(['firewall', 'router', 'switch', 'ap', 'server', 'nas', 'hypervisor', 'ups', 'printer', 'other']);

/** Ogni quanto si rilegge un apparato mentre la mappa si vede. */
export const SNMP_EVERY = 120_000;

/** Dopo quanto una lettura chiesta e mai tornata si da' per persa (si puo' richiedere). */
export const SNMP_LOST = 100_000;

/** I tipi di interfaccia (IF-MIB ifType) delle prese di rete vere. */
const ETHERNET = new Set([6, 62, 69, 117]);
const WIRELESS = new Set([71]);
const GENERIC = new Set(KINDS.map((kind) => kind.label.toLowerCase()));

// ------------------------------------------------------------------ dati

/** Un MAC scritto in qualunque modo, come «aa:bb:cc:dd:ee:ff»; vuoto se non e' quello di un apparato. */
export function macKey(value) {
  const hex = String(value ?? '').toLowerCase().replace(/[^0-9a-f]/g, '');
  if (hex.length !== 12 || /^0+$/.test(hex) || /^f+$/.test(hex)) return '';
  return hex.match(/../g).join(':');
}

/** La lettura che arriva dall'app, ripulita: niente che non sia del tipo giusto. */
export function normalizeReport(raw) {
  const o = raw && typeof raw === 'object' ? raw : {};
  const text = (value, max = 200) => (typeof value === 'string' ? value.slice(0, max) : '');
  const num = (value) => (typeof value === 'number' && Number.isFinite(value) ? value : null);
  const interfaces = (Array.isArray(o.interfaces) ? o.interfaces : []).slice(0, 2048).map((one) => ({
    index: num(one?.index) ?? 0,
    name: text(one?.name, 80),
    descr: text(one?.descr, 120),
    alias: text(one?.alias, 120),
    type: num(one?.type) ?? 0,
    speed: Math.max(0, num(one?.speed) ?? 0),
    mac: macKey(one?.mac),
    up: one?.up === true,
    inBps: num(one?.inBps),
    outBps: num(one?.outBps),
  })).filter((one) => one.index > 0);
  const neighbors = (Array.isArray(o.neighbors) ? o.neighbors : []).slice(0, 1024).map((one) => ({
    ifIndex: num(one?.ifIndex) ?? 0,
    port: text(one?.port, 80),
    protocol: one?.protocol === 'cdp' ? 'cdp' : 'lldp',
    name: text(one?.name, 80),
    mac: macKey(one?.mac),
    address: isIpv4(one?.address) ? one.address.trim() : '',
    remotePort: text(one?.remotePort, 80),
    description: text(one?.description, 160),
  }));
  const macs = new Map();
  if (o.macs && typeof o.macs === 'object') {
    for (const [index, list] of Object.entries(o.macs)) {
      const n = Number(index);
      if (!Number.isInteger(n) || n <= 0 || !Array.isArray(list)) continue;
      macs.set(n, [...new Set(list.slice(0, 8192).map(macKey).filter(Boolean))]);
    }
  }
  const arp = new Map();
  if (o.arp && typeof o.arp === 'object') {
    for (const [ip, mac] of Object.entries(o.arp)) {
      const key = macKey(mac);
      if (isIpv4(ip) && key) arp.set(ip, key);
    }
  }
  return {
    ok: o.ok === true,
    error: text(o.error, 300),
    address: text(o.address, 64),
    name: text(o.name, 80),
    description: text(o.description, 300),
    location: text(o.location, 120),
    uptime: num(o.uptime),
    version: o.version === 'v1' ? 'v1' : 'v2c',
    window: Math.max(0, num(o.window) ?? 0),
    interfaces,
    neighbors,
    macs,
    arp,
  };
}

// ------------------------------------------------------------------ interfacce

const LONG_NAMES = [
  [/^hundredgig(abit)?e(thernet)?/, 'hu'],
  [/^fortygig(abit)?e(thernet)?/, 'fo'],
  [/^twentyfivegig(abit)?e(thernet)?/, 'twe'],
  [/^tengig(abit)?e(thernet)?/, 'te'],
  [/^gig(abit)?e(thernet)?/, 'gi'],
  [/^fastethernet/, 'fa'],
  [/^ethernet/, 'eth'],
  [/^port-?channel/, 'po'],
];

/** Il nome di una porta in forma corta: «GigabitEthernet1/0/5» e «Gi1/0/5» sono «gi1/0/5». */
export function portCanon(label) {
  let textValue = String(label ?? '').trim().toLowerCase().replace(/\s+/g, '');
  for (const [pattern, short] of LONG_NAMES) {
    if (pattern.test(textValue)) {
      textValue = textValue.replace(pattern, short);
      break;
    }
  }
  return textValue;
}

const SFP_NAME = /^(te|tw|twe|fo|hu|xe|et-|sfp|qsfp)/;

/**
 * L'interfaccia che il nome della porta di un cavo indica: lo stesso nome, la stessa descrizione
 * o alias, lo stesso nome in forma corta; un numero solo (la presa del pannello) va bene se una
 * sola presa di rete finisce con quel numero (prima il rame).
 */
export function interfaceFor(report, label) {
  const wanted = String(label ?? '').trim();
  if (!wanted || !report?.interfaces?.length) return null;
  const lower = wanted.toLowerCase();
  const exact = report.interfaces.find((one) => [one.name, one.descr, one.alias].some((value) => value && value.toLowerCase() === lower));
  if (exact) return exact;
  const canon = portCanon(wanted);
  const same = report.interfaces.find((one) => portCanon(one.name) === canon || portCanon(one.descr) === canon);
  if (same) return same;
  if (!/^\d{1,3}$/.test(wanted)) return null;
  const n = Number(wanted);
  const ending = report.interfaces.filter((one) => ETHERNET.has(one.type) && Number(/(\d+)\s*$/.exec(one.name || one.descr)?.[1]) === n);
  if (ending.length === 1) return ending[0];
  const copper = ending.filter((one) => !SFP_NAME.test(portCanon(one.name)));
  return copper.length === 1 ? copper[0] : null;
}

/** Il nome da scrivere sul cavo per un'interfaccia: il nome corto (ifName), o la descrizione. */
const labelOf = (iface) => iface?.name || iface?.descr || '';

/** La velocita' di un'interfaccia come quelle dei cavi («1G», «10G»); vuota se non e' una di quelle. */
export function speedOf(iface) {
  const mbps = iface?.speed ?? 0;
  if (!mbps || !iface?.up) return '';
  const textValue = mbps >= 1000 ? `${mbps / 1000}G` : `${mbps}M`;
  return SPEEDS.includes(textValue) ? textValue : '';
}

const SPEED_MBPS = { '10M': 10, '100M': 100, '1G': 1000, '2.5G': 2500, '5G': 5000, '10G': 10000, '25G': 25000, '40G': 40000, '100G': 100000 };

// ------------------------------------------------------------------ chi c'e' sulle porte

/** Il nome breve per confrontare: minuscolo, senza dominio e senza il seriale fra parentesi dei CDP. */
const shortName = (value) => {
  const name = String(value ?? '').trim().toLowerCase().replace(/\(.*\)\s*$/, '').split('.')[0].trim();
  return name.length >= 3 && !GENERIC.has(name) && !isIpv4(value) ? name : '';
};

/**
 * Gli apparati della mappa per indirizzo, nome e MAC (con i MAC delle tabelle ARP lette): un
 * valore che indica due apparati diversi non indica nessuno.
 */
function nodeIndex(map, hostOf, reports) {
  const byIp = new Map();
  const byName = new Map();
  const byMac = new Map();
  const add = (index, key, node) => {
    if (!key) return;
    const had = index.get(key);
    index.set(key, had === undefined || had === node ? node : null);
  };
  const arp = new Map();
  for (const report of reports) for (const [ip, mac] of report.arp) if (!arp.has(ip)) arp.set(ip, mac);
  for (const node of map.nodes) {
    if (node.kind === 'internet') continue;
    const host = hostOf(node);
    const ips = [...new Set([node.host, host?.ip].map((ip) => String(ip ?? '').trim()).filter(isIpv4))];
    for (const ip of ips) add(byIp, ip, node);
    for (const name of new Set([node.name, isIpv4(node.host) ? '' : node.host, host?.name].map(shortName))) add(byName, name, node);
    for (const mac of new Set([node.mac, host?.mac, ...ips.map((ip) => arp.get(ip))].map(macKey))) add(byMac, mac, node);
  }
  return { byIp, byName, byMac };
}

const found = (index, key) => (key ? index.get(key) ?? null : null);

function neighborNode(neighbor, index) {
  return found(index.byIp, neighbor.address) || found(index.byMac, neighbor.mac) || found(index.byName, shortName(neighbor.name));
}

/** Gli apparati sopra a uno, nell'albero della mappa (dal genitore in su). */
function ancestors(tree, id) {
  const out = [];
  for (let at = tree?.parent?.get(id); at && !out.includes(at); at = tree.parent.get(at)) out.push(at);
  return out;
}

/**
 * Chi sta dietro a una porta con piu' MAC: quello, fra gli apparati riconosciuti, che sta sopra a
 * tutti gli altri sulla mappa (un router dietro all'uplink, un access point coi suoi client); o il
 * loro antenato comune se non puo' comparire nelle tabelle (uno switch senza indirizzo ne' MAC).
 * null se non si capisce.
 */
function headOf(tree, ids, self, managed) {
  if (ids.length === 1) return ids[0];
  const heads = ids.filter((id) => ids.every((other) => other === id || ancestors(tree, other).includes(id)));
  if (heads.length === 1) return heads[0];
  const paths = ids.map((id) => ancestors(tree, id));
  const common = paths[0].find((id) => paths.every((path) => path.includes(id)));
  if (!common || common === self || managed.has(common) || ancestors(tree, self).includes(common)) return null;
  return common;
}

/**
 * Per un apparato letto via SNMP: gli apparati della mappa che stanno sulle sue porte, ciascuno
 * con le porte (interfacce) da cui lo si vede, la porta dall'altra parte (se un vicino la dice)
 * e da dove si sa (lldp, cdp, mac). Prima i vicini LLDP/CDP; i MAC solo sulle porte senza vicini
 * riconosciuti.
 */
export function attachedTo(map, node, report, { hostOf, tree, reports = [report] }) {
  const result = new Map();
  if (!report?.ok) return result;
  const index = nodeIndex(map, hostOf, reports);
  const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
  const add = (other, iface, label, remote, via) => {
    let entry = result.get(other.id);
    if (!entry) result.set(other.id, (entry = { other, ports: [], remote: '', via }));
    // un vicino che si presenta conta piu' di un MAC visto passare
    if (via !== 'mac' && entry.via === 'mac') Object.assign(entry, { ports: [], remote: '', via });
    if (via === 'mac' && entry.via !== 'mac') return;
    if (label && !entry.ports.some((port) => port.label === label)) entry.ports.push({ iface, label });
    if (!entry.remote && remote) entry.remote = remote;
  };

  const known = new Set();
  for (const neighbor of report.neighbors) {
    const other = neighborNode(neighbor, index);
    if (!other || other.id === node.id) continue;
    const iface = byIndex.get(neighbor.ifIndex) ?? interfaceFor(report, neighbor.port);
    if (iface) known.add(iface.index);
    add(other, iface, labelOf(iface) || neighbor.port, neighbor.remotePort, neighbor.protocol);
  }

  const managed = new Set([...index.byMac.values()].filter(Boolean).map((one) => one.id));
  for (const [ifIndex, macs] of report.macs) {
    if (known.has(ifIndex)) continue;
    const ids = [...new Set(macs.map((mac) => found(index.byMac, mac)).filter((one) => one && one.id !== node.id).map((one) => one.id))];
    if (ids.length === 0) continue;
    const head = headOf(tree, ids, node.id, managed);
    const other = head ? map.nodes.find((one) => one.id === head) : null;
    if (!other || other.kind === 'internet') continue;
    const iface = byIndex.get(ifIndex) ?? null;
    add(other, iface, labelOf(iface) || String(ifIndex), '', 'mac');
  }

  for (const entry of result.values()) entry.ports.sort((p, q) => p.label.localeCompare(q.label, 'it', { numeric: true }));
  return result;
}

// ------------------------------------------------------------------ proposte

const VIA = { lldp: 'LLDP', cdp: 'CDP', mac: 'tabella MAC' };
const nameOf = (node) => node?.name || KINDS.find((kind) => kind.id === node?.kind)?.label || 'apparato';

/** Le prese di rete del pannello che le interfacce dicono: rame e SFP (le VLAN, i loopback e gli aggregati no). */
export function panelFrom(report) {
  let copper = 0;
  let sfp = 0;
  for (const one of report?.interfaces ?? []) {
    const canon = portCanon(one.name || one.descr);
    if (!ETHERNET.has(one.type) || /^(vlan|po|lo|mgmt|cpu|br|bond|veth|docker|virbr|tap|tun)/.test(canon)) continue;
    if (SFP_NAME.test(canon) || /sfp|fib(er|re)/i.test(one.descr)) sfp++;
    else copper++;
  }
  return { copper: Math.min(copper, 128), sfp: Math.min(sfp, 16) };
}

/**
 * Le proposte per un apparato letto via SNMP: i cavi che mancano (Collega), le porte e le
 * velocita' che mancano o non tornano sui cavi che ci sono (Completa), il pannello delle porte se
 * non e' ancora scritto. Ognuna: { key, kind, title, detail, hint, apply: { links, patches } }.
 */
export function proposalsFor(map, node, report, context) {
  if (!report?.ok) return [];
  const out = [];
  const tree = context.tree;
  for (const entry of attachedTo(map, node, report, context).values()) {
    const { other, ports, remote, via } = entry;
    if (ports.length === 0) continue;
    const first = ports[0];
    const speed = speedOf(first.iface);
    const between = map.links.filter((link) => (link.a === node.id && link.b === other.id) || (link.a === other.id && link.b === node.id));
    const where = `${ports.map((port) => port.label).join(', ')}${remote ? ` ↔ ${remote}` : ''}`;
    if (between.length === 0) {
      const wifi = WIRELESS.has(first.iface?.type) || /^(wlan|wl\d|ath|wifi|radio|ra\d)/i.test(first.label);
      const kind = wifi ? 'wifi' : context.kindBetween?.(node, other) === 'virt' ? 'virt' : 'eth';
      const extra = { kind, pa: first.label, pb: remote };
      if (speed && kind !== 'virt') extra.speed = speed;
      if (ports.length > 1 && kind === 'eth') extra.lag = Math.min(8, ports.length);
      // sulla mappa sta gia' sotto a un altro: lo si dice (il cavo vecchio lo toglie chi guarda)
      const parent = tree?.parent?.get(other.id);
      const elsewhere = parent && parent !== node.id ? map.nodes.find((one) => one.id === parent) : null;
      out.push({
        key: `link:${other.id}`,
        kind: 'link',
        other: other.id,
        title: `Collega «${nameOf(other)}»`,
        detail: `${where} · ${VIA[via]}`,
        hint: elsewhere ? `Sulla mappa sta sotto «${nameOf(elsewhere)}»` : '',
        apply: { links: [{ a: node.id, b: other.id, extra }], patches: [] },
      });
      continue;
    }

    // il cavo c'e': le porte (la nostra se manca o e' un'altra, la loro se un vicino la dice), la velocita'
    const link = between[0];
    const mine = link.a === node.id ? 'pa' : 'pb';
    const theirs = mine === 'pa' ? 'pb' : 'pa';
    const patch = {};
    const current = link[mine] ? interfaceFor(report, link[mine]) : null;
    if (!link[mine] || (first.iface && current?.index !== first.iface.index)) patch[mine] = first.label;
    if (remote && !link[theirs] && physical(link)) patch[theirs] = remote;
    if (!link.speed && speed && physical(link)) patch.speed = speed;
    if (ports.length > 1 && physical(link) && (link.lag ?? 1) < ports.length) patch.lag = Math.min(8, ports.length);
    if (Object.keys(patch).length === 0) continue;
    const changes = [];
    if (patch[mine]) changes.push(link[mine] ? `${patch[mine]} (era ${link[mine]})` : patch[mine]);
    if (patch[theirs]) changes.push(`${nameOf(other)} ${patch[theirs]}`);
    if (patch.speed) changes.push(patch.speed);
    if (patch.lag) changes.push(`${patch.lag} cavi`);
    out.push({
      key: `ports:${link.id}`,
      kind: 'ports',
      other: other.id,
      link: link.id,
      title: `Cavo con «${nameOf(other)}»`,
      detail: `${changes.join(' · ')} · ${VIA[via]}`,
      hint: '',
      apply: { links: [], patches: [{ id: link.id, patch }] },
    });
  }

  // il pannello: quante prese, se l'apparato non le ha ancora
  if (!node.ports && !node.sfp) {
    const { copper, sfp } = panelFrom(report);
    if (copper + sfp > 0) {
      out.push({
        key: `panel:${node.id}`,
        kind: 'panel',
        other: node.id,
        title: `Pannello: ${copper} ${copper === 1 ? 'porta' : 'porte'}${sfp ? ` e ${sfp} SFP` : ''}`,
        detail: 'Dalle interfacce lette via SNMP',
        hint: '',
        apply: { links: [], patches: [{ id: node.id, patch: { ports: copper, sfp } }] },
      });
    }
  }

  const order = { panel: 0, link: 1, ports: 2 };
  return out.sort((p, q) => order[p.kind] - order[q.kind] || p.title.localeCompare(q.title, 'it', { numeric: true }));
}

// ------------------------------------------------------------------ traffico

/** Una velocita' in bit al secondo, divisa in numero e unita' («12,4» «Mbit/s»). */
export function rateParts(bps) {
  const value = Math.max(0, bps ?? 0);
  const [unit, size] = value >= 1e9 ? ['Gbit/s', 1e9] : value >= 1e6 ? ['Mbit/s', 1e6] : value >= 1e3 ? ['kbit/s', 1e3] : ['bit/s', 1];
  const scaled = value / size;
  const rounded = scaled >= 10 || size === 1 ? Math.round(scaled) : Math.round(scaled * 10) / 10;
  return { value: String(rounded).replace('.', ','), unit };
}

/** «↓ 12 ↑ 1,2 Mbit/s» (un'unita' sola se e' la stessa), «↓ 1,2 Gbit/s ↑ 40 Mbit/s». */
export function trafficText(down, up) {
  const a = rateParts(down);
  const b = rateParts(up);
  if ((down ?? 0) < 1000 && (up ?? 0) >= 1000) return `↓ 0 ↑ ${b.value} ${b.unit}`;
  if ((up ?? 0) < 1000 && (down ?? 0) >= 1000) return `↓ ${a.value} ↑ 0 ${a.unit}`;
  return a.unit === b.unit ? `↓ ${a.value} ↑ ${b.value} ${a.unit}` : `↓ ${a.value} ${a.unit} ↑ ${b.value} ${b.unit}`;
}

/**
 * Il traffico sui cavi, cavo per cavo: { down, up, text, title, level }. Si misura dal capo
 * letto via SNMP, sull'interfaccia della porta scritta sul cavo (o, senza porta, quella da cui
 * si vede l'altro capo); se i capi letti sono due, da quello che sta sopra. ↓ e ↑ sono visti da
 * chi sta sotto. level: 'red' oltre il 90% della velocita' della porta, 'yellow' oltre il 70%.
 * reportOf(node): la lettura dell'apparato (solo quelli con l'interruttore acceso).
 */
export function trafficOf(map, { reportOf, hostOf, tree }) {
  const out = new Map();
  const nodes = new Map(map.nodes.map((node) => [node.id, node]));
  const reports = new Map();
  for (const node of map.nodes) {
    const report = reportOf(node);
    if (report?.ok) reports.set(node.id, report);
  }
  if (reports.size === 0) return out;
  const context = { hostOf, tree, reports: [...reports.values()] };
  const attached = new Map();
  const attachedOf = (node) => {
    if (!attached.has(node.id)) attached.set(node.id, attachedTo(map, node, reports.get(node.id), context));
    return attached.get(node.id);
  };

  for (const link of map.links) {
    if (link.kind === 'vpn') continue;
    const a = nodes.get(link.a);
    const b = nodes.get(link.b);
    if (!a || !b) continue;
    // chi sta sotto: quello il cui genitore e' l'altro (se no, il secondo capo)
    const child = tree?.parent?.get(a.id) === b.id ? 'a' : 'b';
    const measured = [];
    for (const end of ['a', 'b']) {
      const node = end === 'a' ? a : b;
      const report = reports.get(node.id);
      if (!report) continue;
      const other = end === 'a' ? b : a;
      const label = end === 'a' ? link.pa : link.pb;
      const iface = (label ? interfaceFor(report, label) : null) ?? (label ? null : attachedOf(node).get(other.id)?.ports[0]?.iface ?? null);
      if (iface && (iface.inBps != null || iface.outBps != null)) measured.push({ end, node, report, iface });
    }
    if (measured.length === 0) continue;
    const pick = measured.find((one) => one.end !== child) ?? measured[0];
    const { iface, node } = pick;
    // dal capo di sopra: ↓ e' quello che esce dalla sua porta; dal capo di sotto, quello che entra
    const down = pick.end === child ? iface.inBps : iface.outBps;
    const up = pick.end === child ? iface.outBps : iface.inBps;
    const mbps = iface.speed || SPEED_MBPS[link.speed] || 0;
    const busy = mbps ? Math.max(down ?? 0, up ?? 0) / (mbps * 1e6) : 0;
    const below = child === 'a' ? a : b;
    const window = pick.report.window >= 90 ? `media degli ultimi ${Math.round(pick.report.window / 60)} minuti` : `ultimi ${Math.round(pick.report.window) || 5} secondi`;
    out.set(link.id, {
      down: down ?? 0,
      up: up ?? 0,
      text: trafficText(down, up),
      level: busy >= 0.9 ? 'red' : busy >= 0.7 ? 'yellow' : '',
      title: `Traffico (SNMP, ${window}) sulla porta ${labelOf(iface)} di «${nameOf(node)}»: ${rateParts(down).value} ${rateParts(down).unit} verso «${nameOf(below)}», ${rateParts(up).value} ${rateParts(up).unit} da «${nameOf(below)}»${mbps ? ` (${Math.round(busy * 100)}% di ${mbps >= 1000 ? `${mbps / 1000} Gbit/s` : `${mbps} Mbit/s`})` : ''}`,
    });
  }
  return out;
}

/**
 * L'interfaccia da cui un apparato letto via SNMP raggiunge chi gli sta sopra sulla mappa (il
 * genitore nell'albero): quella della porta scritta sul cavo, o quella da cui lo si vede. Sulla
 * scheda il suo traffico si legge come sul cavo: ↓ e' quello che entra (verso chi sta sotto).
 */
export function uplinkOf(map, node, report, context) {
  const parent = context.tree?.parent?.get(node.id);
  if (!parent || !report?.ok) return null;
  const link = map.links.find((one) => one.kind !== 'vpn' && ((one.a === node.id && one.b === parent) || (one.b === node.id && one.a === parent)));
  const label = link ? (link.a === node.id ? link.pa : link.pb) : '';
  if (label) return interfaceFor(report, label);
  return attachedTo(map, node, report, context).get(parent)?.ports[0]?.iface ?? null;
}

/** Le interfacce con piu' traffico di una lettura (per la scheda): al massimo most. */
export function busiest(report, most = 5) {
  return (report?.interfaces ?? [])
    .filter((one) => (one.inBps ?? 0) + (one.outBps ?? 0) >= 1000)
    .sort((p, q) => Math.max(q.inBps ?? 0, q.outBps ?? 0) - Math.max(p.inBps ?? 0, p.outBps ?? 0))
    .slice(0, most);
}
