// Il profilo «Per ticket»: una copia della mappa da mandare a un fornitore o al supporto, senza
// dati riservati. Non si toglie quello che si conosce come rischioso: si ricostruisce la mappa
// tenendo solo quello che serve a capire la rete (tipi, posizioni, porte, cavi, velocita', VLAN
// per numero, modelli e firmware). Nomi, indirizzi, MAC e reti Wi-Fi diventano alias stabili (lo
// stesso apparato ha lo stesso alias a ogni esportazione; gli indirizzi della stessa sottorete
// restano nella stessa sottorete); persone, proprietari, seriali, posizioni, accessi e indirizzi
// pubblici non escono mai; il testo libero (note, nomi di zone e VLAN, provider) solo se lo si
// chiede. L'originale non cambia.

import { KIND, CABLE } from './model.js';
import { vpnOf } from './vpn.js';
import { L } from '../common/words.js';

/** Un traduttore di indirizzi: IPv4 nella rete 10.99.x.y (una x per sottorete /24), IPv6 e nomi di documentazione. */
function addresses(all) {
  const v4 = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(\/\d{1,2})?$/;
  const nets = [...new Set(all.map((text) => v4.exec(String(text ?? '').trim())).filter(Boolean).map((m) => `${m[1]}.${m[2]}.${m[3]}`))]
    .sort((a, b) => a.split('.').map(Number).reduce((x, n) => x * 256 + n, 0) - b.split('.').map(Number).reduce((x, n) => x * 256 + n, 0));
  const netIndex = new Map(nets.map((net, i) => [net, i + 1]));
  const names = new Map();
  const sixes = new Map();
  const alias = (text) => {
    const value = String(text ?? '').trim();
    if (!value) return '';
    const m = v4.exec(value);
    if (m) {
      const k = netIndex.get(`${m[1]}.${m[2]}.${m[3]}`) ?? 0;
      return `10.${99 + Math.floor(k / 256)}.${k % 256}.${m[4]}${m[5] ?? ''}`;
    }
    if (value.includes(':')) {
      if (!sixes.has(value.toLowerCase())) sixes.set(value.toLowerCase(), sixes.size + 1);
      return `2001:db8::${sixes.get(value.toLowerCase()).toString(16)}`;
    }
    if (!names.has(value.toLowerCase())) names.set(value.toLowerCase(), names.size + 1);
    return `host-${names.get(value.toLowerCase())}.example.invalid`;
  };
  return { alias, nets: nets.length };
}

/** Solo i numeri delle VLAN ("10 Uffici, 20 Ospiti" -> "10, 20"): il nome e' testo libero. */
const vlanNumbers = (text) => [...String(text ?? '').matchAll(/\b(\d{1,4})\b/g)].map((m) => m[1]).filter((n) => Number(n) >= 1 && Number(n) <= 4094).join(', ');

const byId = (a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);

/** Solo i campi nominati: un campo nuovo della mappa non esce finche' non lo si aggiunge qui. */
const pick = (from, keys) => Object.fromEntries(keys.filter((key) => key in from).map((key) => [key, structuredClone(from[key])]));

const NODE_KEEP = ['id', 'kind', 'x', 'y', 'model', 'firmware', 'ports', 'sfp', 'bays', 'platform', 'os', 'down', 'up', 'va', 'runtime', 'exposed', 'expose', 'hide', 'mute'];
const LINK_KEEP = ['id', 'a', 'b', 'kind', 'speed', 'pa', 'pb', 'sa', 'sb', 'band', 'lag', 'vpn', 'points', 'auto'];
const ZONE_KEEP = ['id', 'x', 'y', 'w', 'h', 'tone'];
const VLAN_KEEP = ['id', 'tone'];

/**
 * La mappa per ticket e cosa e' cambiato. text: anche il testo libero (note, nomi delle zone e
 * delle VLAN, posizioni no: quelle dicono dove sta qualcuno). report: quanti nomi, indirizzi e
 * MAC sono diventati alias (con qualche esempio, per l'anteprima) e quanti campi sono rimasti fuori.
 */
