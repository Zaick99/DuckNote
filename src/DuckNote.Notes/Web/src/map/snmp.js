// SNMP sulla mappa. Gli apparati con l'interruttore SNMP acceso si fanno leggere dall'app
// (dm.snmp): marca, modello, seriale e firmware, le porte vere del pannello, interfacce coi
// contatori, vicini LLDP e CDP, MAC imparati su ogni porta, tabella ARP, VLAN, dati dell'UPS. Da
// qui vengono le proposte (la scheda, il pannello, i cavi che mancano e le loro porte, le VLAN) e
// il traffico sui cavi, visto da chi sta sotto: ↓ verso di lui, ↑ da lui.

import { KINDS, KIND, SPEEDS, BAY_KINDS, MOST_BAYS, isIpv4, physical, portNumber, sfpNumber } from './model.js';
import { L } from '../common/words.js';

/** Gli apparati che si leggono via SNMP: la rete, i server, le stampanti; non i PC o le VM. */
export const SNMP_KINDS = new Set(['firewall', 'router', 'switch', 'ap', 'server', 'nas', 'hypervisor', 'ups', 'printer', 'other']);

/** Ogni quanto si rilegge un apparato mentre la mappa si vede: ogni 10 minuti («Leggi ora» subito). */
export const SNMP_EVERY = 600_000;

/** Dopo quanto una lettura chiesta e mai tornata si da' per persa (si puo' richiedere). */
export const SNMP_LOST = 100_000;

/** Quante letture di processore e memoria si tengono per apparato (le linee della sezione «Salute»). */
export const SNMP_TRAIL = 30;

/** I tipi di interfaccia (IF-MIB ifType) delle prese di rete vere. */
const ETHERNET = new Set([6, 62, 69, 117]);
const WIRELESS = new Set([71]);
const GENERIC = new Set(KINDS.flatMap((kind) => L.every(kind.label)).map((label) => label.toLowerCase()));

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
/** Il PoE e lo Spanning Tree di una porta, la salute SMART e il ruolo di un disco (MapFeed.Snmp). */
const PORT_POE = new Set(['on', 'searching', 'off', 'fault', 'test']);
const PORT_STP = new Set(['forwarding', 'blocking', 'listening', 'learning', 'disabled', 'broken']);
const DISK_HEALTH = new Set(['ok', 'warning', 'critical', 'failing']);
const DISK_ROLES = new Set(['data', 'spare', 'cache']);
/** Lo stato di un volume (busy: si ricostruisce, si verifica, si espande) e quello di Internet che dice la console UniFi. */
const VOLUME_STATES = new Set(['ok', 'warning', 'busy', 'failed']);
const WAN_STATES = new Set(['ok', 'warning', 'error', 'unknown']);
/** I sensori della salute: cosa misurano, lo stato che dice l'apparato, l'unita'. */
const SENSOR_KINDS = new Set(['temperature', 'fan', 'power', 'voltage', 'current', 'watts', 'system']);
const SENSOR_STATES = new Set(['ok', 'warning', 'critical', 'failed']);
const SENSOR_UNITS = new Set(['°C', 'rpm', 'V', 'A', 'W']);
const POE_STATES = new Set(['on', 'off', 'faulty']);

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
  // dei watt, al decimo
  const watts = (value) => {
    const n = num(value);
    return n != null && n >= 0 && n < 100_000 ? Math.round(n * 10) / 10 : null;
  };
  const mbps = (value) => {
    const n = num(value);
    return n != null && n > 0 && n <= 1_000_000 ? Math.round(n) : 0;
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
      // gli scarti (pacchetti buttati con le code piene), se e' caduta e tornata dalla lettura di
      // prima, il PoE (on, searching, off, fault, test) e lo Spanning Tree della porta
      inDiscards: count(one?.inDiscards),
      outDiscards: count(one?.outDiscards),
      newInDiscards: count(one?.newInDiscards),
      newOutDiscards: count(one?.newOutDiscards),
      flapped: one?.flapped === true,
      poe: PORT_POE.has(one?.poe) ? one.poe : '',
      poeWatts: watts(one?.poeWatts),
      stp: PORT_STP.has(one?.stp) ? one.stp : '',
      // quanto regge la porta, quanto offre l'altro capo quando negozia, a quanto l'ha fermata chi
      // gestisce l'apparato (Mbit/s; 0: non si sa)
      maxSpeed: mbps(one?.maxSpeed),
      peerMax: mbps(one?.peerMax),
      limit: mbps(one?.limit),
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
    // i dati SMART che il NAS riassume: la salute, i settori danneggiati e i tentativi (in tutto e
    // nuovi dalla lettura di prima), la vita residua di un SSD, a cosa serve (data, spare, cache)
    health: DISK_HEALTH.has(one?.health) ? one.health : '',
    badSectors: count(one?.badSectors),
    newBadSectors: count(one?.newBadSectors),
    retries: count(one?.retries),
    newRetries: count(one?.newRetries),
    life: known(one?.life, 0, 100),
    role: DISK_ROLES.has(one?.role) ? one.role : '',
  }));
  const volumes = (Array.isArray(o.volumes) ? o.volumes : []).slice(0, 32).map((one) => ({
    name: text(one?.name, 60),
    level: text(one?.level, 30),
    state: VOLUME_STATES.has(one?.state) ? one.state : 'ok',
    detail: text(one?.detail, 60),
    bytes: bytes(one?.bytes),
    free: bytes(one?.free),
  }));
  // le linee Internet di un router (la console UniFi): accesa, quella in uso, la disponibilita' e la
  // latenza nel periodo, i controlli che non vanno, le cadute e gli avvisi recenti della console
  const share = (value) => {
    const n = num(value);
    return n != null && n >= 0 && n <= 100 ? Math.round(n * 100) / 100 : null;
  };
  const checks = (list) => (Array.isArray(list) ? list : []).slice(0, 8).map((one) => ({
    target: text(one?.target, 80),
    type: text(one?.type, 20),
    availability: share(one?.availability),
    latency: known(one?.latency, 0, 100_000),
  })).filter((one) => one.target);
  const wans = (Array.isArray(o.wans) ? o.wans : []).slice(0, 4).map((one) => ({
    name: text(one?.name, 20) || 'WAN',
    port: Math.max(0, Math.min(512, Math.round(num(one?.port) ?? 0))),
    up: typeof one?.up === 'boolean' ? one.up : null,
    active: one?.active === true,
    availability: share(one?.availability),
    period: count(one?.period) ?? 0,
    down: count(one?.down),
    latency: known(one?.latency, 0, 100_000),
    drops: count(one?.drops),
    alerting: checks(one?.alerting),
    checks: checks(one?.checks),
    status: WAN_STATES.has(one?.status) ? one.status : '',
    isp: text(one?.isp, 80),
    packetLoss: count(one?.packetLoss) ?? 0,
    highLatency: count(one?.highLatency) ?? 0,
    outages: count(one?.outages) ?? 0,
  }));
  return {
    ok: o.ok === true,
    error: text(o.error, 300),
    // il perche' in breve, come lo dice l'app ('noanswer', 'notlocal', ...): per i consigli
    failure: /^[a-z0-9-]{1,24}$/.test(o.failure ?? '') ? o.failure : '',
    address: text(o.address, 64),
    name: text(o.name, 80),
    description: text(o.description, 300),
    location: text(o.location, 120),
    uptime: count(o.uptime),
    // si e' riavviato dalla lettura di prima
    rebooted: o.rebooted === true,
    health: healthOf(o.health, { text, num, count, watts }),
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
    wans,
    // un consiglio per leggere di piu' (un UNAS letto dalla console: la chiave va creata sull'UNAS)
    hint: text(o.hint, 300),
  };
}

/**
 * La salute letta: CPU e memoria in % (null se non le dice), memoryBytes (0 se non si sa), i
 * sensori [{ kind, name, value, unit, state, high }], il PoE { budget, used, state } e lo Spanning
 * Tree (cambi di topologia in tutto, dalla lettura di prima, secondi dall'ultimo); null se la
 * lettura non dice niente di questo.
 */
function healthOf(raw, { text, num, count, watts }) {
  if (!raw || typeof raw !== 'object') return null;
  const percent = (value) => {
    const n = num(value);
    return n != null && n >= 0 && n <= 100 ? Math.round(n) : null;
  };
  const sensors = (Array.isArray(raw.sensors) ? raw.sensors : []).slice(0, 48).map((one) => {
    const value = num(one?.value);
    const high = num(one?.high);
    return {
      kind: SENSOR_KINDS.has(one?.kind) ? one.kind : '',
      name: text(one?.name, 60),
      value: value != null && Math.abs(value) < 1_000_000 ? Math.round(value * 100) / 100 : null,
      unit: SENSOR_UNITS.has(one?.unit) ? one.unit : '',
      state: SENSOR_STATES.has(one?.state) ? one.state : '',
      high: high != null && high > 0 && high < 1_000_000 ? Math.round(high * 10) / 10 : null,
    };
  }).filter((one) => one.kind && (one.value != null || one.state));
  const budget = watts(raw.poe?.budget);
  const poeState = POE_STATES.has(raw.poe?.state) ? raw.poe.state : '';
  const poe = raw.poe && typeof raw.poe === 'object' && (budget > 0 || poeState === 'faulty')
    ? { budget: budget ?? 0, used: watts(raw.poe.used) ?? 0, state: poeState }
    : null;
  const health = {
    cpu: percent(raw.cpu),
    memory: percent(raw.memory),
    memoryBytes: Math.max(0, Math.round(num(raw.memoryBytes) ?? 0)),
    sensors,
    poe,
    topologyChanges: count(raw.topologyChanges),
    newTopologyChanges: count(raw.newTopologyChanges),
    sinceTopologyChange: count(raw.sinceTopologyChange),
  };
  return health.cpu == null && health.memory == null && !sensors.length && !poe && health.topologyChanges == null ? null : health;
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
  up: L.T('accesa'),
  down: L.T('spenta'),
  disabled: L.T('disattivata'),
  absent: L.T('senza modulo'),
  testing: L.T('in prova'),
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
  const [n, one, many] = s < 90 ? [s, L.T('secondo'), L.T('secondi')]
    : s < 5400 ? [Math.round(s / 60), L.T('minuto'), L.T('minuti')]
      : s < 129600 ? [Math.round(s / 3600), L.T('ora'), L.T('ore')]
        : [Math.round(s / 86400), L.T('giorno'), L.T('giorni')];
  return `${n} ${n === 1 ? one : many}`;
}

