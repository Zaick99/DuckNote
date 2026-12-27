// La scheda a destra: i dati di quello che e' selezionato. Un apparato (nome, tipo, indirizzo
// col suo stato, MAC, marca, posizione, porte, cavi, note), un cavo (tipo, velocita', porte ai
// due capi, VLAN), una zona (rete, VLAN, colore), o piu' oggetti insieme (allinea, distribuisci,
// raggruppa). Si ricostruisce quando cambia la selezione; quando cambia la mappa si aggiornano
// solo i valori, e mai il campo in cui si sta scrivendo.

import { VPNS, logoSvg } from './vpn.js';
import { h, s as svg, icon, fill, shortcut } from '../common/dom.js';
import { ui as uiIcons, kinds as kindIcons } from '../common/icons.js';
import {
  KIND, PORTED, PORT_PRESETS, CABLES, SPEEDS, TONES, membersOf, parseCidr, inCidr, isIpv4, portOf, zeroBased, physical, hostKey,
  linkAtPort, portLabel, kindFromScan, nameFromScan, publicUrl, BANDS, BAY_KINDS, MOST_BAYS,
} from './model.js';
import { show, hide, cascade, tween, stop, Curves } from '../common/motion.js';
import { segments } from '../common/segments.js';
import { vlanPicker } from './vlans.js';
import { kindPicker } from './picker.js';
import { PLATFORMS, OSES, OS_KINDS, brandSvg, osFromScan, platformFromScan } from './brands.js';
import {
  SNMP_KINDS, trafficText, modelText, bytesText, portCounts, levelOf, healthProblems, healthChecked, diskProblems, diskOtherProblems, diskHealthText, diskHeat, diskPlace, inBay, givenName,
  sensorLevel, sensorTitle, sensorValue, sensorStateText, ramText, poeText, stpText, durationText as longDuration,
  wanName, wanJack, wanState, wanProblems, percentText, periodText, whole,
} from './snmp.js';
import { vendorFound, vendorSvg } from './vendors.js';
import { L } from '../common/words.js';

const TONE_NAMES = { Blue: L.T('Blu'), Teal: L.T('Verde acqua'), Green: L.T('Verde'), Yellow: L.T('Giallo'), Purple: L.T('Viola'), Pink: L.T('Rosa'), Red: L.T('Rosso'), Gray: L.T('Grigio') };
/** Un MAC scritto in uno dei modi soliti (00:11:22:aa:bb:cc, 00-11-…, 0011.22aa.bbcc, tutto attaccato). */
const MAC = /^\s*(?:[0-9a-f]{2}([:-]?)[0-9a-f]{2}(?:\1[0-9a-f]{2}){4}|[0-9a-f]{4}\.[0-9a-f]{4}\.[0-9a-f]{4})\s*$/i;
const STATE = {
  up: { label: L.T('Attivo'), tone: 'Green' },
  down: { label: L.T('Spento'), tone: 'Red' },
  wait: { label: L.T('Da verificare'), tone: 'Orange' },
  unknown: { label: L.T('Mai controllato'), tone: 'Gray' },
};

/** Le aperture di un host (dalla scansione): l'icona e il nome breve sul pulsante. */
const DOORS = {
  web: { icon: uiIcons.network, box: 16 },
  share: { icon: kindIcons.nas, box: 24, label: L.T('Condivisioni') },
  ssh: { icon: uiIcons.terminal, box: 16, label: 'SSH' },
  rdp: { icon: kindIcons.pc, box: 24, label: L.T('Desktop remoto') },
};

/**
 * Quello che la scansione sa di un apparato e la sua scheda no: solo i campi vuoti (o il tipo
 * "altro", o un nome di serie come "Router 2"), mai sopra a cosa e' stato scritto a mano.
 * skip: i campi da non proporre (il nome, se le letture ne sanno uno). { patch, said, shown } o null.
 */
export function fromNetwork(node, host, skip = []) {
  if (!node || !host) return null;
  const patch = {};
  const said = [];
  const shown = [];
  const take = (field, value, what, text = value) => {
    if (skip.includes(field)) return;
    patch[field] = value;
    said.push(what);
    shown.push(text);
  };
  const mac = String(host.mac ?? '').trim();
  if (!node.mac && mac) take('mac', mac, 'MAC');
  const model = [host.vendor, host.model].map((part) => String(part ?? '').trim()).filter(Boolean)
    .filter((part, index, all) => all.indexOf(part) === index).join(' ');
  if (!node.model && model) take('model', model.slice(0, 160), L.T('marca e modello'));
  const kind = kindFromScan(host);
  if (node.kind === 'other' && kind && kind !== 'other') take('kind', kind, L.T('tipo'), KIND[kind]?.label ?? kind);
  const kindNow = patch.kind ?? node.kind;
  const os = OS_KINDS.has(kindNow) ? osFromScan(host.os) : '';
  if (!node.os && os) take('os', os, L.T('sistema'), OSES.find((one) => one.id === os)?.label ?? os);
  const platform = kindNow === 'hypervisor' ? platformFromScan(host) : '';
  if (!node.platform && platform) take('platform', platform, L.T('piattaforma'), PLATFORMS.find((one) => one.id === platform)?.label ?? platform);
  const name = nameFromScan(host);
    if (name && (!node.name || givenName(node.kind).test(node.name)) && name !== node.name) take('name', name, L.T('nome'));
  return said.length ? { patch, said, shown } : null;
}

/** "https://192.168.1.1:8443/" diventa "https :8443": il resto si legge nel suggerimento. */
function doorText(door) {
  if (door.kind !== 'web') return DOORS[door.kind]?.label ?? String(door.label ?? '');
  try {
    const url = new URL(String(door.label));
    return `${url.protocol.replace(':', '')}${url.port ? ` :${url.port}` : ''}`;
  } catch {
    return L.T('Pagina web');
  }
}

/** Come si legge un apparato con il suo accesso: «SNMP», «API UniFi», «API MikroTik». */
function readVia(access) {
  if (access?.kind === 'unifi') return 'API UniFi';
  if (access?.kind === 'mikrotik') return 'API MikroTik';
  return 'SNMP';
}

/** Cosa completa «Leggi l'apparato» sulla scheda, secondo il tipo (main.js, OWN_OFFERS). */
function fillWhat(kind) {
  if (kind === 'ups') return L.T('potenza, autonomia, modello, firmware e seriale');
  if (BAY_KINDS.has(kind)) return L.T('alloggiamenti dei dischi, porte, modello, firmware e seriale');
  if (kind === 'printer') return L.T('modello, firmware e seriale');
  return L.T('porte e SFP, modello, firmware e seriale');
}

/** I protocolli della sezione Lettura: Auto (l'accesso che vale per l'indirizzo), le versioni SNMP, l'API della marca. */
const PROTOCOLS = [
  { id: 'auto', label: L.T('Auto'), title: L.T('Automatico: l\'accesso delle Impostazioni che copre questo indirizzo; se nessuno, l\'SNMP predefinito') },
  { id: 'v1', label: 'v1', title: L.T('SNMP v1, con la community') },
  { id: 'v2c', label: 'v2c', title: L.T('SNMP v2c, con la community') },
  { id: 'v3', label: 'v3', title: L.T('SNMPv3: utente, autenticazione e cifratura') },
  { id: 'api', label: 'API', title: L.T('L\'API della marca: console UniFi (chiave API) o router MikroTik (utente e password)') },
];

/** I gruppi del menu «Accesso», uno per protocollo. */
const ACCESS_GROUPS = [
  { id: 'v1', label: 'SNMP v1' },
  { id: 'v2c', label: 'SNMP v2c' },
  { id: 'v3', label: 'SNMPv3' },
  { id: 'api', label: L.T('API della marca') },
];

/** Il protocollo dell'accesso di un apparato: 'auto' (nessuno scelto), 'v1', 'v2c', 'v3', 'api'; '' se non c'e' piu'. */
function protoOf(node, access) {
  if (!String(node?.access ?? '').trim()) return 'auto';
  if (!access) return '';
  if (access.kind !== 'snmp') return 'api';
  return access.version === '1' ? 'v1' : access.version.startsWith('3') ? 'v3' : 'v2c';
}

/** Una versione SNMP delle Impostazioni detta in breve: «v2c», «v3, poi v2c». */
const versionText = (version) => ({ 1: 'v1', 3: 'v3', '3+2c': L.T('v3, poi v2c') })[version] ?? 'v2c';

/** L'accesso in breve, accanto all'interruttore in sola vista: «Automatico», «SNMP v2c», «SNMPv3», «API UniFi». */
function accessText(node, access) {
  if (!String(node?.access ?? '').trim()) return L.T('Automatico');
  if (!access) return L.T('Accesso mancante');
  if (access.kind !== 'snmp') return readVia(access);
  return access.version === '1' ? 'SNMP v1' : access.version.startsWith('3') ? 'SNMPv3' : 'SNMP v2c';
}

/**
 * Le voci di un gruppo del menu «Accesso»: l'SNMP predefinito con quella versione (gli accessi gia'
 * pronti @v1, @v2c, @v3), gli accessi delle Impostazioni dello stesso protocollo e, in modifica,
 * «Nuovo accesso…» (value '+tipo:versione'). [{ value, label, title }]
 */
function accessItems(group, list, defaults, edit) {
  if (group === 'api') {
    return [
      ...list.filter((one) => one.kind !== 'snmp').map((one) => ({ value: one.name, label: `${one.name} · ${one.kind === 'unifi' ? 'UniFi' : 'MikroTik'}`, title: one.label })),
      ...(edit ? [{ value: '+unifi', label: L.T('Nuovo accesso API UniFi…') }, { value: '+mikrotik', label: L.T('Nuovo accesso API MikroTik…') }] : []),
    ];
  }
  const version = group === 'v1' ? '1' : group === 'v3' ? '3' : '2c';
  const lacks = version === '3' && !defaults.v3;
  return [
    {
      value: `@${group}`,
      label: version === '3' ? L.T`Utente v3 predefinito${lacks ? L.T(' · manca') : ''}` : L.T('Community predefinita'),
      title: version === '3' ? L.T('L\'utente v3 delle Impostazioni › Accessi, SNMP predefinito') : L.T('La community delle Impostazioni › Accessi, SNMP predefinito'),
    },
    ...list.filter((one) => one.kind === 'snmp' && (version === '3' ? one.version.startsWith('3') : one.version === version))
      .map((one) => ({ value: one.name, label: one.name, title: one.label })),
    ...(edit ? [{ value: `+snmp:${version}`, label: version === '3' ? L.T('Nuovo accesso SNMPv3…') : L.T`Nuovo accesso SNMP v${version}…` }] : []),
  ];
}

/** Cosa dire sotto il menu «Accesso»: con cosa si legge, o cosa manca. [testo, da guardare] */
function accessNote(access, missing, pending, defaults) {
  if (pending === 'v3') return [L.T('Nessun utente SNMPv3: crealo qui con «Nuovo accesso SNMPv3…», o scrivilo in Impostazioni › Accessi, SNMP predefinito.'), true];
  if (pending === 'api') return [L.T('Nessun accesso API nelle Impostazioni: creane uno qui (la chiave resta nell\'app).'), true];
  if (missing) return [L.T('Nelle Impostazioni › Accessi non c\'è più (o la cassaforte è chiusa): si legge come con Automatico.'), true];
  if (!access) return [L.T`L'accesso delle Impostazioni che copre questo indirizzo; se nessuno, l'SNMP predefinito (${versionText(defaults.version)}).`, false];
  // il riassunto delle Impostazioni solo se dice di piu' del protocollo («SNMPv3 · SHA/AES-128», «API UniFi · 192.168.10.1»)
  if (!access.builtIn) return [String(access.label ?? '').includes(' · ') ? access.label : '', false];
  if (access.version !== '3') return [L.T`La community delle Impostazioni › Accessi, SNMP predefinito, in SNMP v${access.version}.`, false];
  return defaults.v3
    ? [L.T('L\'utente v3 delle Impostazioni › Accessi, SNMP predefinito.'), false]
    : [L.T('Manca l\'utente v3 nelle Impostazioni › Accessi, SNMP predefinito: scrivilo lì, o crea qui un accesso SNMPv3.'), true];
}

/** Il pulsante e l'icona di una proposta, secondo cosa fa. */
const OFFER_LABEL = { link: L.T('Collega'), panel: L.T('Usa'), bays: L.T('Usa'), vlans: L.T('Aggiungi'), name: L.T('Rinomina') };
const OFFER_ICON = { net: uiIcons.pulse, name: uiIcons.pen, card: uiIcons.pen, panel: uiIcons.table, vlans: uiIcons.network, vlan: uiIcons.network };

/** Come e' stata fatta una lettura: dall'API della marca, o la versione SNMP se non e' la solita. */
function readHow(report) {
  if (report.source === 'unifi') return L.T(' dall\'API UniFi');
  if (report.source === 'mikrotik') return L.T(' dall\'API MikroTik');
  if (report.version === 'v3') return ' (SNMPv3)';
  return report.version === 'v1' ? ' (SNMP v1)' : '';
}

/**
 * Come e' stata chiesta una lettura non riuscita: a quale indirizzo, in che modo e con quali
 * credenziali (solo il nome: l'accesso «X», o quelle predefinite delle Impostazioni, defaults).
 */
/** Le letture fallite prima di chiedere: indirizzo non locale, l'utente v3 o la chiave che mancano. */
const NOT_ASKED = new Set(['notlocal', 'v3none', 'apimissing']);

function askedText(report, node, defaults, accesses = []) {
  // senza il perche' (un'app vecchia), o fallita prima di chiedere: non si dice come
  if (!report.failure || NOT_ASKED.has(report.failure)) return '';
  const where = report.address ? L.T` a ${report.address}` : '';
  if (report.source === 'unifi' || report.source === 'mikrotik') {
    return L.T`Chiesta${where} all'API ${report.source === 'unifi' ? 'UniFi' : 'MikroTik'}${report.access ? L.T` con «${report.access}»` : ''}.`;
  }
  if (report.access) {
    // la versione e' quella dell'accesso delle Impostazioni (il rapporto di un errore puo' non dirla)
    const known = accesses.find((one) => one.kind === 'snmp' && one.name.toLowerCase() === report.access.toLowerCase());
    return L.T`Chiesta${where}${known?.version ? L.T` in SNMP v${known.version}` : ''} con l'accesso «${report.access}».`;
  }
  const builtIn = { '@v1': L.T('la community predefinita, in SNMP v1'), '@v2c': L.T('la community predefinita, in SNMP v2c'), '@v3': L.T('l\'utente v3 predefinito') }[node.access ?? ''];
  return L.T`Chiesta${where} con ${builtIn ?? L.T`l'SNMP predefinito delle Impostazioni (${versionText(defaults?.version)})`}.`;
}

/**
 * Un apparato muto con le credenziali predefinite, mentre altri della mappa rispondono con un
 * accesso SNMP delle Impostazioni: forse vale anche per lui (lo si sceglie, non si prova da soli).
 */
function otherAccessText(report, working) {
  if (report.failure !== 'noanswer' || report.source !== 'snmp' || report.access || !working.length) return '';
  const names = working.map((name) => L.quote(name)).join(L.T(' o '));
  return L.T`Altri apparati della mappa rispondono con ${names}: se vale anche per questo, sceglilo in Accesso.`;
}

/** Quanto tempo, detto in breve: «40 s», «12 min», «2 h 5 min». */
function durationText(seconds) {
  if (seconds < 60) return `${Math.max(0, Math.round(seconds))} s`;
  if (seconds < 3600) return L.T`${Math.round(seconds / 60)} min`;
  const minutes = Math.round((seconds % 3600) / 60);
  return `${Math.floor(seconds / 3600)} h${minutes ? L.T` ${minutes} min` : ''}`;
}

const UPS_SOURCE_TEXT = {
  line: L.T('Dalla rete elettrica'),
  battery: L.T('A batteria'),
  bypass: L.T('In bypass: la batteria non protegge'),
  boost: L.T('Dalla rete, alza la tensione bassa'),
  trim: L.T('Dalla rete, abbassa la tensione alta'),
  eco: L.T('Dalla rete, in modalità eco'),
  test: L.T('Prova della batteria in corso'),
  off: L.T('Uscita spenta'),
};
const UPS_BATTERY_TEXT = { ok: L.T('Buona'), low: L.T('Scarica'), depleted: L.T('Esaurita'), fault: L.T('Guasta'), absent: L.T('Manca') };
const UPS_TEST_TEXT = { pass: L.T('Passata'), warning: L.T('Con avvisi'), failed: L.T('Fallita'), running: L.T('In corso') };

/**
 * Cosa dire di un UPS letto, per la sezione «Batteria»: il livello (high, mid, low, bad), lo
 * stato (line, discharging), la riga sotto la percentuale, la nota del titolo e i valori.
 */
function upsView(power) {
  const bad = power.replace || power.battery === 'fault' || power.battery === 'depleted' || power.battery === 'absent';
  const low = (power.charge != null && power.charge < 20) || power.battery === 'low';
  const level = bad ? 'bad' : low ? 'low' : power.charge != null && power.charge < 50 ? 'mid' : 'high';
  const state = power.onBattery ? 'discharging' : power.source === 'bypass' ? 'bypass' : 'line';
  const away = power.onBattery && power.secondsOnBattery ? L.T` da ${durationText(power.secondsOnBattery)}` : '';
  const stateText = `${UPS_SOURCE_TEXT[power.source] ?? (power.onBattery ? L.T('A batteria') : L.T('Corrente: non lo dice'))}${away}`;
  const stats = [];
  if (power.minutes != null) stats.push([L.T('Autonomia'), L.T`${power.minutes} min`, power.onBattery ? (low ? 'red' : 'yellow') : '']);
  if (power.load != null) stats.push([L.T('Carico'), `${power.load}%${power.watts ? ` · ${power.watts} W` : ''}`, power.load >= 100 ? 'red' : power.load >= 85 ? 'yellow' : '']);
  else if (power.watts) stats.push([L.T('Potenza'), `${power.watts} W`, '']);
  if (power.inputVolts || power.outputVolts) stats.push([L.T('Tensione'), [power.inputVolts ? `${power.inputVolts} V in` : '', power.outputVolts ? `${power.outputVolts} V out` : ''].filter(Boolean).join(' · '), '']);
  if (power.celsius != null) stats.push([L.T('Temperatura'), `${power.celsius} °C`, power.celsius >= 45 ? 'yellow' : '']);
  if (power.battery || power.replace) stats.push([L.T('Stato'), power.replace ? L.T('Da sostituire') : UPS_BATTERY_TEXT[power.battery], bad ? 'red' : low ? 'yellow' : '']);
  if (power.test) stats.push([L.T('Ultima prova'), UPS_TEST_TEXT[power.test], power.test === 'failed' ? 'red' : power.test === 'warning' ? 'yellow' : '']);
  const alert = power.onBattery || bad || low;
  const aside = power.onBattery ? L.T('a batteria') : bad ? (power.replace ? L.T('da sostituire') : UPS_BATTERY_TEXT[power.battery]?.toLowerCase() ?? '') : power.va ? `${power.va} VA` : '';
  const label = [L.T`Batteria ${power.charge != null ? `${power.charge}%` : L.T('non letta')}`, stateText].join(', ');
  return { level, state, stateText, stats, aside, alert, label };
}

const DISK_STATE = { ok: L.T('Funziona'), warning: L.T('Da controllare'), failed: L.T('Guasto'), empty: L.T('Vuoto') };
/** Un volume: «In lavoro» quando si ricostruisce, si verifica o si espande (il NAS dice cosa). */
const VOLUME_STATE = { ok: L.T('Funziona'), warning: L.T('Degradato'), busy: L.T('In lavoro'), failed: L.T('Guasto') };
const DISK_KIND = { hdd: 'HDD', ssd: 'SSD', nvme: 'NVMe' };
const DISK_ROLE = { spare: L.T('di riserva'), cache: 'cache' };
const same = (a, b) => a.trim().toLowerCase() === b.trim().toLowerCase();

/**
 * Un disco del NAS nella scheda: l'alloggiamento, il modello, misura, tipo e temperatura, lo
 * stato; sotto i dati SMART (salute, settori danneggiati, vita residua). Due spie come sulle
 * porte: lo stato che dice il NAS, e i problemi (rossa, gialla; spenta se non ce ne sono).
 */