export function ticketMap(map, { text = false } = {}) {
  const counts = new Map();
  const names = new Map();
  for (const node of [...map.nodes].sort((a, b) => (a.kind < b.kind ? -1 : a.kind > b.kind ? 1 : byId(a, b)))) {
    const label = KIND[node.kind]?.label ?? L.T('Apparato');
    counts.set(label, (counts.get(label) ?? 0) + 1);
    names.set(node.id, `${label} ${counts.get(label)}`);
  }
  const net = addresses([...map.nodes.map((n) => n.host), ...map.zones.map((z) => z.cidr), ...(map.vlans ?? []).map((v) => v.cidr)]);
  const macs = new Map();
  const ssids = new Map();
  const dropped = { notes: 0, owners: 0, people: (map.people ?? []).length, serials: 0, places: 0, access: 0, urls: 0 };
  const examples = [];

  const nodes = [...map.nodes].map((node) => {
    if (node.notes && !text) dropped.notes++;
    if (node.owner) dropped.owners++;
    if (node.serial) dropped.serials++;
    if (node.place) dropped.places++;
    if (node.access) dropped.access++;
    if (node.url) dropped.urls++;
    if (node.mac && !macs.has(node.mac.toLowerCase())) macs.set(node.mac.toLowerCase(), macs.size + 1);
    const alias = names.get(node.id);
    if (node.name && examples.length < 4) examples.push([node.name, alias]);
    return {
      ...pick(node, NODE_KEEP),
      name: alias,
      host: net.alias(node.host),
      mac: node.mac ? `00:00:5e:00:53:${(macs.get(node.mac.toLowerCase()) % 256).toString(16).padStart(2, '0')}` : '',
      place: '',
      serial: '',
      notes: text ? node.notes : '',
      isp: text ? node.isp : '',
      url: '',
      owner: '',
      access: '',
      snmp: false,
    };
  });
  const links = map.links.map((link) => {
    if (link.notes && !text) dropped.notes++;
    if (link.ssid && !ssids.has(link.ssid)) ssids.set(link.ssid, ssids.size + 1);
    return {
      ...pick(link, LINK_KEEP),
      ssid: link.ssid ? L.T`Wi-Fi ${ssids.get(link.ssid)}` : '',
      vlan: text ? link.vlan : vlanNumbers(link.vlan),
      notes: text ? link.notes : '',
    };
  });
  const zones = [...map.zones].sort(byId).map((zone, i) => {
    if (zone.notes && !text) dropped.notes++;
    return {
      ...pick(zone, ZONE_KEEP),
      name: text ? zone.name : L.T`Zona ${i + 1}`,
      cidr: net.alias(zone.cidr),
      vlan: text ? zone.vlan : vlanNumbers(zone.vlan),
      notes: text ? zone.notes : '',
    };
  });
  const vlans = (map.vlans ?? []).map((vlan) => ({ ...pick(vlan, VLAN_KEEP), name: text ? vlan.name : '', cidr: net.alias(vlan.cidr) }));

  const out = { ...pick(map, ['id', 'view', 'orient']), name: text ? map.name : L.T('Mappa per ticket'), nodes, links, zones, vlans, people: [] };
  return {
    map: out,
    report: {
      names: names.size,
      examples,
      hosts: map.nodes.filter((n) => n.host).length,
      nets: net.nets,
      macs: macs.size,
      ssids: ssids.size,
      dropped,
    },
  };
}

/**
 * Lo stato degli apparati si legge da quelli veri (per id), ma niente schede degli host, letture
 * SNMP o elenco degli host di Rete: nomi di sistema, descrizioni delle porte e MAC visti restano a casa.
 */
export function ticketStore(store, original) {
  const real = new Map(original.nodes.map((node) => [node.id, node]));
  return {
    stateOf: (node) => store.stateOf(real.get(node.id) ?? node),
    hostOf: () => null,
    snmpOf: () => null,
    hosts: [],
  };
}

/** Il testo da incollare in un ticket: gli apparati e i cavi, uno per riga. */
export function ticketText(map, stateOf) {
  const STATE = { up: L.T('attivo'), down: L.T('spento'), wait: L.T('da verificare') };
  const nodes = new Map(map.nodes.map((node) => [node.id, node]));
  const lines = [L.T`${map.name}: ${map.nodes.length} apparati, ${map.links.length} collegamenti`, '', L.T('Apparati')];
  for (const node of [...map.nodes].sort((a, b) => a.name.localeCompare(b.name, 'it', { numeric: true }))) {
    const bits = [KIND[node.kind]?.label ?? '', node.host, node.model, node.firmware, STATE[stateOf(node)] ?? ''].filter(Boolean);
    lines.push(`- ${node.name}${bits.length ? ` (${bits.join(' · ')})` : ''}`);
  }
  if (map.links.length) {
    lines.push('', L.T('Collegamenti'));
    for (const link of map.links) {
      const a = nodes.get(link.a)?.name ?? '?';
      const b = nodes.get(link.b)?.name ?? '?';
      const bits = [[CABLE[link.kind]?.label, vpnOf(link)?.label].filter(Boolean).join(' '), link.speed, link.vlan ? `VLAN ${link.vlan}` : '', link.ssid].filter(Boolean);
      lines.push(`- ${a}${link.pa ? ` [${link.pa}]` : ''} — ${b}${link.pb ? ` [${link.pb}]` : ''}${bits.length ? ` (${bits.join(' · ')})` : ''}`);
    }
  }
  return `${lines.join('\n')}\n`;
}
