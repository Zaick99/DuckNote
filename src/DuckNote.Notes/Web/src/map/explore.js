// L'esplorazione SNMP a cascata («Esplora la rete da qui», nella scheda di un apparato letto via
// SNMP): l'app legge l'apparato, poi i vicini LLDP e CDP che hanno un indirizzo della rete locale,
// a cascata, e manda ogni lettura con dm.snmp. Da tutte le letture insieme viene il piano di quello
// che manca alla mappa: gli apparati di rete (letti, o solo visti come vicini), i cavi fra loro con
// le porte dei due capi, gli host sulle porte (dalle tabelle MAC, con l'indirizzo dalle tabelle
// ARP), gli switch non gestiti dove su una porta passano piu' apparati senza che nessuno si
// presenti, i client Wi-Fi delle radio, le VLAN, e quello che manca alle schede e ai cavi che ci
// sono gia'. Si sceglie per gruppi e si aggiunge in un passo solo di Annulla.

import { GRID, KIND, isIpv4, kindFromScan, nameFromScan, sizeOf } from './model.js';
import {
  SNMP_KINDS, macKey, nodeIndex, shortName, systemName, placeOf, vlanName, interfaceFor, cableLabel, speedOf,
  vlanText, panelFrom, modelText, kindFromCapabilities, wireless, proposalsFor, wanName, wanState,
} from './snmp.js';
import { arrange, byRank, forest, layoutUnder } from './layout.js';
import { L } from '../common/words.js';

/** I gruppi del piano, nell'ordine in cui si vedono, e se partono scelti. */
export const GROUPS = [
  { id: 'devices', title: L.T('Apparati di rete'), on: true },
  { id: 'links', title: L.T('Cavi fra gli apparati'), on: true },
  { id: 'hosts', title: L.T('Host sulle porte'), on: true },
  { id: 'unmanaged', title: L.T('Switch non gestiti'), on: true },
  { id: 'wifi', title: L.T('Client Wi-Fi'), on: false },
  { id: 'quiet', title: L.T('Host senza indirizzo'), on: false },
  { id: 'fill', title: L.T('Schede e cavi già sulla mappa'), on: true },
  { id: 'vlans', title: 'VLAN', on: true },
];

/** Le capacita' (LLDP, CDP) di un apparato di rete. */
const NETWORK_CAPS = new Set(['bridge', 'router', 'ap', 'repeater', 'docsis']);
/**
 * Un vicino che e' un apparato di rete. Un telefono dice «bridge» per la porta del PC e un
 * computer «station»: sono host, salvo che facciano anche da router o da access point.
 */
const isNetwork = (caps) => caps.includes('router') || caps.includes('ap')
  || (caps.some((cap) => NETWORK_CAPS.has(cap)) && !caps.includes('phone') && !caps.includes('station'));
/** Gli apparati della mappa che hanno altri apparati dietro a una porta sola: la rete... */
const NETWORK_KINDS = new Set(['firewall', 'router', 'switch', 'ap']);
/** ...e quelli che ci hanno le loro VM e i loro container. */
const HOST_KINDS = new Set(['hypervisor', 'server', 'nas']);
/** Al massimo tanti host nuovi in un'esplorazione: una tabella MAC enorme non riempie la mappa. */
export const MOST_HOSTS = 400;
/** Fino a tanti apparati dietro a un server sulla sua porta sono le sue VM; oltre, c'e' uno switch. */
const MOST_GUESTS = 8;
/** Le misure degli switch non gestiti: la prima che basta. */
const SIZES = [5, 8, 16, 24, 48];
/** Lo spazio fra gli apparati nuovi e quelli che c'erano. */
const PAD = 24;

const found = (index, key) => (key ? index.get(key) ?? null : null);
/**
 * Una chiave (indirizzo, MAC, seriale, nome) che sulla mappa indica piu' apparati: l'apparato c'e'
 * (anche due volte), solo non si sa quale. Non se ne propone un altro: niente doppioni dei doppioni.
 */
const crowded = (index, key) => !!key && index.has(key) && index.get(key) === null;
/** Sulla mappa c'e' (una volta o piu'). */
const listed = (index, key) => !!key && index.has(key);
/** Una porta come si dice: «porta 10» (anche per «Port 10» degli switch UniFi), «porta Gi1/0/3». */
const portWords = (label) => L.T`porta ${String(label).replace(/^port\s*(?=\d)/i, '')}`;
const pairKey = (a, b) => (a < b ? `${a}|${b}` : `${b}|${a}`);
const byLabel = (p, q) => p.localeCompare(q, 'it', { numeric: true });
const snap = (value) => Math.round(value / GRID) * GRID;
const rectOf = (node) => ({ x: node.x, y: node.y, ...sizeOf(node) });

// ------------------------------------------------------------------ chi e' dal MAC

/** La marca di un MAC come nome: senza «Inc.», «Co., Ltd» e simili. */
export function vendorName(text) {
  return String(text ?? '')
    .replace(/[\u0000-\u001f\u007f]/g, ' ')
    .replace(/\s*[,.]?\s*\b(inc|incorporated|corp|corporation|co|company|ltd|limited|llc|gmbh|ag|s\.?p\.?a|s\.?r\.?l|b\.?v|oy|ab|plc|technologies|technology|electronics)\b\.?/gi, ' ')
    .replace(/[,.\s]+$/, '')
    .replace(/\s{2,}/g, ' ')
    .trim()
    .slice(0, 40);
}