function diskRow(disk) {
  const said = DISK_STATE[disk.state] ?? DISK_STATE.ok;
  const empty = disk.state === 'empty';
  const problems = diskProblems(disk);
  const level = levelOf(problems);
  const detail = [disk.bytes ? bytesText(disk.bytes) : '', DISK_KIND[disk.kind] ?? '', disk.celsius ? `${disk.celsius} °C` : '', disk.detail && !same(disk.detail, said) ? disk.detail : said].filter(Boolean).join(' · ');
  const smart = [
    disk.health ? `SMART ${diskHealthText(disk)}` : '',
    disk.badSectors ? `${disk.badSectors} ${disk.badSectors === 1 ? L.T('settore danneggiato') : L.T('settori danneggiati')}` : disk.badSectors === 0 ? L.T('nessun settore danneggiato') : '',
    disk.life != null ? L.T`vita residua ${disk.life}%` : '',
    DISK_ROLE[disk.role] ?? '',
  ].filter(Boolean).join(' · ');
  const issues = problems.map((one) => one.text).join(', ');
  const others = diskOtherProblems(problems).map((one) => one.text).join(', ');
  const place = diskPlace(disk);
  const cache = !inBay(disk);
  return h('div', { class: `dm-disk ${disk.state}${level ? ` issue-${level}` : ''}${cache ? ' cache' : ''}`, dataset: { slot: disk.slot }, title: `${place}: ${empty ? L.T('vuoto') : [detail, smart, others].filter(Boolean).join(' · ')}` },
    h('span', { class: 'dm-disk-slot' }, cache ? 'M.2' : disk.slot ? String(disk.slot) : '–'),
    h('span', { class: 'dm-disk-text' },
      h('span', { class: 'dm-disk-name' }, empty ? L.T('Vuoto') : disk.model || disk.name || L.T('Disco')),
      empty ? null : h('span', { class: `dm-disk-detail${diskHeat(disk) ? ` hot-${diskHeat(disk)}` : ''}` }, detail),
      empty || !smart ? null : h('span', { class: 'dm-disk-detail dm-disk-smart' }, smart)),
    h('span', { class: 'dm-disk-leds' },
      h('span', { class: 'dm-disk-led', 'aria-label': said }),
      empty ? null : h('span', { class: `dm-disk-alert${level ? ` ${level}` : ''}`, 'aria-label': level ? issues : L.T('Nessun problema') })));
}

/**
 * La linea delle ultime letture (processore, memoria): da 0 a 100, la piu' recente a destra.
 * null finche' le letture sono meno di 3.
 */
function sparkline(values, label) {
  const points = values.filter((value) => value != null);
  if (points.length < 3) return null;
  const [w, ht] = [60, 18];
  // le letture che ci sono (lo store ne tiene al massimo 30), su tutta la larghezza
  const step = w / (points.length - 1);
  const coords = points.map((value, i) => `${Math.round(i * step * 10) / 10},${Math.round((ht - 1.5 - (value / 100) * (ht - 3)) * 10) / 10}`).join(' ');
  const low = Math.min(...points);
  const high = Math.max(...points);
  return h('span', { class: 'dm-spark', title: L.T`${label}, ultime ${points.length} letture: da ${low}% a ${high}%`, role: 'img', 'aria-label': L.T`${label}: da ${low}% a ${high}% nelle ultime ${points.length} letture` },
    svg('svg', { viewBox: `0 0 ${w} ${ht}`, width: w, height: ht, 'aria-hidden': 'true' },
      svg('line', { x1: 0, y1: ht - 1.5, x2: w, y2: ht - 1.5, class: 'dm-spark-base' }),
      svg('polyline', { points: coords, class: 'dm-spark-line' }),
      svg('circle', { cx: w, cy: coords.split(' ').pop().split(',')[1], r: 1.8, class: 'dm-spark-dot' })));
}

/** I sensori in ordine: temperature, ventole, alimentatori, poi le misure elettriche; nel gruppo, come li dice l'apparato. */
const SENSOR_ORDER = { temperature: 0, fan: 1, power: 2, system: 3, watts: 4, voltage: 5, current: 6 };

/** Un volume (o un gruppo RAID): nome e livello, quanto e' pieno (con la barra), lo stato. */
function volumeRow(volume) {
  const said = VOLUME_STATE[volume.state] ?? VOLUME_STATE.ok;
  const used = volume.bytes > 0 ? Math.min(1, Math.max(0, (volume.bytes - volume.free) / volume.bytes)) : 0;
  const size = volume.bytes ? L.T`${bytesText(Math.max(0, volume.bytes - volume.free))} usati di ${bytesText(volume.bytes)}` : '';
  const state = volume.detail && !same(volume.detail, said) ? volume.detail : volume.state === 'ok' ? '' : said;
  return h('div', { class: `dm-disk dm-volume ${volume.state}${used >= 0.9 ? ' full' : ''}` },
    h('span', { class: 'dm-disk-slot' }, icon(kindIcons.nas, 12, 24)),
    h('span', { class: 'dm-disk-text' },
      h('span', { class: 'dm-disk-name' }, [volume.name || L.T('Volume'), volume.level].filter(Boolean).join(' · ')),
      h('span', { class: 'dm-disk-detail' }, [size, state].filter(Boolean).join(' · ') || said),
      volume.bytes ? h('span', { class: 'dm-volume-bar', role: 'img', 'aria-label': L.T`${Math.round(used * 100)}% usato` }, h('span', { style: { width: `${Math.round(used * 1000) / 10}%` } })) : null),
    h('span', { class: 'dm-disk-led', 'aria-label': said }));
}

/** Chi dice i nomi: «SNMP», o l'API se l'hanno detti tutti lei («l'API UniFi»). */
/**
 * I problemi delle porte o dei dischi, uno per riga per porta o disco: la riga ha il colore del
 * piu' grave e i problemi uno sotto l'altro (dal piu' grave); le righe dalla piu' grave, a parita'
 * nell'ordine del pannello. issues: [{ key, level, name, what, text }] nell'ordine del pannello.
 */
/**
 * Un testo con ogni numero attaccato alla parola che segue («3 cadute», «210 ms», «41 giorni»):
 * nella scheda stretta si va a capo fra le parole, mai fra il numero e la sua unita'. Il testo
 * resta quello (gli spazi sono spazi): uno span che non va a capo, solo per la coppia.
 */
const TOGETHER = /\d[\d.,]*%? \S+/g;
function together(value) {
  if (typeof value !== 'string') return [value];
  const out = [];
  let at = 0;
  for (const match of value.matchAll(TOGETHER)) {
    if (match.index > at) out.push(value.slice(at, match.index));
    out.push(h('span', { class: 'dm-nobr' }, match[0]));
    at = match.index + match[0].length;
  }
  if (at < value.length) out.push(value.slice(at));
  return out;
}

const ISSUE_RANK = { crit: 0, warn: 1, info: 2 };
function issueRows(issues, data) {
  const groups = new Map();
  for (const one of issues) {
    const group = groups.get(one.key) ?? groups.set(one.key, { ...one, lines: [] }).get(one.key);
    group.lines.push(one);
  }
  const rows = [...groups.values()];
  for (const row of rows) {
    row.lines.sort((a, b) => ISSUE_RANK[a.level] - ISSUE_RANK[b.level]);
    row.level = row.lines[0].level;
  }
  rows.sort((a, b) => ISSUE_RANK[a.level] - ISSUE_RANK[b.level]);
  return rows.map((row) => h('div', { class: `dm-port-issue ${row.level}`, dataset: data(row) },
    h('span', { class: 'dm-port-issue-name' }, row.name, row.what ? h('span', { class: 'dm-port-issue-port' }, row.what) : null),
    h('span', { class: 'dm-port-issue-text' }, ...row.lines.map((line) => h('span', { class: `dm-issue-line ${line.level}` }, ...together(line.text))))));
}

function readSource(names) {
  const from = [...new Set(names.map((one) => one.from))];
  return from.length === 1 && from[0].startsWith('API') ? `l'${from[0]}` : 'SNMP';
}

/**
 * Com'e' andata la lettura, per la sezione Lettura: { title, detail }. Spenta (e cosa farebbe), in
 * corso, letta (quando, come, con quale accesso; sotto cosa ha trovato) o perche' no, e come e'
 * stata chiesta (defaults: l'SNMP predefinito delle Impostazioni; working: gli accessi SNMP con cui
 * altri apparati della mappa rispondono).
 */
function snmpLine(node, view, { defaults, accesses = [], working = [] } = {}) {
  if (!node.host) return { title: L.T('Manca l\'indirizzo'), detail: L.T('Scrivilo in Generale › Rete: DuckNote legge l\'apparato da lì.') };
  if (!node.snmp) {
    return { title: L.T('Spenta'), detail: L.T('Accendila per leggere modello, porte, vicini (LLDP e CDP), client, VLAN e traffico ogni 10 minuti, con l\'accesso scelto qui sopra.') };
  }
  const report = view?.report ?? null;
  if (!report) return { title: view?.busy ? L.T('Lettura in corso…') : L.T('In attesa della prima lettura'), detail: '' };
  if (!report.ok) {
    return view?.busy
      ? { title: L.T('Lettura in corso…'), detail: '' }
      : { title: L.T('La lettura non è riuscita'), detail: [report.error || L.T('Nessuna risposta SNMP.'), askedText(report, node, defaults, accesses), otherAccessText(report, working)].filter(Boolean).join(' ') };
  }
  const when = new Date(report.seenAt ?? Date.now()).toLocaleTimeString(L.locale, { hour: '2-digit', minute: '2-digit' });
  const macs = [...report.macs.values()].reduce((sum, list) => sum + list.length, 0);
  // quello che ha trovato: solo quello che c'e' (le interfacce se non dice le porte)
  const counts = [
    [report.ports?.length ?? 0, L.T('porta'), L.T('porte')],
    [report.ports?.length ? 0 : report.interfaces.length, L.T('interfaccia'), L.T('interfacce')],
    [(report.disks ?? []).filter((disk) => disk.state !== 'empty').length, L.T('disco'), L.T('dischi')],
    [report.wans?.length ?? 0, L.T('linea Internet'), L.T('linee Internet')],
    [report.neighbors.length, L.T('vicino'), L.T('vicini')],
    [macs, 'MAC', 'MAC'],
    [report.vlans?.length ?? 0, 'VLAN', 'VLAN'],
  ].filter(([n]) => n > 0).map(([n, one, many]) => `${n} ${n === 1 ? one : many}`);
  const parts = [report.name || report.address, modelText(report.vendor, report.model), ...counts];
  return {
    title: L.T`Letta alle ${when}${readHow(report)}${report.access ? L.T` con «${report.access}»` : ''}${view?.busy ? L.T(' · di nuovo in corso…') : ''}`,
    detail: parts.filter(Boolean).join(' · '),
  };
}

/** Da dove arriva la marca riconosciuta, detto sotto il modello. */
const VENDOR_FROM = { model: L.T('dal modello'), snmp: L.T('dalla lettura SNMP'), api: L.T('dalla lettura API'), mac: L.T("dall'indirizzo MAC") };

/** Il segno accanto al titolo di ogni gruppo della scheda, nella lingua in cui si legge: [disegno, griglia] (16 se non detta). */
const SECTION_ICONS = {
  [L.T('Proposte')]: [uiIcons.spark],
  [L.T('Rete')]: [uiIcons.network],
  [L.T('Apparato')]: [uiIcons.chip],
  [L.T('Linea')]: [uiIcons.pulse],
  [L.T('Note')]: [uiIcons.note],
  [L.T('Interventi')]: [uiIcons.todo],
  [L.T('Porte')]: [uiIcons.jack],
  [L.T('Collegamenti')]: [uiIcons.link],
  [L.T('Dischi')]: [kindIcons.nas, 24],
  [L.T('Alimentazione')]: [uiIcons.battery],
  [L.T('Lettura')]: [uiIcons.repeat],
  [L.T('Salute')]: [uiIcons.pulse],
  [L.T('Internet')]: [kindIcons.internet, 24],
  [L.T('Scoperta')]: [uiIcons.explore],
  [L.T('Avvisi')]: [uiIcons.warn],
  [L.T('Collegamento')]: [uiIcons.link],
  [L.T('Capi')]: [uiIcons.swap],
  VLAN: [uiIcons.network],
  [L.T('Percorso')]: [uiIcons.layout],
  [L.T('Aspetto')]: [uiIcons.pen],
  [L.T('Apparati')]: [uiIcons.library],
  [L.T('Allinea')]: [uiIcons.alignLeft],
  [L.T('Distribuisci')]: [uiIcons.spreadH],
};

/** Le icone di quello che sa un apparato letto (sezione Scoperta, riepilogo dell'esplorazione). */
const KNOW_ICONS = { devices: [kindIcons.switch, 24], clients: [kindIcons.pc, 24], vlans: [uiIcons.group, 16], wans: [kindIcons.internet, 24] };

/** Una riga di quello che sa un apparato (explore.js knowledgeLines): l'icona, il titolo col numero, il dettaglio. */
export function knowRow(line) {
  const [glyph, grid] = KNOW_ICONS[line.id] ?? [uiIcons.network, 16];
  return h('div', { class: 'dm-know-row', dataset: { know: line.id } },
    h('span', { class: 'dm-know-icon' }, icon(glyph, grid === 24 ? 15 : 13, grid)),
    h('span', { class: 'dm-know-text' },
      h('span', { class: 'dm-know-title' }, line.title, h('span', { class: 'dm-know-count' }, String(line.count))),
      h('span', { class: 'dm-know-detail' }, ...String(line.detail ?? '').split(' · ').flatMap((part, i) => [i ? ' · ' : null, h('span', { class: 'dm-know-part' }, part)]))));
}

/**
 * Le linguette della scheda di un apparato, nell'ordine. Quella dell'hardware si chiama come quello
 * che contiene (Dischi per NAS e server, Batteria per un UPS), quella delle porte «Cavi» per Internet.
 */
const NODE_TABS = [
  { id: 'general', label: L.T('Generale') },
  { id: 'ports', label: L.T('Porte') },
  { id: 'hardware', label: L.T('Dischi') },
  { id: 'read', label: L.T('Lettura') },
  { id: 'alerts', label: L.T('Avvisi') },
];

/** La larghezza della scheda: quella di sempre, e quanto si puo' stringere o allargare tirandone il bordo. */
const WIDTH = { normal: 320, least: 300, most: 640 };
const WIDTH_KEY = 'dm-inspector-width';

/** La larghezza scelta l'ultima volta, se il browser la ricorda. */
function savedWidth() {
  try {
    const width = Number.parseInt(localStorage.getItem(WIDTH_KEY) ?? '', 10);
    return Number.isFinite(width) ? width : WIDTH.normal;
  } catch {
    return WIDTH.normal;
  }
}

/**
 * Le colonne della griglia delle porte, come sul pannello dell'apparato: fino a 8 porte in una
 * fila, poi due file; se la scheda e' stretta piu' file, tutte piene uguali. Conta il rame (le SFP
 * vanno sotto), width e' lo spazio in pixel.
 */
export function portColumns(ports, sfp, width) {
  const count = ports || sfp;
  const fit = Math.max(4, Math.floor((width + 3) / 22));
  const rows = Math.max(count > 8 ? 2 : 1, Math.ceil(count / fit));
  return Math.max(4, Math.ceil(count / rows));
}

