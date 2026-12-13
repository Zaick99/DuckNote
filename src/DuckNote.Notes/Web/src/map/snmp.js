// SNMP sulla mappa. Gli apparati con l'interruttore SNMP acceso si fanno leggere dall'app
// (dm.snmp): marca, modello, seriale e firmware, le porte vere del pannello, interfacce coi
// contatori, vicini LLDP e CDP, MAC imparati su ogni porta, tabella ARP, VLAN, dati dell'UPS. Da
// qui vengono le proposte (la scheda, il pannello, i cavi che mancano e le loro porte, le VLAN) e
// il traffico sui cavi, visto da chi sta sotto: ↓ verso di lui, ↑ da lui.

import { KINDS, KIND, SPEEDS, BAY_KINDS, MOST_BAYS, isIpv4, physical, portNumber, sfpNumber } from './model.js';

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

/** Le capacita' che i vicini LLDP e CDP dicono di avere. */
const CAPABILITIES = new Set(['other', 'repeater', 'bridge', 'ap', 'router', 'phone', 'docsis', 'station']);
const PORTS_FROM = new Set(['catalog', 'entity', 'interfaces', 'api']);
/** Come si e' saputo di un vicino: LLDP, CDP, MNDP (MikroTik) o l'API della marca (UniFi). */
const PROTOCOLS = new Set(['lldp', 'cdp', 'mndp', 'api']);
/** Da dove viene una lettura: SNMP, o l'API di una marca. */
const SOURCES = new Set(['snmp', 'unifi', 'mikrotik']);
const VERSIONS = new Set(['v1', 'v2c', 'v3', 'API UniFi', 'API MikroTik']);
const DISK_STATES = new Set(['ok', 'warning', 'failed', 'empty']);
const DISK_KINDS = new Set(['hdd', 'ssd', 'nvme']);
/** La batteria di un UPS, da dove arriva la corrente in uscita, l'ultima prova (MapFeed.Snmp). */
const UPS_BATTERY = new Set(['ok', 'low', 'depleted', 'fault', 'absent']);
const UPS_SOURCES = new Set(['line', 'battery', 'bypass', 'boost', 'trim', 'eco', 'test', 'off']);
const UPS_TESTS = new Set(['pass', 'warning', 'failed', 'running']);