/** Un numero intero con i punti delle migliaia: «1.234.567». */
/** Un numero intero coi punti delle migliaia: «12.400». */
export const whole = (n) => String(Math.round(n)).replace(/\B(?=(\d{3})+(?!\d))/g, L.thousands);

/** «negli ultimi 2 minuti», «nell'ultimo minuto», «negli ultimi 5 secondi». */
function lastText(window) {
  const span = window >= 90 ? durationText(window) : L.T`${Math.round(window) || 5} secondi`;
  return `${/^1 /.test(span) ? L.T('nell\'ultimo') : L.T('negli ultimi')} ${span.replace(/^1 /, '')}`;
}

/** «12 errori negli ultimi 2 minuti», «1 errore negli ultimi 5 secondi». */
export function errorsText(count, window) {
  return `${whole(count)} ${count === 1 ? L.T('errore') : L.T('errori')} ${lastText(window)}`;
}

/** «300 pacchetti scartati negli ultimi 2 minuti». */
export function discardsText(count, window) {
  return `${whole(count)} ${count === 1 ? L.T('pacchetto scartato') : L.T('pacchetti scartati')} ${lastText(window)}`;
}

/** La velocita' di una porta per esteso: «1 Gbit/s», «100 Mbit/s», «2,5 Gbit/s». */
export function mbpsText(mbps) {
  if (!mbps) return '';
  return mbps >= 1000 ? `${L.decimal(mbps / 1000)} Gbit/s` : `${mbps} Mbit/s`;
}

/** Dei watt: «4,5 W», «120 W». */
export function wattsText(watts) {
  return `${L.decimal(Math.round((watts ?? 0) * 10) / 10)} W`;
}

/** Lo Spanning Tree di una porta, quando non e' quello di tutti i giorni (inoltra o non c'e'). */
export const STP_TEXT = { blocking: L.T('bloccata'), broken: L.T('rotta'), listening: L.T('in ascolto'), learning: L.T('impara gli indirizzi') };

/** Gli scarti nuovi di una porta (entrata e uscita); null se la lettura non li conta. */
function droppedOf(iface) {
  return iface?.newInDiscards == null && iface?.newOutDiscards == null ? null : (iface.newInDiscards ?? 0) + (iface.newOutDiscards ?? 0);
}

/**
 * Tanti scarti da dirlo: almeno uno al secondo in media sulla finestra della lettura (e almeno
 * 10). Qualcuno ogni tanto e' normale: un picco di traffico riempie le code per un attimo.
 */
const manyDropped = (dropped, window) => dropped >= (window > 0 ? Math.max(10, window) : 100);

/**
 * La porta letta in una riga, per il titolo della presa e il riquadro col mouse sopra:
 * «accesa da 3 giorni · 1 Gbit/s full duplex · PoE 4,5 W · 12 errori negli ultimi 2 minuti».
 */
export function portText(iface, window = 0) {
  const live = portState(iface);
  if (!live?.state) return '';
  const parts = [`${PORT_STATES[live.state]}${iface.since != null && live.state !== 'absent' ? L.T` da ${durationText(iface.since)}` : ''}`];
  if (live.state === 'up') {
    // una porta Gigabit (o piu') a 100 Mbit/s o meno: lo si dice accanto alla velocita'
    const speed = mbpsText(iface.speed);
    const under = speed && slowerThanPort(iface) ? L.T` (porta da ${mbpsText(iface.maxSpeed)})` : '';
    const duplex = iface.duplex ? L.T`${iface.duplex} duplex` : '';
    if (speed || duplex) parts.push([speed + under, duplex].filter(Boolean).join(' '));
  }
  if (iface.poe === 'on') parts.push(`PoE${iface.poeWatts ? ` ${wattsText(iface.poeWatts)}` : ''}`);
  else if (iface.poe === 'fault') parts.push(L.T('PoE in errore'));
  if (live.errors) parts.push(errorsText(live.errors, window));
  const dropped = droppedOf(iface);
  if (dropped && manyDropped(dropped, window)) parts.push(discardsText(dropped, window));
  if (iface.flapped && live.state === 'up') parts.push(L.T('caduta e tornata dalla lettura di prima'));
  if (STP_TEXT[iface.stp]) parts.push(L.T`Spanning Tree: ${STP_TEXT[iface.stp]}`);
  return parts.join(' · ');
}

/**
 * Chi oggi va almeno a 1 Gbit/s: una porta verso di loro a 100 Mbit/s e' quasi sempre il cavo
 * (non telecamere, stampanti, UPS; e non gli apparati di rete, che a 100 ci sono ancora).
 */
const GIGABIT = new Set(['pc', 'laptop', 'server', 'nas', 'hypervisor']);
/**
 * Chi arriva spesso solo a 100 Mbit/s: una porta Gigabit verso di loro a 100 e' normale (le
 * stampanti piccole, i telefoni, le telecamere, le schede di rete degli UPS, la domotica).
 */
const SLOW_OK = new Set(['printer', 'phone', 'camera', 'ups', 'iot']);
/**
 * Una gabbia (SFP) detta dal nome o dalla descrizione («sfp-sfpplus1», «... SFP», «fiber»), anche
 * quando la presa non lo dice; non Te e Tw, che sono anche porte in rame (multi-gigabit).
 */
const cageLike = (iface) => /sfp|fib(er|re)|optic|transceiver/i.test(`${iface.name} ${iface.descr}`);
/** Una porta che regge almeno 1 Gbit/s e va a 100 Mbit/s o meno. */
const slowerThanPort = (iface) => iface.maxSpeed >= 1000 && iface.speed > 0 && iface.speed <= 100;
const LEVELS = { crit: 0, warn: 1, info: 2 };
/** Dal piu' grave: rossi, gialli, poi quello che e' solo da sapere. */
export const byLevel = (list) => list.sort((a, b) => LEVELS[a.level] - LEVELS[b.level]);
/** Il livello di un elenco di problemi: 'crit', 'warn' o '' (quelli da sapere non contano). */
export const levelOf = (list) => (list.some((one) => one.level === 'crit') ? 'crit' : list.some((one) => one.level === 'warn') ? 'warn' : '');

/**
 * I problemi di una porta letta, dal piu' grave: [{ level, rule, text }]. level 'crit' (rosso:
 * da sistemare), 'warn' (giallo: da guardare), 'info' (da sapere: una porta bloccata dallo
 * Spanning Tree e' un percorso di riserva, non un guasto). cable: il cavo della mappa sulla presa
 * ({ other, kind, speed }: il nome e il tipo di chi c'e' dall'altra parte, la velocita' scritta).
 * cage: la presa e' una gabbia (un modulo da 100 Mbit/s in una gabbia SFP e' normale).
 * rule: la regola dell'avviso sulla scheda (warnings.js).
 */