/** Le colonne alla griglia delle porte (data-ports, data-sfp); le caselle non passano i 53 px. */
function setPortColumns(grid, width) {
  const columns = portColumns(Number(grid.dataset.ports) || 0, Number(grid.dataset.sfp) || 0, width);
  grid.style.gridTemplateColumns = `repeat(${columns}, minmax(0, 1fr))`;
  grid.style.maxWidth = `${columns * 56}px`;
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
    // i fogli degli interventi della nota legati agli apparati: [{ map, node, sheet, name, date, done }]
    this.interventions = [];
    // la linguetta scelta nella scheda di un apparato: resta passando da un apparato all'altro
    this.tab = 'general';
    this.tabs = null;
    // in alto il nome e le linguette (fermi), in mezzo quello che scorre, in fondo i comandi:
    // fuori dallo scorrimento, sempre staccati dal bordo
    this.top = h('div', { class: 'dm-insp-top', hidden: true });
    this.body = h('div', { class: 'dm-insp-body' });
    this.scroller = h('div', { class: 'dm-insp-scroll' }, this.body);
    this.foot = h('div', { class: 'dm-insp-foot', hidden: true });
    // il bordo sinistro si tira per allargare la scheda (anche con le frecce, quando ha il focus)
    this.grip = h('div', {
      class: 'dm-insp-grip',
      role: 'separator',
      tabindex: '0',
      'aria-orientation': 'vertical',
      'aria-label': L.T('Larghezza della scheda'),
      'aria-valuemin': String(WIDTH.least),
      title: L.T('Trascina per allargare o stringere la scheda; doppio clic per la larghezza normale'),
    });
    this.told = null;
    this.toldAt = -Infinity;
    this.el = h('aside', { class: 'dm-inspector', hidden: true, 'aria-label': L.T('Scheda') }, this.grip, this.top, this.scroller, this.foot);
    // l'ombra sotto le linguette quando si e' scesi, e sopra i comandi quando c'e' altro sotto
    this.scroller.addEventListener('scroll', () => this.edges(), { passive: true });
    this.resize(savedWidth(), false);
    this.grip.addEventListener('pointerdown', (event) => this.drag(event));
    this.grip.addEventListener('dblclick', () => this.resize(WIDTH.normal));
    this.grip.addEventListener('keydown', (event) => {
      const step = event.shiftKey ? 64 : 16;
      const to = { ArrowLeft: this.width + step, ArrowRight: this.width - step, Home: WIDTH.least, End: Infinity }[event.key];
      if (to === undefined) return;
      event.preventDefault();
      event.stopPropagation();
      this.resize(Math.min(this.widest(), to));
    });
    // le porte si dispongono secondo lo spazio: quando la scheda si allarga o compare la barra
    if (typeof ResizeObserver === 'function') {
      new ResizeObserver(() => {
        this.layoutPorts();
        this.placeInk();
        this.edges();
      }).observe(this.body);
    }
  }

  /** Le ombre ai bordi di quello che scorre: sotto le linguette se si e' scesi, sopra i comandi se c'e' altro sotto. */
  edges() {
    const el = this.scroller;
    this.top.classList.toggle('lifted', el.scrollTop > 2);
    this.foot.classList.toggle('lifted', el.scrollTop + el.clientHeight < el.scrollHeight - 2);
  }

  /** Quanto si puo' allargare la scheda: al piu' 640 px e il 60% della mappa, mai meno della normale. */
  widest() {
    const room = this.el.parentElement?.clientWidth || window.innerWidth || 1200;
    return Math.max(WIDTH.normal, Math.min(WIDTH.most, Math.round(room * 0.6), room - 24));
  }

  /** La larghezza della scheda; save la ricorda per la prossima volta (quella normale non si scrive). */
  resize(width, save = true) {
    this.width = Math.round(Math.max(WIDTH.least, Math.min(WIDTH.most, width)));
    this.el.style.width = `${this.width}px`;
    this.grip.setAttribute('aria-valuenow', String(this.width));
    this.grip.setAttribute('aria-valuemax', String(this.el.isConnected ? this.widest() : WIDTH.most));
    if (!save) return;
    try {
      if (this.width === WIDTH.normal) localStorage.removeItem(WIDTH_KEY);
      else localStorage.setItem(WIDTH_KEY, String(this.width));
    } catch {
      // il browser non la ricorda: vale per questa volta
    }
  }

  /** Il bordo sinistro tirato col mouse: verso la mappa la scheda si allarga. */
  drag(event) {
    if (event.button !== 0) return;
    event.preventDefault();
    const grip = this.grip;
    const start = event.clientX;
    const from = this.el.getBoundingClientRect().width;
    const most = this.widest();
    grip.setPointerCapture?.(event.pointerId);
    this.el.classList.add('resizing');
    const move = (e) => this.resize(Math.min(most, from + start - e.clientX), false);
    const end = () => {
      grip.removeEventListener('pointermove', move);
      grip.removeEventListener('pointerup', end);
      grip.removeEventListener('pointercancel', end);
      this.el.classList.remove('resizing');
      this.resize(this.width);
    };
    grip.addEventListener('pointermove', move);
    grip.addEventListener('pointerup', end);
    grip.addEventListener('pointercancel', end);
  }

  /** Le griglie delle porte nella scheda: le colonne secondo lo spazio che c'e'. */
  layoutPorts() {
    for (const grid of this.body.querySelectorAll('.dm-ports-grid[data-ports]')) {
      const width = grid.parentElement?.clientWidth ?? 0;
      if (width > 0) setPortColumns(grid, width);
    }
  }

  refresh(what) {
    const ids = [...this.store.sel];
    if (ids.length === 0) {
      this.key = null;
      if (this.visible) {
        this.visible = false;
        hide(this.el, { dx: 24, dy: 0, ms: 170 });
      }
      return;
    }
    const key = ids.join(',') + (this.store.readonly ? '#ro' : '');
    if (key !== this.key || what === 'doc' || (what === 'map' && ids.some((id) => !this.store.find(id)))) {
      const other = key !== this.key;
      // un apparato solo, diverso da quello di prima: la scheda lo presenta (enter, settle)
      const fresh = ids.length === 1 && ids[0] !== this.told;
      const before = this.visible && fresh ? this.el.offsetHeight : 0;
      const hurry = performance.now() - this.toldAt < 180;
      this.told = ids.length === 1 ? ids[0] : null;
      this.toldAt = performance.now();
      this.key = key;
      this.build(ids);
      // un'altra scelta si legge dall'inizio
      if (other) this.scroller.scrollTop = 0;
      this.edges();
      // anche se stava ancora sparendo: la scheda torna (la nuova animazione ferma la vecchia)
      if (!this.visible) {
        this.visible = true;
        this.rest();
        show(this.el, { dx: 28, dy: 0, ms: 300 });
        for (const fit of this.fits) fit();
        if (fresh) this.enter(60);
        return;
      }
      for (const fit of this.fits) fit();
      if (fresh && !hurry) {
        this.settle(before);
        this.enter(0);
      }
      return;
    }
    for (const up of this.ups) up();
  }

  /**
   * Le parti della scheda arrivano una dopo l'altra, dall'alto: il segno dell'apparato con un
   * piccolo scatto, poi il nome, i comandi, le linguette e i gruppi che si vedono.
   */
  enter(base) {
    const shown = (list) => [...list].filter((el) => !el.hidden && el.offsetHeight > 0);
    const panel = this.body.querySelector(':scope > .dm-tab-panel:not([hidden])');
    const parts = [...shown(this.top.children), ...shown((panel ?? this.body).children)].slice(0, 9);
    cascade(parts, (_, index) => base + index * 28, { ms: 300 });
    const tile = this.top.querySelector('.dm-insp-tile');
    if (tile) tween(tile, 'pop', 0.7, 1, 380, (v) => { tile.style.transform = `scale(${v})`; }, () => { tile.style.transform = ''; }, Curves.backOut(0.5));
  }

  /** Da un apparato all'altro la scheda cresce o si accorcia fino alla misura nuova, invece di saltarci. */
  settle(before) {
    this.rest();
    const after = this.el.offsetHeight;
    if (Math.abs(after - before) < 2) return;
    // senza barra di scorrimento a meta' strada, se alla fine non serve
    this.el.classList.toggle('settling', this.scroller.scrollHeight <= this.scroller.clientHeight + 1);
    tween(this.el, 'height', before, after, 260, (v) => { this.el.style.height = `${v}px`; }, () => this.rest());
  }

  /** L'altezza torna quella di quel che c'e' scritto. */
  rest() {
    stop(this.el, 'height');
    this.el.style.height = '';
    this.el.classList.remove('settling');
    this.edges();
  }

  /** Il cursore nel campo dato (doppio clic sulla mappa, F2): se e' in un'altra linguetta, prima quella. */
  focus(field) {
    const input = this.el.querySelector(`[data-field="${field}"]`);
    if (!input) return;
    const panel = input.closest('.dm-tab-panel');
    if (panel?.hidden) this.showTab(panel.dataset.tab);
    input.focus();
    input.select?.();
  }

  /**
   * Rifa' la scheda di quello che e' scelto. Una vista e' un elenco di parti, o { top, body, foot }
   * (l'apparato: il nome e le linguette restano fermi in alto). I comandi in fondo (dm-insp-actions)
   * vanno sempre nel piede, fuori dallo scorrimento.
   */
  build(ids) {
    this.ups = [];
    this.fits = [];
    this.tabs = null;
    const types = ids.map((id) => this.store.typeOf(id));
    let view;
    if (ids.length === 1 && types[0] === 'node') view = this.nodeView(ids[0]);
    else if (ids.length === 1 && types[0] === 'link') view = this.linkView(ids[0]);
    else if (ids.length === 1 && types[0] === 'zone') view = this.zoneView(ids[0]);
    else view = this.manyView(ids);
    const parts = Array.isArray(view) ? { top: [], body: view } : view;
    const body = [parts.body].flat(2).filter(Boolean);
    const foot = parts.foot ? [parts.foot].flat().filter(Boolean) : body.filter((el) => el.classList?.contains('dm-insp-actions'));
    const focused = document.activeElement;
    fill(this.top, ...[parts.top ?? []].flat(2).filter(Boolean));
    fill(this.body, ...body.filter((el) => !foot.includes(el)));
    fill(this.foot, ...foot);
    this.top.hidden = this.top.childElementCount === 0;
    this.foot.hidden = this.foot.childElementCount === 0;
    this.el.classList.toggle('tabbed', !!this.tabs);
    if (focused && !document.contains(focused)) this.actions.focusMap();
    for (const up of this.ups) up();
    if (this.store.readonly) for (const el of this.el.querySelectorAll('input, textarea, select, button.edit')) el.disabled = true;
  }

  // ------------------------------------------------------------------ campi

  head(title, sub, tile) {
    const close = h('button', { class: 'dm-tool small dm-press', type: 'button', title: L.T('Chiudi la scheda (Esc)'), onclick: () => {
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

  /**
   * Come field, ma senza <label>: per i comandi (le linguette, i pulsanti che aprono un elenco)
   * che un clic sull'etichetta farebbe scattare.
   */
  line(textValue, control, below) {
    return h('div', { class: 'dm-frow' }, h('span', { class: 'dm-flabel' }, textValue), control, below ? h('div', { class: 'dm-fbelow' }, below) : null);
  }

  /** Due righe che vanno affiancate quando la scheda e' larga (Seriale e Firmware, Download e Upload). */
  pair(...rows) {
    return h('div', { class: 'dm-fpair' }, ...rows);
  }

  /**
   * Un gruppo della scheda: il titolo col suo segno (SECTION_ICONS), un filo che lo separa da quello
   * che va a destra (aside: un conteggio, un interruttore, un comando) e le sue righe.
   */
  section(title, aside, ...rows) {
    const mark = SECTION_ICONS[title];
    return h('section', { class: 'dm-sect', dataset: { sect: title } },
      h('div', { class: 'dm-sect-head' },
        h('span', { class: 'dm-sect-title' }, mark ? h('span', { class: 'dm-sect-mark', 'aria-hidden': 'true' }, icon(mark[0], 12, mark[1] ?? 16)) : null, title),
        h('span', { class: 'dm-sect-rule', 'aria-hidden': 'true' }),
        aside ?? null),
      ...rows);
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
    const el = h('textarea', { class: 'dm-field notes', rows: 3, placeholder: L.T('Note: credenziali no, ma tutto il resto si'), spellcheck: 'true', 'data-field': 'notes', maxlength: 4000 });
    // il riquadro cresce col testo (fino a 320 px, poi scorre)
    let fitted = null;
    const fit = () => {
      if (!el.isConnected || fitted === el.value) return;
      el.style.height = 'auto';
      if (!el.scrollHeight) return;
      el.style.height = `${Math.min(el.scrollHeight + 2, 320)}px`;
      fitted = el.value;
    };
    // appena scritto nella scheda non si vede ancora: si misura quando la scheda c'e' (refresh)
    this.fits.push(fit);
    el.addEventListener('input', () => {
      this.store.update(id, { notes: el.value }, `${id}:notes`);
      fit();
    });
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
      fit();
    });
    return bare ? el : this.label(L.T('Note'), el);
  }

  buttons(...items) {
    return h('div', { class: 'dm-insp-actions' }, ...items);
  }

  /** Le scelte rapide di un numero (le porte, gli alloggiamenti): un clic lo scrive, quello in uso e' acceso. */
  picks(id, field, current, values, said = null) {
    return [0, ...values].map((value) => h('button', {
      class: `dm-pick dm-press edit${current === value ? ' on' : ''}`,
      type: 'button',
      'data-pick': `${field}-${value}`,
      disabled: this.store.readonly,
      title: said ? said(value) : value === 0 ? (field === 'sfp' ? L.T('Nessuna porta SFP') : L.T('Nessuna porta')) : `${value} ${field === 'sfp' ? (value === 1 ? L.T('porta SFP') : L.T('porte SFP')) : (value === 1 ? L.T('porta') : L.T('porte'))}`,
      onclick: () => this.store.update(id, { [field]: value }),
    }, value === 0 ? '–' : String(value)));
  }

  /** Nascondi (con quello che ha sotto) o Rimetti sulla mappa: si scrive nella mappa, in modifica. */
  hideButton(id) {
    const button = this.button(uiIcons.eyeOff, L.T('Nascondi'), () => {
      const node = this.store.find(id);
      if (node) this.actions.hide?.([id], !node.hide);
    }, { title: L.T('Toglie dalla mappa l\'apparato e quello che ha sotto; si rivede da «Mostra i nascosti»') });
    this.ups.push(() => {
      const hidden = !!this.store.find(id)?.hide;
      button.lastChild.textContent = hidden ? L.T('Rimetti') : L.T('Nascondi');
      button.title = hidden ? L.T('Rimette l\'apparato sulla mappa, con quello che ha sotto') : L.T('Toglie dalla mappa l\'apparato e quello che ha sotto; si rivede da «Mostra i nascosti»');
    });
    return button;
  }

  /** keep: un comando che non cambia la mappa (il Promemoria), attivo anche in sola lettura. */
  button(path, label, onclick, { danger = false, primary = false, title, keep = false } = {}) {
    return h('button', { class: `dm-button small dm-press${keep ? ' keep' : ' edit'}${danger ? ' danger' : ''}${primary ? ' primary' : ''}`, type: 'button', title, onclick }, path ? icon(path, 13) : null, h('span', {}, label));
  }

  /**
   * Gli interventi dell'apparato: i fogli della nota legati a lui (per id: rinominato, resta suo),
   * dal piu' recente; un clic apre il foglio. «Apri intervento» ne fa uno nuovo da modello, anche
   * in sola vista (si scrive nella nota, non nella mappa).
   */
  interventionsSection(id) {
    const list = h('div', { class: 'dm-interventions' });
    const open = this.button(uiIcons.add, L.T('Apri intervento'), () => this.actions.intervention?.(this.store.find(id)), {
      keep: true,
      title: L.T('Una pagina nel libro «Interventi» (data, motivo, procedura, esito, prossimo controllo) e una voce da fare nel calendario, legate a questo apparato'),
    });
    open.classList.add('dm-intervention-new');
    const section = this.section(L.T('Interventi'), null, list, open);
    const mapId = () => this.store.map?.id ?? '';
    const paint = () => {
      const mine = this.interventions
        .filter((one) => one.node === id && (!one.map || one.map === mapId()))
        .sort((a, b) => String(b.date).localeCompare(String(a.date)));
      list.replaceChildren(...mine.slice(0, 8).map((one) => h('button', {
        class: `dm-intervention dm-press keep${one.done ? ' done' : ''}`,
        type: 'button',
        title: L.T('Apri la pagina dell\'intervento'),
        onclick: () => this.actions.openSheet?.(one.sheet),
      },
      h('span', { class: 'dm-intervention-mark' }, icon(one.done ? uiIcons.check : uiIcons.todo, 12)),
      h('span', { class: 'dm-intervention-name' }, one.name || L.T('Intervento')),
      h('span', { class: 'dm-intervention-date' }, one.date ? one.date.split('-').reverse().join('/') : ''))));
      list.hidden = mine.length === 0;
    };
    paint();
    this.ups.push(paint);
    return section;
  }

  /** I fogli degli interventi cambiati (uno nuovo, uno concluso, rinominato): la scheda si ridipinge. */
  setInterventions(list) {
    this.interventions = Array.isArray(list) ? list.filter((one) => one && typeof one.sheet === 'string' && typeof one.node === 'string') : [];
    for (const up of this.ups) up();
  }

  // ------------------------------------------------------------------ un apparato

  /**
   * La scheda di un apparato, dall'alto: nome, tipo e stato; i comandi rapidi (controlla, apri,
   * accendi); gli avvisi; le proposte, tutte in un posto; Rete (indirizzo, MAC, esposto su
   * Internet); Lettura (SNMP o API: protocollo e accesso); Apparato (modello, sistema, seriale e
   * firmware, posizione, di chi); quello del suo tipo (linea, alimentazione, porte, dischi);
   * Collegamenti; Note. Promemoria, Duplica, Nascondi ed Elimina restano in fondo, sempre a portata.
   */
  nodeView(id) {
    const get = () => this.store.find(id);
    const tile = h('span', { class: 'dm-insp-tile' }, icon(kindIcons.other, 22, 24));
    const name = this.input(id, 'name', { placeholder: L.T('Nome dell\'apparato'), big: true, max: 160 });

    // il tipo: il suo nome, e un clic apre la griglia dei tipi (con i nomi, non solo le icone)
    const kindIcon = h('span', { class: 'dm-kind-button-icon' }, icon(kindIcons.other, 14, 24));
    const kindName = h('span', { class: 'dm-kind-button-label' });
    const kindButton = h('button', {
      class: 'dm-kind-button dm-press edit',
      type: 'button',
      title: L.T('Cambia il tipo dell\'apparato'),
      'aria-haspopup': 'dialog',
      onclick: () => kindPicker(this.actions.popups, kindButton, null, (kind) => this.store.update(id, { kind }), L.T('Tipo dell\'apparato'), get()?.kind),
    }, kindIcon, kindName, h('span', { class: 'dm-kind-chevron' }, icon(uiIcons.down, 11)));
    // accanto al tipo, lo stato dell'indirizzo: risponde o no, e in quanto
    const state = h('span', { class: 'dm-insp-state' });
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
      // si rifa' solo se cambia: l'alone dello stato non riparte a ogni aggiornamento
      const chip = this.stateChip(node);
      const said = chip.map((el) => el.title + el.className + el.textContent).join();
      if (state.dataset.said === said) return;
      state.dataset.said = said;
      fill(state, ...chip);
    });

    const notes = this.section(L.T('Note'), null, this.notes(id, true));
    this.ups.push(() => notes.classList.toggle('blank', !get()?.notes));
    // i comandi in fondo, due per riga (quattro se la scheda e' larga): il promemoria (anche in
    // sola vista), duplica, nascondi; elimina sempre nello stesso posto, in fondo a destra
    const actions = this.buttons(
      this.button(uiIcons.bell, L.T('Promemoria'), () => this.actions.remind(get()), { keep: true, title: L.T('Una voce nel calendario legata a questo apparato (una scadenza, un intervento)') }),
      this.button(uiIcons.duplicate, L.T('Duplica'), () => this.actions.duplicate(), { title: L.T`Duplica (${shortcut('D')})` }),
      this.hideButton(id),
      this.button(uiIcons.trash, L.T('Elimina'), () => this.actions.remove(), { danger: true, title: L.T('Elimina (Canc)') }));
    actions.classList.add('dm-node-actions');

    // la x di chiusura sta sopra, a destra del nome: il tipo e lo stato hanno tutta la riga sotto
    const head = this.head(h('div', { class: 'dm-insp-name' }, name, h('div', { class: 'dm-insp-kindline' }, kindButton, state)), null, tile);
    head.classList.add('dm-node-head');

    // i gruppi, divisi per linguetta: Generale (proposte, rete, apparato, linea, note), Porte (e
    // cavi), Dischi o Batteria, Lettura (com'e' andata, Internet, salute), Avvisi
    const tabs = this.tabBar(id, {
      general: [this.offersSection(id), this.networkSection(id), this.deviceSection(id), this.lineSection(id), notes, this.interventionsSection(id)],
      ports: [this.portSection(id), this.linksSection(id)],
      hardware: [this.storageSection(id), this.powerSection(id)],
      read: [this.readSection(id), this.wanSection(id), this.discoverySection(id), this.healthSection(id)],
      alerts: [this.alertsSection(id)],
    });
    return { top: [head, this.quickBar(id), tabs.bar], body: tabs.panels, foot: actions };
  }

  /**
   * Le linguette della scheda di un apparato (NODE_TABS): la riga ferma in alto e un pannello per
   * linguetta coi suoi gruppi. Si vedono solo quelle con qualcosa da mostrare (Avvisi sempre);
   * quella scelta resta passando da un apparato all'altro. Frecce, Home e Fine passano dall'una
   * all'altra; una linea sotto segue quella scelta.
   */
  tabBar(id, groups) {
    const buttons = new Map();
    const panels = new Map();
    const ink = h('span', { class: 'dm-tabs-ink', 'aria-hidden': 'true' });
    const bar = h('div', { class: 'dm-tabs', role: 'tablist', 'aria-label': L.T('Parti della scheda') });
    for (const tab of NODE_TABS) {
      const button = h('button', {
        class: 'dm-tab',
        type: 'button',
        role: 'tab',
        id: `dm-tab-${tab.id}`,
        'aria-controls': `dm-panel-${tab.id}`,
        'aria-selected': 'false',
        tabindex: '-1',
        dataset: { tab: tab.id },
        onclick: () => this.showTab(tab.id, true),
      }, h('span', { class: 'dm-tab-label' }, tab.label), h('span', { class: 'dm-tab-mark', 'aria-hidden': 'true' }));
      buttons.set(tab.id, button);
      bar.append(button);
      panels.set(tab.id, h('div', {
        class: 'dm-tab-panel',
        role: 'tabpanel',
        id: `dm-panel-${tab.id}`,
        'aria-labelledby': `dm-tab-${tab.id}`,
        hidden: true,
        dataset: { tab: tab.id },
      }, ...groups[tab.id]));
    }
    bar.append(ink);
    bar.addEventListener('scroll', () => this.tabEdges(), { passive: true });
    bar.addEventListener('keydown', (event) => {
      const shown = NODE_TABS.map((tab) => tab.id).filter((key) => !buttons.get(key).hidden);
      const at = shown.indexOf(this.tabs?.shown);
      const to = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: shown.length - 1 }[event.key];
      if (to === undefined || !shown.length) return;
      event.preventDefault();
      event.stopPropagation();
      const key = shown[(to + shown.length) % shown.length];
      this.showTab(key, true);
      buttons.get(key).focus();
    });
    this.tabs = { bar, ink, buttons, panels, shown: null, placed: false };
    this.ups.push(() => this.tabsUp(id));
    return { bar, panels: [...panels.values()] };
  }

  /**
   * Dopo ogni aggiornamento: quali linguette si vedono (in vista, i gruppi vuoti non contano), i
   * nomi che dipendono dall'apparato, il numero degli avvisi (rosso o giallo) e un pallino sulle
   * linguette con un problema da guardare (una porta, un disco, la batteria, la linea, la lettura).
   */
  tabsUp(id) {
    const tabs = this.tabs;
    if (!tabs) return;
    const node = this.store.find(id);
    const viewing = !!this.el.closest('.viewing');
    const shows = (section) => !section.hidden && !(viewing && section.classList.contains('blank'));
    for (const [key, panel] of tabs.panels) {
      tabs.buttons.get(key).hidden = key !== 'alerts' && ![...panel.children].some(shows);
    }
    tabs.buttons.get('hardware').firstChild.textContent = node?.kind === 'ups' ? L.T('Batteria') : L.T('Dischi');
    tabs.buttons.get('ports').firstChild.textContent = node?.kind === 'internet' ? L.T('Cavi') : L.T('Porte');

    // gli avvisi: quanti, del colore del piu' grave
    const live = (node ? this.actions.warnings?.(id) ?? [] : []).filter((one) => !one.muted);
    const count = tabs.buttons.get('alerts').lastChild;
    count.textContent = live.length ? String(live.length) : '';
    count.className = `dm-tab-mark count${live.some((one) => one.level === 'red') ? ' red' : live.length ? ' yellow' : ''}`;
    tabs.buttons.get('alerts').title = live.length ? L.T`${live.length === 1 ? L.T('1 avviso') : L.T`${live.length} avvisi`} sull'apparato` : L.T('Nessun avviso');
    // un pallino dove la linguetta mostra un problema
    for (const key of ['ports', 'hardware', 'read']) {
      const seen = [...tabs.panels.get(key).children].filter(shows);
      const crit = seen.some((one) => one.querySelector('.dm-verdict.crit, .dm-sect-aside.red'));
      const warn = !crit && seen.some((one) => one.querySelector('.dm-verdict.warn, .dm-sect-aside.yellow, .dm-snmp-state.bad'));
      tabs.buttons.get(key).lastChild.className = `dm-tab-mark dot${crit ? ' red' : warn ? ' yellow' : ''}`;
    }

    // resta quella che si sta guardando; se non c'e' piu', quella scelta l'ultima volta, o la prima
    const visible = (key) => !!key && tabs.buttons.get(key)?.hidden === false;
    const want = visible(tabs.shown) ? tabs.shown : visible(this.tab) ? this.tab : NODE_TABS.find((tab) => visible(tab.id))?.id ?? 'alerts';
    if (want !== tabs.shown) this.showTab(want);
    else this.placeInk();
  }

  /**
   * Mostra una linguetta. user: l'ha scelta chi usa la scheda (resta per gli apparati dopo, la
   * scheda torna in cima e il pannello entra con un'animazione breve).
   */
  showTab(key, user = false) {
    const tabs = this.tabs;
    if (!tabs?.panels.has(key)) return;
    if (user) this.tab = key;
    const changed = tabs.shown !== key;
    tabs.shown = key;
    for (const [one, button] of tabs.buttons) {
      const on = one === key;
      button.classList.toggle('on', on);
      button.setAttribute('aria-selected', String(on));
      button.tabIndex = on ? 0 : -1;
      tabs.panels.get(one).hidden = !on;
    }
    // le note nate in una linguetta chiusa prendono la loro altezza adesso
    if (changed) for (const fit of this.fits) fit();
    if (changed && user) {
      this.scroller.scrollTop = 0;
      const panel = tabs.panels.get(key);
      panel.classList.remove('entering');
      void panel.offsetWidth;
      panel.classList.add('entering');
      // la linguetta scelta tutta in vista, se la riga scorre (scheda stretta)
      const button = tabs.buttons.get(key);
      const bar = tabs.bar;
      if (button.offsetLeft < bar.scrollLeft) bar.scrollLeft = button.offsetLeft - 8;
      else if (button.offsetLeft + button.offsetWidth > bar.scrollLeft + bar.clientWidth) bar.scrollLeft = button.offsetLeft + button.offsetWidth - bar.clientWidth + 8;
    }
    this.layoutPorts();
    this.placeInk();
    this.edges();
  }

  /**
   * Le linguette nella larghezza della scheda: se non ci stanno (cinque linguette, scheda stretta)
   * si stringono; se non basta, la riga scorre e sfuma dal lato dove ce ne sono altre.
   */
  fitTabs() {
    const bar = this.tabs?.bar;
    if (!bar?.clientWidth) return;
    bar.classList.remove('tight');
    if (bar.scrollWidth > bar.clientWidth + 1) bar.classList.add('tight');
    this.tabEdges();
  }

  /** La sfumatura ai lati della riga delle linguette, dove ce ne sono altre fuori vista. */
  tabEdges() {
    const bar = this.tabs?.bar;
    if (!bar) return;
    const more = bar.scrollWidth - bar.clientWidth;
    bar.classList.toggle('more-left', more > 1 && bar.scrollLeft > 1);
    bar.classList.toggle('more-right', more > 1 && bar.scrollLeft < more - 1);
  }

  /** La linea sotto la linguetta scelta: la prima volta ci va subito, poi ci scivola. */
  placeInk() {
    this.fitTabs();
    const tabs = this.tabs;
    const button = tabs?.buttons.get(tabs.shown);
    if (!button?.offsetWidth) return;
    const { ink } = tabs;
    if (!tabs.placed) ink.style.transition = 'none';
    ink.style.width = `${button.offsetWidth}px`;
    ink.style.transform = `translateX(${button.offsetLeft}px)`;
    if (!tabs.placed) {
      void ink.offsetWidth;
      ink.style.transition = '';
      tabs.placed = true;
    }
  }

  /** Lo stato dell'indirizzo, accanto al tipo: risponde o no, in quanto, e l'IP se l'indirizzo e' un nome. */
  stateChip(node) {
    if (!node?.host) return [];
    const host = this.store.hostOf(node);
    const state = this.store.stateOf(node);
    const look = STATE[state] ?? STATE.unknown;
    const details = [];
    if (state === 'up' && host?.rtt) details.push(host.rtt);
    if (host?.ip && hostKey(host.ip) !== hostKey(node.host)) details.push(host.ip);
    return [h('span', { class: `dm-chip tone-${look.tone}`, title: `${node.host}: ${look.label.toLowerCase()}` },
      h('span', { class: `dm-dot st-${state}` }), look.label, details.length ? h('span', { class: 'dm-chip-sub' }, details.join(' · ')) : null)];
  }

  /**
   * I comandi rapidi dell'apparato, in una riga sotto il nome: Controlla e In Rete (con
   * l'indirizzo), le aperture che la scansione ha trovato (pagina web, SSH, desktop remoto,
   * condivisioni: le apre l'app) e Accendi (Wake-on-LAN, per uno col MAC che non risponde). Non
   * cambiano la mappa: ci sono anche in sola vista.
   */
  quickBar(id) {
    const get = () => this.store.find(id);
    const bar = h('div', { class: 'dm-quick', role: 'toolbar', 'aria-label': L.T('Comandi rapidi') });
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      const known = node.host ? this.store.hostOf(node) : null;
      const doors = Array.isArray(known?.doors) ? known.doors.filter((door) => DOORS[door?.kind]).slice(0, 6) : [];
      const wake = MAC.test(node.mac ?? '') && this.store.stateOf(node) !== 'up';
      // si rifa' solo se cambia: un clic non perde il fuoco per niente
      const sig = JSON.stringify([node.host, doors.map((door) => [door.kind, door.label]), wake]);
      if (bar.dataset.sig === sig) return;
      bar.dataset.sig = sig;
      const items = [];
      if (node.host) {
        items.push(this.quick(uiIcons.pulse, L.T('Controlla'), L.T('Controlla adesso se risponde'), () => this.actions.check(get()?.host)));
        items.push(this.quick(uiIcons.open, L.T('In Rete'), L.T('Mostra l\'host nella pagina Rete'), () => this.actions.reveal(get()?.host)));
      }
      for (const door of doors) {
        const button = this.quick(DOORS[door.kind].icon, doorText(door), L.T`Apri ${door.label}`, () => this.actions.open?.(get()?.host, door.kind, String(door.label ?? '')), DOORS[door.kind].box);
        button.classList.add('dm-door');
        button.dataset.door = door.kind;
        items.push(button);
      }
      if (wake) {
        const button = this.quick(uiIcons.power, L.T('Accendi'), L.T('Accendi (Wake-on-LAN): manda il pacchetto di accensione al MAC. L\'apparato deve averlo attivo'), () => this.actions.wake?.(get()));
        button.classList.add('dm-wake');
        items.push(button);
      }
      bar.hidden = items.length === 0;
      fill(bar, ...items);
    });
    return bar;
  }

  /** Un comando rapido: l'icona e il nome (box: la griglia dell'icona). */
  quick(path, label, title, onclick, box = 16) {
    return h('button', { class: 'dm-quick-button dm-press keep', type: 'button', title, onclick }, icon(path, 13, box), h('span', {}, label));
  }

  /**
   * Gli avvisi (warnings.js), nella loro linguetta: il motivo e cosa fare; in modifica si ignorano,
   * uno per uno. Senza avvisi, cosa comparirebbe qui.
   */
  alertsSection(id) {
    const get = () => this.store.find(id);
    const list = h('div', { class: 'dm-alerts' });
    const count = h('span', { class: 'dm-alerts-count' });
    const empty = h('div', { class: 'dm-alerts-empty', role: 'status' },
      h('span', { class: 'dm-alerts-empty-mark', 'aria-hidden': 'true' }, icon(uiIcons.check, 15)),
      h('span', { class: 'dm-alerts-empty-text' },
        h('strong', {}, L.T('Nessun avviso')),
        h('span', {}, L.T('Qui DuckNote segnala quello che non va: l\'apparato non risponde, una porta ha errori, un disco o la batteria danno problemi, la linea Internet è scarsa, la lettura non riesce.'))));
    const section = this.section(L.T('Avvisi'), count, list, empty);
    section.classList.add('dm-alerts-sect');
    this.ups.push(() => {
      const readonly = this.store.readonly;
      const all = (get() ? this.actions.warnings?.(id) ?? [] : []).filter((one) => !one.muted || !readonly);
      const live = all.filter((one) => !one.muted);
      empty.hidden = all.length > 0;
      list.hidden = all.length === 0;
      section.classList.toggle('red', live.some((one) => one.level === 'red'));
      count.textContent = live.length ? String(live.length) : '';
      // si rifa' solo se cambia qualcosa: un clic su «Ignora» non perde il fuoco per niente
      const sig = JSON.stringify([readonly, all.map((one) => [one.rule, one.level, one.title, one.muted, one.action?.label ?? ''])]);
      if (list.dataset.sig === sig) return;
      list.dataset.sig = sig;
      fill(list, ...all.map((one) => this.alertRow(id, one, readonly)));
    });
    return section;
  }

  /**
   * Le proposte, tutte in un posto: i campi vuoti che la scansione sa, il nome che dicono le
   * letture, quello che vedono la sua lettura e quelle degli altri apparati (cavi, porte, la scheda,
   * il pannello, le VLAN). Ognuna col suo pulsante; «Applica tutte» in un passo solo di Annulla.
   * Solo in modifica, e solo quando ce n'e'.
   */
  offersSection(id) {
    const list = h('div', { class: 'dm-snmp-offers' });
    const count = h('span', { class: 'dm-offers-count' });
    const all = h('button', {
      class: 'dm-link-button',
      type: 'button',
      title: L.T('Tutte insieme; si annullano con un Annulla solo'),
      onclick: () => this.actions.snmpApply?.(id, null),
    }, L.T('Applica tutte'));
    const section = this.section(L.T('Proposte'), h('span', { class: 'dm-sect-tools' }, count, all), list);
    section.classList.add('dm-offers-sect');
    this.ups.push(() => {
      const offers = this.store.readonly ? [] : this.actions.proposals?.(id) ?? [];
      section.hidden = offers.length === 0;
      count.textContent = offers.length > 1 ? String(offers.length) : '';
      all.hidden = offers.length < 2;
      const sig = JSON.stringify(offers.map((one) => [one.key, one.title, one.seen, one.detail, one.hint]));
      if (list.dataset.sig === sig) return;
      list.dataset.sig = sig;
      fill(list, ...offers.map((one) => this.offerRow(id, one)));
    });
    return section;
  }

  /**
   * Rete: l'indirizzo (scritto, la rete completa da sola i campi vuoti), il MAC e se l'apparato e'
   * esposto su Internet (le porte aperte verso fuori, l'indirizzo pubblico: un clic lo apre nel
   * browser). Internet stesso non si espone.
   */
  networkSection(id) {
    const get = () => this.store.find(id);
    const host = this.input(id, 'host', { placeholder: L.T('192.168.1.10 o nas.casa.lan'), mono: true, settle: true, max: 253, after: () => this.actions.autofill?.(id) });
    const hostRow = this.field(L.T('Indirizzo'), host, h('span', { class: 'dm-hint' }, L.T('Con l\'indirizzo DuckNote controlla l\'apparato e lo colora col suo stato.')));
    const hostHint = hostRow.querySelector('.dm-fbelow');
    const exposeSwitch = h('button', {
      class: 'dm-switch dm-press edit',
      type: 'button',
      role: 'switch',
      'aria-label': L.T('Esposto su Internet'),
      title: L.T('Raggiungibile da Internet: porte inoltrate dal router, un proxy, un tunnel'),
      onclick: () => this.store.update(id, { exposed: !get()?.exposed }),
    }, h('span', { class: 'dm-switch-knob' }));
    const urlOpen = h('button', {
      class: 'dm-tool small dm-press keep',
      type: 'button',
      title: L.T('Apri l\'indirizzo pubblico nel browser'),
      'aria-label': L.T('Apri l\'indirizzo pubblico'),
      onclick: () => {
        const href = publicUrl(get()?.url);
        if (href) this.actions.openUrl?.(href);
      },
    }, icon(uiIcons.open, 13));
    const exposeRows = [
      this.field(L.T('Porte'), this.input(id, 'expose', { placeholder: L.T('443, 8443/tcp, 51820/udp'), mono: true, max: 160 })),
      this.field('URL', h('div', { class: 'dm-unit' }, this.input(id, 'url', { placeholder: 'https://nas.example.com', mono: true, max: 200 }), urlOpen)),
    ];
    const expose = h('div', { class: 'dm-expose' },
      this.line(L.T('Internet'), h('div', { class: 'dm-switch-line' }, exposeSwitch, h('span', { class: 'dm-switch-said' }))),
      ...exposeRows);
    const exposeSaid = expose.querySelector('.dm-switch-said');
    const section = this.section(L.T('Rete'), null,
      hostRow,
      this.field('MAC', this.input(id, 'mac', { placeholder: '00:11:22:33:44:55', mono: true, max: 40 })),
      expose);
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      const readonly = this.store.readonly;
      hostHint.hidden = !!node.host || readonly;
      expose.hidden = node.kind === 'internet' || (readonly && !node.exposed);
      exposeSwitch.classList.toggle('on', node.exposed);
      exposeSwitch.setAttribute('aria-checked', String(node.exposed));
      exposeSaid.textContent = node.exposed ? L.T('Esposto: raggiungibile da fuori') : L.T('Non esposto');
      for (const row of exposeRows) row.hidden = !node.exposed;
      urlOpen.disabled = !publicUrl(node.url);
      section.classList.toggle('blank', !node.host && !node.mac && !node.exposed);
    });
    return section;
  }

  /**
   * Lettura: l'interruttore; il protocollo (Auto, v1, v2c, v3, API) e l'accesso con cui leggere
   * (solo il nome: le credenziali restano all'app; da qui se ne crea anche uno nuovo); com'e'
   * andata l'ultima lettura; «Leggi l'apparato» (in sola vista «Leggi ora») e «Esplora la rete».
   * Per gli apparati che si leggono: router, firewall, switch, access point, server, NAS, UPS,
   * stampanti.
   */
  readSection(id) {
    const get = () => this.store.find(id);
    const toggle = h('button', {
      class: 'dm-switch dm-press edit',
      type: 'button',
      role: 'switch',
      'aria-label': L.T('Lettura ogni 10 minuti'),
      title: L.T('Legge interfacce, vicini (LLDP e CDP), tabella MAC, VLAN e traffico ogni 10 minuti, con l\'accesso scelto qui sotto'),
      onclick: () => {
        const on = !get()?.snmp;
        this.store.update(id, { snmp: on });
        this.store.cut();
        if (on) this.actions.snmpRead?.(id);
      },
    }, h('span', { class: 'dm-switch-knob' }));
    const via = h('span', { class: 'dm-read-via' });

    // il protocollo: un clic sceglie l'accesso che va da se' (v1 e v2c con la community delle
    // Impostazioni, v3 col suo utente, l'API della marca); se non ce n'e', il menu propone di crearlo
    let pending = '';
    const proto = segments(PROTOCOLS, (want) => {
      const node = get();
      if (!node || this.store.readonly) return;
      const next = this.accessFor(node, want);
      pending = next === null ? want : '';
      if (next !== null) this.pickAccess(id, next);
      this.refresh();
    });
    proto.el.classList.add('dm-proto');
    proto.el.setAttribute('aria-label', L.T('Protocollo di lettura'));
    const protoRow = this.line(L.T('Protocollo'), proto.el);

    // l'accesso: quelli del protocollo scelto (con Auto tutti, divisi per protocollo) e, in
    // modifica, «Nuovo accesso…», che apre la finestra dell'app (le credenziali si scrivono li')
    const box = h('select', { class: 'dm-field', 'data-field': 'access', 'aria-label': L.T('Accesso per leggere l\'apparato') });
    box.addEventListener('change', () => {
      const value = box.value;
      if (value.startsWith('+')) {
        box.value = box.dataset.value ?? '';
        const [kind, version = ''] = value.slice(1).split(':');
        this.actions.newAccess?.(id, kind, version);
        return;
      }
      if (value === '?') return;
      pending = '';
      this.pickAccess(id, value);
      this.refresh();
    });
    const note = h('span', {});
    // accanto al menu: modificare l'accesso scelto, crearne uno, gestirli tutti (le credenziali si
    // scrivono nelle finestre dell'app: alla pagina arriva solo il nome)
    const accessTools = h('button', {
      class: 'dm-tool small dm-press edit dm-access-tools',
      type: 'button',
      title: L.T('Modifica l\'accesso scelto, creane uno nuovo o gestiscili tutti'),
      'aria-label': L.T('Accessi'),
      'aria-haspopup': 'menu',
      onclick: () => this.accessTools(accessTools, id),
    }, icon(uiIcons.gear, 14));
    const accessRow = this.line(L.T('Accesso'), h('div', { class: 'dm-access-pick' }, box, accessTools), note);
    accessRow.classList.add('dm-access-row');

    // com'e' andata l'ultima lettura, e leggere adesso
    const textTitle = h('div', { class: 'dm-snmp-title' });
    const textDetail = h('div', { class: 'dm-snmp-detail' });
    const text = h('div', { class: 'dm-snmp-text', role: 'status' }, textTitle, textDetail);
    // i due pulsanti: «Leggi l'apparato» lo legge adesso e ne completa la scheda secondo il tipo
    // (porte, dischi, modello...); «Esplora la rete» cerca quello che conosce (explore.js) e
    // propone di aggiungere alla mappa solo quello che manca. In sola vista si legge e basta
    const readLabel = h('span', {});
    const readNow = h('button', {
      class: 'dm-button small dm-press keep dm-read-go',
      type: 'button',
      'data-read': 'now',
      onclick: () => (this.store.readonly ? this.actions.snmpRead?.(id) : this.actions.snmpFill?.(id)),
    }, h('span', { class: 'dm-read-go-icon' }, icon(uiIcons.repeat, 13)), readLabel);
    const exploreLabel = h('span', {});
    const exploreGo = h('button', {
      class: 'dm-button small dm-press dm-explore-go',
      type: 'button',
      'data-read': 'explore',
      'aria-haspopup': 'dialog',
      onclick: () => this.actions.snmpExplore?.(id),
    }, h('span', { class: 'dm-read-go-icon' }, icon(uiIcons.explore, 13)), exploreLabel);
    const readGroup = h('div', { class: 'dm-read-actions', role: 'group', 'aria-label': L.T('Lettura') }, readNow, exploreGo);
    const stateMark = h('span', { class: 'dm-snmp-mark', 'aria-hidden': 'true' });
    const stateRow = h('div', { class: 'dm-snmp-state' }, h('div', { class: 'dm-snmp-line' }, stateMark, text), readGroup);
    // un consiglio della lettura per leggere di piu' (un UNAS letto dalla console: la chiave va creata sull'UNAS)
    const hintText = h('span', {});
    const hintRow = h('div', { class: 'dm-read-hint', hidden: true }, icon(uiIcons.info, 13), hintText);

    // l'esplorazione a cascata da qui (explore.js): come va, e «Rivedi» quando e' finita
    const exploreText = h('span', { class: 'dm-snmp-explore-text', role: 'status' });
    const exploreSee = h('button', {
      class: 'dm-link-button',
      type: 'button',
      title: L.T('Quello che l\'esplorazione ha trovato e alla mappa manca'),
      'aria-haspopup': 'dialog',
      onclick: (event) => this.actions.exploreReview?.(event.currentTarget),
    }, L.T('Rivedi'));
    const exploreLine = h('div', { class: 'dm-snmp-explore-line' }, h('span', { class: 'dm-explore-spin', 'aria-hidden': 'true' }), exploreText, exploreSee);
    const exploreRow = h('div', { class: 'dm-snmp-explore' }, exploreLine);

    const section = this.section(L.T('Lettura'), h('span', { class: 'dm-sect-tools' }, via, toggle), protoRow, accessRow, stateRow, hintRow, exploreRow);
    section.classList.add('dm-snmp');
    this.ups.push(() => {
      const node = get();
      const readonly = this.store.readonly;
      section.hidden = !node || !SNMP_KINDS.has(node.kind) || (readonly && !node.snmp);
      if (section.hidden) return;
      const chosen = this.store.accessOf(node);
      const current = protoOf(node, chosen);
      if (readonly || pending === current) pending = '';
      const shown = pending || current;
      if (proto.value !== shown) proto.set(shown, proto.value === null);
      proto.el.classList.toggle('none', !shown);
      protoRow.hidden = readonly;
      via.textContent = readonly ? accessText(node, chosen) : '';
      this.accessMenu(box, note, node, chosen, shown, pending);
      box.disabled = readonly;
      accessRow.hidden = readonly && !node.access;
      toggle.classList.toggle('on', node.snmp);
      toggle.setAttribute('aria-checked', String(node.snmp));
      toggle.disabled = readonly || (!node.host && !node.snmp);
      section.classList.toggle('blank', !node.snmp);
      const view = node.snmp ? this.actions.reading?.(id) ?? null : null;
      const report = view?.report ?? null;
      readGroup.hidden = !node.snmp || !node.host;
      const reading = !!view?.busy || !!view?.filling;
      readNow.disabled = reading;
      readNow.classList.toggle('busy', reading);
      readLabel.textContent = reading ? L.T('Lettura in corso…') : readonly ? L.T('Leggi ora') : L.T('Leggi l\'apparato');
      readNow.title = readonly
        ? L.T`Legge adesso l'apparato via ${readVia(chosen)}`
        : L.T`Legge adesso l'apparato via ${readVia(chosen)} e completa la scheda con quello che dice: ${fillWhat(node.kind)}`;
      const bad = !!report && !report.ok && !view?.busy;
      stateRow.classList.toggle('bad', bad);
      stateRow.classList.toggle('good', !!report?.ok);
      stateRow.classList.toggle('busy', !!view?.busy);
      stateRow.classList.toggle('off', !node.snmp || !node.host);
      fill(stateMark, icon(bad ? uiIcons.warn : report?.ok ? uiIcons.check : node.snmp && node.host ? uiIcons.repeat : uiIcons.power, 13));
      hintText.textContent = report?.ok ? report.hint ?? '' : '';
      hintRow.hidden = !hintText.textContent;
      const line = snmpLine(node, view, { defaults: this.store.snmpDefault, accesses: this.store.access ?? [], working: report && !report.ok ? this.answeringAccesses(node) : [] });
      textTitle.textContent = line.title;
      textDetail.textContent = line.detail;
      textDetail.hidden = !line.detail;
      // in modifica, con l'interruttore acceso e l'indirizzo: da qui si esplora (una esplorazione
      // per volta; ogni volta da capo, sulla mappa di adesso); la riga dice come va, e «Rivedi»
      // riapre l'ultima senza rifarla
      const explore = !readonly && node.snmp && node.host ? this.actions.explore?.(id) ?? null : null;
      exploreGo.hidden = !explore;
      readGroup.classList.toggle('single', !explore);
      exploreGo.disabled = !explore || explore.state === 'running' || explore.state === 'other';
      exploreGo.classList.toggle('busy', explore?.state === 'running');
      exploreLabel.textContent = explore?.state === 'running' ? L.T('Esplorazione…') : L.T('Esplora la rete');
      exploreGo.title = explore?.state === 'other'
        ? L.T('C\'è già un\'esplorazione in corso, da un altro apparato')
        : L.T('Cerca gli apparati e i client che conosce (e, a cascata, quelli dei vicini) e propone di aggiungere alla mappa solo quelli che mancano');
      exploreRow.hidden = !explore?.text;
      if (explore) {
        exploreRow.classList.toggle('running', explore.state === 'running');
        exploreText.textContent = explore.text;
        exploreLine.hidden = !explore.text;
        exploreSee.hidden = explore.state !== 'done';
      }
    });
    return section;
  }

  /**
   * Il menu accanto ad «Accesso»: modificare quello scelto (la finestra dell'app: indirizzo,
   * chiave, community o utente), crearne uno nuovo del protocollo scelto, gestirli tutti in
   * Impostazioni › Accessi (anche la community e l'utente v3 predefiniti).
   */
  accessTools(anchor, id) {
    const node = this.store.find(id);
    if (!node || this.store.readonly) return;
    const chosen = this.store.accessOf(node);
    const custom = chosen && !chosen.builtIn ? chosen : null;
    const proto = protoOf(node, chosen);
    const brand = vendorFound(node, this.store.hostOf(node), this.store.snmpOf?.(node))?.vendor.id;
    const api = custom && custom.kind !== 'snmp' ? custom.kind : brand === 'mikrotik' ? 'mikrotik' : 'unifi';
    const fresh = proto === 'api'
      ? { kind: api, version: '', label: L.T`Nuovo accesso API ${api === 'mikrotik' ? 'MikroTik' : 'UniFi'}…` }
      : { kind: 'snmp', version: { v1: '1', v3: '3' }[proto] ?? '2c', label: proto === 'v3' ? L.T('Nuovo accesso SNMPv3…') : proto === 'v1' ? L.T('Nuovo accesso SNMP v1…') : L.T('Nuovo accesso SNMP v2c…') };
    this.actions.popups.menu(anchor, [
      custom ? {
        label: L.T`Modifica «${custom.name}»…`,
        icon: uiIcons.pen,
        title: custom.kind === 'snmp' ? L.T('Cambia versione, community o utente v3 e gli indirizzi su cui vale') : L.T('Cambia indirizzo, chiave o utente: le credenziali restano nell\'app'),
        action: () => this.actions.editAccess?.(id, custom.name),
      } : null,
      {
        label: fresh.label,
        icon: uiIcons.add,
        title: L.T('Un accesso nuovo nelle Impostazioni, subito scelto per questo apparato'),
        action: () => this.actions.newAccess?.(id, fresh.kind, fresh.version),
      },
      'sep',
      {
        label: L.T('Gestisci accessi…'),
        icon: uiIcons.gear,
        title: L.T('Impostazioni › Accessi: tutti gli accessi, la community e l\'utente v3 predefiniti'),
        action: () => this.actions.manageAccess?.(),
      },
    ], { width: 260 });
  }

  /**
   * Gli accessi SNMP delle Impostazioni con cui altri apparati della mappa hanno risposto
   * all'ultima lettura (scelti sulla scheda o che ne coprono l'indirizzo), al massimo 2.
   */
  answeringAccesses(node) {
    const names = [];
    for (const one of this.store.map.nodes) {
      const report = one === node ? null : this.store.snmpOf(one);
      if (!report?.ok || report.source !== 'snmp' || !report.access || names.includes(report.access)) continue;
      names.push(report.access);
      if (names.length === 2) break;
    }
    return names;
  }

  /**
   * L'accesso con cui leggere un apparato col protocollo scelto: '' (Automatico), uno gia' pronto
   * (@v1, @v2c, @v3: l'SNMP predefinito con quella versione), uno delle Impostazioni (per l'API
   * quello della marca riconosciuta, se c'e'); null se non ce n'e' (v3 senza utente, nessuna API).
   */
  accessFor(node, want) {
    const list = this.store.access;
    const chosen = this.store.accessOf(node);
    if (want === 'auto') return '';
    if (want === 'v1' || want === 'v2c') return `@${want}`;
    if (want === 'v3') {
      if (chosen?.kind === 'snmp' && chosen.version.startsWith('3')) return chosen.name;
      if (this.store.snmpDefault.v3) return '@v3';
      return list.find((one) => one.kind === 'snmp' && one.version.startsWith('3'))?.name ?? null;
    }
    if (chosen && chosen.kind !== 'snmp') return chosen.name;
    const apis = list.filter((one) => one.kind !== 'snmp');
    const brand = vendorFound(node, this.store.hostOf(node), this.store.snmpOf?.(node))?.vendor.id;
    const wanted = brand === 'ubiquiti' ? 'unifi' : brand === 'mikrotik' ? 'mikrotik' : '';
    return (apis.find((one) => one.kind === wanted) ?? apis[0])?.name ?? null;
  }

  /** L'accesso scelto per un apparato (un passo di Annulla): se si legge, si rilegge subito con quello. */
  pickAccess(id, value) {
    const node = this.store.find(id);
    if (!node || this.store.readonly || (node.access ?? '') === value) return;
    this.store.update(id, { access: value });
    this.store.cut();
    if (node.snmp && node.host) this.actions.snmpRead?.(id);
  }

  /**
   * Il menu «Accesso» col protocollo scelto (proto): l'SNMP predefinito con quella versione, gli
   * accessi delle Impostazioni dello stesso protocollo, in modifica «Nuovo accesso…»; con Auto (o
   * con un accesso che non c'e' piu') Automatico e tutti, divisi per protocollo. Con un protocollo
   * che non ha ancora un accesso (pending) il menu chiede di sceglierne o crearne uno. Si rifa' solo
   * se cambia: un menu aperto non si chiude da solo a ogni lettura.
   */
  accessMenu(box, note, node, chosen, proto, pending) {
    const list = this.store.access;
    const defaults = this.store.snmpDefault;
    const edit = !this.store.readonly;
    const missing = node.access && !chosen ? node.access.trim() : '';
    const sig = JSON.stringify([list, defaults, proto, pending, missing, edit]);
    if (box.dataset.sig !== sig) {
      box.dataset.sig = sig;
      // con Auto tutti quelli che ci sono, divisi per protocollo; «Nuovo accesso…» dopo aver scelto il protocollo
      const every = proto === 'auto' || proto === '';
      const groups = ACCESS_GROUPS.filter((group) => every || group.id === proto)
        .map((group) => ({ ...group, items: accessItems(group.id, list, defaults, edit && !every) }))
        .filter((group) => group.items.length);
      const option = (one) => h('option', { value: one.value, title: one.title || null, disabled: one.disabled }, one.label);
      fill(box,
        pending ? option({ value: '?', label: pending === 'api' ? L.T('Scegli o crea un accesso API') : L.T('Scegli o crea un accesso SNMPv3'), disabled: true }) : null,
        every ? option({ value: '', label: L.T('Automatico') }) : null,
        missing ? option({ value: missing, label: L.T`${missing} · non c'è più nelle Impostazioni` }) : null,
        groups.map((group) => (every ? h('optgroup', { label: group.label }, ...group.items.map(option)) : group.items.map(option))));
    }
    const value = pending ? '?' : missing || (chosen?.name ?? '');
    box.dataset.value = value;
    if (box.value !== value) box.value = value;
    const [said, warn] = accessNote(chosen, missing, pending, defaults);
    note.textContent = said;
    note.classList.toggle('warn', warn);
  }

  /**
   * Apparato: modello (con la marca riconosciuta e da dove), il sistema operativo o la piattaforma
   * di virtualizzazione (col logo), seriale e firmware, posizione, di chi e'.
   */
  deviceSection(id) {
    const get = () => this.store.find(id);
    // la marca riconosciuta (il logo sulla scheda) e da dove: si cambia scrivendo marca e modello
    const brandMark = h('span', { class: 'dm-brand-mark' });
    const brandText = h('span', { class: 'dm-brand-said' });
    const brandLine = h('div', { class: 'dm-brand-found', title: L.T('Il logo sulla scheda: per cambiarlo scrivi marca e modello') }, brandMark, brandText);
    this.ups.push(() => {
      const node = get();
      const found = node ? vendorFound(node, this.store.hostOf(node), this.store.snmpOf?.(node)) : null;
      brandLine.hidden = !found;
      if (!found) return;
      if (brandLine.dataset.vendor !== found.vendor.id) {
        brandMark.replaceChildren(vendorSvg(found.vendor, 13));
        brandLine.dataset.vendor = found.vendor.id;
      }
      brandText.textContent = `${found.vendor.label} · ${VENDOR_FROM[found.from]}`;
    });

    // computer, telefoni, server, VM: il sistema operativo; il virtualizzatore: la sua piattaforma
    const osRow = this.line(L.T('Sistema'), this.brandPicker(id, 'os', OSES, L.T('Sistema operativo'), L.T('Nessuno')));
    const platformRow = this.line(L.T('Piattaforma'), this.brandPicker(id, 'platform', PLATFORMS, L.T('Piattaforma di virtualizzazione'), L.T('Nessuna')));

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
    const ownerRow = this.line(L.T('Di chi'), ownerButton);

    const section = this.section(L.T('Apparato'), null,
      this.field(L.T('Modello'), this.input(id, 'model', { placeholder: L.T('Marca e modello') }), brandLine),
      osRow,
      platformRow,
      this.pair(
        this.field(L.T('Seriale'), this.input(id, 'serial', { placeholder: L.T('Numero di serie'), mono: true, max: 80 })),
        this.field(L.T('Firmware'), this.input(id, 'firmware', { placeholder: L.T('Versione'), mono: true, max: 80 }))),
      this.field(L.T('Posizione'), this.input(id, 'place', { placeholder: L.T('es. sala server, rack 1, U12') })),
      ownerRow);
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      const readonly = this.store.readonly;
      const person = node.owner ? (this.store.map.people ?? []).find((one) => one.id === node.owner) : null;
      ownerName.textContent = person ? person.name : L.T('Nessuno');
      ownerButton.classList.toggle('empty', !person);
      ownerButton.title = person ? L.T`Di ${person.name}: cambia o togli` : L.T('Di nessuno: scegli una persona, o scrivine una nuova');
      ownerRow.hidden = readonly && !person;
      osRow.hidden = !OS_KINDS.has(node.kind) || (readonly && !node.os);
      platformRow.hidden = node.kind !== 'hypervisor' || (readonly && !node.platform);
      section.classList.toggle('blank', !node.model && !node.place && !node.owner && !node.serial && !node.firmware && osRow.hidden && platformRow.hidden);
    });
    return section;
  }

  /**
   * La scelta col logo (il sistema operativo, la piattaforma di un virtualizzatore): un campo con
   * quella in uso, che apre l'elenco; none toglie la scelta.
   */
  brandPicker(id, field, brands, label, none) {
    const mark = h('span', { class: 'dm-brand-pick-mark' });
    const name = h('span', { class: 'dm-brand-pick-name' });
    const more = icon(uiIcons.down, 11);
    more.classList.add('dm-owner-more');
    const button = h('button', {
      class: 'dm-field dm-brand-pick dm-press edit',
      type: 'button',
      'data-field': field,
      'aria-haspopup': 'dialog',
      'aria-label': label,
      onclick: () => this.brandPop(button, id, field, brands, label, none),
    }, mark, name, more);
    this.ups.push(() => {
      const current = this.store.find(id)?.[field] ?? '';
      if (button.dataset.value === current) return;
      button.dataset.value = current;
      const brand = brands.find((one) => one.id === current) ?? null;
      mark.replaceChildren(...(brand ? [brandSvg(brand, 14)] : []));
      name.textContent = brand ? brand.label : none;
      button.classList.toggle('empty', !brand);
      button.title = brand ? `${label}: ${brand.label}` : `${label}: ${none.toLowerCase()}`;
    });
    return button;
  }

  /** L'elenco col logo che apre brandPicker: un clic sceglie (un passo di Annulla) e lo chiude. */
  brandPop(anchor, id, field, brands, label, none) {
    if (this.store.readonly) return;
    const current = this.store.find(id)?.[field] ?? '';
    const grid = h('div', { class: 'dm-vpns dm-brands', role: 'radiogroup', 'aria-label': label });
    for (const brand of [...brands, null]) {
      const on = (brand?.id ?? '') === current;
      grid.append(h('button', {
        class: `dm-vpn dm-press${brand ? '' : ' none'}${on ? ' on' : ''}`,
        type: 'button',
        role: 'radio',
        'aria-checked': String(on),
        'data-brand': brand?.id ?? '',
        title: brand ? brand.label : none,
        style: brand ? { '--vpn': brand.color } : null,
        onclick: () => {
          this.actions.popups.close();
          this.store.update(id, { [field]: brand?.id ?? '' });
          this.store.cut();
          this.actions.focusMap();
        },
      }, brand ? brandSvg(brand, 15) : null, h('span', {}, brand ? brand.short ?? brand.label : none)));
    }
    const el = h('div', { class: 'dm-pop dm-brand-pop', role: 'dialog', 'aria-label': label }, h('div', { class: 'dm-pop-title' }, label), grid);
    this.actions.popups.open(el, anchor);
    (el.querySelector('button.on') ?? el.querySelector('button'))?.focus({ preventScroll: true });
  }

  /**
   * La salute di un apparato letto: l'esito sempre detto («Nessun problema», o i problemi dal
   * piu' grave), processore e memoria con la linea delle ultime letture, i sensori (temperature,
   * ventole, alimentatori, tensioni), il PoE, lo Spanning Tree e da quanto e' acceso. «Copia
   * diagnostica» mette negli appunti, in testo, tutto quello che la lettura dice dell'apparato.
   */
  healthSection(id) {
    const get = () => this.store.find(id);
    const aside = h('span', { class: 'dm-sect-aside' });
    const verdict = h('div', { class: 'dm-health-verdict' });
    const meters = h('div', { class: 'dm-health-meters' });
    const sensors = h('div', { class: 'dm-health-sensors' });
    const facts = h('div', { class: 'dm-health-facts' });
    const copy = this.button(uiIcons.copy, L.T('Copia diagnostica'), () => this.copyDiagnostics(id), {
      keep: true,
      title: L.T('Mette negli appunti, in testo, quello che la lettura dice dell\'apparato: salute, porte, dischi e i problemi trovati (senza credenziali)'),
    });
    copy.dataset.tool = 'diagnostics';
    const section = this.section(L.T('Salute'), aside, verdict, meters, sensors, facts, h('div', { class: 'dm-health-tools' }, copy));
    section.classList.add('dm-health');
    this.ups.push(() => {
      const node = get();
      const report = node?.snmp ? this.actions.reading?.(id)?.report ?? null : null;
      const shown = !!report?.ok && (!!report.health || report.uptime != null);
      section.hidden = !shown;
      if (!shown) {
        delete section.dataset.sig;
        return;
      }
      const trail = report.trail ?? [];
      const sig = JSON.stringify([report.health, report.uptime, report.rebooted, trail.map((one) => [one.cpu, one.memory])]);
      if (section.dataset.sig === sig) return;
      section.dataset.sig = sig;
      const health = report.health;
      const problems = healthProblems(report);
      const level = levelOf(problems);
      const by = new Map(problems.map((one) => [one.what, one.level]));

      // l'esito, in cima: nessun problema (e cosa si e' guardato), o i problemi dal piu' grave
      aside.textContent = problems.length ? `${problems.length} ${problems.length === 1 ? L.T('problema') : L.T('problemi')}` : L.T('tutto bene');
      aside.classList.toggle('red', level === 'crit');
      aside.classList.toggle('yellow', level === 'warn');
      aside.classList.toggle('green', !problems.length);
      fill(verdict,
        h('div', { class: `dm-verdict ${level || 'ok'}`, role: 'status', dataset: { verdict: 'health' } },
          icon(level ? uiIcons.warn : uiIcons.check, 13),
          h('span', { class: 'dm-verdict-text' }, problems.length ? L.T`${problems.length === 1 ? L.T('1 problema') : L.T`${problems.length} problemi`} da guardare` : L.T('Nessun problema')),
          problems.length ? null : h('span', { class: 'dm-verdict-sub' }, healthChecked(health) || (report.uptime != null ? L.T`acceso da ${longDuration(report.uptime)}` : ''))),
        ...problems.map((one) => h('div', { class: `dm-port-issue ${one.level}`, dataset: { what: one.what } }, h('span', { class: 'dm-port-issue-text' }, one.text))));

      // processore e memoria: la barra, la percentuale, la linea delle ultime letture
      const meter = (what, label, value, sub) => h('div', { class: ['dm-meter', by.get(what)].filter(Boolean).join(' '), dataset: { what } },
        h('span', { class: 'dm-meter-label' }, label, sub ? h('span', { class: 'dm-meter-sub' }, sub) : null),
        h('span', { class: 'dm-meter-bar', role: 'img', 'aria-label': L.T`${label} al ${value}%` }, h('span', { style: { width: `${value}%` } })),
        h('span', { class: 'dm-meter-value' }, `${value}%`),
        sparkline(trail.map((one) => one[what]), label) ?? h('span', { class: 'dm-spark empty' }));
      fill(meters,
        health?.cpu != null ? meter('cpu', L.T('Processore'), health.cpu, '') : null,
        health?.memory != null ? meter('memory', L.T('Memoria'), health.memory, health.memoryBytes ? ramText(health.memoryBytes) : '') : null);

      // i sensori: temperature, ventole, alimentatori, poi le misure elettriche
      const list = (health?.sensors ?? []).map((sensor, i) => ({ sensor, i }))
        .sort((a, b) => (SENSOR_ORDER[a.sensor.kind] ?? 9) - (SENSOR_ORDER[b.sensor.kind] ?? 9) || a.i - b.i);
      fill(sensors, ...list.map(({ sensor, i }) => {
        const tone = sensorLevel(sensor);
        const value = sensorValue(sensor);
        const state = sensorStateText(sensor);
        // una ventola ferma senza stato: si dice, ma non e' un guaio (tante si fermano col fresco)
        const said = sensor.kind === 'fan' && sensor.value === 0 && !sensor.state ? L.T('ferma') : value || (state ? state.charAt(0).toUpperCase() + state.slice(1) : '–');
        const limit = sensor.high ? L.T` · soglia ${Math.round(sensor.high)} °C` : '';
        return h('div', { class: ['dm-sensor', tone].filter(Boolean).join(' '), dataset: { what: `sensor:${i}`, kind: sensor.kind }, title: `${sensorTitle(sensor)}: ${[value, state].filter(Boolean).join(', ') || L.T('nessun valore')}${limit}` },
          h('span', { class: 'dm-sensor-dot' }),
          h('span', { class: 'dm-sensor-name' }, sensorTitle(sensor)),
          h('span', { class: 'dm-sensor-value' }, said));
      }));
      sensors.hidden = !list.length;

      // PoE, Spanning Tree, da quanto e' acceso
      const fact = (what, label, value) => (value ? h('div', { class: ['dm-fact', by.get(what)].filter(Boolean).join(' '), dataset: { what } }, h('span', { class: 'dm-fact-label' }, label), h('span', { class: 'dm-fact-value' }, ...together(value))) : null);
      const up = report.uptime != null ? `${longDuration(report.uptime)}${report.rebooted ? L.T(', riavviato dalla lettura di prima') : ''}` : '';
      fill(facts,
        fact('poe', 'PoE', poeText(health?.poe)),
        fact('stp', L.T('Spanning Tree'), stpText(health)),
        fact('uptime', L.T('Acceso da'), up));
    });
    return section;
  }

  /**
   * Internet: le linee (WAN) di un router letto. Per ognuna com'e' (Buona, Scarsa, Pessima, Giù, Di
   * scorta), la presa e l'operatore, la disponibilita' e la latenza del periodo della console, i
   * controlli (gli indirizzi che la console interroga) e gli avvisi recenti. Una linea che la
   * console da' scarsa («Poor Internet Connection» su UniFi) si vede qui, sulla sua porta e negli
   * Avvisi.
   */
  wanSection(id) {
    const get = () => this.store.find(id);
    const aside = h('span', { class: 'dm-sect-aside' });
    const list = h('div', { class: 'dm-wans' });
    const section = this.section(L.T('Internet'), aside, list);
    section.classList.add('dm-wan-sect');
    this.ups.push(() => {
      const node = get();
      const report = node?.snmp ? this.actions.reading?.(id)?.report ?? null : null;
      const wans = report?.ok ? report.wans ?? [] : [];
      section.hidden = wans.length === 0;
      if (section.hidden) {
        delete section.dataset.sig;
        return;
      }
      const sig = JSON.stringify([wans, (report.ports ?? []).map((one) => [one.index, one.kind, one.number])]);
      if (section.dataset.sig === sig) return;
      section.dataset.sig = sig;
      const problems = wanProblems(report);
      const level = levelOf(problems);
      aside.textContent = problems.length
        ? problems.length === 1 && wans.length === 1 ? L.T('da guardare') : L.T`${problems.length} su ${wans.length} da guardare`
        : wans.length === 1 ? L.T('tutto bene') : L.T`${wans.length} linee, tutto bene`;
      aside.classList.toggle('red', level === 'crit');
      aside.classList.toggle('yellow', level === 'warn');
      aside.classList.toggle('green', !problems.length);
      fill(list, ...wans.map((wan, i) => this.wanBlock(report, wan, i)));
    });
    return section;
  }

  /**
   * Scoperta: quello che sa l'apparato letto (gli apparati di rete, i client, le reti) e quanti
   * ce ne sono gia' sulla mappa, dalla sua lettura o dall'esplorazione partita da qui. Per
   * aggiungere quello che manca c'e' «Esplora la rete», nella sezione Lettura.
   */
  discoverySection(id) {
    const aside = h('span', { class: 'dm-sect-aside' });
    const list = h('div', { class: 'dm-know' });
    const section = this.section(L.T('Scoperta'), aside, list);
    section.classList.add('dm-know-sect');
    this.ups.push(() => {
      const view = this.actions.knowledge?.(id) ?? null;
      section.hidden = !view?.lines.length;
      if (section.hidden) {
        delete list.dataset.sig;
        return;
      }
      aside.textContent = view.from === 'explore' ? L.T('dall\'esplorazione') : L.T('dalla lettura');
      aside.title = view.from === 'explore'
        ? L.T('Da tutti gli apparati letti dall\'esplorazione partita da qui')
        : L.T('Da questa lettura; l\'esplorazione aggiunge quello che sanno gli altri apparati');
      const sig = JSON.stringify(view.lines);
      if (list.dataset.sig !== sig) {
        list.dataset.sig = sig;
        fill(list, ...view.lines.map(knowRow));
      }
    });
    return section;
  }

  /** Una linea Internet: il nome, la presa e l'operatore, com'e', e le sue misure (colorate quando non vanno). */
  wanBlock(report, wan, i) {
    const state = wanState(wan);
    const jack = wanJack(report, wan);
    const when = periodText(wan.period);
    const facts = [];
    const fact = (label, value, level = '', title = '') => facts.push(h('div', { class: ['dm-fact', level].filter(Boolean).join(' '), title: title || null },
      h('span', { class: 'dm-fact-label' }, label), h('span', { class: 'dm-fact-value' }, ...together(value))));
    if (wan.up === false && wan.down) fact(L.T('Giù da'), longDuration(wan.down), wan.active ? 'crit' : 'warn');
    if (wan.up !== false && wan.availability != null) {
      const avail = wan.availability < 95 ? 'crit' : wan.availability < 99 ? 'warn' : '';
      const extra = [wan.down ? L.T`ferma ${longDuration(wan.down)}` : '', wan.drops ? `${whole(wan.drops)} ${wan.drops === 1 ? L.T('caduta') : L.T('cadute')}` : ''].filter(Boolean).join(', ');
      fact(L.T('Disponibile'), `${percentText(wan.availability)}${when ? ` ${when}` : ''}${extra ? ` · ${extra}` : ''}`, avail, L.T('La parte del tempo in cui la linea ha portato Internet, secondo la console'));
    }
    if (wan.up !== false && wan.latency != null) {
      fact(L.T('Latenza'), L.T`${whole(wan.latency)} ms di media`, wan.latency >= 300 ? 'crit' : wan.latency >= 100 ? 'warn' : '', L.T('Il tempo medio di risposta degli indirizzi che la console controlla'));
    }
    const alerting = new Set(wan.alerting.map((one) => one.target));
    for (const check of wan.checks.length ? wan.checks : wan.alerting) {
      const said = [check.availability != null ? percentText(check.availability) : '', check.latency != null ? L.T`${whole(check.latency)} ms` : ''].filter(Boolean).join(' · ');
      const bad = alerting.has(check.target);
      fact(L.T('Controllo'), `${check.target}${said ? ` · ${said}` : ''}${bad ? L.T(' · risponde male') : ''}`, bad ? 'warn' : '', L.T('Un indirizzo che la console interroga per sapere se Internet va'));
    }
    const recent = [[wan.packetLoss, L.T('perdita di pacchetti'), L.T('perdite di pacchetti')], [wan.highLatency, L.T('latenza alta'), L.T('latenze alte')], [wan.outages, L.T('interruzione'), L.T('interruzioni')]]
      .filter(([n]) => n > 0).map(([n, one, many]) => `${n} ${n === 1 ? one : many}`);
    if (recent.length) fact(L.T('Ultime 24 ore'), recent.join(', '), 'warn', L.T('Gli avvisi della console sulla linea'));
    // la console la da' scarsa (o giu') senza dire perche': si dice comunque
    const told = wan.status === 'error' ? L.T('La console dice che Internet non va.') : wan.status === 'warning' ? L.T('La console dà la connessione scarsa.') : '';
    const where = [jack ? jack.name.charAt(0).toUpperCase() + jack.name.slice(1) : '', wan.isp].filter(Boolean).join(' · ');
    return h('div', { class: `dm-wan ${state.state}${wan.active ? ' active' : ''}`, dataset: { what: `wan:${i}`, port: jack?.key ?? '' } },
      h('div', { class: 'dm-wan-head' },
        h('span', { class: 'dm-wan-dot', 'aria-hidden': 'true' }),
        h('span', { class: 'dm-wan-name' }, wanName(wan), where ? h('span', { class: 'dm-wan-where' }, where) : null),
        h('span', { class: 'dm-wan-state' }, state.label)),
      told ? h('div', { class: `dm-wan-told ${wan.status === 'error' ? 'crit' : 'warn'}` }, icon(uiIcons.warn, 11), h('span', {}, told)) : null,
      facts.length ? h('div', { class: 'dm-wan-facts' }, ...facts) : null);
  }

  /** «Copia diagnostica»: il testo di diagnosticsText negli appunti (main.js lo copia e lo dice). */
  copyDiagnostics(id) {
    const node = this.store.find(id);
    const report = node?.snmp ? this.actions.reading?.(id)?.report ?? null : null;
    if (!node || !report?.ok) return;
    this.actions.copyDiagnostics?.(id);
  }

  /** Internet: la velocita' della linea e chi la da'. */
  lineSection(id) {
    const get = () => this.store.find(id);
    const section = this.section(L.T('Linea'), null,
      this.pair(
        this.field(L.T('Download'), h('div', { class: 'dm-unit' }, this.input(id, 'down', { type: 'number', min: 0, max: 100000, step: 1, mono: true }), h('span', {}, 'Mbit/s'))),
        this.field(L.T('Upload'), h('div', { class: 'dm-unit' }, this.input(id, 'up', { type: 'number', min: 0, max: 100000, step: 1, mono: true }), h('span', {}, 'Mbit/s')))),
      this.field(L.T('Operatore'), this.input(id, 'isp', { placeholder: L.T('es. fibra FTTH, 4G di scorta'), max: 60 })));
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      section.hidden = node.kind !== 'internet';
      section.classList.toggle('blank', !node.down && !node.up && !node.isp);
    });
    return section;
  }

  /**
   * Un UPS: com'e' adesso, se si legge (la batteria, quanto regge, la corrente, il carico, lo stato
   * e gli allarmi), e quanto e' grosso (potenza e autonomia scritte sulla scheda).
   */
  powerSection(id) {
    const get = () => this.store.find(id);
    const gaugeFill = h('span', { class: 'dm-ups-fill' });
    const gaugeBig = h('span', { class: 'dm-ups-big' });
    const gaugeState = h('span', { class: 'dm-ups-state' });
    const gauge = h('div', { class: 'dm-ups-gauge', role: 'img' }, h('span', { class: 'dm-ups-cell' }, gaugeFill), gaugeBig, gaugeState);
    const stats = h('div', { class: 'dm-ups-stats' });
    const alarms = h('div', { class: 'dm-ups-alarms' });
    const live = h('div', { class: 'dm-ups-live' }, gauge, stats, alarms);
    const aside = h('span', { class: 'dm-sect-aside' });
    const section = this.section(L.T('Alimentazione'), aside,
      live,
      this.pair(
        this.field(L.T('Potenza'), h('div', { class: 'dm-unit' }, this.input(id, 'va', { type: 'number', min: 0, max: 100000, step: 50, mono: true }), h('span', {}, 'VA'))),
        this.field(L.T('Autonomia'), h('div', { class: 'dm-unit' }, this.input(id, 'runtime', { type: 'number', min: 0, max: 10000, step: 1, mono: true }), h('span', {}, 'min')))));
    section.classList.add('dm-power');
    this.ups.push(() => {
      const node = get();
      section.hidden = node?.kind !== 'ups';
      if (section.hidden) return;
      const power = this.actions.power?.(id) ?? null;
      live.hidden = !power;
      section.classList.toggle('blank', !power && !node.va && !node.runtime);
      if (!power) {
        aside.textContent = '';
        aside.classList.remove('red');
        delete live.dataset.sig;
        return;
      }
      const sig = JSON.stringify(power);
      if (live.dataset.sig === sig) return;
      live.dataset.sig = sig;
      const view = upsView(power);
      gauge.className = `dm-ups-gauge ${view.level} ${view.state}`;
      gauge.setAttribute('aria-label', view.label);
      gaugeFill.style.width = `${power.charge ?? 0}%`;
      gaugeBig.textContent = power.charge != null ? `${power.charge}%` : '–';
      gaugeState.textContent = view.stateText;
      aside.textContent = view.aside;
      aside.classList.toggle('red', view.alert);
      fill(stats, ...view.stats.map(([label, value, tone]) => h('div', { class: `dm-ups-stat${tone ? ` ${tone}` : ''}` }, h('span', { class: 'dm-ups-stat-label' }, label), h('span', { class: 'dm-ups-stat-value' }, value))));
      fill(alarms, ...power.alarms.map((alarm) => h('span', { class: 'dm-ups-alarm' }, icon(uiIcons.warn, 11), h('span', {}, alarm))));
      alarms.hidden = power.alarms.length === 0;
    });
    return section;
  }

  /**
   * Le porte di ogni apparato (tranne Internet): un numero scritto o una scelta rapida per il
   * tipo, le gabbie SFP (fibra, uplink) in un gruppo a parte, il pannello con le occupate e, se si
   * legge, le porte con piu' traffico.
   */
  portSection(id) {
    const get = () => this.store.find(id);
    const ports = this.input(id, 'ports', { type: 'number', min: 0, max: 128, step: 1, mono: true });
    const portPicks = h('div', { class: 'dm-picks' });
    const sfp = this.input(id, 'sfp', { type: 'number', min: 0, max: 16, step: 1, mono: true });
    const sfpPicks = h('div', { class: 'dm-picks' });
    const panel = h('div', { class: 'dm-ports' });
    const states = h('div', { class: 'dm-port-states' });
    const top = h('div', { class: 'dm-snmp-top' });
    const free = h('span', { class: 'dm-sect-aside' });
    const section = this.section(L.T('Porte'), free,
      this.field(L.T('Rame'), h('div', { class: 'dm-port-count' }, ports, portPicks)),
      this.field('SFP', h('div', { class: 'dm-port-count' }, sfp, sfpPicks)),
      panel,
      states,
      top);
    this.ups.push(() => {
      const node = get();
      section.hidden = !node || !PORTED.has(node.kind);
      if (section.hidden) return;
      const presets = PORT_PRESETS[node.kind] ?? PORT_PRESETS.other;
      fill(portPicks, ...this.picks(id, 'ports', node.ports, presets.ports));
      fill(sfpPicks, ...this.picks(id, 'sfp', node.sfp, presets.sfp));
      panel.hidden = !node.ports && !node.sfp;
      if (node.ports || node.sfp) {
        const { cells, total, used } = this.panel(node);
        fill(panel, ...cells);
        this.layoutPorts();
        free.textContent = L.T`${total - used} ${total - used === 1 ? L.T('libera') : L.T('libere')} su ${total}`;
      } else {
        free.textContent = '';
      }
      this.portStates(states, node);
      // le porte con piu' traffico, dalla lettura: si rifanno solo se cambiano
      const traffic = node.snmp ? this.actions.traffic?.(id) ?? null : null;
      const busiest = traffic?.top ?? [];
      section.classList.toggle('blank', !node.ports && !node.sfp && busiest.length === 0);
      const sig = JSON.stringify([busiest.map((one) => [one.index, one.name, one.alias, one.inBps, one.outBps]), traffic?.uplink ?? null]);
      if (top.dataset.sig === sig) return;
      top.dataset.sig = sig;
      fill(top, ...(busiest.length ? [
        h('div', { class: 'dm-snmp-head' }, h('span', {}, L.T('Più traffico'))),
        // come sui cavi: ↓ verso chi sta sotto. Sulla porta verso chi sta sopra (l'uplink) ↓ e' quello che entra
        ...busiest.map((one) => {
          const up = one.index === traffic.uplink;
          const said = up ? L.T('verso chi sta sopra sulla mappa: ↓ entra in questo apparato, ↑ esce') : L.T('↓ esce dalla porta verso chi c\'è collegato, ↑ entra');
          return h('div', { class: `dm-snmp-port${up ? ' uplink' : ''}`, title: `${one.descr || one.name}${one.alias ? ` · ${one.alias}` : ''}: ${said}` },
            h('span', { class: 'dm-snmp-port-name' }, one.name || one.descr, one.alias ? h('span', { class: 'dm-snmp-port-alias' }, one.alias) : null),
            h('span', { class: 'dm-snmp-port-rate' }, up ? trafficText(one.inBps, one.outBps) : trafficText(one.outBps, one.inBps)));
        }),
      ] : []));
    });
    return section;
  }

  /**
   * Un NAS (o un server): quanti alloggiamenti (i cassetti sulla scheda), e i dischi e i volumi
   * che dice la lettura, ciascuno col suo stato.
   */
  storageSection(id) {
    const get = () => this.store.find(id);
    const bays = this.input(id, 'bays', { type: 'number', min: 0, max: MOST_BAYS, step: 1, mono: true });
    const bayPicks = h('div', { class: 'dm-picks' });
    const disks = h('div', { class: 'dm-disks' });
    const verdict = h('div', { class: 'dm-disk-states' });
    const aside = h('span', { class: 'dm-sect-aside' });
    const section = this.section(L.T('Dischi'), aside,
      this.field(L.T('Vani'), h('div', { class: 'dm-port-count', title: L.T('Gli alloggiamenti per i dischi: i cassetti sulla scheda') }, bays, bayPicks)),
      verdict,
      disks);
    this.ups.push(() => {
      const node = get();
      section.hidden = !node || !BAY_KINDS.has(node.kind);
      if (section.hidden) return;
      fill(bayPicks, ...this.picks(id, 'bays', node.bays, [2, 4, 6, 8, 12], (value) => (value === 0 ? L.T('Nessun alloggiamento sulla scheda') : L.T`${value} alloggiamenti`)));
      const storage = this.actions.storage?.(id) ?? null;
      const present = storage ? storage.disks.filter((disk) => disk.state !== 'empty') : [];
      const failed = present.filter((disk) => disk.state === 'failed').length;
      aside.textContent = storage?.disks.length
        ? `${present.length} ${present.length === 1 ? L.T('disco') : L.T('dischi')}${node.bays ? L.T` su ${node.bays}` : ''}${failed ? `, ${failed} ${failed === 1 ? L.T('guasto') : L.T('guasti')}` : ''}`
        : '';
      // il segno accanto al titolo: rosso con un disco guasto o un problema grave, giallo con uno da guardare
      const worst = levelOf(present.flatMap((disk) => diskProblems(disk)));
      aside.classList.toggle('red', failed > 0 || worst === 'crit');
      aside.classList.toggle('yellow', !failed && worst === 'warn');
      section.classList.toggle('blank', !node.bays && !storage);
      disks.hidden = !storage;
      verdict.hidden = !storage;
      const sig = JSON.stringify(storage);
      if (disks.dataset.sig === sig) return;
      disks.dataset.sig = sig;
      fill(disks, ...(storage ? [...storage.disks.map((disk) => diskRow(disk)), ...storage.volumes.map((volume) => volumeRow(volume))] : []));
      this.diskStates(verdict, storage);
    });
    return section;
  }

  /**
   * L'esito dei dischi letti, come per le porte: «Nessun problema sui dischi», o i dischi da
   * guardare dal piu' grave (guasti, salute SMART, settori danneggiati, caldi, vita residua,
   * tentativi di lettura), e i volumi degradati o pieni.
   */
  diskStates(el, storage) {
    if (!storage) {
      fill(el);
      return;
    }
    const issues = [];
    for (const disk of storage.disks) {
      // «da controllare» (lo stato che dice il NAS) solo se non c'e' un motivo piu' preciso
      const all = diskProblems(disk);
      const said = all.length > 1 ? all.filter((one) => one.rule !== 'disk-warning') : all;
      for (const problem of said) {
        issues.push({ key: `disk:${disk.slot}`, level: problem.level, name: diskPlace(disk), what: disk.model || disk.name || '', text: problem.text, slot: disk.slot });
      }
    }
    for (const [i, volume] of storage.volumes.entries()) {
      const used = volume.bytes > 0 ? (volume.bytes - volume.free) / volume.bytes : 0;
      const name = volume.name || L.T('Volume');
      const key = `volume:${i}`;
      if (volume.state === 'failed' || volume.state === 'warning') issues.push({ key, level: volume.state === 'failed' ? 'crit' : 'warn', name, what: volume.level, text: volume.state === 'failed' ? L.T('guasto') : L.T('degradato') });
      if (used >= 0.9) issues.push({ key, level: used >= 0.97 ? 'crit' : 'warn', name, what: volume.level, text: L.T`pieno al ${Math.floor(used * 100)}%` });
    }
    const present = storage.disks.filter((disk) => disk.state !== 'empty');
    const level = issues.some((one) => one.level === 'crit') ? 'crit' : issues.length ? 'warn' : 'ok';
    const smart = present.some((disk) => disk.health || disk.badSectors != null);
    const troubled = new Set(issues.filter((one) => one.slot != null).map((one) => one.slot)).size;
    const verdict = !issues.length ? L.T('Nessun problema sui dischi')
      : troubled ? L.T`${troubled === 1 ? L.T('1 disco') : L.T`${troubled} dischi`} con problemi` : L.T('Volumi da guardare');
    const sub = issues.length ? '' : smart ? L.T('stato, salute SMART, settori e temperature a posto') : L.T('stato e temperature a posto');
    fill(el,
      present.length ? h('div', { class: `dm-verdict ${level}`, role: 'status', dataset: { verdict: 'disks' } },
        icon(level === 'ok' ? uiIcons.check : uiIcons.warn, 13),
        h('span', { class: 'dm-verdict-text' }, verdict),
        sub ? h('span', { class: 'dm-verdict-sub' }, sub) : null) : null,
      ...issueRows(issues, (row) => (row.slot != null ? { slot: row.slot } : {})));
  }

  /**
   * Collegamenti: i cavi dell'apparato (un clic li seleziona), «Collega a…» per uno nuovo senza
   * trascinare, e quello che ha sotto nell'albero di Disponi (in una bolla o sulla mappa; anche in
   * sola vista).
   */
  linksSection(id) {
    const get = () => this.store.find(id);
    const list = h('div', { class: 'dm-cables' });
    const count = h('span', { class: 'dm-sect-aside' });
    const add = this.button(uiIcons.link, L.T('Collega a…'), null, { title: L.T('Un cavo verso un altro apparato della mappa, scelto da un elenco') });
    add.onclick = () => this.connectTo(add, id);
    const empty = h('div', { class: 'dm-hint' }, L.T('Nessun cavo: «Collega a…», o trascina dal pallino sul bordo dell\'apparato.'));
    const belowText = h('span', { class: 'dm-offer-text' });
    const belowButton = h('button', { class: 'dm-button small dm-press keep', type: 'button', title: L.T('Anche col clic centrale sull\'apparato'), onclick: () => {
      const state = this.actions.below?.(id);
      if (state) this.actions.fold?.(id, !state.folded);
    } }, h('span', {}));
    const below = h('div', { class: 'dm-offer dm-below' }, icon(uiIcons.group, 13), belowText, belowButton);
    const section = this.section(L.T('Collegamenti'), h('span', { class: 'dm-sect-tools' }, count, add), list, empty, below);
    section.classList.add('dm-links-sect');
    this.ups.push(() => {
      const node = get();
      if (!node) return;
      const links = this.store.map.links.filter((link) => link.a === id || link.b === id);
      add.hidden = this.store.readonly || this.store.map.nodes.length < 2;
      count.textContent = links.length ? String(links.length) : '';
      empty.hidden = links.length > 0 || add.hidden;
      const state = this.actions.below?.(id);
      below.hidden = !state || state.count === 0;
      if (!below.hidden) {
        belowText.textContent = L.T`${state.count === 1 ? L.T('1 apparato') : L.T`${state.count} apparati`} sotto${state.folded ? L.T(', in una bolla') : ''}`;
        belowButton.lastChild.textContent = state.folded ? L.T('Espandi') : L.T('Comprimi');
      }
      section.classList.toggle('blank', links.length === 0 && below.hidden);
      fill(list, ...this.cableRows(node, links));
    });
    return section;
  }

  /** I cavi di un apparato: verso chi, le porte ai due capi, velocita' e VLAN; un clic sceglie il cavo. */
  cableRows(node, links) {
    const nodes = new Map(this.store.map.nodes.map((n) => [n.id, n]));
    return links.map((link) => {
      const mine = link.a === node.id;
      const other = nodes.get(mine ? link.b : link.a);
      const ports = [mine ? link.pa : link.pb, mine ? link.pb : link.pa];
      const detail = [ports[0] || ports[1] ? `${ports[0] || '?'} → ${ports[1] || '?'}` : '', link.speed, link.vlan ? `VLAN ${link.vlan}` : ''].filter(Boolean).join(' · ');
      return h('button', { class: `dm-cable k-${link.kind}`, type: 'button', onclick: () => this.store.select([link.id]) },
        h('span', { class: 'dm-cable-line' }),
        h('span', { class: 'dm-cable-text' }, h('span', { class: 'dm-cable-name' }, other?.name || L.T('Apparato')), detail ? h('span', { class: 'dm-cable-sub' }, detail) : null));
    });
  }

  /**
   * Le porte lette via SNMP sotto al pannello: quante accese, spente, disattivate; poi l'esito,
   * sempre detto: «Nessun problema sulle porte», o le porte da guardare dalla piu' grave (errori
   * nuovi, un cavo della mappa su una porta spenta, PoE in errore, Spanning Tree rotto, half
   * duplex, velocita' bassa, pacchetti scartati, porte cadute e tornate). Le porte bloccate dallo
   * Spanning Tree si dicono, ma non sono un problema.
   */
  portStates(el, node) {
    const read = node.snmp ? this.actions.portStates?.(node.id) ?? null : null;
    const live = read?.live ?? new Map();
    const issues = [];
    for (const [key, one] of live) {
      const [kind, n] = key.split(':');
      const name = `${kind === 'cage' ? 'SFP' : L.T('Porta')} ${n}`;
      const port = one.iface.name || one.iface.descr;
      for (const problem of one.problems) issues.push({ key, level: problem.level, name, what: port, text: problem.text });
    }
    const counts = portCounts(live);
    const counted = (read?.window ?? 0) > 0;
    const sig = JSON.stringify([[...live].map(([key, one]) => `${key}:${one.state}:${one.level}`), issues.map((one) => `${one.key}:${one.level}:${one.text}`), counted]);
    if (el.dataset.sig === sig) return;
    el.dataset.sig = sig;
    if (!live.size) {
      fill(el);
      return;
    }
    const said = [
      ['up', counts.up, counts.up === 1 ? L.T('accesa') : L.T('accese')],
      ['down', counts.down, counts.down === 1 ? L.T('spenta') : L.T('spente')],
      ['disabled', counts.disabled, counts.disabled === 1 ? L.T('disattivata') : L.T('disattivate')],
      ['absent', counts.absent, L.T('senza modulo')],
      ['testing', counts.testing, L.T('in prova')],
    ].filter(([, n]) => n > 0);
    const bad = issues.filter((one) => one.level !== 'info');
    const level = bad.some((one) => one.level === 'crit') ? 'crit' : bad.length ? 'warn' : 'ok';
    const verdict = bad.length
      ? L.T`${counts.problems === 1 ? L.T('1 porta') : L.T`${counts.problems} porte`} con problemi`
      : L.T('Nessun problema sulle porte');
    const verdictSub = bad.length ? ''
      : counted ? L.T('errori, scarti, duplex, velocità e cavi a posto') : L.T('gli errori si contano dalla prossima lettura');
    fill(el,
      h('div', { class: 'dm-port-summary', title: L.T('Com\'è ogni porta del pannello, dalla lettura: accesa (c\'è il collegamento), spenta (nessun collegamento), disattivata (spenta da chi gestisce l\'apparato)') },
        ...said.flatMap(([state, n, text], i) => [i ? h('span', { class: 'dm-port-sep' }, ' · ') : null, h('span', { class: `dm-port-sum st-${state}` }, h('b', {}, String(n)), ` ${text}`)])),
      h('div', { class: `dm-verdict ${level}`, role: 'status', dataset: { verdict: 'ports' } },
        icon(level === 'ok' ? uiIcons.check : uiIcons.warn, 13),
        h('span', { class: 'dm-verdict-text' }, verdict),
        verdictSub ? h('span', { class: 'dm-verdict-sub' }, verdictSub) : null),
      ...issueRows(issues, (row) => ({ port: row.key })));
  }

  /** Il pannello frontale: una casella per porta, piena se un cavo la usa; il puntino dice com'e' la porta letta. */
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
    // com'e' ogni porta, se l'apparato si legge via SNMP: il puntino della cella
    const live = node.snmp ? this.actions.portStates?.(node.id)?.live ?? null : null;
    const cells = [];
    const cell = (kind, n) => {
      const link = used.get(`${kind}:${n}`);
      const other = link ? nodes.get(link.a === node.id ? link.b : link.a) : null;
      const name = kind === 'cage' ? `SFP ${n}` : L.T`Porta ${n}`;
      const one = live?.get(`${kind}:${n}`);
      // blink: il puntino lampeggia come la seconda spia della presa sulla scheda (non per il cavo su una porta spenta)
      const read = one ? ` st-${one.state}${one.errors ? ' errors' : ''}${one.half ? ' half' : ''}${one.level ? ` issue-${one.level}` : ''}${one.alert ? ` blink-${one.alert}` : ''}` : '';
      cells.push(h('button', {
        class: `dm-port-cell${kind === 'cage' ? ' sfp' : ''}${link ? ` on k-${link.kind}` : ''}${read}`,
        type: 'button',
        title: `${link ? `${name}: ${other?.name ?? ''}${link.vlan ? ` · VLAN ${link.vlan}` : ''}${link.speed ? ` · ${link.speed}` : ''}` : L.T`${name}: libera`}${one?.text ? ` · ${one.text}` : ''}`,
        onclick: () => {
          if (link) this.store.select([link.id]);
        },
      }, kind === 'cage' ? `S${n}` : String(n)));
    };
    for (let n = 1; n <= node.ports; n++) cell('rj45', n);
    for (let n = 1; n <= node.sfp; n++) cell('cage', n);
    const total = node.ports + node.sfp;
    const named = node.kind === 'switch' || node.kind === 'router' || node.kind === 'firewall'
      ? L.T('Gi1/0/12 è la 12; quelle in fibra (Te1/0/1, sfp-sfpplus1) vanno nelle SFP')
      : L.T('LAN2 è la 2, eth0 la prima');
    return {
      total,
      used: used.size,
      cells: [h('div', { class: 'dm-ports-grid', dataset: { ports: node.ports, sfp: node.sfp } }, ...cells),
        h('div', { class: 'dm-hint', title: L.T`La porta di un cavo si conta dal numero in fondo al nome: ${named}.` }, L.T`Il numero in fondo al nome è la porta (${named.split(';')[0]}).`)],
    };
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
    const field = h('input', { class: 'dm-field', type: 'search', placeholder: L.T('Cerca: nome, tipo o indirizzo'), spellcheck: 'false', autocomplete: 'off', 'aria-label': L.T('Cerca l\'apparato da collegare') });
    const list = h('div', { class: 'dm-connect-list', role: 'listbox', 'aria-label': L.T('Apparati') });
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
      }) : [h('div', { class: 'dm-hint dm-connect-none' }, L.T('Nessun apparato con questo nome.'))]));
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
    const title = ids.length > 1 ? L.T`Collega i ${ids.length} apparati a…` : L.T`Collega ${me.name || L.T('l\'apparato')} a…`;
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
      title: warning.muted ? L.T('Torna a contare questo avviso') : L.T('Non conta più per questo apparato: niente segno sulla scheda (qui resta, sbiadito)'),
      onclick: () => this.mute(id, warning.rule, !warning.muted),
    }, warning.muted ? L.T('Riattiva') : L.T('Ignora'));
    const action = !readonly && warning.action && !warning.muted ? h('div', { class: 'dm-alert-tools' }, h('button', {
      class: 'dm-button small dm-press',
      type: 'button',
      title: L.T('Aggiorna la scheda; si annulla con Annulla'),
      onclick: () => {
        this.store.update(id, warning.action.patch);
        this.store.cut();
      },
    }, h('span', {}, warning.action.label))) : null;
    return h('div', { class: `dm-alert ${warning.level}${warning.muted ? ' muted' : ''}`, 'data-rule': warning.rule },
      h('span', { class: 'dm-alert-icon' }, icon(uiIcons.warn, 14)),
      h('div', { class: 'dm-alert-text' },
        h('div', { class: 'dm-alert-line' },
          h('div', { class: 'dm-alert-title' }, warning.title, warning.muted ? h('span', { class: 'dm-alert-muted' }, L.T(' · ignorato')) : null),
          mute),
        h('div', { class: 'dm-alert-hint' }, warning.hint),
        action));
  }

  /**
   * «Rinomina da SNMP» e «Collega da SNMP» per gli apparati ids: il nome che le letture sanno
   * (sysName, i vicini LLDP, CDP e MNDP, i client della console UniFi) e i cavi che vedono, con le
   * porte. Si vedono solo in modifica e quando cambierebbero qualcosa; un passo di Annulla.
   */
  fromSnmp(ids) {
    const rename = this.button(null, L.T('Rinomina da SNMP'), () => this.actions.renameFromSnmp?.(ids));
    const connect = this.button(null, L.T('Collega da SNMP'), () => this.actions.connectFromSnmp?.(ids));
    const said = h('span', { class: 'dm-from-snmp-text' });
    const row = h('div', { class: 'dm-from-snmp', role: 'group', 'aria-label': L.T('Dalle letture SNMP') },
      h('span', { class: 'dm-from-snmp-icon', 'aria-hidden': 'true' }, icon(uiIcons.network, 13)), said, h('span', { class: 'dm-from-snmp-buttons' }, rename, connect));
    this.ups.push(() => {
      const readonly = this.store.readonly;
      const names = readonly ? [] : this.actions.snmpRenames?.(ids) ?? [];
      const cables = readonly ? 0 : this.actions.snmpCables?.(ids) ?? 0;
      rename.hidden = names.length === 0;
      connect.hidden = cables === 0;
      row.hidden = rename.hidden && connect.hidden;
      if (row.hidden) return;
      rename.title = names.length === 1 ? L.T`Diventa «${names[0].name}», il nome che dice ${names[0].from}` : L.T`${names.length} apparati prendono il nome che dicono SNMP e l'API della marca`;
      connect.title = cables === 1 ? L.T('Un cavo (o le sue porte) da quello che vedono le letture') : L.T`${cables} cavi (o le loro porte) da quello che vedono le letture`;
      const parts = [];
      if (names.length === 1 && ids.length === 1) parts.push(L.T`si chiama «${names[0].name}»`);
      else if (names.length) parts.push(names.length === 1 ? L.T('1 nome nuovo') : L.T`${names.length} nomi nuovi`);
      if (cables) parts.push(cables === 1 ? L.T('1 cavo') : L.T`${cables} cavi`);
      said.textContent = L.T`Secondo ${readSource(names)}: ${parts.join(', ')}`;
    });
    return row;
  }

  /**
   * Piu' apparati che si leggono, insieme: la lettura accesa per tutti (o spenta) e lo stesso
   * accesso a tutti, ognuno un passo di Annulla; le letture ripartono con l'accesso nuovo.
   */
  manyRead(ids) {
    const nodes = () => ids.map((id) => this.store.find(id)).filter(Boolean);
    const toggle = h('button', {
      class: 'dm-switch dm-press edit',
      type: 'button',
      role: 'switch',
      'aria-label': L.T('Leggi tutti gli apparati scelti'),
      title: L.T('Accende (o spegne) la lettura di tutti quelli scelti che hanno un indirizzo'),
      onclick: () => this.actions.setRead?.(ids, !nodes().filter((one) => one.host).every((one) => one.snmp)),
    }, h('span', { class: 'dm-switch-knob' }));
    const box = h('select', { class: 'dm-field', 'data-field': 'access-many', 'aria-label': L.T('Accesso degli apparati scelti') });
    box.addEventListener('change', () => {
      if (box.value !== '*') this.actions.setAccess?.(ids, box.value);
    });
    const note = h('span', {});
    const row = this.field(L.T('Accesso'), box, note);
    row.classList.add('dm-access-row');
    const said = h('div', { class: 'dm-snmp-text dm-many-read-text' });
    this.ups.push(() => {
      const list = this.store.access;
      const all = nodes();
      const hosted = all.filter((one) => one.host);
      const on = hosted.filter((one) => one.snmp).length;
      toggle.classList.toggle('on', hosted.length > 0 && on === hosted.length);
      toggle.setAttribute('aria-checked', on === 0 ? 'false' : on === hosted.length ? 'true' : 'mixed');
      toggle.disabled = hosted.length === 0;
      said.textContent = hosted.length === 0 ? L.T('Nessuno ha un indirizzo.')
        : `${on === hosted.length ? L.T('Si leggono tutti') : on === 0 ? L.T('Nessuno si legge') : L.T`Se ne leggono ${on} su ${hosted.length}`}${hosted.length < all.length ? L.T` (${all.length - hosted.length} senza indirizzo)` : ''}.`;
      const values = [...new Set(all.map((one) => (one.access ?? '').trim()))];
      const lone = values.length === 1 ? values[0] : null;
      const known = lone ? this.store.accessOf({ access: lone }) : null;
      const missing = lone && !known ? lone : '';
      const defaults = this.store.snmpDefault;
      const sig = JSON.stringify([list, defaults, values.length > 1, missing]);
      if (box.dataset.sig !== sig) {
        box.dataset.sig = sig;
        // tutti gli accessi, divisi per protocollo; «Nuovo accesso…» si fa dalla scheda di uno
        fill(box,
          values.length > 1 ? h('option', { value: '*' }, L.T('Diversi')) : null,
          h('option', { value: '' }, L.T('Automatico')),
          missing ? h('option', { value: missing }, L.T`${missing} · non c'è più nelle Impostazioni`) : null,
          ACCESS_GROUPS.map((group) => accessItems(group.id, list, defaults, false))
            .map((items, at) => (items.length ? h('optgroup', { label: ACCESS_GROUPS[at].label },
              ...items.map((one) => h('option', { value: one.value, title: one.title || null }, one.label))) : null)));
      }
      const value = values.length > 1 ? '*' : known?.name ?? missing;
      if (box.value !== value) box.value = value;
      note.textContent = values.length > 1 ? L.T('Ognuno ha il suo: se ne sceglie uno per tutti.') : L.T`Per tutti i ${all.length} scelti che si leggono.`;
    });
    const section = this.section(L.T('Lettura'), toggle, said, row);
    section.classList.add('dm-snmp');
    return section;
  }

  /** Una proposta: cosa, dove e da dove si sa, col pulsante che la applica (si annulla con Annulla). */
  offerRow(id, offer) {
    return h('div', { class: `dm-snmp-offer ${offer.kind}`, 'data-key': offer.key },
      h('span', { class: 'dm-snmp-offer-icon' }, offer.kind === 'bays' ? icon(kindIcons.nas, 13, 24) : icon(OFFER_ICON[offer.kind] ?? uiIcons.link, 13)),
      h('div', { class: 'dm-snmp-offer-text' },
        h('div', { class: 'dm-snmp-offer-title' }, offer.title),
        offer.seen ? h('div', { class: 'dm-snmp-offer-seen' }, offer.seen) : null,
        h('div', { class: 'dm-snmp-offer-detail' }, offer.detail),
        offer.hint ? h('div', { class: 'dm-snmp-offer-hint' }, offer.hint) : null),
      h('button', {
        class: 'dm-button small dm-press',
        type: 'button',
        title: L.T('Si annulla con Annulla'),
        onclick: () => {
          // quella di adesso: le righe si rifanno solo quando cambia quello che dicono
          const now = (this.actions.proposals?.(id) ?? []).find((one) => one.key === offer.key);
          if (now) this.actions.snmpApply?.(id, [now]);
        },
      }, h('span', {}, OFFER_LABEL[offer.kind] ?? L.T('Completa'))));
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
    const field = h('input', { class: 'dm-field', type: 'search', placeholder: L.T('Cerca o scrivi un nome'), spellcheck: 'false', autocomplete: 'off', maxlength: 40, 'aria-label': L.T('Di chi è'), 'data-field': 'owner-search' });
    const list = h('div', { class: 'dm-connect-list', role: 'listbox', 'aria-label': L.T('Persone') });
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
        ...(typed && !exact ? [{ add: typed, label: L.T`Aggiungi «${typed}»`, icon: uiIcons.add }] : []),
        ...(wanted ? [] : [{ id: '', label: L.T('Nessuno'), icon: uiIcons.close }]),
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
    const el = h('div', { class: 'dm-pop dm-connect-pop dm-owner-pop', role: 'dialog', 'aria-label': L.T('Di chi è') }, h('div', { class: 'dm-pop-title' }, L.T('Di chi è')), field, list);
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
    const nameA = h('button', { class: 'dm-end-name', type: 'button', title: L.T('Vai all\'apparato'), onclick: () => this.actions.show?.(get()?.a) });
    const nameB = h('button', { class: 'dm-end-name', type: 'button', title: L.T('Vai all\'apparato'), onclick: () => this.actions.show?.(get()?.b) });
    const nodeName = (nodeId) => this.store.node(nodeId)?.name || L.T('Apparato');
    this.ups.push(() => {
      const link = get();
      if (!link) return;
      ends.textContent = `${nodeName(link.a)} ⟷ ${nodeName(link.b)}`;
      nameA.textContent = nodeName(link.a);
      nameB.textContent = nodeName(link.b);
    });

    const kinds = h('div', { class: 'dm-chips', role: 'radiogroup', 'aria-label': L.T('Tipo di cavo') });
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
    const services = h('div', { class: 'dm-vpns', role: 'radiogroup', 'aria-label': L.T('Servizio VPN') });
    for (const vpn of [...VPNS, null]) {
      const chip = h('button', {
        class: `dm-vpn dm-press edit${vpn ? '' : ' none'}`,
        type: 'button',
        role: 'radio',
        'data-vpn': vpn?.id ?? '',
        title: vpn ? `${vpn.label} · ${vpn.kind}` : L.T('Una VPN qualsiasi, senza logo'),
        style: vpn ? { '--vpn': `var(--vpn-${vpn.id})` } : null,
        onclick: () => this.store.update(id, { vpn: vpn?.id ?? '' }),
      }, vpn ? logoSvg(vpn, 16) : null, h('span', {}, vpn ? vpn.short ?? vpn.label : L.T('Altra')));
      services.append(chip);
      this.ups.push(() => {
        const on = (get()?.vpn ?? '') === (vpn?.id ?? '') || (!vpn && !VPNS.some((one) => one.id === get()?.vpn));
        chip.classList.toggle('on', on);
        chip.setAttribute('aria-checked', String(on));
      });
    }
    const servicesRow = this.field(L.T('Servizio'), services);
    this.ups.push(() => {
      servicesRow.hidden = get()?.kind !== 'vpn';
    });

    const speed = h('select', { class: 'dm-field', 'data-field': 'speed' }, ...SPEEDS.map((value) => h('option', { value }, value || L.T('Non indicata'))));
    speed.addEventListener('change', () => this.store.update(id, { speed: speed.value }));
    // un cavo messo da solo (auto): la velocita' la dice la porta letta, finche' non la si sceglie qui
    const speedRow = this.field(L.T('Velocità'), speed, h('span', { class: 'dm-hint' }, L.T('La dice la porta letta e si aggiorna da sola; scelta qui, resta fissa.')));
    const speedNote = speedRow.querySelector('.dm-fbelow');
    this.ups.push(() => {
      const v = get()?.speed ?? '';
      if (speed.value !== v) speed.value = v;
      speedNote.hidden = get()?.auto !== true;
    });

    // un Wi-Fi: la rete (SSID) e la banda, scritte sul collegamento («IOT · 5 GHz»)
    const ssidRow = this.field(L.T('Rete'), this.input(id, 'ssid', { placeholder: L.T('es. Ufficio, IOT, Ospiti'), max: 32 }));
    const bands = h('div', { class: 'dm-picks', role: 'radiogroup', 'aria-label': L.T('Banda Wi-Fi') });
    for (const band of ['', ...BANDS]) {
      const pick = h('button', { class: 'dm-pick dm-press edit', type: 'button', role: 'radio', 'data-band': band, title: band ? `${band} GHz` : L.T('Banda non indicata'), onclick: () => this.store.update(id, { band }) }, band ? `${band} GHz` : '–');
      bands.append(pick);
      this.ups.push(() => {
        const on = (get()?.band ?? '') === band;
        pick.classList.toggle('on', on);
        pick.setAttribute('aria-checked', String(on));
      });
    }
    const bandRow = this.field(L.T('Banda'), bands);
    // un aggregato (LAG, bond): piu' cavi uguali fanno un collegamento solo, «2 × 10G»
    const lags = h('div', { class: 'dm-picks', role: 'radiogroup', 'aria-label': L.T('Cavi aggregati') });
    for (const count of [1, 2, 4, 8]) {
      const pick = h('button', { class: 'dm-pick dm-press edit', type: 'button', role: 'radio', 'data-lag': String(count), title: count === 1 ? L.T('Un cavo solo') : L.T`${count} cavi uguali aggregati (LAG, bond)`, onclick: () => this.store.update(id, { lag: count }) }, count === 1 ? '1' : `${count} ×`);
      lags.append(pick);
      this.ups.push(() => {
        const on = (get()?.lag ?? 1) === count;
        pick.classList.toggle('on', on);
        pick.setAttribute('aria-checked', String(on));
      });
    }
    const lagRow = this.field(L.T('Cavi'), lags);
    this.ups.push(() => {
      const link = get();
      ssidRow.hidden = link?.kind !== 'wifi';
      bandRow.hidden = link?.kind !== 'wifi';
      lagRow.hidden = !link || !physical(link) || link.kind === 'wan';
    });

    const swap = h('button', { class: 'dm-tool small dm-press edit', type: 'button', title: L.T('Scambia i due capi'), onclick: () => this.store.swapEnds(id) }, icon(uiIcons.swap, 14));
    // il percorso: automatico, o disegnato a mano trascinando le maniglie dei tratti
    const routeHint = h('div', { class: 'dm-hint' });
    const routeReset = this.button(uiIcons.undo, L.T('Percorso automatico'), () => this.store.update(id, { points: [] }), { title: L.T('Torna al percorso che sceglie la mappa') });
    const routeRow = h('div', { class: 'dm-route' }, routeHint, routeReset);
    this.ups.push(() => {
      const manual = (get()?.points?.length ?? 0) > 0;
      routeHint.textContent = manual
        ? L.T('Percorso disegnato a mano: trascina le maniglie dei tratti per sistemarlo.')
        : L.T('Percorso automatico: trascina le maniglie sui tratti per spostarli.');
      routeReset.hidden = !manual;
    });
    const title = h('div', { class: 'dm-insp-title' }, L.T('Cavo'));
    const portA = this.input(id, 'pa', { placeholder: L.T('es. Gi1/0/12, eth0, porta 5'), mono: true, max: 40 });
    const portB = this.input(id, 'pb', { placeholder: L.T('es. LAN1'), mono: true, max: 40 });
    // un collegamento VPN o Wi-Fi non passa da una presa: ai capi c'e' un'interfaccia (wg0, tailscale0)
    this.ups.push(() => {
      const link = get();
      if (!link) return;
      const wire = link.kind === 'vpn' || link.kind === 'wifi';
      title.textContent = link.kind === 'vpn' ? L.T('Collegamento VPN') : link.kind === 'wifi' ? L.T('Collegamento Wi-Fi') : L.T('Cavo');
      labelA.textContent = wire ? L.T('Interfaccia') : L.T('Porta');
      labelB.textContent = wire ? L.T('Interfaccia') : L.T('Porta');
      portA.placeholder = link.kind === 'vpn' ? L.T('es. wg0, tailscale0') : link.kind === 'wifi' ? L.T('es. wlan0') : L.T('es. Gi1/0/12, eth0, porta 5');
      portB.placeholder = link.kind === 'vpn' ? L.T('es. wg0') : link.kind === 'wifi' ? L.T('es. wlan0') : L.T('es. LAN1');
    });
    // i capi: per ciascuno la porta e il lato, libero (quello rivolto all'altro apparato) o fissato
    const SIDE_SAID = { top: L.T('in alto'), right: L.T('a destra'), bottom: L.T('in basso'), left: L.T('a sinistra') };
    const sideChip = (field) => {
      const chip = h('span', { class: 'dm-side-chip' });
      this.ups.push(() => {
        const side = get()?.[field] ?? '';
        chip.classList.toggle('fixed', !!side);
        fill(chip, side
          ? [h('span', {}, L.T`Fissato ${SIDE_SAID[side]}`), h('button', { class: 'dm-side-free dm-press edit', type: 'button', title: L.T('Libera il capo: torna sul lato rivolto all\'altro apparato'), 'aria-label': L.T('Libera il capo'), onclick: () => this.store.update(id, { [field]: '' }) }, icon(uiIcons.close, 10))]
          : [h('span', {}, L.T('Lato più vicino'))]);
        chip.title = side ? L.T('Il capo resta su questo lato anche se gli apparati si spostano') : L.T('Il capo esce dal lato rivolto all\'altro apparato; trascinalo sul bordo di un apparato per fissarlo');
      });
      return chip;
    };
    // la porta si scrive, o si sceglie sul pannello dell'apparato (le libere; le occupate dicono di chi sono)
    const portPick = (end) => {
      const pick = h('button', {
        class: 'dm-tool small dm-press edit dm-port-open',
        type: 'button',
        title: L.T('Scegli la porta sul pannello dell\'apparato'),
        'aria-label': L.T('Scegli la porta'),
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
    const freeAll = this.button(uiIcons.undo, L.T('Capi liberi'), () => this.store.update(id, { sa: '', sb: '' }), { title: L.T('Tutti e due i capi tornano sul lato rivolto all\'altro apparato') });
    this.ups.push(() => {
      const link = get();
      freeAll.hidden = !link?.sa && !link?.sb;
    });

    return [
      this.head(h('div', { class: 'dm-insp-title-row' }, title, swap), ends, h('span', { class: 'dm-insp-tile line' }, icon(uiIcons.link, 18))),
      this.section(L.T('Collegamento'), null,
        this.field(L.T('Tipo'), kinds),
        servicesRow,
        ssidRow,
        bandRow,
        speedRow,
        lagRow),
      this.section(L.T('Capi'), freeAll,
        endBlock(nameA, 'sa', labelA, portA, 'a'),
        endBlock(nameB, 'sb', labelB, portB, 'b')),
      this.section('VLAN', null, vlanPicker(this.store, this.actions.popups, id, this.input(id, 'vlan', { placeholder: L.T('10, oppure 10,20,30-35, oppure trunk'), mono: true, max: 120 }), this.ups)),
      this.section(L.T('Percorso'), null, routeRow),
      this.section(L.T('Note'), null, this.notes(id, true)),
      this.buttons(this.button(uiIcons.trash, L.T('Elimina il cavo'), () => this.actions.remove(), { danger: true })),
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
      const name = kind === 'cage' ? `SFP ${n}` : L.T`Porta ${n}`;
      cells.push(h('button', {
        class: `dm-port-cell${kind === 'cage' ? ' sfp' : ''}${other ? ` on taken k-${other.kind}` : ''}${here ? ' here' : ''}`,
        type: 'button',
        disabled: !!other,
        'data-kind': kind,
        'data-port': String(n),
        title: other ? L.T`${name}: già collegata a ${far?.name || L.T('un apparato')}` : here ? L.T`${name}: questo cavo` : L.T`${name}: libera`,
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
    const grid = h('div', { class: 'dm-ports-grid', dataset: { ports: node.ports, sfp: node.sfp } }, ...cells);
    const el = h('div', { class: 'dm-pop dm-port-pop', role: 'dialog', 'aria-label': L.T`Porte di ${node.name || L.T('apparato')}` },
      h('div', { class: 'dm-pop-title' }, L.T`Porta su ${node.name || L.T('apparato')}`, h('span', { class: 'dm-pop-sub' }, L.T`${free} ${free === 1 ? L.T('libera') : L.T('libere')} su ${total}`)),
      grid);
    setPortColumns(grid, 296);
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
    const name = this.input(id, 'name', { placeholder: L.T('Nome della zona'), big: true, max: 60 });
    const cidr = this.input(id, 'cidr', { placeholder: '192.168.1.0/24', mono: true, max: 64 });
    const cidrHint = h('div', { class: 'dm-hint' });
    this.ups.push(() => {
      const zone = get();
      const net = parseCidr(zone?.cidr);
      cidrHint.textContent = !zone?.cidr ? L.T('La sottorete: chi la scansione trova lì dentro finisce in questa zona.')
        : net ? L.T`${net.usable.toLocaleString(L.locale)} indirizzi utili.` : L.T('Si scrive come 192.168.1.0/24.');
    });

    const tones = h('div', { class: 'dm-tones', role: 'radiogroup', 'aria-label': L.T('Colore') });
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
        h('span', {}, inside.length === 1 ? L.T('1 apparato nella zona') : L.T`${inside.length} apparati nella zona`),
        h('span', { class: 'dm-spacer' }),
        inside.length ? h('button', { class: 'dm-link-button', type: 'button', onclick: () => this.store.select(inside.map((n) => n.id)) }, L.T('Seleziona')) : null,
        waiting.length && !this.store.readonly ? h('button', { class: 'dm-link-button', type: 'button', title: L.T('Gli host della scansione in questa rete che non sono ancora sulla mappa'), onclick: () => this.actions.addHosts(waiting) }, L.T`+${waiting.length} dalla rete`) : null);
    });

    // la sottorete si analizza da qui: gli host trovati arrivano nel «+N dalla rete» qui sotto
    const scan = this.button(uiIcons.pulse, L.T('Analizza la rete'), () => {
      const zone = get();
      if (zone?.cidr) this.actions.scan?.(zone.cidr.trim());
    }, { title: L.T('Cerca gli host di questa sottorete, come Analizza intervallo nella pagina Rete') });
    this.ups.push(() => {
      const net = parseCidr(get()?.cidr);
      scan.hidden = !net || net.prefix < 16 || this.store.readonly;
    });
    const network = this.section(L.T('Rete'), null,
      this.field(L.T('Sottorete'), cidr, h('div', { class: 'dm-subnet-below' }, cidrHint, scan)),
      this.field('VLAN', vlanPicker(this.store, this.actions.popups, id, this.input(id, 'vlan', { placeholder: L.T('es. 10'), mono: true, max: 60 }), this.ups, { single: true })));
    const notes = this.section(L.T('Note'), null, this.notes(id, true));
    this.ups.push(() => {
      const zone = get();
      network.classList.toggle('blank', !zone?.cidr && !zone?.vlan);
      notes.classList.toggle('blank', !zone?.notes);
    });

    return [
      this.head(name, h('div', { class: 'dm-insp-sub' }, L.T('Zona')), tile),
      network,
      this.section(L.T('Aspetto'), null, this.field(L.T('Colore'), tones)),
      this.section(L.T('Apparati'), null, members),
      notes,
      this.buttons(this.button(uiIcons.trash, L.T('Elimina la zona'), () => this.actions.remove(), { danger: true, title: L.T('Gli apparati restano dove sono') })),
    ];
  }

  // ------------------------------------------------------------------ piu' oggetti

  manyView(ids) {
    const nodes = ids.filter((id) => this.store.typeOf(id) === 'node');
    const links = ids.filter((id) => this.store.typeOf(id) === 'link');
    const zones = ids.filter((id) => this.store.typeOf(id) === 'zone');
    const parts = [];
    if (nodes.length) parts.push(nodes.length === 1 ? L.T('1 apparato') : L.T`${nodes.length} apparati`);
    if (links.length) parts.push(links.length === 1 ? L.T('1 cavo') : L.T`${links.length} cavi`);
    if (zones.length) parts.push(zones.length === 1 ? L.T('1 zona') : L.T`${zones.length} zone`);
    const title = h('div', { class: 'dm-insp-title' }, parts.join(', '));
    const out = [this.head(title, h('div', { class: 'dm-insp-sub' }, L.T('Selezionati')), h('span', { class: 'dm-insp-tile line' }, icon(uiIcons.pointer, 17)))];

    if (nodes.length >= 2 && !this.store.readonly) {
      const align = (path, mode, label) => h('button', { class: 'dm-tool dm-press', type: 'button', title: label, onclick: () => this.actions.align(mode) }, icon(path, 16));
      out.push(this.section(L.T('Allinea'), null, h('div', { class: 'dm-tool-row' },
        align(uiIcons.alignLeft, 'left', L.T('A sinistra')), align(uiIcons.alignCenter, 'center', L.T('Al centro')), align(uiIcons.alignRight, 'right', L.T('A destra')),
        h('span', { class: 'dm-tool-gap' }),
        align(uiIcons.alignTop, 'top', L.T('In alto')), align(uiIcons.alignMiddle, 'middle', L.T('A metà')), align(uiIcons.alignBottom, 'bottom', L.T('In basso')))));
    }
    if (nodes.length >= 3 && !this.store.readonly) {
      out.push(this.section(L.T('Distribuisci'), null, h('div', { class: 'dm-tool-row' },
        h('button', { class: 'dm-tool dm-press', type: 'button', title: L.T('Stessa distanza in orizzontale'), onclick: () => this.actions.spread('x') }, icon(uiIcons.spreadH, 16)),
        h('button', { class: 'dm-tool dm-press', type: 'button', title: L.T('Stessa distanza in verticale'), onclick: () => this.actions.spread('y') }, icon(uiIcons.spreadV, 16)))));
    }
    if (nodes.length >= 1) out.push(this.fromSnmp(nodes));
    // la lettura di tutti quelli che si leggono (router, firewall, switch, NAS...): accesa o spenta, con quale accesso
    const readable = nodes.filter((id) => SNMP_KINDS.has(this.store.find(id)?.kind));
    if (readable.length >= 2 && !this.store.readonly) out.push(this.manyRead(readable));
    const actions = [];
    if (nodes.length === 2) actions.push(this.button(uiIcons.link, L.T('Collega'), () => this.actions.connectSelected(), { primary: true }));
    if (nodes.length >= 2 && !this.store.readonly) {
      // tutti verso uno (uno switch): i cavi sulle sue porte libere, in ordine, un passo di Annulla
      const all = this.button(uiIcons.link, L.T('Collega tutti a…'), null, { title: L.T('Un cavo da ognuno degli apparati scelti verso un altro, scelto da un elenco') });
      all.onclick = () => this.connectTo(all, nodes);
      actions.push(all);
    }
    if (nodes.length >= 1) actions.push(this.button(uiIcons.zone, L.T('Raggruppa in una zona'), () => this.actions.zoneAround(), { title: L.T('Una zona attorno agli apparati selezionati') }));
    if (nodes.length >= 2) actions.push(this.button(uiIcons.layout, L.T('Disponi'), () => this.actions.arrange(), { title: L.T('Mette in ordine solo gli apparati selezionati') }));
    actions.push(this.button(uiIcons.trash, L.T('Elimina'), () => this.actions.remove(), { danger: true }));
    out.push(this.buttons(...actions));
    return out;
  }
}