/** La lettura che arriva dall'app, ripulita: niente che non sia del tipo giusto. */
export function normalizeReport(raw) {
  const o = raw && typeof raw === 'object' ? raw : {};
  const text = (value, max = 200) => (typeof value === 'string' ? value.replace(/[\u0000-\u001f\u007f]/g, ' ').slice(0, max).trim() : '');
  const num = (value) => (typeof value === 'number' && Number.isFinite(value) ? value : null);
  const caps = (value) => [...new Set((Array.isArray(value) ? value : []).filter((one) => CAPABILITIES.has(one)))];
  // un numero che si conta (errori, secondi): intero e non negativo, o null se non c'e'
  const count = (value) => {
    const n = num(value);
    return n != null && n >= 0 ? Math.round(n) : null;
  };
  const interfaces = (Array.isArray(o.interfaces) ? o.interfaces : []).slice(0, 2048).map((one) => {
    const up = one?.up === true;
    return {
      index: num(one?.index) ?? 0,
      name: text(one?.name, 80),
      descr: text(one?.descr, 120),
      alias: text(one?.alias, 120),
      type: num(one?.type) ?? 0,
      speed: Math.max(0, num(one?.speed) ?? 0),
      mac: macKey(one?.mac),
      up,
      inBps: num(one?.inBps),
      outBps: num(one?.outBps),
      // lo stato della porta (IF-MIB): ifOperStatus com'e' (1 su, 2 giu', 3 in prova, 5 dormiente,
      // 6 manca il modulo, 7 giu' sotto); admin 2 e' spenta da chi gestisce l'apparato
      status: Number.isInteger(one?.status) && one.status >= 1 && one.status <= 7 ? one.status : up ? 1 : 2,
      admin: [1, 2, 3].includes(one?.admin) ? one.admin : 0,
      since: count(one?.since),
      inErrors: count(one?.inErrors),
      outErrors: count(one?.outErrors),
      newInErrors: count(one?.newInErrors),
      newOutErrors: count(one?.newOutErrors),
      duplex: one?.duplex === 'full' || one?.duplex === 'half' ? one.duplex : '',
    };
  }).filter((one) => one.index > 0);
  const neighbors = (Array.isArray(o.neighbors) ? o.neighbors : []).slice(0, 1024).map((one) => ({
    ifIndex: num(one?.ifIndex) ?? 0,
    port: text(one?.port, 80),
    protocol: PROTOCOLS.has(one?.protocol) ? one.protocol : 'lldp',
    name: text(one?.name, 80),
    mac: macKey(one?.mac),
    address: isIpv4(one?.address) ? one.address.trim() : '',
    remotePort: text(one?.remotePort, 80),
    description: text(one?.description, 160),
    capabilities: caps(one?.capabilities),
    vendor: text(one?.vendor, 60),
    model: text(one?.model, 80),
    serial: text(one?.serial, 60),
    firmware: text(one?.firmware, 60),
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
  // le porte del pannello: rame e gabbie SFP, ciascuna col suo numero (da 1) e la sua interfaccia
  const seen = new Set();
  const ports = (Array.isArray(o.ports) ? o.ports : []).slice(0, 160).map((one) => ({
    index: Math.max(0, Math.round(num(one?.index) ?? 0)),
    kind: one?.kind === 'sfp' ? 'sfp' : 'rj45',
    number: Math.round(num(one?.number) ?? 0),
    label: text(one?.label, 40),
    role: one?.role === 'wan' || one?.role === 'lan' ? one.role : '',
    // PoE della presa (l'API UniFi lo dice): lo standard ("af", "at", "bt") o "poe"; e se sta dando corrente
    poe: /^[a-z0-9+. -]{1,16}$/i.test(String(one?.poe ?? '').trim()) ? String(one.poe).trim().toLowerCase() : '',
    powered: one?.powered === true,
  })).filter((one) => {
    const key = `${one.kind}${one.number}`;
    if (one.number < 1 || one.number > 128 || seen.has(key)) return false;
    seen.add(key);
    return true;
  });
  const vlanId = (value) => (Number.isInteger(value) && value >= 1 && value <= 4094 ? value : 0);
  const vlans = (Array.isArray(o.vlans) ? o.vlans : []).slice(0, 512)
    .map((one) => ({ id: vlanId(one?.id), name: text(one?.name, 60) }))
    .filter((one) => one.id > 0);
  const portVlans = new Map();
  if (o.portVlans && typeof o.portVlans === 'object') {
    for (const [index, value] of Object.entries(o.portVlans)) {
      const n = Number(index);
      if (!Number.isInteger(n) || n <= 0 || !value || typeof value !== 'object') continue;
      const tagged = [...new Set((Array.isArray(value.tagged) ? value.tagged : []).slice(0, 256).map(vlanId).filter(Boolean))].sort((a, b) => a - b);
      portVlans.set(n, { untagged: vlanId(value.untagged), tagged });
    }
  }
  // un UPS: quello che dice (-1 dall'app vuol dire «non lo dice»: qui null)
  const known = (value, low, high) => {
    const n = num(value);
    return n != null && n >= low && n <= high ? Math.round(n) : null;
  };
  const source = o.ups && UPS_SOURCES.has(o.ups.source) ? o.ups.source : o.ups?.onBattery === true ? 'battery' : '';
  const ups = o.ups && typeof o.ups === 'object' ? {
    vendor: text(o.ups.vendor, 60),
    model: text(o.ups.model, 80),
    firmware: text(o.ups.firmware, 60),
    va: Math.max(0, Math.round(num(o.ups.va) ?? 0)),
    charge: known(o.ups.charge, 0, 100),
    minutes: known(o.ups.minutes, 0, 10_000),
    onBattery: o.ups.onBattery === true || source === 'battery',
    load: known(o.ups.load, 0, 1000),
    battery: UPS_BATTERY.has(o.ups.battery) ? o.ups.battery : '',
    replace: o.ups.replace === true,
    source,
    celsius: o.ups.celsius === -1 ? null : known(o.ups.celsius, -40, 150),
    inputVolts: known(o.ups.inputVolts, 1, 1000),
    outputVolts: known(o.ups.outputVolts, 1, 1000),
    watts: known(o.ups.watts, 1, 1_000_000),
    secondsOnBattery: known(o.ups.secondsOnBattery, 0, 100_000_000),
    test: UPS_TESTS.has(o.ups.test) ? o.ups.test : '',
    alarms: [...new Set((Array.isArray(o.ups.alarms) ? o.ups.alarms : []).slice(0, 24).map((one) => text(one, 60)).filter(Boolean))],
  } : null;
  // i nomi dei client che l'apparato conosce (la console UniFi), per MAC
  const names = new Map();
  if (o.names && typeof o.names === 'object') {
    for (const [mac, name] of Object.entries(o.names)) {
      if (names.size >= 16_384) break;
      const key = macKey(mac);
      const said = text(name, 80);
      if (key && said) names.set(key, said);
    }
  }
  // i dischi e i volumi di un NAS (o di un server), e quanti alloggiamenti ha
  const bytes = (value) => Math.max(0, Math.round(num(value) ?? 0));
  const disks = (Array.isArray(o.disks) ? o.disks : []).slice(0, 64).map((one) => ({
    slot: Math.max(0, Math.round(num(one?.slot) ?? 0)),
    name: text(one?.name, 60),
    model: text(one?.model, 80),
    state: DISK_STATES.has(one?.state) ? one.state : 'ok',
    detail: text(one?.detail, 60),
    kind: DISK_KINDS.has(one?.kind) ? one.kind : '',
    bytes: bytes(one?.bytes),
    celsius: Math.max(0, Math.min(150, Math.round(num(one?.celsius) ?? 0))),
  }));
  const volumes = (Array.isArray(o.volumes) ? o.volumes : []).slice(0, 32).map((one) => ({
    name: text(one?.name, 60),
    level: text(one?.level, 30),
    state: DISK_STATES.has(one?.state) ? one.state : 'ok',
    detail: text(one?.detail, 60),
    bytes: bytes(one?.bytes),
    free: bytes(one?.free),
  }));
  return {
    ok: o.ok === true,
    error: text(o.error, 300),
    address: text(o.address, 64),
    name: text(o.name, 80),
    description: text(o.description, 300),
    location: text(o.location, 120),
    uptime: num(o.uptime),
    version: VERSIONS.has(o.version) ? o.version : 'v2c',
    source: SOURCES.has(o.source) ? o.source : 'snmp',
    access: text(o.access, 60),
    window: Math.max(0, num(o.window) ?? 0),
    // su quanti secondi sono contati gli errori nuovi delle porte (0: nessun conto)
    errorWindow: Math.max(0, num(o.errorWindow) ?? 0),
    vendor: text(o.vendor, 60),
    model: text(o.model, 80),
    serial: text(o.serial, 60),
    firmware: text(o.firmware, 60),
    kind: KIND[o.kind] && o.kind !== 'internet' ? o.kind : '',
    capabilities: caps(o.capabilities),
    ports,
    portsFrom: PORTS_FROM.has(o.portsFrom) ? o.portsFrom : '',
    vlans,
    portVlans,
    ups,
    interfaces,
    neighbors,
    macs,
    arp,
    names,
    disks,
    volumes,
    bays: Math.max(0, Math.min(64, Math.round(num(o.bays) ?? 0))),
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
 * o alias, lo stesso nome in forma corta. Se la lettura conosce il pannello (le porte vere), il
 * nome della presa («WAN», «SFP+ LAN»), il suo numero («5») o la gabbia («sfp2»); se no, un
 * numero solo va bene se una sola presa di rete finisce con quel numero (prima il rame).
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
  if (report.portsFrom) {
    const cage = sfpNumber(wanted);
    const copper = /^\d{1,3}$/.test(wanted) ? Number(wanted) : null;
    const port = report.ports.find((one) => one.label && one.label.toLowerCase() === lower)
      ?? report.ports.find((one) => (one.kind === 'sfp' && one.number === cage) || (one.kind === 'rj45' && one.number === copper));
    return port ? report.interfaces.find((one) => one.index === port.index) ?? null : null;
  }
  if (!/^\d{1,3}$/.test(wanted)) return null;
  const n = Number(wanted);
  const ending = report.interfaces.filter((one) => ETHERNET.has(one.type) && Number(/(\d+)\s*$/.exec(one.name || one.descr)?.[1]) === n);
  if (ending.length === 1) return ending[0];
  const copper = ending.filter((one) => !SFP_NAME.test(portCanon(one.name)));
  return copper.length === 1 ? copper[0] : null;
}

/** Il nome di un'interfaccia: il nome corto (ifName), o la descrizione. */
const labelOf = (iface) => iface?.name || iface?.descr || '';

const ETH = /^eth\d+$/i;
const jackCache = new WeakMap();

/**
 * Le prese del pannello di una lettura, per interfaccia: { port, label }. label e' il nome da
 * scrivere sul cavo perche' finisca sulla presa giusta della scheda: il nome dell'interfaccia se
 * il pannello lo legge come quella presa (Gi1/0/5 e' la 5; eth0 la 1, se tutte le prese in rame
 * sono eth contate da zero), se no il numero della presa (le gabbie «sfp1», «sfp2»): sulla UDM SE
 * eth0-eth8 restano tali, eth9 ed eth10 (le SFP+) diventano sfp1 e sfp2.
 */
function jacksOf(report) {
  if (!report?.portsFrom) return new Map();
  let jacks = jackCache.get(report);
  if (jacks) return jacks;
  jacks = new Map();
  const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
  const nameOf = (port) => labelOf(byIndex.get(port.index));
  const copper = report.ports.filter((port) => port.kind === 'rj45');
  const eth = copper.length > 0 && copper.every((port) => ETH.test(nameOf(port)) && portNumber(nameOf(port)) === port.number - 1);
  for (const port of report.ports) {
    if (port.index <= 0) continue;
    const name = nameOf(port);
    const label = port.kind === 'sfp'
      ? (name && sfpNumber(name) === port.number ? name : `sfp${port.number}`)
      : eth || (name && !ETH.test(name) && portNumber(name) === port.number) ? name : String(port.number);
    jacks.set(port.index, { port, label });
  }
  jackCache.set(report, jacks);
  return jacks;
}

/** Il nome da scrivere sul cavo per un'interfaccia: quello della sua presa sul pannello, o il suo. */
export function cableLabel(report, iface) {
  if (!iface) return '';
  return jacksOf(report).get(iface.index)?.label ?? labelOf(iface);
}

/** La presa del pannello di un'interfaccia (null se non e' una porta del pannello). */
export function jackOf(report, iface) {
  return iface ? jacksOf(report).get(iface.index)?.port ?? null : null;
}

/** La velocita' di un'interfaccia come quelle dei cavi («1G», «10G»); vuota se non e' una di quelle. */
export function speedOf(iface) {
  const mbps = iface?.speed ?? 0;
  if (!mbps || !iface?.up) return '';
  const textValue = mbps >= 1000 ? `${mbps / 1000}G` : `${mbps}M`;
  return SPEEDS.includes(textValue) ? textValue : '';
}

const SPEED_MBPS = { '10M': 10, '100M': 100, '1G': 1000, '2.5G': 2500, '5G': 5000, '10G': 10000, '25G': 25000, '40G': 40000, '100G': 100000 };

// ------------------------------------------------------------------ stato delle porte

/** Lo stato di una porta detto a parole: accesa, spenta, disattivata... */
export const PORT_STATES = {
  up: 'accesa',
  down: 'spenta',
  disabled: 'disattivata',
  absent: 'senza modulo',
  testing: 'in prova',
};

/**
 * Lo stato di una porta letta: state e' 'up' (c'e' il collegamento), 'down' (nessun
 * collegamento), 'disabled' (spenta da chi gestisce l'apparato, non un cavo staccato), 'absent'
 * (una gabbia SFP senza modulo), 'testing' (in prova), '' se la lettura non lo dice. errors: gli
 * errori nuovi nella finestra della lettura (null se non si sa); half: collegata in half duplex.
 */
export function portState(iface) {
  if (!iface) return null;
  const state = iface.admin === 2 ? 'disabled'
    : iface.status === 1 ? 'up'
      : iface.status === 6 ? 'absent'
        : iface.status === 3 ? 'testing'
          : [2, 5, 7].includes(iface.status) ? 'down' : '';
  const errors = iface.newInErrors == null && iface.newOutErrors == null ? null : (iface.newInErrors ?? 0) + (iface.newOutErrors ?? 0);
  return { state, errors, half: state === 'up' && iface.duplex === 'half' };
}

/** Quanto tempo, in parole: «40 secondi», «1 minuto», «5 ore», «12 giorni». */
export function durationText(seconds) {
  const s = Math.max(0, Math.round(seconds ?? 0));
  const [n, one, many] = s < 90 ? [s, 'secondo', 'secondi']
    : s < 5400 ? [Math.round(s / 60), 'minuto', 'minuti']
      : s < 129600 ? [Math.round(s / 3600), 'ora', 'ore']
        : [Math.round(s / 86400), 'giorno', 'giorni'];
  return `${n} ${n === 1 ? one : many}`;
}

/** Un numero intero con i punti delle migliaia: «1.234.567». */
const whole = (n) => String(Math.round(n)).replace(/\B(?=(\d{3})+(?!\d))/g, '.');

/** «12 errori negli ultimi 2 minuti», «1 errore negli ultimi 5 secondi». */
export function errorsText(count, window) {
  const span = window >= 90 ? durationText(window) : `${Math.round(window) || 5} secondi`;
  return `${whole(count)} ${count === 1 ? 'errore' : 'errori'} ${/^1 /.test(span) ? 'nell\'ultimo' : 'negli ultimi'} ${span.replace(/^1 /, '')}`;
}

/** La velocita' di una porta per esteso: «1 Gbit/s», «100 Mbit/s», «2,5 Gbit/s». */
export function mbpsText(mbps) {
  if (!mbps) return '';
  return mbps >= 1000 ? `${String(mbps / 1000).replace('.', ',')} Gbit/s` : `${mbps} Mbit/s`;
}

/**
 * La porta letta in una riga, per il titolo della presa e il riquadro col mouse sopra:
 * «accesa da 3 giorni · 1 Gbit/s full duplex · 12 errori negli ultimi 2 minuti».
 */
export function portText(iface, window = 0) {
  const live = portState(iface);
  if (!live?.state) return '';
  const parts = [`${PORT_STATES[live.state]}${iface.since != null && live.state !== 'absent' ? ` da ${durationText(iface.since)}` : ''}`];
  if (live.state === 'up') {
    const speed = mbpsText(iface.speed);
    const duplex = iface.duplex ? `${iface.duplex} duplex` : '';
    if (speed || duplex) parts.push([speed, duplex].filter(Boolean).join(' '));
  }
  if (live.errors) parts.push(errorsText(live.errors, window));
  return parts.join(' · ');
}

const liveCache = new WeakMap();

/**
 * Lo stato letto di ogni presa della scheda: Map('rj45:5' -> { iface, state, errors, half,
 * text }). Le prese vengono dal pannello della lettura (le porte vere); quelle con un cavo che
 * dice la sua porta (used: le porte usate della scheda, da usedPorts) anche senza pannello. Solo
 * le prese che la scheda disegna.
 */
export function liveJacks(report, node, used = null) {
  if (!report?.ok || !node) return new Map();
  const key = `${node.ports}:${node.sfp}:${used ? [...used].map(([at, one]) => `${at}=${one.label ?? ''}`).join(',') : ''}`;
  let byNode = liveCache.get(report);
  if (!byNode) liveCache.set(report, byNode = new Map());
  const cached = byNode.get(node.id);
  if (cached?.key === key) return cached.value;
  const value = new Map();
  const put = (at, iface) => {
    const live = portState(iface);
    if (live?.state) value.set(at, { iface, ...live, text: portText(iface, report.errorWindow) });
  };
  if (report.portsFrom) {
    const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
    for (const port of report.ports) {
      const kind = port.kind === 'sfp' ? 'cage' : 'rj45';
      if (port.number > ((kind === 'cage' ? node.sfp : node.ports) ?? 0)) continue;
      const iface = byIndex.get(port.index);
      if (iface) put(`${kind}:${port.number}`, iface);
    }
  }
  for (const [at, one] of used ?? []) {
    if (value.has(at) || !one.label) continue;
    const iface = interfaceFor(report, one.label);
    if (iface) put(at, iface);
  }
  byNode.set(node.id, { key, value });
  return value;
}

/**
 * Quante porte del pannello sono accese, spente, disattivate e con errori o in half duplex:
 * { up, down, disabled, absent, errors, half, total }.
 */
export function portCounts(live) {
  const counts = { up: 0, down: 0, disabled: 0, absent: 0, testing: 0, errors: 0, half: 0, total: 0 };
  for (const one of live.values()) {
    counts.total++;
    if (one.state in counts) counts[one.state]++;
    if (one.errors) counts.errors++;
    if (one.half) counts.half++;
  }
  return counts;
}

// ------------------------------------------------------------------ chi c'e' sulle porte

/** Il nome breve per confrontare: minuscolo, senza dominio e senza il seriale fra parentesi dei CDP. */
export const shortName = (value) => {
  const name = String(value ?? '').trim().toLowerCase().replace(/\(.*\)\s*$/, '').split('.')[0].trim();
  return name.length >= 3 && !GENERIC.has(name) && !isIpv4(value) ? name : '';
};

/**
 * Gli apparati della mappa per indirizzo, nome e MAC (con i MAC delle tabelle ARP lette): un
 * valore che indica due apparati diversi non indica nessuno.
 */
export function nodeIndex(map, hostOf, reports) {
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
  const add = (other, iface, label, remote, via, neighbor = null) => {
    let entry = result.get(other.id);
    if (!entry) result.set(other.id, (entry = { other, ports: [], remote: '', via, neighbor }));
    // un vicino che si presenta conta piu' di un MAC visto passare
    if (via !== 'mac' && entry.via === 'mac') Object.assign(entry, { ports: [], remote: '', via, neighbor });
    if (via === 'mac' && entry.via !== 'mac') return;
    if (label && !entry.ports.some((port) => port.label === label)) entry.ports.push({ iface, label });
    if (!entry.remote && remote) entry.remote = remote;
    if (!entry.neighbor && neighbor) entry.neighbor = neighbor;
  };

  const known = new Set();
  for (const neighbor of report.neighbors) {
    const other = neighborNode(neighbor, index);
    if (!other || other.id === node.id) continue;
    const iface = byIndex.get(neighbor.ifIndex) ?? interfaceFor(report, neighbor.port);
    if (iface) known.add(iface.index);
    add(other, iface, cableLabel(report, iface) || neighbor.port, neighbor.remotePort, neighbor.protocol, neighbor);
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
    add(other, iface, cableLabel(report, iface) || String(ifIndex), '', 'mac');
  }

  for (const entry of result.values()) entry.ports.sort((p, q) => p.label.localeCompare(q.label, 'it', { numeric: true }));
  return result;
}

// ------------------------------------------------------------------ proposte

const VIA = { lldp: 'LLDP', cdp: 'CDP', mndp: 'MNDP', mac: 'tabella MAC' };

/** Da dove viene la lettura, per le proposte: SNMP o l'API della marca. */
export function sourceText(report) {
  if (report?.source === 'unifi') return 'API UniFi';
  if (report?.source === 'mikrotik') return 'API MikroTik';
  return 'SNMP';
}

/** Da dove si sa un collegamento: il protocollo del vicino, la tabella MAC o l'API della marca. */
const viaText = (via, report) => (via === 'api' ? sourceText(report) : VIA[via] ?? sourceText(report));
const nameOf = (node) => node?.name || KINDS.find((kind) => kind.id === node?.kind)?.label || 'apparato';

/**
 * Le prese di rete del pannello: quelle della lettura (dal catalogo dei modelli, dall'inventario
 * ENTITY-MIB o dalle interfacce fisiche, mai i bridge, le VLAN e i tunnel); senza, contate dalle
 * interfacce. from: da dove si sa ('catalog', 'entity', 'interfaces', 'api', '').
 */
export function panelFrom(report) {
  if (report?.portsFrom) {
    const copper = report.ports.filter((port) => port.kind === 'rj45').length;
    return { copper: Math.min(copper, 128), sfp: Math.min(report.ports.length - copper, 16), from: report.portsFrom };
  }
  let copper = 0;
  let sfp = 0;
  for (const one of report?.interfaces ?? []) {
    const canon = portCanon(one.name || one.descr);
    // le radio di un access point (ra0, wifi0, ath0: per net-snmp sono «ethernet») non sono prese
    if (!ETHERNET.has(one.type) || wireless(one) || /^(vlan|po|lo|mgmt|cpu|br|bond|veth|docker|virbr|tap|tun)/.test(canon)) continue;
    if (SFP_NAME.test(canon) || /sfp|fib(er|re)/i.test(one.descr)) sfp++;
    else copper++;
  }
  return { copper: Math.min(copper, 128), sfp: Math.min(sfp, 16), from: '' };
}

/** Marca e modello come si scrivono sulla scheda: «Ubiquiti UDM-SE», senza ripetere la marca. */
export function modelText(vendor, model) {
  const v = String(vendor ?? '').trim();
  const m = String(model ?? '').trim();
  if (!m) return v;
  return !v || m.toLowerCase().startsWith(v.toLowerCase()) ? m : `${v} ${m}`;
}

/** Le posizioni di serie (sysLocation) che non dicono niente: net-snmp, Cisco, firmware vari. */
const NO_PLACE = /^(unknown|unknow|not ?set|none|n\/?a|-+|\?+|default( location)?|location|my location|sitting on the dock of the bay|.*\b(change ?me|configure)\b.*)$/i;

/** La posizione scritta sull'apparato (sysLocation), se dice qualcosa. */
export function placeOf(value) {
  const place = String(value ?? '').trim();
  return place && !NO_PLACE.test(place) ? place.slice(0, 160) : '';
}

/** Un'interfaccia radio (Wi-Fi): il tipo IF-MIB, o il nome (wlan0, ath0, ra0, rai0, wifi0...). */
export function wireless(iface, label = '') {
  return WIRELESS.has(iface?.type) || /^(wlan|wl\d|ath|wifi|radio|ra\d|rai\d|apcli|wds)/i.test(label || labelOf(iface));
}

const escape = (value) => value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** Un nome scritto da nessuno: vuoto, l'indirizzo, o di serie («Switch 2», «Apparato»). */
function plainName(node) {
  const name = String(node?.name ?? '').trim();
  if (!name || isIpv4(name) || name === String(node?.host ?? '').trim()) return true;
  return new RegExp(`^(Host|Apparato|${escape(KIND[node.kind]?.label ?? 'Altro')})( \\d+)?$`, 'i').test(name);
}

/** Il nome di sistema (sysName) sulla scheda: senza dominio, se resta un nome vero. */
export function systemName(value) {
  // CDP aggiunge il seriale fra parentesi al nome (Nexus: «sw-core(FOC1234X5YZ)»)
  const name = String(value ?? '').replace(/\(.*\)\s*$/, '').trim();
  if (!name || isIpv4(name)) return '';
  const short = name.split('.')[0];
  return (short.length >= 2 ? short : name).slice(0, 160);
}

/**
 * I nomi che SNMP (o l'API della marca) sa degli apparati della mappa, per «Rinomina da SNMP»:
 * il nome di sistema di chi si fa leggere, quello che i vicini LLDP, CDP e MNDP dicono di chi sta
 * loro accanto, quello che la console UniFi da' ai suoi client. Il primo che si sa vale.
 * context: { hostOf(node), reportOf(node) (la lettura sua, se c'e'), reports (tutte quelle buone) }.
 * Map id → { name, from } (from: «SNMP», «API UniFi», «LLDP»...).
 */
export function snmpNames(map, { hostOf = () => null, reportOf = () => null, reports = [] } = {}) {
  const out = new Map();
  const all = reports.filter((one) => one?.ok);
  const index = nodeIndex(map, hostOf, all);
  const take = (node, name, from) => {
    if (node && node.kind !== 'internet' && name && !out.has(node.id)) out.set(node.id, { name: name.slice(0, 160), from });
  };
  for (const node of map.nodes) {
    const report = reportOf(node);
    if (report?.ok) take(node, systemName(report.name), sourceText(report));
  }
  for (const report of all) {
    for (const neighbor of report.neighbors) take(neighborNode(neighbor, index), systemName(neighbor.name), viaText(neighbor.protocol, report));
  }
  for (const report of all) {
    for (const [mac, name] of report.names ?? []) take(found(index.byMac, mac), String(name ?? '').trim(), sourceText(report));
  }
  return out;
}

/** Il tipo di un vicino da quello che dice di saper fare (LLDP, CDP); vuoto se non e' chiaro. */
export function kindFromCapabilities(capabilities) {
  const caps = capabilities ?? [];
  if (caps.includes('ap')) return 'ap';
  if (caps.includes('phone')) return 'phone';
  if (caps.includes('router') && !caps.includes('bridge')) return 'router';
  if (caps.includes('bridge') && !caps.includes('router')) return 'switch';
  return '';
}

/**
 * Quello che una lettura (o un vicino LLDP/CDP) sa della scheda di un apparato e la scheda no:
 * solo i campi vuoti, il tipo se e' «Altro», il nome se e' di serie. Per un UPS anche potenza e
 * autonomia. { patch, said, shown } o null.
 */
export function cardPatch(node, data) {
  const patch = {};
  const said = [];
  const shown = [];
  const model = modelText(data.vendor, data.model).slice(0, 160);
  if (!node.model && model) {
    patch.model = model;
    said.push('modello');
    shown.push(model);
  }
  if (node.kind === 'other' && data.kind && KIND[data.kind] && !['other', 'internet'].includes(data.kind)) {
    patch.kind = data.kind;
    said.push('tipo');
    shown.push(KIND[data.kind].label);
  }
  const name = systemName(data.name);
  if (name && name.toLowerCase() !== String(node.name ?? '').trim().toLowerCase() && plainName(node)) {
    patch.name = name;
    said.push('nome');
    shown.push(name);
  }
  const place = placeOf(data.place);
  if (!node.place && place) {
    patch.place = place;
    said.push('posizione');
    shown.push(patch.place);
  }
  if (!node.serial && data.serial) {
    patch.serial = String(data.serial).trim().slice(0, 80);
    said.push('seriale');
    shown.push(`S/N ${patch.serial}`);
  }
  if (!node.firmware && data.firmware) {
    patch.firmware = String(data.firmware).trim().slice(0, 80);
    said.push('firmware');
    shown.push(`firmware ${patch.firmware}`);
  }
  if ((patch.kind ?? node.kind) === 'ups') {
    if (!node.va && data.va > 0) {
      patch.va = Math.min(100000, Math.round(data.va));
      said.push('potenza');
      shown.push(`${patch.va} VA`);
    }
    if (!node.runtime && data.runtime > 0) {
      patch.runtime = Math.min(10000, Math.round(data.runtime));
      said.push('autonomia');
      shown.push(`${patch.runtime} min`);
    }
  }
  return said.length ? { patch, said, shown } : null;
}

/** Le VLAN di una porta come si scrivono sul cavo: «10», «1,10,20», «100-110»; niente per la sola VLAN 1. */
export function vlanText(entry) {
  if (!entry) return '';
  const ids = [...new Set([entry.untagged, ...(entry.tagged ?? [])].filter((id) => id >= 1 && id <= 4094))].sort((a, b) => a - b);
  if (ids.length === 0 || (ids.length === 1 && ids[0] === 1)) return '';
  const parts = [];
  for (let i = 0; i < ids.length;) {
    let j = i;
    while (j + 1 < ids.length && ids[j + 1] === ids[j] + 1) j++;
    parts.push(j - i >= 2 ? `${ids[i]}-${ids[j]}` : ids.slice(i, j + 1).join(','));
    i = j + 1;
  }
  const text = parts.join(',');
  return text.length <= 120 ? text : 'trunk';
}

/** Il nome di una VLAN da tenere: non quelli di serie («VLAN0010», «default»). */
export const vlanName = (name) => (/^(vlan[\s_-]*0*\d+|default)$/i.test(String(name ?? '').trim()) ? '' : String(name ?? '').trim().slice(0, 40));

const plural = (n, one, many) => (n === 1 ? `1 ${one}` : `${n} ${many}`);
const listed = (items, most, rest) => `${items.slice(0, most).join(' · ')}${items.length > most ? ` · e ${rest(items.length - most)}` : ''}`;

/**
 * Le proposte per un apparato letto via SNMP: la scheda (modello, tipo, nome, posizione,
 * seriale, firmware, l'UPS) sua e dei vicini che si presentano, il pannello delle porte, le VLAN
 * della mappa, i cavi che mancano (Collega), le porte e le velocita' che mancano o non tornano
 * sui cavi che ci sono, le VLAN dei cavi. Solo i campi vuoti: niente di scritto a mano si perde.
 * Ognuna: { key, kind, title, detail, hint, apply: { links, patches, vlans? } }; quelle della
 * scheda anche card: { said, shown, via }, i campi uno per uno (per toglierne uno).
 */
export function proposalsFor(map, node, report, context) {
  if (!report?.ok) return [];
  const out = [];
  const tree = context.tree;

  const card = cardPatch(node, {
    vendor: report.vendor || report.ups?.vendor,
    model: report.model || report.ups?.model,
    kind: report.kind,
    name: report.name,
    place: report.location,
    serial: report.serial,
    firmware: report.firmware || report.ups?.firmware,
    va: report.ups?.va ?? 0,
    runtime: report.ups?.minutes ?? 0,
  });
  if (card) {
    out.push({
      key: `card:${node.id}`,
      kind: 'card',
      other: node.id,
      title: `Scheda: ${card.said.join(', ')}`,
      detail: `${card.shown.join(' · ')} · ${sourceText(report)}`,
      hint: '',
      card: { said: card.said, shown: card.shown, via: sourceText(report) },
      apply: { links: [], patches: [{ id: node.id, patch: card.patch }] },
    });
  }

  const attached = attachedTo(map, node, report, context);
  for (const entry of attached.values()) {
    const { other, ports, remote, via, neighbor } = entry;
    // quello che un vicino dice di se' (LLDP-MED, CDP) va sulla sua scheda
    if (neighbor && via !== 'mac') {
      const theirs = cardPatch(other, {
        vendor: neighbor.vendor,
        model: neighbor.model,
        kind: kindFromCapabilities(neighbor.capabilities),
        name: neighbor.name,
        serial: neighbor.serial,
        firmware: neighbor.firmware,
      });
      if (theirs) {
        out.push({
          key: `card:${other.id}`,
          kind: 'card',
          other: other.id,
          title: `Scheda di «${nameOf(other)}»: ${theirs.said.join(', ')}`,
          detail: `${theirs.shown.join(' · ')} · ${viaText(via, report)}`,
          hint: '',
          card: { said: theirs.said, shown: theirs.shown, via: viaText(via, report) },
          apply: { links: [], patches: [{ id: other.id, patch: theirs.patch }] },
        });
      }
    }
    if (ports.length === 0) continue;
    const first = ports[0];
    const speed = speedOf(first.iface);
    const between = map.links.filter((link) => (link.a === node.id && link.b === other.id) || (link.a === other.id && link.b === node.id));
    const jack = jackOf(report, first.iface);
    const where = `${ports.map((port) => port.label).join(', ')}${jack?.label && jack.label !== first.label ? ` (${jack.label})` : ''}${remote ? ` ↔ ${remote}` : ''}`;
    if (between.length === 0) {
      const wifi = wireless(first.iface, first.label);
      const kind = wifi ? 'wifi' : context.kindBetween?.(node, other) === 'virt' ? 'virt' : 'eth';
      const extra = { kind, pa: first.label, pb: remote };
      if (speed && kind !== 'virt') extra.speed = speed;
      if (ports.length > 1 && kind === 'eth') extra.lag = Math.min(8, ports.length);
      const vlan = kind === 'eth' && first.iface ? vlanText(report.portVlans.get(first.iface.index)) : '';
      if (vlan) extra.vlan = vlan;
      // sulla mappa sta gia' sotto a un altro: lo si dice (il cavo vecchio lo toglie chi guarda)
      const parent = tree?.parent?.get(other.id);
      const elsewhere = parent && parent !== node.id ? map.nodes.find((one) => one.id === parent) : null;
      out.push({
        key: `link:${other.id}`,
        kind: 'link',
        other: other.id,
        title: `Collega «${nameOf(other)}»`,
        detail: `${where}${vlan ? ` · VLAN ${vlan}` : ''} · ${viaText(via, report)}`,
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
    // il Wi-Fi, le VPN e i collegamenti virtuali non hanno prese
    if (physical(link) && (!link[mine] || (first.iface && current?.index !== first.iface.index))) patch[mine] = first.label;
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
      detail: `${changes.join(' · ')} · ${viaText(via, report)}`,
      hint: '',
      apply: { links: [], patches: [{ id: link.id, patch }] },
    });
  }

  // il pannello: quante prese, se l'apparato non le ha ancora o se il modello dice altro
  const { copper, sfp, from } = panelFrom(report);
  const sure = from === 'catalog' || from === 'entity' || from === 'api';
  if (copper + sfp > 0 && ((!node.ports && !node.sfp) || (sure && (node.ports !== copper || node.sfp !== sfp)))) {
    const had = node.ports || node.sfp ? ` (ora ${node.ports}${node.sfp ? ` e ${node.sfp} SFP` : ''})` : '';
    out.push({
      key: `panel:${node.id}`,
      kind: 'panel',
      other: node.id,
      title: `Pannello: ${plural(copper, 'porta', 'porte')}${sfp ? ` e ${sfp} SFP` : ''}${had}`,
      detail: from === 'catalog' ? `Dal modello ${modelText(report.vendor, report.model) || 'riconosciuto'}`
        : from === 'entity' ? 'Dall\'inventario dell\'apparato (ENTITY-MIB)'
          : from === 'api' ? `Dalle porte che dice l'${sourceText(report)}`
            : from === 'interfaces' ? 'Dalle interfacce fisiche lette via SNMP' : 'Dalle interfacce lette via SNMP',
      hint: had ? 'I cavi sulle porte che non ci sono più restano, col loro nome' : '',
      apply: { links: [], patches: [{ id: node.id, patch: { ports: copper, sfp } }] },
    });
  }

  // un NAS (o un server) che dice quanti alloggiamenti ha: il pannello coi cassetti
  const bays = Math.min(report.bays, MOST_BAYS);
  if (BAY_KINDS.has(node.kind) && bays > 0 && node.bays !== bays) {
    const present = report.disks.filter((disk) => disk.state !== 'empty').length;
    out.push({
      key: `bays:${node.id}`,
      kind: 'bays',
      other: node.id,
      title: `Alloggiamenti: ${bays}${node.bays ? ` (ora ${node.bays})` : ''}`,
      detail: `${present ? `${plural(present, 'disco', 'dischi')} in ${plural(bays, 'alloggiamento', 'alloggiamenti')}` : `${plural(bays, 'alloggiamento', 'alloggiamenti')}, nessun disco`} · ${sourceText(report)}`,
      hint: '',
      apply: { links: [], patches: [{ id: node.id, patch: { bays } }] },
    });
  }

  // le VLAN che l'apparato conosce e la mappa no (la 1, quella di sempre, no)
  const known = new Set((map.vlans ?? []).map((vlan) => vlan.id));
  const room = Math.max(0, 512 - (map.vlans?.length ?? 0));
  const fresh = report.vlans.filter((vlan) => vlan.id !== 1 && !known.has(vlan.id)).slice(0, room)
    .map((vlan) => ({ id: vlan.id, name: vlanName(vlan.name) }));
  if (fresh.length) {
    out.push({
      key: `vlans:${node.id}`,
      kind: 'vlans',
      other: node.id,
      title: fresh.length === 1 ? `VLAN ${fresh[0].id}${fresh[0].name ? ` «${fresh[0].name}»` : ''} nella mappa` : `${fresh.length} VLAN nella mappa`,
      detail: `${listed(fresh.map((vlan) => (vlan.name ? `${vlan.id} ${vlan.name}` : String(vlan.id))), 5, (n) => (n === 1 ? 'un\'altra' : `altre ${n}`))} · configurate sull'apparato`,
      hint: '',
      apply: { links: [], patches: [], vlans: fresh },
    });
  }

  // le VLAN dei cavi che non le hanno scritte: quelle della porta (untagged e tagged)
  if (report.portVlans.size) {
    const changes = [];
    for (const link of map.links) {
      if (!physical(link) || link.vlan || (link.a !== node.id && link.b !== node.id)) continue;
      const mine = link.a === node.id ? link.pa : link.pb;
      const otherId = link.a === node.id ? link.b : link.a;
      const iface = mine ? interfaceFor(report, mine) : attached.get(otherId)?.ports[0]?.iface ?? null;
      const text = iface ? vlanText(report.portVlans.get(iface.index)) : '';
      if (text) changes.push({ link, text, other: map.nodes.find((one) => one.id === otherId), label: mine || cableLabel(report, iface) });
    }
    if (changes.length) {
      out.push({
        key: `vlan:${node.id}`,
        kind: 'vlan',
        other: node.id,
        title: changes.length === 1 ? `VLAN sul cavo con «${nameOf(changes[0].other)}»` : `VLAN su ${changes.length} cavi`,
        detail: `${listed(changes.map((one) => `${one.label} ${one.text}`), 4, (n) => (n === 1 ? 'un altro' : `altri ${n}`))} · SNMP`,
        hint: '',
        apply: { links: [], patches: changes.map((one) => ({ id: one.link.id, patch: { vlan: one.text } })) },
      });
    }
  }

  // prima la scheda dell'apparato, poi quelle dei vicini, il pannello, le VLAN, i cavi
  const order = { card: 0, panel: 2, vlans: 3, link: 4, ports: 5, vlan: 6 };
  const rank = (one) => (one.kind === 'card' && one.other !== node.id ? 1 : order[one.kind]);
  return out.sort((p, q) => rank(p) - rank(q) || p.title.localeCompare(q.title, 'it', { numeric: true }));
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

/** Una misura di disco come la scrive chi li vende (unita' decimali): «4 TB», «1,5 TB», «500 GB». */
export function bytesText(bytes) {
  const units = [['TB', 1e12], ['GB', 1e9], ['MB', 1e6]];
  for (const [unit, size] of units) {
    if (bytes >= size * 0.95 || unit === 'MB') {
      const value = bytes / size;
      const shown = value >= 100 ? Math.round(value) : Math.round(value * 10) / 10;
      return `${String(shown).replace('.', ',')} ${unit}`;
    }
  }
  return '';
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