/** Il tipo di un host che si conosce solo dal MAC (la marca); radio: e' un client Wi-Fi. */
export function kindFromVendor(vendor, mac = '', radio = false) {
  const v = String(vendor ?? '').toLowerCase();
  if (/hikvision|dahua|axis comm|reolink|hanwha|uniview|vivotek|amcrest|mobotix|foscam/.test(v)) return 'camera';
  if (/brother|canon|seiko epson|epson|kyocera|lexmark|ricoh|xerox|konica|sharp corp|oki data|zebra/.test(v)) return 'printer';
  if (/yealink|polycom|\bpoly\b|snom|grandstream|avaya|mitel|gigaset|fanvil|aastra/.test(v)) return 'phone';
  if (/synology|qnap|asustor|terramaster|buffalo|readynas/.test(v)) return 'nas';
  if (/super ?micro|supermicro/.test(v)) return 'server';
  if (/american power|\bapc\b|schneider|eaton|cyber ?power|riello|vertiv|liebert/.test(v)) return 'ups';
  if (/vmware|xensource|parallels|virtualbox|innotek|qemu|nutanix/.test(v)) return 'vm';
  if (/espressif|tuya|shelly|sonoff|itead|signify|philips light|nest labs|ecobee|amazon|google|sonos|roku|raspberry/.test(v)) return 'iot';
  if (/apple/.test(v)) return radio ? 'phone' : 'pc';
  if (/samsung|huawei|xiaomi|oneplus|oppo|vivo mobile|motorola|realme|honor/.test(v)) return 'phone';
  if (/dell|lenovo|intel|realtek|asustek|giga-?byte|micro-?star|asrock|hp inc|hewlett|fujitsu|acer|microsoft/.test(v)) return radio ? 'laptop' : 'pc';
  // un MAC casuale (il bit «locale» acceso): i telefoni e i portatili col Wi-Fi privato
  const second = parseInt(String(mac).replace(/[^0-9a-f]/gi, '').charAt(1) || '0', 16);
  if (second & 2) return radio ? 'phone' : 'other';
  return radio ? 'laptop' : 'other';
}

/** La scheda di un apparato letto via SNMP che sulla mappa non c'e'. */
function deviceData(report, mgmt) {
  const { copper, sfp } = panelFrom(report);
  const said = report.kind || kindFromCapabilities(report.capabilities) || (report.capabilities.includes('router') ? 'router' : 'switch');
  const kind = KIND[said] && said !== 'internet' ? said : 'switch';
  const model = modelText(report.vendor, report.model).slice(0, 160);
  return {
    kind,
    name: systemName(report.name) || model || report.address,
    host: report.address,
    mac: mgmt,
    model,
    place: placeOf(report.location),
    serial: report.serial.slice(0, 80),
    firmware: report.firmware.slice(0, 80),
    ports: copper,
    sfp,
    snmp: SNMP_KINDS.has(kind),
  };
}

/** La scheda di un vicino LLDP o CDP che non si e' fatto leggere (o non parla SNMP). */
function neighborData(neighbor, scan, network) {
  const said = `${neighbor.description} ${neighbor.model}`;
  const caps = neighbor.capabilities;
  let kind = network || caps.includes('phone') ? kindFromCapabilities(caps) : '';
  if (!kind && network) kind = /gateway|router|firewall|udm|usg|uxg|ucg|fortigate|pfsense|opnsense|routeros|mikrotik|edgerouter/i.test(said) ? 'router' : 'switch';
  if (!kind) kind = scan ? kindFromScan(scan) : caps.includes('station') ? 'server' : 'other';
  const model = modelText(neighbor.vendor, neighbor.model).slice(0, 160);
  return {
    kind,
    name: systemName(neighbor.name) || (String(scan?.name ?? '').trim() ? nameFromScan(scan) : '') || model || neighbor.address || KIND[kind]?.label || L.T('Apparato'),
    host: neighbor.address || String(scan?.ip || scan?.key || ''),
    mac: neighbor.mac,
    model,
    serial: neighbor.serial.slice(0, 80),
    firmware: neighbor.firmware.slice(0, 80),
  };
}

/**
 * La scheda di un host trovato in una tabella MAC: il nome che gli da' la console (UniFi lo sa di
 * tutti i client), se no dalla scansione, se no dalla marca.
 */
function hostData(mac, ip, scan, vendor, radio, known = '') {
  const named = String(scan?.name ?? '').trim() ? nameFromScan(scan) : '';
  return {
    kind: scan ? kindFromScan(scan) : kindFromVendor(vendor, mac, radio),
    name: known || named || vendor || ip || L.T`Host ${mac.slice(-5).replace(':', '')}`,
    host: ip || String(scan?.ip || scan?.key || ''),
    mac,
    model: vendor,
  };
}

/** Uno switch che non si vede ma c'e': quante prese, e perche' lo si pensa. */
function unmanagedData(count, why) {
  return {
    kind: 'switch',
    name: L.T('Switch non gestito'),
    ports: SIZES.find((size) => size >= count) ?? 48,
    notes: L.T`Dedotto dall'esplorazione SNMP: ${why}.`,
  };
}

// ------------------------------------------------------------------ il piano

/**
 * Il piano dell'esplorazione. reports: le letture ({ address, report }), la prima e' quella
 * dell'apparato da cui si e' partiti. context: { seedId, hosts (gli host della scansione),
 * hostOf(node), vendors (Map mac → marca), tree (l'albero della mappa), kindBetween }.
 * Torna { read, nodes, links, patches, vlans }: nodes [{ ref, group, needs, anchor, data, where }]
 * in ordine (chi pende da un altro, needs, viene dopo di lui; anchor e' chi gli sta sopra per
 * disporlo), links [{ a, b, group, via, extra }] fra id della mappa e ref dei nuovi, patches
 * [{ id, group, patch }] (solo i campi vuoti), vlans [{ id, name }].
 */