export function portProblems(iface, { window = 0, cable = null, cage = false } = {}) {
  const live = portState(iface);
  if (!live?.state) return [];
  const out = [];
  const add = (level, rule, text) => out.push({ level, rule, text });
  const other = cable ? L.quote(cable.other || L.T('un apparato')) : '';
  if (live.errors) add('crit', 'port-errors', errorsText(live.errors, window));
  if (cable && live.state === 'down') add('crit', 'port-down', L.T`spenta, ma c'è il cavo per ${other}`);
  if (cable && live.state === 'disabled') add('warn', 'port-disabled', L.T`disattivata, ma c'è il cavo per ${other}`);
  if (iface.poe === 'fault') add('crit', 'port-poe', L.T('PoE in errore: chi è collegato chiede troppa corrente, o il cavo è in corto'));
  if (iface.stp === 'broken') add('crit', 'port-stp', L.T('Spanning Tree: porta rotta (un anello, o una configurazione che non torna)'));
  if (live.half) add('warn', 'port-half', L.T('in half duplex'));
  if (live.state === 'up' && iface.speed) {
    const written = SPEED_MBPS[cable?.speed] ?? 0;
    const max = iface.maxSpeed ?? 0;
    const peer = iface.peerMax ?? 0;
    const them = cable ? other : L.T('l\'apparato collegato');
    // fissata da chi gestisce l'apparato (velocita' fissa, o annunciata solo fin li'): voluta
    const fixed = iface.limit > 0 && iface.speed >= iface.limit && (iface.limit <= 100 || (max > 0 && iface.limit < max));
    if (fixed) add('info', 'port-slow', L.T`fissata a ${mbpsText(iface.limit)} da chi gestisce l'apparato`);
    else if (slowerThanPort(iface) && !(cage || cageLike(iface))) {
      // una porta Gigabit (o piu') a 100 Mbit/s o meno. Il Gigabit usa le quattro coppie del cavo,
      // i 100 Mbit/s due: con una coppia rotta (o un cavo a quattro fili) la porta scende a 100
      const at = L.T`porta da ${mbpsText(max)} ferma a ${mbpsText(iface.speed)}`;
      const why = iface.speed === 100 ? L.T('quasi sempre il cavo (una coppia interrotta) o la presa') : L.T('un cavo rovinato, o la velocità fissata su uno dei due lati');
      if (peer >= 1000) add('warn', 'port-slow', L.T`${at}, ma anche ${them} regge ${mbpsText(peer)}: ${why}`);
      else if (peer > 0 && peer <= iface.speed && GIGABIT.has(cable?.kind)) add('warn', 'port-slow', L.T`${at}: ${them} si presenta solo a ${mbpsText(peer)}, guarda la sua scheda di rete (poi il cavo)`);
      else if (peer > 0 && peer <= iface.speed) add('info', 'port-slow', L.T`a ${mbpsText(iface.speed)}: ${them} non va oltre`);
      else if (written > iface.speed) add('warn', 'port-slow', L.T`${at}, ma il cavo è da ${cable.speed}`);
      else if (iface.speed === 100 && SLOW_OK.has(cable?.kind)) add('info', 'port-slow', L.T`a 100 Mbit/s verso ${other}: normale, se non va oltre`);
      else add('warn', 'port-slow', `${at}${cable ? L.T` verso ${other}` : ''}: ${why}`);
    } else if (iface.speed === 10) add('warn', 'port-slow', L.T('collegata a 10 Mbit/s'));
    else if (written > iface.speed) add('warn', 'port-slow', L.T`va a ${mbpsText(iface.speed)}, ma il cavo è da ${cable.speed}`);
    else if (iface.speed === 100 && !written && GIGABIT.has(cable?.kind)) add('warn', 'port-slow', L.T`va a 100 Mbit/s verso ${other}, che regge almeno 1 Gbit/s`);
  }
  const dropped = droppedOf(iface);
  if (dropped && manyDropped(dropped, window)) add('warn', 'port-discards', discardsText(dropped, window));
  if (iface.flapped && live.state === 'up') add('warn', 'port-flap', L.T('è caduta e tornata su dalla lettura di prima'));
  if (iface.stp === 'blocking') add('info', 'port-stp', L.T('bloccata dallo Spanning Tree: è un percorso di riserva'));
  return byLevel(out);
}

const liveCache = new WeakMap();

/**
 * Il cavo della mappa su una presa, come lo vuole portProblems: chi c'e' dall'altra parte e la
 * velocita' scritta. Quella di un cavo automatico non e' scritta: segue la porta, non dice cosa ci
 * si aspetta (un NAS a 100 Mbit/s resta da guardare).
 */
function cableOf(one) {
  if (!one) return null;
  const other = one.other && typeof one.other === 'object' ? one.other : null;
  return {
    other: other ? other.name || KIND[other.kind]?.label || '' : String(one.other ?? ''),
    kind: other?.kind ?? one.otherKind ?? '',
    speed: one.auto ? '' : one.speed ?? '',
  };
}

/**
 * Lo stato letto di ogni presa della scheda: Map('rj45:5' -> { iface, state, errors, half, text,
 * problems, level, alert }). Le prese vengono dal pannello della lettura (le porte vere); quelle con un
 * cavo che dice la sua porta (used: le porte usate della scheda, da usedPorts) anche senza
 * pannello. problems: i guai della porta (portProblems, coi cavi della mappa); level: il piu'
 * grave ('crit', 'warn' o ''); alert: lo stesso senza il cavo su una porta spenta (la seconda
 * spia della presa: quello lo dice la prima). Solo le prese che la scheda disegna.
 */