export function explorePlan(map, reports, context = {}) {
  const { seedId = '', hostOf = () => null, vendors = new Map(), hosts = [], kindBetween = null } = context;
  const all = (reports ?? []).map((one) => one?.report).filter((report) => report?.ok);
  const plan = { read: all.length, nodes: [], links: [], patches: [], vlans: [] };
  if (all.length === 0) return plan;
  // i nomi dei client che le letture conoscono (la console UniFi), per MAC
  const clientNames = new Map();
  for (const report of all) for (const [mac, name] of report.names ?? []) if (!clientNames.has(mac)) clientNames.set(mac, name);

  const index = nodeIndex(map, hostOf, all);
  const byId = new Map(map.nodes.map((node) => [node.id, node]));
  const bySerial = new Map();
  for (const node of map.nodes) {
    const key = String(node.serial ?? '').trim().toLowerCase();
    if (key) bySerial.set(key, bySerial.has(key) && bySerial.get(key) !== node ? null : node);
  }

  // chi ha quale indirizzo: le tabelle ARP di tutti (quella del router le ha quasi tutte)
  const ipOfMac = new Map();
  const macOfIp = new Map();
  for (const report of all) {
    for (const [ip, mac] of report.arp) {
      if (!macOfIp.has(ip)) macOfIp.set(ip, mac);
      if (!ipOfMac.has(mac)) ipOfMac.set(mac, ip);
    }
  }
  // gli host della scansione: il nome, il tipo e la marca di chi si trova sulle porte
  const scanByMac = new Map();
  const scanByIp = new Map();
  for (const host of hosts ?? []) {
    const mac = macKey(host?.mac);
    if (mac && !scanByMac.has(mac)) scanByMac.set(mac, host);
    const ip = [host?.ip, host?.key].map((one) => String(one ?? '').trim()).find(isIpv4);
    if (ip && !scanByIp.has(ip)) scanByIp.set(ip, host);
  }

  // gli apparati nuovi, in ordine di scoperta: { ref, group, needs, data, where, info }
  const fresh = new Map();
  let counter = 0;
  const create = (group, data, extra = {}) => {
    const ref = `x${counter++}`;
    fresh.set(ref, { ref, group, needs: null, data, ...extra });
    return ref;
  };
  const nameOf = (ref) => fresh.get(ref)?.data.name || byId.get(ref)?.name || KIND[byId.get(ref)?.kind]?.label || L.T('apparato');

  // gli apparati letti: sulla mappa (lo stesso indirizzo, seriale, MAC o nome) o nuovi
  const taken = new Set();
  const devices = all.map((report, i) => {
    const mgmt = macOfIp.get(report.address) ?? '';
    const macs = new Set([...report.interfaces.map((one) => one.mac), mgmt].filter(Boolean));
    let node = i === 0 && seedId ? byId.get(seedId) ?? null : null;
    node ??= found(index.byIp, report.address)
      ?? (report.serial ? found(bySerial, report.serial.toLowerCase()) : null)
      ?? [...macs].map((mac) => found(index.byMac, mac)).find(Boolean)
      ?? found(index.byName, shortName(report.name));
    if (node && (taken.has(node.id) || node.kind === 'internet')) node = null;
    if (node) taken.add(node.id);
    const device = { ref: node?.id ?? '', report, node, macs, byIndex: new Map(report.interfaces.map((one) => [one.index, one])) };
    // sulla mappa piu' di una volta (lo stesso indirizzo, MAC, seriale o nome): c'e', e non se ne
    // propone un altro; i suoi cavi e quello che ha dietro restano come sono
    const twice = !node && (crowded(index.byIp, report.address) || [...macs].some((mac) => crowded(index.byMac, mac))
      || (!!report.serial && crowded(bySerial, report.serial.toLowerCase())) || crowded(index.byName, shortName(report.name)));
    if (!node && !twice) device.ref = create('devices', deviceData(report, mgmt));
    return device;
  });
  const deviceAt = { ip: new Map(), mac: new Map(), name: new Map(), serial: new Map() };
  for (const device of devices) {
    const { report } = device;
    if (!deviceAt.ip.has(report.address)) deviceAt.ip.set(report.address, device);
    for (const mac of device.macs) if (!deviceAt.mac.has(mac)) deviceAt.mac.set(mac, device);
    const name = shortName(report.name);
    if (name && !deviceAt.name.has(name)) deviceAt.name.set(name, device);
    if (report.serial) deviceAt.serial.set(report.serial.toLowerCase(), device);
  }
  const deviceOf = (neighbor) => (neighbor.address && deviceAt.ip.get(neighbor.address))
    || (neighbor.mac && deviceAt.mac.get(neighbor.mac))
    || (neighbor.serial && deviceAt.serial.get(neighbor.serial.toLowerCase()))
    || deviceAt.name.get(shortName(neighbor.name))
    || null;

  // ---- i cavi: da un capo o dall'altro, con le porte che ciascuno dice delle sue
  const between = new Set(map.links.map((link) => pairKey(link.a, link.b)));
  const linked = new Set(map.links.flatMap((link) => [link.a, link.b]));
  const mapNear = new Map();
  for (const link of map.links) {
    for (const [from, to] of [[link.a, link.b], [link.b, link.a]]) {
      if (!mapNear.has(from)) mapNear.set(from, new Set());
      mapNear.get(from).add(to);
    }
  }
  const links = new Map();
  const observe = (from, to, { mine = '', theirs = '', speed = '', vlan = '', kind = 'eth', via = 'mac', group = 'links' } = {}) => {
    if (!from || !to || from === to) return;
    const key = pairKey(from, to);
    if (between.has(key)) return;
    let link = links.get(key);
    if (!link) {
      link = { a: from, b: to, group, own: new Map([[from, new Set()], [to, new Set()]]), weak: new Map(), speed: '', vlan: '', kind, via };
      links.set(key, link);
    }
    if (mine) link.own.get(from).add(mine);
    if (theirs && !link.weak.has(to)) link.weak.set(to, theirs);
    link.speed ||= speed;
    link.vlan ||= vlan;
    if (kind !== 'eth' && link.kind === 'eth') link.kind = kind;
    if (via !== 'mac' && link.via === 'mac') link.via = via;
  };
  // un cavo verso un apparato della mappa (solo se non ha gia' i suoi cavi) o nuovo (che da qui dipende)
  const attach = (from, target, options = {}) => {
    if (!from || !target || target.ref === from) return;
    const entry = fresh.get(target.ref);
    if (target.node) {
      if (linked.has(target.ref)) return;
      linked.add(target.ref);
    } else if (entry && entry.group !== 'devices' && !entry.needs) entry.needs = from;
    observe(from, target.ref, { ...options, group: options.group ?? (entry && entry.group !== 'devices' ? entry.group : 'links') });
  };

  // ---- i vicini che non sono apparati letti: della mappa, o nuovi
  const extras = { ip: new Map(), mac: new Map(), name: new Map() };
  const extraOf = (neighbor) => {
    const name = shortName(neighbor.name);
    const known = (neighbor.address && extras.ip.get(neighbor.address)) || (neighbor.mac && extras.mac.get(neighbor.mac)) || (name && extras.name.get(name));
    if (known) return known;
    const node = found(index.byIp, neighbor.address) ?? found(index.byMac, neighbor.mac) ?? found(index.byName, name);
    let target = null;
    if (node?.kind === 'internet') return null;
    // sulla mappa piu' di una volta: c'e', non se ne propone un altro
    if (!node && (crowded(index.byIp, neighbor.address) || crowded(index.byMac, neighbor.mac) || crowded(index.byName, name))) return null;
    if (node && taken.has(node.id)) target = { ref: node.id, device: devices.find((one) => one.ref === node.id) };
    else if (node) target = { ref: node.id, node };
    else if (neighbor.address || neighbor.mac || name) {
      const network = isNetwork(neighbor.capabilities);
      const scan = scanByMac.get(neighbor.mac) ?? (neighbor.address ? scanByIp.get(neighbor.address) : null);
      const data = neighborData(neighbor, scan, network);
      target = { ref: create(network ? 'devices' : data.host ? 'hosts' : 'quiet', data, { info: { neighbor: true } }) };
    }
    if (!target) return null;
    if (neighbor.address) extras.ip.set(neighbor.address, target);
    if (neighbor.mac) extras.mac.set(neighbor.mac, target);
    if (name) extras.name.set(name, target);
    return target;
  };

  // ---- le porte di ogni apparato letto: chi si presenta (LLDP, CDP) e quali apparati letti si vedono
  const deviceMacs = new Map();
  for (const device of devices) for (const mac of device.macs) if (!deviceMacs.has(mac)) deviceMacs.set(mac, device);
  for (const device of devices) {
    const { report, byIndex } = device;
    // i vicini per porta (0: la porta non si sa), uno per apparato
    device.lldp = new Map();
    for (const neighbor of report.neighbors) {
      const other = deviceOf(neighbor);
      if (other === device) continue;
      const target = other ? { ref: other.ref, device: other } : extraOf(neighbor);
      if (!target || target.ref === device.ref) continue;
      const iface = byIndex.get(neighbor.ifIndex) ?? interfaceFor(report, neighbor.port);
      const at = iface?.index ?? 0;
      if (!device.lldp.has(at)) device.lldp.set(at, new Map());
      const here = device.lldp.get(at);
      if (!here.has(target.ref)) here.set(target.ref, { neighbor, target });
    }
    // le porte da cui passano i MAC di altri apparati letti
    device.sees = new Map();
    for (const [at, list] of report.macs) {
      for (const mac of list) {
        const other = deviceMacs.get(mac);
        if (!other || other === device) continue;
        if (!device.sees.has(at)) device.sees.set(at, new Set());
        device.sees.get(at).add(other);
      }
    }
    // le porte verso il resto della rete letta: gli host che ci passano stanno piu' in la'
    device.infra = new Set(device.sees.keys());
    for (const [at, here] of device.lldp) if ([...here.values()].some((one) => one.target.device)) device.infra.add(at);
  }

  const remote = (device, text) => {
    const iface = text ? interfaceFor(device.report, text) : null;
    return iface ? cableLabel(device.report, iface) : text;
  };
  const facts = (device, iface, label) => ({
    speed: speedOf(iface),
    vlan: iface ? vlanText(device.report.portVlans.get(iface.index)) : '',
    kind: iface && wireless(iface, label) ? 'wifi' : 'eth',
  });

  // piu' vicini su una porta sola: in mezzo c'e' uno switch che fa passare LLDP e CDP senza parlarli
  const junctions = new Map();
  const junction = (device, at, iface, mine, list) => {
    const key = [device.ref, ...list.map((one) => one.target.ref)].sort().join('|');
    let ref = junctions.get(key);
    if (!ref) {
      ref = create('unmanaged', unmanagedData(list.length + 1, L.T`sulla ${portWords(mine || at)} di «${nameOf(device.ref)}» si presentano ${list.length} apparati`), {
        where: L.T`${portWords(mine || at)} di «${nameOf(device.ref)}»: ${list.length} apparati che si presentano`,
      });
      fresh.get(ref).needs = device.ref;
      junctions.set(key, ref);
    }
    attach(device.ref, { ref }, { mine, ...facts(device, iface, mine), kind: 'eth', via: 'lldp' });
    for (const { neighbor, target } of list) {
      if (target.device) observe(ref, target.ref, { theirs: remote(target.device, neighbor.remotePort), via: neighbor.protocol, group: 'unmanaged' });
      else attach(ref, target, { theirs: neighbor.remotePort, via: neighbor.protocol, group: 'unmanaged' });
    }
  };

  // ---- 1. i cavi che LLDP e CDP raccontano. Prima le porte con piu' vicini: dall'altra parte
  // ciascuno di loro vede solo questo apparato (LLDP passa lo switch muto), e non e' un cavo diretto
  const viaHub = new Set();
  for (const device of devices) {
    for (const [at, here] of device.lldp) {
      const list = [...here.values()];
      if (list.length < 2 || !at) continue;
      const iface = device.byIndex.get(at) ?? null;
      junction(device, at, iface, iface ? cableLabel(device.report, iface) : '', list);
      for (const { target } of list) viaHub.add(pairKey(device.ref, target.ref));
    }
  }
  const heads = [];
  for (const device of devices) {
    for (const [at, here] of device.lldp) {
      const list = [...here.values()];
      if (list.length > 1 && at) continue;
      const iface = at ? device.byIndex.get(at) ?? null : null;
      const mine = iface ? cableLabel(device.report, iface) : '';
      for (const { neighbor, target } of list) {
        if (viaHub.has(pairKey(device.ref, target.ref))) continue;
        const label = mine || neighbor.port;
        const port = facts(device, iface, label);
        if (target.device) observe(device.ref, target.ref, { mine: label, theirs: remote(target.device, neighbor.remotePort), ...port, via: neighbor.protocol });
        else if (!at || device.infra.has(at)) attach(device.ref, target, { mine: label, theirs: neighbor.remotePort, ...port, via: neighbor.protocol });
        // da solo su una porta: con quelli che gli passano dietro, piu' sotto
        else heads.push({ device, at, head: { neighbor, target } });
      }
    }
  }

  // ---- 2. i cavi fra apparati letti che LLDP non dice: dai MAC che si vedono l'un l'altro
  const toward = (from, to) => {
    for (const [at, set] of from.sees) if (set.has(to)) return at;
    return null;
  };
  for (const device of devices) {
    for (const [at, seen] of device.sees) {
      if (device.lldp.has(at)) continue;
      const iface = device.byIndex.get(at) ?? null;
      const mine = cableLabel(device.report, iface) || String(at);
      for (const other of seen) {
        const back = toward(other, device);
        // diretto se tutti gli altri visti da questa porta gli stanno dietro (da una sua porta che non e' quella verso di noi)
        const direct = [...seen].every((third) => third === other || (toward(other, third) ?? back) !== back);
        if (!direct) continue;
        const theirs = back != null ? cableLabel(other.report, other.byIndex.get(back) ?? null) || String(back) : '';
        observe(device.ref, other.ref, { mine, theirs, ...facts(device, iface, mine), via: 'mac' });
      }
    }
  }

  // ---- 3. gli host sulle porte: ogni MAC sulla porta che ne vede meno (non quelle verso altri apparati letti)
  const owner = new Map();
  for (const device of devices) {
    for (const [at, list] of device.report.macs) {
      if (device.infra.has(at)) continue;
      for (const mac of list) {
        if (deviceMacs.has(mac)) continue;
        const best = owner.get(mac);
        if (!best || list.length < best.count) owner.set(mac, { device, at, count: list.length });
      }
    }
  }
  const ports = new Map();
  const portAt = (device, at) => {
    const key = `${device.ref}|${at}`;
    if (!ports.has(key)) ports.set(key, { device, at, macs: [], head: null });
    return ports.get(key);
  };
  for (const { device, at, head } of heads) portAt(device, at).head = head;
  for (const [mac, { device, at }] of owner) portAt(device, at).macs.push(mac);

  const hostRefs = new Map();
  let hostCount = 0;
  const hostTarget = (mac, radio) => {
    const ip = ipOfMac.get(mac) ?? '';
    const node = found(index.byMac, mac) ?? (ip ? found(index.byIp, ip) : null);
    if (node) return node.kind === 'internet' || taken.has(node.id) ? null : { ref: node.id, node };
    // sulla mappa piu' di una volta (stesso MAC o indirizzo): c'e', non se ne propone un altro
    if (crowded(index.byMac, mac) || (ip && crowded(index.byIp, ip))) return null;
    if (hostRefs.has(mac)) return hostRefs.get(mac);
    if (hostCount >= MOST_HOSTS) return null;
    hostCount++;
    const scan = scanByMac.get(mac) ?? (ip ? scanByIp.get(ip) : null);
    const vendor = vendorName(vendors.get(mac) ?? '') || vendorName(scan?.vendor);
    const data = hostData(mac, ip, scan, vendor, radio, clientNames.get(mac) ?? '');
    const target = { ref: create(radio ? 'wifi' : data.host ? 'hosts' : 'quiet', data, { info: { mac, scan, vendor } }) };
    hostRefs.set(mac, target);
    return target;
  };
  const kindOf = (target) => target.node?.kind ?? target.device?.node?.kind ?? fresh.get(target.ref)?.data.kind ?? 'other';
  const kindOfRef = (ref) => byId.get(ref)?.kind ?? fresh.get(ref)?.data.kind ?? 'other';
  // i vicini di un apparato sulla mappa e nel piano
  const nearOf = (ref) => {
    const out = new Set(mapNear.get(ref) ?? []);
    for (const link of links.values()) {
      if (link.a === ref) out.add(link.b);
      else if (link.b === ref) out.add(link.a);
    }
    return out;
  };
  // l'apparato a cui sono collegati tutti quelli dati: uno di rete prima, l'apparato della porta per ultimo
  const commonNeighbor = (refs, port, skip) => {
    let common = null;
    for (const ref of refs) {
      const near = nearOf(ref);
      common = common ? new Set([...common].filter((one) => near.has(one))) : near;
    }
    const left = [...(common ?? [])].filter((one) => !skip.includes(one));
    return left.find((one) => one !== port && NETWORK_KINDS.has(kindOfRef(one)))
      ?? left.find((one) => one !== port)
      ?? (left.includes(port) ? port : null);
  };
  const toWifi = (target) => {
    const entry = fresh.get(target.ref);
    if (!entry || !['hosts', 'quiet'].includes(entry.group)) return;
    entry.group = 'wifi';
    if (entry.info && !entry.info.neighbor && !entry.info.scan) entry.data.kind = kindFromVendor(entry.info.vendor, entry.info.mac, true);
  };
  const asGuest = (target) => {
    const entry = fresh.get(target.ref);
    if (entry && !entry.info?.neighbor && ['pc', 'laptop', 'other'].includes(entry.data.kind)) entry.data.kind = 'vm';
  };

  for (const { device, at, macs, head } of ports.values()) {
    const iface = device.byIndex.get(at) ?? null;
    const mine = cableLabel(device.report, iface) || String(at);
    const port = facts(device, iface, mine);
    const radio = port.kind === 'wifi';
    const members = [];
    const refs = new Set();
    if (head) {
      members.push(head);
      refs.add(head.target.ref);
    }
    for (const mac of macs) {
      if (head && mac === head.neighbor.mac) continue;
      const target = hostTarget(mac, radio);
      if (!target || refs.has(target.ref)) continue;
      refs.add(target.ref);
      members.push({ target, neighbor: null });
    }
    if (members.length === 0) continue;
    const said = (one) => ({ theirs: one.neighbor?.remotePort ?? '', via: one.neighbor?.protocol ?? 'mac' });
    // chi e' gia' sulla mappa coi suoi cavi resta dov'e' (attach non lo tocca)
    const placed = members.filter((one) => one.target.node && linked.has(one.target.ref));
    if (placed.length === members.length) continue;

    // le radio: i client Wi-Fi
    if (radio) {
      for (const one of members) {
        toWifi(one.target);
        attach(device.ref, one.target, { ...said(one), kind: 'wifi' });
      }
      continue;
    }
    if (members.length === 1) {
      attach(device.ref, members[0].target, { mine, ...port, ...said(members[0]) });
      continue;
    }
    // piu' apparati su una porta: dietro a chi si presenta (o a uno della mappa che puo' averne
    // dietro: uno switch, un access point, un server con le sue VM); se no, uno switch non gestito
    const able = members.filter((one) => one.target.node && (NETWORK_KINDS.has(one.target.node.kind) || HOST_KINDS.has(one.target.node.kind)));
    const leader = head ?? (able.length === 1 ? able[0] : null);
    // senza un capo, ma con qualcuno gia' messo: i nuovi vanno dove stanno quelli (dietro a uno
    // switch disegnato a mano o a quello non gestito di un'esplorazione di prima; dritti
    // sull'apparato se cosi' li ha disegnati chi ha fatto la mappa). Se non stanno insieme, si lascia stare
    if (!leader && placed.length) {
      const hub = commonNeighbor(placed.map((one) => one.target.ref), device.ref, members.map((one) => one.target.ref));
      if (!hub) continue;
      const style = kindOfRef(hub) === 'ap' ? 'wifi' : 'eth';
      for (const one of members) {
        if (placed.includes(one)) continue;
        if (style === 'wifi') toWifi(one.target);
        attach(hub, one.target, { kind: style, via: 'mac' });
      }
      continue;
    }
    const rest = members.filter((one) => one !== leader);
    const kind = leader ? kindOf(leader.target) : '';
    const style = !leader ? '' : kind === 'ap' ? 'wifi' : NETWORK_KINDS.has(kind) || kind === 'phone' ? 'eth' : rest.length <= MOST_GUESTS ? 'virt' : '';
    if (style) {
      attach(device.ref, leader.target, { mine, ...port, ...said(leader) });
      for (const one of rest) {
        if (style === 'wifi') toWifi(one.target);
        if (style === 'virt') asGuest(one.target);
        attach(leader.target.ref, one.target, { kind: style, via: 'mac' });
      }
      continue;
    }
    const ref = create('unmanaged', unmanagedData(members.length + 1, L.T`sulla ${portWords(mine)} di «${nameOf(device.ref)}» passano ${members.length} apparati e nessuno si presenta`), {
      where: L.T`${portWords(mine)} di «${nameOf(device.ref)}»: ${members.length} apparati`,
    });
    fresh.get(ref).needs = device.ref;
    attach(device.ref, { ref }, { mine, ...port, via: 'mac' });
    for (const one of members) attach(ref, one.target, said(one));
  }

  // ---- 4. quello che manca alle schede e ai cavi che ci sono (le proposte di ogni apparato letto)
  const patches = new Map();
  const patch = (id, change) => {
    if (id && change && Object.keys(change).length) patches.set(id, { ...change, ...(patches.get(id) ?? {}) });
  };
  const around = { hostOf, tree: context.tree ?? forest(map), reports: all, kindBetween };
  for (const device of devices) {
    if (!device.node) continue;
    for (const offer of proposalsFor(map, device.node, device.report, around)) {
      if (offer.kind === 'link' || offer.kind === 'vlans') continue;
      for (const one of offer.apply.patches) patch(one.id, one.patch);
    }
    // ha risposto: da qui in poi si legge da solo, ogni 10 minuti
    if (!device.node.snmp && SNMP_KINDS.has(patches.get(device.node.id)?.kind ?? device.node.kind)) patch(device.node.id, { snmp: true });
  }
  plan.patches = [...patches].map(([id, change]) => ({ id, group: 'fill', patch: change }));

  // ---- 5. le VLAN che gli apparati conoscono e la mappa no (la 1 no)
  const known = new Set((map.vlans ?? []).map((vlan) => vlan.id));
  const vlans = new Map();
  for (const report of all) {
    for (const vlan of report.vlans) {
      if (vlan.id === 1 || known.has(vlan.id)) continue;
      const name = vlanName(vlan.name);
      if (!vlans.has(vlan.id) || (!vlans.get(vlan.id) && name)) vlans.set(vlan.id, name);
    }
  }
  plan.vlans = [...vlans].sort((p, q) => p[0] - q[0]).slice(0, Math.max(0, 512 - known.size)).map(([id, name]) => ({ id, name }));

  // ---- i cavi come vanno sulla mappa: la porta che ciascun capo dice di se', se no quella che dice l'altro
  plan.links = [...links.values()].map((link) => {
    const ownA = [...link.own.get(link.a)].sort(byLabel);
    const ownB = [...link.own.get(link.b)].sort(byLabel);
    const extra = { kind: link.kind, pa: ownA[0] ?? link.weak.get(link.a) ?? '', pb: ownB[0] ?? link.weak.get(link.b) ?? '' };
    if (link.kind === 'virt') {
      extra.pa = '';
      extra.pb = '';
    }
    if (link.kind === 'eth') {
      if (link.speed) extra.speed = link.speed;
      if (link.vlan) extra.vlan = link.vlan;
      const lag = Math.max(ownA.length, ownB.length);
      if (lag > 1) extra.lag = Math.min(8, lag);
    }
    return { a: link.a, b: link.b, group: link.group, via: link.via, extra };
  });

  // ---- gli apparati nuovi: chi sta sopra a chi (dalla partenza lungo i cavi), e in che ordine aggiungerli
  const near = new Map();
  for (const link of plan.links) {
    for (const [from, to] of [[link.a, link.b], [link.b, link.a]]) {
      if (!near.has(from)) near.set(from, []);
      near.get(from).push(to);
    }
  }
  const anchor = new Map();
  const queue = [...new Set([seedId, ...devices.filter((one) => one.node).map((one) => one.ref)])].filter((ref) => ref && byId.has(ref));
  const visited = new Set(queue);
  const reachedOrder = [];
  while (queue.length) {
    const ref = queue.shift();
    for (const next of near.get(ref) ?? []) {
      if (visited.has(next)) continue;
      visited.add(next);
      if (fresh.has(next)) {
        anchor.set(next, ref);
        reachedOrder.push(next);
      }
      queue.push(next);
    }
  }
  const touched = new Set(plan.links.flatMap((link) => [link.a, link.b]));
  const ordered = [];
  const placed = new Set();
  const visit = (ref, path = new Set()) => {
    if (placed.has(ref) || path.has(ref) || !fresh.has(ref)) return;
    path.add(ref);
    const { needs } = fresh.get(ref);
    if (needs) visit(needs, path);
    placed.add(ref);
    ordered.push(ref);
  };
  for (const ref of reachedOrder) visit(ref);
  for (const ref of fresh.keys()) visit(ref);
  plan.nodes = ordered
    // un host senza cavi non serve a niente (gli apparati letti si, anche da soli)
    .filter((ref) => fresh.get(ref).group === 'devices' || touched.has(ref))
    .map((ref) => {
      const entry = fresh.get(ref);
      return { ref, group: entry.group, needs: entry.needs, anchor: anchor.get(ref) ?? entry.needs ?? (seedId || null), data: entry.data, where: entry.where ?? '' };
    });
  return plan;
}