export function liveJacks(report, node, used = null) {
  if (!report?.ok || !node) return new Map();
  const key = `${node.ports}:${node.sfp}:${used ? [...used].map(([at, one]) => {
    const cable = cableOf(one);
    return `${at}=${one.label ?? ''}/${cable.other}/${cable.kind}/${cable.speed}`;
  }).join(',') : ''}`;
  let byNode = liveCache.get(report);
  if (!byNode) liveCache.set(report, byNode = new Map());
  const cached = byNode.get(node.id);
  if (cached?.key === key) return cached.value;
  const value = new Map();
  // le linee Internet con problemi (la console UniFi): il problema va anche sulla loro porta
  const wanAt = new Map(wanProblems(report).filter((one) => one.port).map((one) => [one.port, one]));
  const put = (at, iface) => {
    const live = portState(iface);
    if (!live?.state) return;
    const wan = wanAt.get(iface.index);
    const problems = byLevel([
      ...portProblems(iface, { window: report.errorWindow, cable: cableOf(used?.get(at)), cage: at.startsWith('cage:') }),
      ...(wan ? [{ level: wan.level, rule: 'port-wan', text: wan.portText }] : []),
    ]);
    // alert: la seconda spia della presa; il cavo su una porta spenta lo dice gia' la prima, rossa
    const alert = levelOf(problems.filter((one) => one.rule !== 'port-down'));
    value.set(at, { iface, ...live, text: portText(iface, report.errorWindow), problems, level: levelOf(problems), alert });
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
 * Quante porte del pannello sono accese, spente, disattivate, con errori o in half duplex, e con
 * un problema (rosso o giallo): { up, down, disabled, absent, testing, errors, half, problems, total }.
 */
export function portCounts(live) {
  const counts = { up: 0, down: 0, disabled: 0, absent: 0, testing: 0, errors: 0, half: 0, problems: 0, total: 0 };
  for (const one of live.values()) {
    counts.total++;
    if (one.state in counts) counts[one.state]++;
    if (one.errors) counts.errors++;
    if (one.half) counts.half++;
    if (one.level) counts.problems++;
  }
  return counts;
}

// ------------------------------------------------------------------ salute e dischi

const WORDS = {
  temperature: L.T('Temperatura'),
  fan: L.T('Ventola'),
  power: L.T('Alimentatore'),
  voltage: L.T('Tensione'),
  current: L.T('Corrente'),
  watts: L.T('Consumo'),
  system: L.T('Stato'),
};
/** Un nome che dice gia' cosa misura il sensore: «Ventola di sistema» non diventa «Ventola Ventola di sistema». */
const SAYS = {
  temperature: /temp/i,
  fan: /ventol|\bfan/i,
  power: /aliment|power|psu/i,
  voltage: /tension|volt/i,
  current: /corrent|current/i,
  watts: /consum|potenz|power|watt/i,
  system: /./,
};
/** I nomi dei sensori di RouterOS in italiano: «cpu-temperature» e' la CPU, «fan1-speed» la ventola 1. */
const ROUTEROS_NAMES = [
  [/^cpu-temperature$/, 'CPU'],
  [/^temperature$/, L.T('Apparato')],
  [/^board-temperature(\d*)$/, `${L.In('sensore', 'Scheda')} $1`],
  [/^switch-temperature$/, 'Switch'],
  [/^sfp-temperature$/, 'SFP'],
  [/^phy-temperature$/, 'PHY'],
  [/^fan(\d*)-speed$/, `${L.T('Ventola')} $1`],
  [/^fan-state$/, L.T('Ventole')],
  [/^psu(\d*)-state$/, `${L.T('Alimentatore')} $1`],
  [/^psu(\d*)-voltage$/, `${L.T('Alimentatore')} $1`],
  [/^psu(\d*)-current$/, `${L.T('Alimentatore')} $1`],
  [/^power-consumption$/, L.T('Apparato')],
  [/^poe-out-consumption$/, L.T('PoE in uscita')],
  [/^voltage$/, L.T('Ingresso')],
  [/^current$/, L.T('Ingresso')],
  // i nomi semplici degli altri (ENTITY-SENSOR, Cisco): «Fan 2», «Power Supply A»
  [/^fan[\s_-]*(\d+)$/i, `${L.T('Ventola')} $1`],
  [/^power[\s_-]*supply[\s_-]*([a-z0-9]{0,3})$/i, `${L.T('Alimentatore')} $1`],
];

/** Il nome di un sensore da mostrare: quelli di RouterOS e i piu' semplici in italiano, gli altri come li dice l'apparato. */
export function sensorName(sensor) {
  const name = String(sensor?.name ?? '').trim();
  for (const [pattern, said] of ROUTEROS_NAMES) {
    if (pattern.test(name)) return name.replace(pattern, said).trim();
  }
  return name;
}

/** Il sensore detto con quello che misura: «Temperatura CPU», «Ventola di sistema», «Alimentatore PS1». */
export function sensorTitle(sensor) {
  const name = sensorName(sensor);
  const word = WORDS[sensor?.kind] ?? L.T('Sensore');
  if (!name) return word;
  if (SAYS[sensor.kind]?.test(name)) return name;
  if (L.code === 'en') return `${name[0].toUpperCase()}${name.slice(1)} ${word.toLowerCase()}`; // «CPU temperature»
  // «Temperatura sistema», ma «Temperatura CPU»
  return `${word} ${/^[A-ZÀ-Ý][a-zà-ÿ]/.test(name) ? name[0].toLowerCase() + name.slice(1) : name}`;
}

/** Il valore di un sensore: «56 °C», «4.200 giri/min», «12,1 V»; vuoto se dice solo lo stato. */
export function sensorValue(sensor) {
  if (sensor?.value == null) return '';
  const value = sensor.unit === 'rpm' || sensor.unit === '°C' ? Math.round(sensor.value) : Math.round(sensor.value * 10) / 10;
  const said = sensor.unit === 'rpm' ? whole(value) : L.decimal(value);
  return `${said} ${sensor.unit === 'rpm' ? L.T('giri/min') : sensor.unit}`.trim();
}

/** Le temperature dei chip (processore, ASIC, PHY) reggono di piu' di quelle dell'aria dentro l'apparato. */
const SILICON = /cpu|processor|processore|soc|core|asic|switch|phy|chip|hotspot|die\b/i;

/**
 * Quanto e' grave un sensore: 'crit', 'warn' o ''. Lo stato che dice l'apparato prima; per le
 * temperature anche il valore: oltre la soglia dell'apparato (gialla 5 gradi prima) o, se non la
 * dice, 90/100 °C per i chip e 75/90 °C per il resto. Una ventola ferma senza stato non e' un
 * guaio: tante si fermano da sole quando fa fresco.
 */
export function sensorLevel(sensor) {
  const said = sensor.state === 'critical' || sensor.state === 'failed' ? 'crit' : sensor.state === 'warning' ? 'warn' : '';
  if (said || sensor.kind !== 'temperature' || sensor.value == null) return said;
  const [warm, hot] = sensor.high ? [sensor.high - 5, sensor.high] : SILICON.test(sensor.name) ? [90, 100] : [75, 90];
  return sensor.value >= hot ? 'crit' : sensor.value >= warm ? 'warn' : '';
}

const SENSOR_STATE_TEXT = { ok: L.T('funziona'), warning: L.T('da controllare'), critical: L.T('critico'), failed: L.T('non funziona') };
const SENSOR_RULE = { temperature: 'health-temperature', fan: 'health-fan', power: 'health-power', voltage: 'health-power', current: 'health-power', watts: 'health-power', system: 'health-sensor' };

/** Lo stato di un sensore a parole: «funziona», «non funziona»; vuoto se l'apparato non lo dice. */
export const sensorStateText = (sensor) => SENSOR_STATE_TEXT[sensor?.state] ?? '';

/**
 * I problemi della salute di un apparato letto, dal piu' grave: [{ level, rule, text, what }].
 * what: la riga della sezione «Salute» a cui si riferiscono ('uptime', 'cpu', 'memory',
 * 'sensor:3', 'poe', 'stp'). Il processore dal 85% (rosso dal 95), la memoria dal 90% (dal 97),
 * i sensori (sensorLevel), il PoE guasto o quasi tutto usato, lo Spanning Tree che cambia spesso,
 * un riavvio dalla lettura di prima o nell'ultima ora.
 */
export function healthProblems(report) {
  const out = [];
  if (!report?.ok) return out;
  const health = report.health;
  const add = (level, rule, text, what) => out.push({ level, rule, text, what });
  if (report.rebooted) add('warn', 'health-reboot', L.T`Si è riavviato dalla lettura di prima${report.uptime != null ? L.T`: acceso da ${durationText(report.uptime)}` : ''}`, 'uptime');
  else if (report.uptime != null && report.uptime < 3600) add('warn', 'health-reboot', L.T`Acceso da ${durationText(report.uptime)}: si è riavviato da poco`, 'uptime');
  if (health?.cpu != null && health.cpu >= 85) add(health.cpu >= 95 ? 'crit' : 'warn', 'health-cpu', L.T`Processore al ${health.cpu}%`, 'cpu');
  if (health?.memory != null && health.memory >= 90) add(health.memory >= 97 ? 'crit' : 'warn', 'health-memory', L.T`Memoria al ${health.memory}%`, 'memory');
  for (const [i, sensor] of (health?.sensors ?? []).entries()) {
    const level = sensorLevel(sensor);
    if (!level) continue;
    const value = sensorValue(sensor);
    const state = sensor.state && sensor.state !== 'ok' ? sensorStateText(sensor) : '';
    const limit = sensor.kind === 'temperature' && sensor.high ? L.T` (soglia ${Math.round(sensor.high)} °C)` : '';
    add(level, SENSOR_RULE[sensor.kind] ?? 'health-sensor', `${sensorTitle(sensor)}: ${[value, state].filter(Boolean).join(', ') || L.T('da controllare')}${limit}`, `sensor:${i}`);
  }
  const poe = health?.poe;
  if (poe?.state === 'faulty') add('crit', 'health-poe', L.T('PoE guasto: l\'apparato non dà corrente alle porte'), 'poe');
  else if (poe?.budget > 0 && poe.used / poe.budget >= 0.9) {
    add('warn', 'health-poe', L.T`PoE quasi esaurito: ${wattsText(poe.used)} di ${wattsText(poe.budget)} (${Math.round((100 * poe.used) / poe.budget)}%)`, 'poe');
  }
  if (health?.newTopologyChanges >= 3) {
    add('warn', 'health-stp', L.T`Spanning Tree: la rete è cambiata ${health.newTopologyChanges} volte dalla lettura di prima`, 'stp');
  }
  return byLevel(out);
}

/** Il disco sta in un alloggiamento della scheda: tutti, tranne le cache interne (M.2). */
export const inBay = (disk) => !(disk?.role === 'cache' && /^M\.2\b/i.test(disk.name ?? ''));

/**
 * Dov'e' un disco: «Alloggiamento 3», o il nome della sua presa se e' una cache interna (le M.2 di
 * un UNAS: «M.2 1», che non e' un cassetto sulla scheda). lower: a meta' frase («alloggiamento 3»).
 */
export function diskPlace(disk, lower = false) {
  if (!inBay(disk)) return disk.name;
  const slot = disk?.slot || '?';
  return lower ? L.T`alloggiamento ${slot}` : L.T`Alloggiamento ${slot}`;
}

const DISK_HEALTH_TEXT = { ok: L.T('buona'), warning: L.T('da controllare'), critical: L.T('critica'), failing: L.T('sta per guastarsi') };
/** La salute SMART di un disco a parole: «buona», «critica». */
export const diskHealthText = (disk) => DISK_HEALTH_TEXT[disk?.health] ?? '';

/** Un disco caldo: gli HDD dai 55 °C (rosso dai 60), SSD e NVMe dai 70 (dagli 80). */
export function diskHeat(disk) {
  if (!disk?.celsius) return '';
  const [warm, hot] = disk.kind === 'ssd' || disk.kind === 'nvme' ? [70, 80] : [55, 60];
  return disk.celsius >= hot ? 'crit' : disk.celsius >= warm ? 'warn' : '';
}

/**
 * I problemi di un disco, dal piu' grave: [{ level, rule, text }]. Lo stato che dice il NAS
 * (guasto, da controllare), la salute SMART, i settori danneggiati (rossi se sono nuovi), la
 * temperatura, la vita residua di un SSD (dal 20%, rossa dal 5), i tentativi di lettura nuovi.
 */
export function diskProblems(disk) {
  const out = [];
  if (!disk || disk.state === 'empty') return out;
  const add = (level, rule, text) => out.push({ level, rule, text });
  if (disk.state === 'failed') add('crit', 'disk-failed', L.T('guasto'));
  else if (disk.state === 'warning') add('warn', 'disk-warning', L.T('da controllare'));
  if (disk.health === 'critical' || disk.health === 'failing') add('crit', 'disk-smart', L.T`salute SMART ${DISK_HEALTH_TEXT[disk.health]}`);
  else if (disk.health === 'warning') add('warn', 'disk-smart', L.T('salute SMART da controllare'));
  if (disk.newBadSectors) {
    add('crit', 'disk-sectors', `${whole(disk.newBadSectors)} ${disk.newBadSectors === 1 ? L.T('settore danneggiato nuovo') : L.T('settori danneggiati nuovi')}${disk.badSectors > disk.newBadSectors ? L.T` (${whole(disk.badSectors)} in tutto)` : ''}`);
  } else if (disk.badSectors) {
    add('warn', 'disk-sectors', `${whole(disk.badSectors)} ${disk.badSectors === 1 ? L.T('settore danneggiato') : L.T('settori danneggiati')}`);
  }
  const heat = diskHeat(disk);
  if (heat) add(heat, 'disk-hot', `${heat === 'crit' ? L.T('troppo caldo') : L.T('caldo')} (${disk.celsius} °C)`);
  if (disk.life != null && disk.life <= 20) add(disk.life <= 5 ? 'crit' : 'warn', 'disk-life', L.T`vita residua ${disk.life}%`);
  if (disk.newRetries) add('warn', 'disk-retries', `${whole(disk.newRetries)} ${disk.newRetries === 1 ? L.T('tentativo di lettura nuovo') : L.T('tentativi di lettura nuovi')}`);
  return byLevel(out);
}

/**
 * I problemi del disco oltre allo stato che dice il NAS (guasto, da controllare): dove lo stato
 * si vede gia' (la spia, l'intestazione, il testo del NAS), si elencano solo questi.
 */
export function diskOtherProblems(problems) {
  return problems.filter((one) => one.rule !== 'disk-failed' && one.rule !== 'disk-warning');
}

// ------------------------------------------------------------------ Internet (le WAN di un router)

/** Il nome di una linea: «WAN», «WAN 2». */
export const wanName = (wan) => String(wan?.name || 'WAN').replace(/^WAN\s*(\d+)$/i, 'WAN $1');

/** Una percentuale all'italiana, al decimo: «97,4%», «100%». */
export const percentText = (value) => `${L.decimal(Math.round(value * 10) / 10)}%`;

/** Il periodo delle statistiche: «nelle ultime 24 ore», «negli ultimi 7 giorni»; '' se non lo dice. */
export function periodText(seconds) {
  if (!seconds) return '';
  const hours = Math.round(seconds / 3600);
  if (hours <= 1) return L.T('nell\'ultima ora');
  if (hours <= 48) return L.T`nelle ultime ${hours} ore`;
  return L.T`negli ultimi ${Math.round(hours / 24)} giorni`;
}

/** La presa di una linea sul pannello letto: { key: 'rj45:9', name: 'porta 9' }; null se non si sa. */
export function wanJack(report, wan) {
  const port = wan?.port ? (report?.ports ?? []).find((one) => one.index === wan.port) : null;
  if (!port) return null;
  return port.kind === 'sfp' ? { key: `cage:${port.number}`, name: `SFP ${port.number}` } : { key: `rj45:${port.number}`, name: L.T`porta ${port.number}` };
}

/** Un controllo della console in breve: «1.1.1.1 risponde male (91,2%, 210 ms)». */
const checkText = (check) => {
  const said = [check.availability != null ? percentText(check.availability) : '', check.latency != null ? L.T`${whole(check.latency)} ms` : ''].filter(Boolean).join(', ');
  return L.T`${check.target} risponde male${said ? ` (${said})` : ''}`;
};

/**
 * I problemi di una linea Internet, dal piu' grave: [{ level, text }]. Giu' (rossa se e' quella in
 * uso, gialla se e' di scorta); la disponibilita' (gialla sotto il 99%, rossa sotto il 95); la
 * latenza media (gialla dai 100 ms, rossa dai 300); i controlli della console che rispondono male;
 * lo stato che dice la console (la «connessione scarsa» di UniFi); le cadute; gli avvisi recenti
 * (perdita di pacchetti, latenza alta, interruzioni).
 */
export function wanIssues(wan) {
  const out = [];
  if (!wan) return out;
  const add = (level, text) => out.push({ level, text });
  if (wan.up === false) {
    add(wan.active ? 'crit' : 'warn', L.T('non ha collegamento'));
    return out;
  }
  if (wan.availability != null && wan.availability < 99) {
    const when = periodText(wan.period);
    add(wan.availability < 95 ? 'crit' : 'warn', L.T`disponibile al ${percentText(wan.availability)}${when ? ` ${when}` : ''}${wan.down ? L.T`, ferma ${durationText(wan.down)}` : ''}`);
  }
  if (wan.latency != null && wan.latency >= 100) add(wan.latency >= 300 ? 'crit' : 'warn', L.T`latenza media ${whole(wan.latency)} ms`);
  for (const check of wan.alerting) add('warn', checkText(check));
  if (wan.status === 'error') add('crit', L.T('la console dice che Internet non va'));
  else if (wan.status === 'warning') add('warn', L.T('la console la dà scarsa'));
  if (wan.drops) add('warn', `${whole(wan.drops)} ${wan.drops === 1 ? L.T('caduta') : L.T('cadute')}`);
  const recent = [[wan.packetLoss, L.T('perdita di pacchetti'), L.T('perdite di pacchetti')], [wan.highLatency, L.T('latenza alta'), L.T('latenze alte')], [wan.outages, L.T('interruzione'), L.T('interruzioni')]]
    .filter(([n]) => n > 0).map(([n, one, many]) => `${n} ${n === 1 ? one : many}`);
  if (recent.length) add('warn', L.T`${andText(recent)} nelle ultime 24 ore`);
  return byLevel(out);
}

/** Com'e' una linea, in una parola per la scheda: { state, label }. */
export function wanState(wan) {
  if (wan?.up === false) return { state: 'down', label: wan.active ? L.T('Giù') : L.T('Di scorta, giù') };
  const level = levelOf(wanIssues(wan));
  if (level) return { state: level === 'crit' ? 'bad' : 'poor', label: level === 'crit' ? L.T('Pessima') : L.T('Scarsa') };
  if (!wan?.active) return { state: 'standby', label: L.T('Di scorta') };
  return wan.availability != null || wan.latency != null || wan.status === 'ok' ? { state: 'good', label: L.T('Buona') } : { state: 'unknown', label: L.T('In uso') };
}

/**
 * Le linee Internet con problemi di un router letto, dalla piu' grave: [{ level, rule, title,
 * text, short, portText, issues, port, key, what, wan }]. rule: 'wan-down' (la linea in uso non
 * ha collegamento), 'wan-backup' (quella di scorta), 'wan-poor' (la connessione scarsa). text: tutto,
 * per la diagnostica; short: il titolo dell'avviso; portText: il problema della sua porta.
 */
export function wanProblems(report) {
  const out = [];
  if (!report?.ok) return out;
  for (const [i, wan] of (report.wans ?? []).entries()) {
    const issues = wanIssues(wan);
    const level = levelOf(issues);
    if (!level) continue;
    const jack = wanJack(report, wan);
    const line = `${wanName(wan)}${jack ? ` (${jack.name})` : ''}`;
    const down = wan.up === false;
    const title = down ? (wan.active ? L.T('Internet giù') : L.T('Linea di scorta giù')) : L.T('Connessione a Internet scarsa');
    const said = issues.map((one) => one.text);
    out.push({
      level,
      rule: down ? (wan.active ? 'wan-down' : 'wan-backup') : 'wan-poor',
      title,
      text: down ? L.T`${title}: la ${line} non ha collegamento` : L.T`${title} sulla ${line}: ${said.join(' · ')}`,
      short: down ? L.T`${title}: la ${line} non ha collegamento` : L.T`${title} sulla ${line}: ${said.slice(0, 2).join(' · ')}`,
      portText: down ? (wan.active ? L.T('Internet giù: la linea non ha collegamento') : L.T('linea Internet di scorta senza collegamento')) : L.T`connessione a Internet scarsa: ${said.slice(0, 2).join(', ')}`,
      issues,
      port: wan.port,
      key: jack?.key ?? '',
      what: `wan:${i}`,
      wan,
    });
  }
  return byLevel(out);
}

/** «a, b e c». */
const andText = (items) => (items.length <= 1 ? items[0] ?? '' : L.T`${items.slice(0, -1).join(', ')} e ${items[items.length - 1]}`);

/** Cosa ha controllato la salute, quando va tutto bene: «processore, memoria e 6 sensori nella norma». */
export function healthChecked(health) {
  if (!health) return '';
  const said = [];
  if (health.cpu != null) said.push(L.T('processore'));
  if (health.memory != null) said.push(L.T('memoria'));
  if (health.sensors.length) said.push(health.sensors.length === 1 ? L.T('1 sensore') : L.T`${health.sensors.length} sensori`);
  if (health.poe) said.push('PoE');
  if (health.topologyChanges != null) said.push(L.T('Spanning Tree'));
  return said.length ? L.T`${andText(said)} nella norma` : '';
}

/** Lo Spanning Tree in breve: «12 cambi di topologia, l'ultimo 3 giorni fa (3 dalla lettura di prima)». */
export function stpText(health) {
  if (health?.topologyChanges == null) return '';
  const n = health.topologyChanges;
  const last = health.sinceTopologyChange != null && n > 0 ? L.T`, l'ultimo ${durationText(health.sinceTopologyChange)} fa` : '';
  const fresh = health.newTopologyChanges ? L.T` (${health.newTopologyChanges} dalla lettura di prima)` : '';
  return `${n === 0 ? L.T('nessun cambio di topologia') : n === 1 ? L.T('1 cambio di topologia') : L.T`${whole(n)} cambi di topologia`}${last}${fresh}`;
}

/** La RAM si conta in potenze di 2: 8 GB sono 8 x 1024^3 byte. */
export function ramText(bytes) {
  const gb = bytes / 2 ** 30;
  if (gb >= 1) return `${L.decimal(gb >= 10 ? Math.round(gb) : Math.round(gb * 10) / 10)} GB`;
  return `${Math.max(1, Math.round(bytes / 2 ** 20))} MB`;
}

/** La memoria in parole: «48% di 8 GB». */
export function memoryText(health) {
  if (health?.memory == null) return '';
  return `${health.memory}%${health.memoryBytes ? L.T` di ${ramText(health.memoryBytes)}` : ''}`;
}

/** Il PoE in parole: «46 W di 370 W (12%)», «guasto». */
export function poeText(poe) {
  if (!poe) return '';
  if (poe.state === 'faulty') return L.T('guasto');
  return poe.budget > 0 ? L.T`${wattsText(poe.used)} di ${wattsText(poe.budget)} (${Math.round((100 * poe.used) / poe.budget)}%)` : wattsText(poe.used);
}

const DISK_WORDS = { ok: L.T('funziona'), warning: L.T('da controllare'), failed: L.T('guasto'), empty: L.T('vuoto'), busy: L.T('in lavoro') };
const KIND_WORDS = { hdd: 'HDD', ssd: 'SSD', nvme: 'NVMe' };

/**
 * Tutto quello che la lettura dice di un apparato, in testo da incollare (un ticket, una mail,
 * una nota): chi e', com'e' la salute, le porte una per una, i dischi e i volumi, l'UPS, e i
 * problemi trovati in cima. live: le prese lette (liveJacks). Niente credenziali: dell'accesso
 * si dice solo il protocollo.
 */
export function diagnosticsText(node, report, live = new Map(), at = new Date()) {
  const lines = [];
  const line = (label, value) => {
    if (value) lines.push(`${label}: ${value}`);
  };
  const kind = KIND[node?.kind]?.label ?? '';
  lines.push(L.T`DuckNote · diagnostica di ${node?.name || kind || L.T('un apparato')}`);
  line(L.T('Indirizzo'), report.address || node?.host || '');
  line(L.T('Letto'), L.T`${(report.seenAt ? new Date(report.seenAt) : at).toLocaleString(L.locale, { dateStyle: 'short', timeStyle: 'short' })} via ${sourceText(report)}${report.source === 'snmp' ? ` ${report.version}` : ''}`);
  line(L.T('Nome'), report.name);
  line(L.T('Modello'), [modelText(report.vendor, report.model), report.serial ? L.T`seriale ${report.serial}` : '', report.firmware ? L.T`firmware ${report.firmware}` : ''].filter(Boolean).join(' · '));
  line(L.T('Posizione'), report.location);
  if (report.uptime != null) line(L.T('Acceso da'), `${durationText(report.uptime)}${report.rebooted ? L.T(' (si è riavviato dalla lettura di prima)') : ''}`);

  const ports = [...live].sort(([a], [b]) => {
    const [ka, na] = a.split(':');
    const [kb, nb] = b.split(':');
    return ka === kb ? Number(na) - Number(nb) : ka === 'rj45' ? -1 : 1;
  });
  const jack = (key, one) => `${key.startsWith('cage:') ? 'SFP' : L.T('Porta')} ${key.split(':')[1]}${one.iface.name || one.iface.descr ? ` (${one.iface.name || one.iface.descr})` : ''}`;
  const disks = report.disks ?? [];
  const problems = [
    ...healthProblems(report).map((one) => ({ level: one.level, text: one.text })),
    ...wanProblems(report).map((one) => ({ level: one.level, text: one.text })),
    // il problema della linea sulla sua porta l'ha gia' detto la riga della linea
    ...ports.flatMap(([key, one]) => one.problems.filter((p) => p.level !== 'info' && p.rule !== 'port-wan').map((p) => ({ level: p.level, text: `${jack(key, one)}: ${p.text}` }))),
    ...disks.flatMap((disk) => diskProblems(disk).map((p) => ({ level: p.level, text: `${diskPlace(disk)}${disk.model ? ` (${disk.model})` : ''}: ${p.text}` }))),
    ...(report.volumes ?? []).flatMap((volume) => {
      const name = `Volume ${volume.name || '?'}`;
      const used = volume.bytes > 0 ? (volume.bytes - volume.free) / volume.bytes : 0;
      return [
        volume.state === 'failed' || volume.state === 'warning' ? { level: volume.state === 'failed' ? 'crit' : 'warn', text: `${name}: ${volume.state === 'failed' ? L.T('guasto') : L.T('degradato')}` } : null,
        used >= 0.9 ? { level: used >= 0.97 ? 'crit' : 'warn', text: L.T`${name}: pieno al ${Math.floor(used * 100)}%` } : null,
      ].filter(Boolean);
    }),
  ];
  byLevel(problems);
  lines.push('');
  if (problems.length) {
    lines.push(L.T`Esito: ${problems.length === 1 ? L.T('1 problema') : L.T`${problems.length} problemi`}`);
    for (const one of problems) lines.push(`${one.level === 'crit' ? '[!!]' : '[!]'} ${one.text}`);
  } else {
    lines.push(L.T('Esito: nessun problema'));
  }

  const health = report.health;
  if (health) {
    lines.push('', L.T('Salute'));
    line(L.T('Processore'), health.cpu != null ? `${health.cpu}%` : '');
    line(L.T('Memoria'), memoryText(health));
    for (const sensor of health.sensors) line(sensorTitle(sensor), [sensorValue(sensor), sensor.state ? sensorStateText(sensor) : ''].filter(Boolean).join(', '));
    line('PoE', poeText(health.poe));
    line(L.T('Spanning Tree'), stpText(health));
  }

  if (report.wans?.length) {
    lines.push('', L.T('Internet'));
    for (const wan of report.wans) {
      const jackOfWan = wanJack(report, wan);
      const said = [
        wanState(wan).label,
        wan.isp,
        wan.availability != null ? L.T`disponibile al ${percentText(wan.availability)}${wan.period ? ` ${periodText(wan.period)}` : ''}` : '',
        wan.latency != null ? L.T`latenza media ${whole(wan.latency)} ms` : '',
        wan.drops ? `${whole(wan.drops)} ${wan.drops === 1 ? L.T('caduta') : L.T('cadute')}` : '',
      ].filter(Boolean).join(' · ');
      lines.push(`${wanName(wan)}${jackOfWan ? ` (${jackOfWan.name})` : ''}${wan.active ? L.T(', in uso') : ''}: ${said}`);
      for (const check of wan.checks) {
        lines.push(`  ${check.target}: ${[check.availability != null ? percentText(check.availability) : '', check.latency != null ? L.T`${whole(check.latency)} ms` : ''].filter(Boolean).join(' · ') || L.T('nessun dato')}`);
      }
    }
  }

  if (ports.length) {
    const counts = portCounts(live);
    const said = [[counts.up, L.T('accesa'), L.T('accese')], [counts.down, L.T('spenta'), L.T('spente')], [counts.disabled, L.T('disattivata'), L.T('disattivate')], [counts.absent, L.T('senza modulo'), L.T('senza modulo')]]
      .filter(([n]) => n > 0).map(([n, one, many]) => `${n} ${n === 1 ? one : many}`);
    lines.push('', L.T`Porte: ${said.join(' · ')}`);
    for (const [key, one] of ports) lines.push(`${jack(key, one)}: ${one.text}${one.iface.alias ? ` · ${L.quote(one.iface.alias)}` : ''}`);
  }

  if (disks.length || report.volumes?.length) {
    lines.push('', L.T('Dischi'));
    for (const disk of disks) {
      if (disk.state === 'empty') {
        lines.push(L.T`${diskPlace(disk)}: vuoto`);
        continue;
      }
      lines.push(`${diskPlace(disk)}: ${[disk.model || disk.name, disk.bytes ? bytesText(disk.bytes) : '', KIND_WORDS[disk.kind] ?? '', disk.celsius ? `${disk.celsius} °C` : '', DISK_WORDS[disk.state],
        disk.health ? `SMART ${diskHealthText(disk)}` : '',
        disk.badSectors != null ? `${whole(disk.badSectors)} ${disk.badSectors === 1 ? L.T('settore danneggiato') : L.T('settori danneggiati')}` : '',
        disk.retries != null ? L.T`${whole(disk.retries)} ${disk.retries === 1 ? L.T('tentativo') : L.T('tentativi')} di lettura` : '',
        disk.life != null ? L.T`vita residua ${disk.life}%` : ''].filter(Boolean).join(' · ')}`);
    }
    for (const volume of report.volumes ?? []) {
      const used = volume.bytes ? L.T`${bytesText(Math.max(0, volume.bytes - volume.free))} usati di ${bytesText(volume.bytes)}` : '';
      // un volume che va bene «funziona»; gli altri con quello che dice il NAS (In ricostruzione, Degraded)
      const said = volume.state === 'ok' ? DISK_WORDS.ok : volume.detail || DISK_WORDS[volume.state];
      lines.push(L.T`Volume ${volume.name || '?'}${volume.level ? ` (${volume.level})` : ''}: ${[used, said].filter(Boolean).join(' · ')}`);
    }
  }

  const ups = report.ups;
  if (ups) {
    lines.push('', 'UPS');
    line(L.T('Batteria'), [ups.charge != null ? `${ups.charge}%` : '', ups.minutes != null ? L.T`${ups.minutes} min di autonomia` : '', ups.onBattery ? L.T('a batteria') : '', ups.replace ? L.T('da sostituire') : ''].filter(Boolean).join(' · '));
    line(L.T('Carico'), ups.load != null ? `${ups.load}%${ups.watts ? ` · ${ups.watts} W` : ''}` : '');
    line(L.T('Allarmi'), ups.alarms.join(', '));
  }
  return `${lines.join('\n').replace(/\n{3,}/g, '\n\n').trim()}\n`;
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

// ------------------------------------------------------------------ collegamento automatico

/** Chi ha le porte a cui un apparato si attacca, e chi visto dietro una porta dice che li' c'e' altra rete. */
export const WIRING_KINDS = new Set(['switch', 'router', 'firewall', 'ap']);

/** Chi non si attacca a una porta: Internet, e le VM e i container (stanno sul loro virtualizzatore). */
export const NO_AUTO_WIRE = new Set(['internet', 'vm', 'container']);

/** Chi sta sopra fra gli apparati di rete: un firewall sopra un router, sopra uno switch, sopra un AP. */
const WIRING_RANK = { firewall: 1, router: 2, switch: 3, ap: 4 };
const GUESTS = new Set(['vm', 'container']);

/**
 * Dove si attacca un apparato appena messo sulla mappa (fresh), secondo le letture degli apparati
 * di rete (readings: [{ node, report }]): i cavi da fare, [{ a, b, extra, owner, label, via }]
 * (a: chi lo vede, con la sua porta in pa; extra come nelle proposte, auto: la velocita' segue le
 * letture). Prima i vicini LLDP, CDP e MNDP: un vicino si presenta solo sulla porta a cui e'
 * attaccato, quindi ognuno e' un cavo (piu' porte dello stesso apparato: un aggregato). Senza
 * vicini, la tabella MAC: le porte libere dove passa il suo MAC, nessun vicino che non sia lui e
 * nessun apparato di rete della mappa che gli stia sopra (quelle portano altrove). Su una porta di
 * rame un apparato qualunque dev'esserci da solo (con le sue VM e i suoi container): altri MAC
 * vogliono dire qualcosa in mezzo (uno switch non gestito, un AP, un telefono IP) o un uplink; uno
 * switch o un AP invece ha dietro i suoi, e su una radio i client sono tanti. Una porta col cavo
 * verso uno switch della mappa che non si legge, e che non ha sotto altri apparati di rete, vuol
 * dire che sta dietro di lui (un telefono o un portatile solo dietro un AP). Fra piu' candidati vince
 * quello piu' in basso nell'albero, poi quello con meno della meta' dei MAC sulla porta. Se nessuno
 * lo vede ma lui si fa leggere, il suo vicino: se e' uno solo fra gli apparati di rete della mappa
 * e la sua porta e' libera. Vuoto se non e' chiaro: restano le proposte della scheda.
 */
export function autoWires(map, fresh, { readings = [], hostOf = () => null, tree = null, reports = [], kindBetween = () => 'eth' } = {}) {
  if (!fresh || NO_AUTO_WIRE.has(fresh.kind)) return [];
  const index = nodeIndex(map, hostOf, reports);
  const isFresh = (one) => one?.id === fresh.id;
  const read = new Set(readings.filter((one) => one.report?.ok).map((one) => one.node.id));
  // sta sopra al nuovo: per un apparato qualunque ogni apparato di rete, per uno di rete chi ha rango pari o piu' alto
  const above = (one) => WIRING_KINDS.has(one.kind) && (!WIRING_KINDS.has(fresh.kind) || WIRING_RANK[one.kind] <= WIRING_RANK[fresh.kind]);
  // dietro uno switch che non si legge: se sotto non ha altri apparati di rete (il nuovo potrebbe
  // stare dietro di loro), e un telefono o un portatile solo dietro un AP (altrove, un AP che manca)
  const onlyBehind = (one) => !(tree?.children?.get(one.id) ?? []).some((id) => WIRING_KINDS.has(map.nodes.find((node) => node.id === id)?.kind))
    && (one.kind === 'ap' || !['phone', 'laptop'].includes(fresh.kind));
  const direct = new Map();
  const seen = [];
  for (const { node: owner, report } of readings) {
    if (!report?.ok || isFresh(owner) || !WIRING_KINDS.has(owner.kind)) continue;
    const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
    // le porte con un vicino che non e' lui portano a un altro apparato
    const elsewhere = new Set();
    for (const neighbor of report.neighbors) {
      const iface = byIndex.get(neighbor.ifIndex) ?? interfaceFor(report, neighbor.port);
      if (!iface) continue;
      if (!isFresh(neighborNode(neighbor, index))) {
        elsewhere.add(iface.index);
        continue;
      }
      let entry = direct.get(owner.id);
      if (!entry) direct.set(owner.id, (entry = { owner, report, ports: [], remote: '', via: neighbor.protocol }));
      if (!entry.ports.some((port) => port.iface.index === iface.index)) entry.ports.push({ iface, label: cableLabel(report, iface) || neighbor.port });
      if (!entry.remote && neighbor.remotePort) entry.remote = neighbor.remotePort;
    }
    // le porte che sulla mappa hanno gia' un cavo, e verso chi
    const cabled = new Map();
    for (const link of map.links) {
      if (!physical(link)) continue;
      const label = link.a === owner.id ? link.pa : link.b === owner.id ? link.pb : '';
      const iface = label ? interfaceFor(report, label) : null;
      if (iface) cabled.set(iface.index, link.a === owner.id ? link.b : link.a);
    }
    for (const [ifIndex, macs] of report.macs) {
      const nodes = macs.map((mac) => found(index.byMac, mac));
      if (!nodes.some(isFresh) || elsewhere.has(ifIndex)) continue;
      const behind = cabled.has(ifIndex) ? map.nodes.find((one) => one.id === cabled.get(ifIndex)) ?? null : null;
      // un apparato di rete che gli sta sopra dietro la stessa porta: e' dietro di lui, non qui
      if (nodes.some((one) => one && !isFresh(one) && one.id !== owner.id && one.id !== behind?.id && above(one))) continue;
      if (behind) {
        // gia' cablata: verso uno switch sotto di lui, che non si legge, dietro al quale sta il nuovo
        if (WIRING_KINDS.has(behind.kind) && !read.has(behind.id) && tree?.parent?.get(behind.id) === owner.id && onlyBehind(behind)) {
          seen.push({ owner: behind, report: null, iface: null, label: '', crowd: macs.length, via: 'mac', behind: true });
        }
        continue;
      }
      const iface = byIndex.get(ifIndex) ?? null;
      if (!iface || (!wireless(iface) && !WIRING_KINDS.has(fresh.kind) && !nodes.every((one) => isFresh(one) || GUESTS.has(one?.kind)))) continue;
      seen.push({ owner, report, iface, label: cableLabel(report, iface) || String(ifIndex), crowd: macs.length, via: 'mac' });
    }
  }

  const wireOf = ({ owner, report, ports, remote = '', via, behind = false }) => {
    const first = ports[0];
    const kind = first.iface ? (wireless(first.iface, first.label) ? 'wifi' : 'eth') : kindBetween(owner, fresh) === 'wifi' ? 'wifi' : 'eth';
    const extra = { kind, pa: first.label, pb: remote };
    if (kind === 'eth' && report && first.iface) {
      // la velocita' (e la VLAN) della porta; auto: le letture la tengono aggiornata
      const speed = speedOf(first.iface);
      if (speed) extra.speed = speed;
      extra.auto = true;
      const vlan = vlanText(report.portVlans.get(first.iface.index));
      if (vlan) extra.vlan = vlan;
      if (ports.length > 1) extra.lag = Math.min(8, ports.length);
    }
    return { a: owner.id, b: fresh.id, extra, owner, label: first.label, via, behind };
  };

  if (direct.size) {
    return [...direct.values()].map((entry) => wireOf({
      ...entry,
      ports: entry.ports.sort((p, q) => p.label.localeCompare(q.label, 'it', { numeric: true })),
    }));
  }
  if (seen.length === 0) return ownWire(map, fresh, readings.find((one) => isFresh(one.node))?.report, index);
  // un MAC su due porte dello stesso apparato (o dietro lo stesso switch due volte): non si sa
  const owners = seen.map((one) => one.owner.id);
  if (new Set(owners).size !== owners.length) return [];
  // chi sta sopra a un altro candidato lo vede passare dall'uplink: vince il piu' in basso
  let left = seen.filter((one) => !seen.some((other) => other !== one && ancestors(tree, other.owner.id).includes(one.owner.id)));
  if (left.length > 1) {
    left = [...left].sort((p, q) => p.crowd - q.crowd);
    if (left[0].crowd * 2 > left[1].crowd) return [];
    left = [left[0]];
  }
  return left.length === 1 ? [wireOf({ ...left[0], ports: [{ iface: left[0].iface, label: left[0].label }] })] : [];
}

/**
 * Il cavo che dice l'apparato nuovo stesso, se si fa leggere: il suo vicino LLDP, CDP o MNDP fra
 * gli apparati di rete della mappa, se e' uno solo e la porta che dice di lui e' ancora libera (a:
 * il vicino, con la sua porta; b: l'apparato nuovo, con la sua). Con piu' vicini non si indovina.
 */
function ownWire(map, fresh, report, index) {
  if (!report?.ok || report.neighbors.length === 0) return [];
  const byIndex = new Map(report.interfaces.map((one) => [one.index, one]));
  const ups = new Map();
  for (const neighbor of report.neighbors) {
    const other = neighborNode(neighbor, index);
    if (!other || other.id === fresh.id || !WIRING_KINDS.has(other.kind)) continue;
    const iface = byIndex.get(neighbor.ifIndex) ?? interfaceFor(report, neighbor.port);
    let entry = ups.get(other.id);
    if (!entry) ups.set(other.id, (entry = { other, ports: [], theirs: '', via: neighbor.protocol }));
    if (iface && !entry.ports.some((port) => port.iface.index === iface.index)) entry.ports.push({ iface, label: cableLabel(report, iface) || neighbor.port });
    if (!entry.theirs && neighbor.remotePort) entry.theirs = neighbor.remotePort;
  }
  if (ups.size !== 1) return [];
  const [{ other, ports, theirs, via }] = ups.values();
  // la porta del vicino ha gia' un cavo sulla mappa: e' un altro collegamento, non si tocca
  const canon = portCanon(theirs);
  if (canon && map.links.some((link) => physical(link) && ((link.a === other.id && portCanon(link.pa) === canon) || (link.b === other.id && portCanon(link.pb) === canon)))) return [];
  ports.sort((p, q) => p.label.localeCompare(q.label, 'it', { numeric: true }));
  const first = ports[0];
  const kind = first && wireless(first.iface, first.label) ? 'wifi' : 'eth';
  const extra = { kind, pa: theirs, pb: first?.label ?? '' };
  if (kind === 'eth' && first) {
    const speed = speedOf(first.iface);
    if (speed) extra.speed = speed;
    extra.auto = true;
    const vlan = vlanText(report.portVlans.get(first.iface.index));
    if (vlan) extra.vlan = vlan;
    if (ports.length > 1) extra.lag = Math.min(8, ports.length);
  }
  return [{ a: other.id, b: fresh.id, extra, owner: other, label: theirs, via, behind: false }];
}

/**
 * Le velocita' nuove dei cavi automatici (auto): quella che dice la porta di un capo letto, se e'
 * cambiata ([{ id, speed }]). Una porta spenta o senza velocita' non cambia niente.
 */
export function autoSpeeds(map, reportOf) {
  const out = [];
  const byId = new Map(map.nodes.map((node) => [node.id, node]));
  for (const link of map.links) {
    if (!link.auto || !physical(link)) continue;
    for (const [id, label] of [[link.a, link.pa], [link.b, link.pb]]) {
      const report = label && byId.has(id) ? reportOf(byId.get(id)) : null;
      const iface = report?.ok ? interfaceFor(report, label) : null;
      if (!iface) continue;
      const speed = speedOf(iface);
      if (speed && speed !== link.speed) out.push({ id: link.id, speed });
      break;
    }
  }
  return out;
}

// ------------------------------------------------------------------ proposte

const VIA = { lldp: 'LLDP', cdp: 'CDP', mndp: 'MNDP', mac: L.T('tabella MAC') };

/** Da dove viene la lettura, per le proposte: SNMP o l'API della marca. */
export function sourceText(report) {
  if (report?.source === 'unifi') return 'API UniFi';
  if (report?.source === 'mikrotik') return 'API MikroTik';
  return 'SNMP';
}

/** Da dove si sa un collegamento: il protocollo del vicino, la tabella MAC o l'API della marca. */
const viaText = (via, report) => (via === 'api' ? sourceText(report) : VIA[via] ?? sourceText(report));
const nameOf = (node) => node?.name || KINDS.find((kind) => kind.id === node?.kind)?.label || L.T('apparato');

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

/** I nomi che DuckNote da' da solo agli apparati di un tipo, in tutte le lingue: «Switch 2», «Device». */
export const givenName = (kind) => new RegExp(`^(Host|${[...L.every(L.T('Apparato')), ...L.every(KIND[kind]?.label ?? L.T('Altro'))].map(escape).join('|')})( \\d+)?$`, 'i');

/** Un nome scritto da nessuno: vuoto, l'indirizzo, o di serie («Switch 2», «Apparato»). */
function plainName(node) {
  const name = String(node?.name ?? '').trim();
  if (!name || isIpv4(name) || name === String(node?.host ?? '').trim()) return true;
  return givenName(node.kind).test(name);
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
    said.push(L.T('modello'));
    shown.push(model);
  }
  if (node.kind === 'other' && data.kind && KIND[data.kind] && !['other', 'internet'].includes(data.kind)) {
    patch.kind = data.kind;
    said.push(L.T('tipo'));
    shown.push(KIND[data.kind].label);
  }
  const name = systemName(data.name);
  if (name && name.toLowerCase() !== String(node.name ?? '').trim().toLowerCase() && plainName(node)) {
    patch.name = name;
    said.push(L.T('nome'));
    shown.push(name);
  }
  const place = placeOf(data.place);
  if (!node.place && place) {
    patch.place = place;
    said.push(L.T('posizione'));
    shown.push(patch.place);
  }
  if (!node.serial && data.serial) {
    patch.serial = String(data.serial).trim().slice(0, 80);
    said.push(L.T('seriale'));
    shown.push(`S/N ${patch.serial}`);
  }
  if (!node.firmware && data.firmware) {
    patch.firmware = String(data.firmware).trim().slice(0, 80);
    said.push('firmware');
    shown.push(L.T`firmware ${patch.firmware}`);
  }
  if ((patch.kind ?? node.kind) === 'ups') {
    if (!node.va && data.va > 0) {
      patch.va = Math.min(100000, Math.round(data.va));
      said.push(L.T('potenza'));
      shown.push(`${patch.va} VA`);
    }
    if (!node.runtime && data.runtime > 0) {
      patch.runtime = Math.min(10000, Math.round(data.runtime));
      said.push(L.T('autonomia'));
      shown.push(L.T`${patch.runtime} min`);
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
const listed = (items, most, rest) => `${items.slice(0, most).join(' · ')}${items.length > most ? L.T` · e ${rest(items.length - most)}` : ''}`;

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
      title: L.T`Scheda: ${card.said.join(', ')}`,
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
          title: L.T`Scheda di «${nameOf(other)}»: ${theirs.said.join(', ')}`,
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
        title: L.T`Collega «${nameOf(other)}»`,
        detail: `${where}${vlan ? ` · VLAN ${vlan}` : ''} · ${viaText(via, report)}`,
        hint: elsewhere ? L.T`Sulla mappa sta sotto «${nameOf(elsewhere)}»` : '',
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
    if (patch[mine]) changes.push(link[mine] ? L.T`${patch[mine]} (era ${link[mine]})` : patch[mine]);
    if (patch[theirs]) changes.push(`${nameOf(other)} ${patch[theirs]}`);
    if (patch.speed) changes.push(patch.speed);
    if (patch.lag) changes.push(L.T`${patch.lag} cavi`);
    out.push({
      key: `ports:${link.id}`,
      kind: 'ports',
      other: other.id,
      link: link.id,
      title: L.T`Cavo con «${nameOf(other)}»`,
      detail: `${changes.join(' · ')} · ${viaText(via, report)}`,
      hint: '',
      apply: { links: [], patches: [{ id: link.id, patch }] },
    });
  }

  // il pannello: quante prese, se l'apparato non le ha ancora o se il modello dice altro
  const { copper, sfp, from } = panelFrom(report);
  const sure = from === 'catalog' || from === 'entity' || from === 'api';
  if (copper + sfp > 0 && ((!node.ports && !node.sfp) || (sure && (node.ports !== copper || node.sfp !== sfp)))) {
    const had = node.ports || node.sfp ? L.T` (ora ${node.ports}${node.sfp ? L.T` e ${node.sfp} SFP` : ''})` : '';
    out.push({
      key: `panel:${node.id}`,
      kind: 'panel',
      other: node.id,
      title: L.T`Pannello: ${plural(copper, L.T('porta'), L.T('porte'))}${sfp ? L.T` e ${sfp} SFP` : ''}${had}`,
      detail: from === 'catalog' ? L.T`Dal modello ${modelText(report.vendor, report.model) || L.T('riconosciuto')}`
        : from === 'entity' ? L.T('Dall\'inventario dell\'apparato (ENTITY-MIB)')
          : from === 'api' ? L.T`Dalle porte che dice l'${sourceText(report)}`
            : from === 'interfaces' ? L.T('Dalle interfacce fisiche lette via SNMP') : L.T('Dalle interfacce lette via SNMP'),
      hint: had ? L.T('I cavi sulle porte che non ci sono più restano, col loro nome') : '',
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
      title: L.T`Alloggiamenti: ${bays}${node.bays ? L.T` (ora ${node.bays})` : ''}`,
      detail: `${present ? L.T`${plural(present, L.T('disco'), L.T('dischi'))} in ${plural(bays, L.T('alloggiamento'), L.T('alloggiamenti'))}` : L.T`${plural(bays, L.T('alloggiamento'), L.T('alloggiamenti'))}, nessun disco`} · ${sourceText(report)}`,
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
      title: fresh.length === 1 ? L.T`VLAN ${fresh[0].id}${fresh[0].name ? ` «${fresh[0].name}»` : ''} nella mappa` : L.T`${fresh.length} VLAN nella mappa`,
      detail: L.T`${listed(fresh.map((vlan) => (vlan.name ? `${vlan.id} ${vlan.name}` : String(vlan.id))), 5, (n) => (n === 1 ? L.T('un\'altra') : L.T`altre ${n}`))} · configurate sull'apparato`,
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
        title: changes.length === 1 ? L.T`VLAN sul cavo con «${nameOf(changes[0].other)}»` : L.T`VLAN su ${changes.length} cavi`,
        detail: `${listed(changes.map((one) => `${one.label} ${one.text}`), 4, (n) => (n === 1 ? L.T('un altro') : L.T`altri ${n}`))} · SNMP`,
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
  return { value: L.decimal(rounded), unit };
}

/** Una misura di disco come la scrive chi li vende (unita' decimali): «4 TB», «1,5 TB», «500 GB». */
export function bytesText(bytes) {
  const units = [['TB', 1e12], ['GB', 1e9], ['MB', 1e6]];
  for (const [unit, size] of units) {
    if (bytes >= size * 0.95 || unit === 'MB') {
      const value = bytes / size;
      const shown = value >= 100 ? Math.round(value) : Math.round(value * 10) / 10;
      return `${L.decimal(shown)} ${unit}`;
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
    const window = pick.report.window >= 90 ? L.T`media degli ultimi ${Math.round(pick.report.window / 60)} minuti` : L.T`ultimi ${Math.round(pick.report.window) || 5} secondi`;
    out.set(link.id, {
      down: down ?? 0,
      up: up ?? 0,
      text: trafficText(down, up),
      level: busy >= 0.9 ? 'red' : busy >= 0.7 ? 'yellow' : '',
      title: L.T`Traffico (SNMP, ${window}) sulla porta ${labelOf(iface)} di «${nameOf(node)}»: ${rateParts(down).value} ${rateParts(down).unit} verso «${nameOf(below)}», ${rateParts(up).value} ${rateParts(up).unit} da «${nameOf(below)}»${mbps ? L.T` (${Math.round(busy * 100)}% di ${mbps >= 1000 ? `${mbps / 1000} Gbit/s` : `${mbps} Mbit/s`})` : ''}`,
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