// ------------------------------------------------------------------ quello che sa

/**
 * Quello che sanno le letture (di un apparato, o di tutta un'esplorazione), per dirlo prima di
 * proporre cosa aggiungere: gli apparati di rete (letti, o visti come vicini LLDP, CDP o dalla
 * console), i client (dalle tabelle MAC e ARP e dai nomi della console, tolti gli apparati), le
 * reti (VLAN) e le linee Internet; e quanti ce ne sono gia' sulla mappa. seed: la lettura
 * dell'apparato da cui si guarda (non conta fra gli apparati). Torna { devices: { total, mapped,
 * names }, clients: { total, mapped, wifi, named, addressed }, vlans: [{ id, name }], wans }.
 */
export function knowledgeOf(map, reports, { hostOf = () => null, seed = null } = {}) {
  const all = (reports ?? []).filter((report) => report?.ok);
  const index = nodeIndex(map, hostOf, all);
  // sulla mappa anche se ci sta piu' di una volta (un doppione e' comunque sulla mappa)
  const onMap = (ip, macs, name) => listed(index.byIp, ip) || macs.some((mac) => listed(index.byMac, mac)) || (!!name && listed(index.byName, shortName(name)));

  // gli apparati: uno per indirizzo, MAC o nome (lo stesso visto da due vicini e' uno)
  const devices = [];
  const at = { ip: new Map(), mac: new Map(), name: new Map() };
  const device = (ip, macs, name, self = false) => {
    const short = shortName(name);
    let one = (ip && at.ip.get(ip)) || macs.map((mac) => at.mac.get(mac)).find(Boolean) || (short && at.name.get(short)) || null;
    if (!one) {
      one = { name: '', ip: '', macs: new Set(), self };
      devices.push(one);
    }
    one.self ||= self;
    one.name ||= name;
    one.ip ||= ip;
    if (ip) at.ip.set(ip, one);
    for (const mac of macs) {
      at.mac.set(mac, one);
      one.macs.add(mac);
    }
    if (short) at.name.set(short, one);
    return one;
  };
  const arpAll = new Map();
  for (const report of all) for (const [ip, mac] of report.arp) if (!arpAll.has(ip)) arpAll.set(ip, mac);
  for (const report of all) {
    const macs = [...new Set([...report.interfaces.map((one) => macKey(one.mac)), arpAll.get(report.address)].filter(Boolean))];
    device(report.address, macs, report.name, report === seed);
  }
  for (const report of all) {
    for (const neighbor of report.neighbors) {
      if (!isNetwork(neighbor.capabilities)) continue;
      device(neighbor.address, neighbor.mac ? [neighbor.mac] : [], neighbor.name);
    }
  }
  const others = devices.filter((one) => !one.self);

  // i client: ogni MAC che non e' di un apparato, col suo indirizzo, il nome e se e' in Wi-Fi
  const clients = new Map();
  const client = (mac) => {
    if (!mac || at.mac.has(mac)) return null;
    let one = clients.get(mac);
    if (!one) clients.set(mac, (one = { ip: '', name: '', wifi: false }));
    return one;
  };
  for (const report of all) {
    const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
    for (const [port, list] of report.macs) {
      const radio = wireless(byIndex.get(port));
      for (const mac of list) {
        const one = client(mac);
        if (one && radio) one.wifi = true;
      }
    }
  }
  for (const report of all) {
    for (const [ip, mac] of report.arp) {
      if (at.ip.has(ip)) continue;
      const one = client(mac);
      if (one) one.ip ||= ip;
    }
    for (const [mac, name] of report.names ?? []) {
      const one = clients.get(mac) ?? null;
      if (one) one.name ||= name;
    }
  }
  let mapped = 0;
  let wifi = 0;
  let named = 0;
  let addressed = 0;
  for (const [mac, one] of clients) {
    if (onMap(one.ip, [mac], one.name)) mapped++;
    if (one.wifi) wifi++;
    if (one.name) named++;
    if (one.ip) addressed++;
  }

  // le reti: le VLAN di tutti, col nome che qualcuno dice
  const vlans = new Map();
  for (const report of all) {
    for (const vlan of report.vlans) {
      const had = vlans.get(vlan.id);
      if (!had || (!had.name && vlan.name)) vlans.set(vlan.id, { id: vlan.id, name: vlan.name });
    }
  }
  const gateway = (seed?.ok && seed.wans?.length ? seed : null) ?? all.find((report) => report.wans?.length) ?? null;
  return {
    devices: { total: others.length, mapped: others.filter((one) => onMap(one.ip, [...one.macs], one.name)).length, names: others.map((one) => one.name || one.ip).filter(Boolean) },
    clients: { total: clients.size, mapped, wifi, named, addressed },
    vlans: [...vlans.values()].sort((a, b) => a.id - b.id),
    wans: gateway?.wans ?? [],
  };
}

/**
 * Quello che sanno, in righe da mostrare: [{ id, title, count, detail }] (apparati, client, reti
 * e, con wans, le linee Internet). Vuoto se non sanno niente.
 */
export function knowledgeLines(known, { wans = false } = {}) {
  if (!known) return [];
  const out = [];
  const sample = (items, most) => `${items.slice(0, most).join(', ')}${items.length > most ? L.T` e ${items.length - most === 1 ? L.T('un altro') : L.T`altri ${items.length - most}`}` : ''}`;
  const { devices, clients, vlans } = known;
  if (devices.total) {
    const there = devices.mapped === devices.total ? L.T('tutti già sulla mappa') : devices.mapped ? L.T`${devices.mapped} già sulla mappa` : L.T('nessuno sulla mappa');
    out.push({ id: 'devices', title: L.T('Apparati di rete'), count: devices.total, detail: [sample(devices.names, 3), there].filter(Boolean).join(' · ') });
  }
  if (clients.total) {
    const said = [
      clients.wifi ? L.T`${clients.wifi} in Wi-Fi` : '',
      clients.named ? L.T`${clients.named} con il nome` : '',
      clients.mapped === clients.total ? L.T('tutti sulla mappa') : clients.mapped ? L.T`${clients.mapped} sulla mappa` : L.T('nessuno sulla mappa'),
    ].filter(Boolean);
    out.push({ id: 'clients', title: L.T('Client'), count: clients.total, detail: said.join(' · ') });
  }
  if (vlans.length) {
    out.push({ id: 'vlans', title: L.T('Reti (VLAN)'), count: vlans.length, detail: sample(vlans.map((one) => (one.name ? `${one.id} ${one.name}` : String(one.id))), 4) });
  }
  if (wans && known.wans.length) {
    out.push({ id: 'wans', title: L.T('Linee Internet'), count: known.wans.length, detail: known.wans.map((one) => `${wanName(one)} ${wanState(one).label.toLowerCase()}`).join(', ') });
  }
  return out;
}

/** Solo i gruppi scelti (un Set di id di GROUPS). */
export function pickPlan(plan, chosen) {
  return {
    nodes: plan.nodes.filter((one) => chosen.has(one.group)),
    links: plan.links.filter((one) => chosen.has(one.group)),
    patches: plan.patches.filter((one) => chosen.has(one.group)),
    vlans: chosen.has('vlans') ? plan.vlans : [],
  };
}

/** I gruppi del piano che hanno qualcosa, per la finestra: { id, title, on, count, detail }. */
export function summarize(plan, map) {
  const names = new Map(map.nodes.map((node) => [node.id, node.name || KIND[node.kind]?.label || L.T('Apparato')]));
  for (const one of plan.nodes) names.set(one.ref, one.data.name || KIND[one.data.kind]?.label || L.T('Apparato'));
  const cables = new Map(map.links.map((link) => [link.id, link]));
  const sample = (items, most) => `${items.slice(0, most).join(' · ')}${items.length > most ? L.T` · e ${items.length - most === 1 ? L.T('un altro') : L.T`altri ${items.length - most}`}` : ''}`;
  const end = (ref, port) => `${names.get(ref) ?? L.T('apparato')}${port ? ` ${port}` : ''}`;
  const out = [];
  for (const group of GROUPS) {
    let items;
    let most = 4;
    if (group.id === 'links') {
      items = plan.links.filter((one) => one.group === 'links').map((one) => `${end(one.a, one.extra.pa)} ↔ ${end(one.b, one.extra.pb)}`);
      most = 3;
    } else if (group.id === 'fill') {
      items = plan.patches.map((one) => {
        const cable = cables.get(one.id);
        return cable ? L.T`cavo ${names.get(cable.a) ?? ''} ↔ ${names.get(cable.b) ?? ''}` : names.get(one.id) ?? '';
      }).filter(Boolean);
    } else if (group.id === 'vlans') {
      items = plan.vlans.map((one) => (one.name ? `${one.id} ${one.name}` : String(one.id)));
      most = 8;
    } else if (group.id === 'unmanaged') {
      items = plan.nodes.filter((one) => one.group === 'unmanaged').map((one) => one.where || one.data.name);
      most = 2;
    } else {
      items = plan.nodes.filter((one) => one.group === group.id)
        .map((one) => (one.data.host && one.data.host !== one.data.name ? `${one.data.name} (${one.data.host})` : one.data.name));
    }
    if (items.length) out.push({ id: group.id, title: group.title, on: group.on, count: items.length, detail: sample(items, most) });
  }
  return out;
}

// ------------------------------------------------------------------ dove vanno

/**
 * Mette gli apparati aggiunti ([{ node, anchor }], gia' sulla mappa). Su una mappa quasi vuota
 * (full) si dispone tutto come con Disponi, con l'apparato di partenza dov'era; se no ogni gruppo
 * di nuovi va sotto (o a destra di) quello da cui pende, piu' in la' se c'e' gia' qualcosa, e gli
 * altri apparati restano dove sono.
 */
export function placeExplored(map, added, { seedId = '', orient = 'down', full = false } = {}) {
  if (!added?.length) return;
  const across = orient === 'right';
  const byId = new Map(map.nodes.map((node) => [node.id, node]));
  const fresh = new Set(added.map(({ node }) => node.id));
  if (full) {
    const positions = arrange(map, null, orient);
    if (positions) {
      const seed = byId.get(seedId) ?? map.nodes.find((node) => !fresh.has(node.id));
      const at = seed ? positions.get(seed.id) : null;
      const dx = at ? seed.x - at.x : 0;
      const dy = at ? seed.y - at.y : 0;
      for (const [id, p] of positions) {
        const node = byId.get(id);
        node.x = snap(p.x + dx);
        node.y = snap(p.y + dy);
      }
      for (const link of map.links) link.points = [];
      return;
    }
  }

  const children = new Map();
  for (const { node, anchor } of added) {
    if (!anchor || anchor === node.id || !byId.has(anchor)) continue;
    if (!children.has(anchor)) children.set(anchor, []);
    children.get(anchor).push(node.id);
  }
  for (const list of children.values()) list.sort((p, q) => byRank(byId.get(p), byId.get(q)));
  const roots = [...children.keys()].filter((id) => !fresh.has(id))
    .sort((p, q) => byId.get(p).y - byId.get(q).y || byId.get(p).x - byId.get(q).x);
  const obstacles = map.nodes.filter((node) => !fresh.has(node.id)).map(rectOf);
  const reached = new Set();
  for (const root of roots) {
    const base = byId.get(root);
    const block = new Map();
    for (const [id, p] of layoutUnder(root, children, byId, orient)) {
      if (!fresh.has(id) || reached.has(id)) continue;
      reached.add(id);
      block.set(id, { x: base.x + p.x, y: base.y + p.y });
    }
    clear(block, byId, obstacles, across);
    for (const [id, p] of block) {
      const node = byId.get(id);
      node.x = snap(p.x);
      node.y = snap(p.y);
      obstacles.push(rectOf(node));
    }
  }

  // quelli che non pendono da nessuno: in una griglia sotto a tutto
  const left = added.map(({ node }) => node).filter((node) => !reached.has(node.id));
  if (left.length === 0) return;
  let bottom = -Infinity;
  let start = Infinity;
  for (const one of obstacles) {
    bottom = Math.max(bottom, one.y + one.h);
    start = Math.min(start, one.x);
  }
  if (!Number.isFinite(bottom)) {
    bottom = 0;
    start = 0;
  }
  const columns = Math.max(1, Math.min(6, Math.ceil(Math.sqrt(left.length * 1.5))));
  const cellW = Math.max(...left.map((node) => sizeOf(node).w)) + PAD;
  const cellH = Math.max(...left.map((node) => sizeOf(node).h)) + PAD;
  left.forEach((node, i) => {
    node.x = snap(start + (i % columns) * cellW);
    node.y = snap(bottom + 88 + Math.floor(i / columns) * cellH);
  });
}

/** Sposta tutto il gruppo in giu' (o a destra) finche' non tocca niente di quello che c'e'. */
function clear(block, byId, obstacles, across) {
  for (let round = 0; round < 80 && block.size; round++) {
    let push = 0;
    for (const [id, p] of block) {
      const { w, h } = sizeOf(byId.get(id));
      for (const one of obstacles) {
        if (p.x < one.x + one.w + PAD && p.x + w + PAD > one.x && p.y < one.y + one.h + PAD && p.y + h + PAD > one.y) {
          push = Math.max(push, across ? one.x + one.w + PAD - p.x : one.y + one.h + PAD - p.y);
        }
      }
    }
    if (push <= 0) return;
    for (const p of block.values()) {
      if (across) p.x += push;
      else p.y += push;
    }
  }
}
