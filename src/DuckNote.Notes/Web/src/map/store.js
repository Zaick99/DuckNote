// Lo stato della pagina: il documento (le mappe della nota), la mappa aperta, la selezione, la
// cronologia di Annulla e gli host che la finestra conosce. Ogni modifica passa da qui: prima
// la foto per Annulla (begin), poi il cambiamento, poi l'avviso a chi disegna e a chi salva.

import {
  NODE_W, NODE_H, GRID, KIND, SPEEDS, blankDoc, blankMap, normalizeDoc, normalizeMap, normalizeNode, normalizeLink, normalizeZone,
  normalizeVlan, normalizeVlans, replaceVlan, normalizePeople,
  uid, centerOf, membersOf, boundsOf, hostKey, kindFromScan, nameFromScan, inCidr, isIpv4, zeroBased,
} from './model.js';

import { SNMP_TRAIL } from './snmp.js';
import { openSides } from './geometry.js';
import { L } from '../common/words.js';

const HISTORY = 100;
const MERGE_MS = 1200;
// il peso massimo della cronologia, in caratteri delle foto (Annulla piu' Ripeti): una mappa
// grande tiene meno passi, una piccola tutti e 100; l'ultimo passo resta sempre
export const HISTORY_CHARS = 24 * 1024 * 1024;

export class History {
  constructor(limit = HISTORY_CHARS) {
    this.undo = [];
    this.redo = [];
    this.key = null;
    this.at = 0;
    this.limit = limit;
    /** Quante volte si e' fotografata la mappa (le prove contano che i gesti uniti non ne fanno). */
    this.photos = 0;
  }

  /**
   * La foto di prima; i passi dello stesso gesto (una parola scritta, le frecce) si uniscono, e
   * per loro la mappa non si fotografa nemmeno: take() si chiama solo per un passo nuovo.
   */
  push(take, key) {
    const now = Date.now();
    if (key && key === this.key && now - this.at < MERGE_MS) {
      this.at = now;
      return;
    }
    this.photos++;
    this.undo.push(typeof take === 'function' ? take() : take);
    if (this.undo.length > HISTORY) this.undo.shift();
    this.redo.length = 0;
    this.key = key ?? null;
    this.at = now;
    this.trim();
  }

  /** Quanto pesa la cronologia, in caratteri. */
  get size() {
    let total = 0;
    for (const photo of this.undo) total += photo.length;
    for (const photo of this.redo) total += photo.length;
    return total;
  }

  /** Oltre il limite se ne vanno i passi piu' vecchi (prima quelli da ripetere), mai l'ultimo. */
  trim() {
    let total = this.size;
    while (total > this.limit && this.redo.length > 0) total -= this.redo.shift().length;
    while (total > this.limit && this.undo.length > 1) total -= this.undo.shift().length;
  }

  cut() {
    this.key = null;
  }
}

const photoOf = (map) => JSON.stringify({ name: map.name, nodes: map.nodes, links: map.links, zones: map.zones, vlans: map.vlans ?? [], people: map.people ?? [], orient: map.orient });

/** Gli accessi gia' pronti della scheda: l'SNMP predefinito delle Impostazioni con la versione scelta. */
export const BUILT_IN_ACCESS = { '@v1': '1', '@v2c': '2c', '@v3': '3' };

/** Una versione SNMP come la dicono le Impostazioni: '1', '2c', '3' o '3+2c' (v3, poi v2c). */
const snmpVersion = (value) => (['1', '2c', '3', '3+2c'].includes(value) ? value : '2c');

export class Store {
  constructor() {
    this.doc = blankDoc();
    this.sel = new Set();
    this.readonly = false;
    this.hosts = [];
    this.groups = [];
    this.states = new Map();
    this.listeners = new Set();
    this.histories = new Map();
    // gli apparati appena messi dalla persona (addNode, addHosts): main.js li prende al prossimo 'map'
    this.fresh = [];
    this.revision = 0;
    // cambia a ogni stato nuovo degli host: i cavi giu' diventano rossi, le linguette dicono UP o DOWN
    this.hostsRevision = 0;
    // le letture SNMP (snmp.js) per indirizzo, quando sono arrivate, e quelle chieste e non ancora
    // tornate; non si salvano con la mappa
    this.snmp = new Map();
    this.snmpBusy = new Map();
    this.snmpRevision = 0;
    // gli accessi delle Impostazioni (dm.access): nome, tipo, versione SNMP e riassunto, mai le
    // credenziali; e l'SNMP predefinito (la versione, se c'e' l'utente v3: ne' community ne' utente)
    this.access = [];
    this.snmpDefault = { version: '2c', v3: false };
  }

  get map() {
    return this.doc.maps.find((map) => map.id === this.doc.current) ?? this.doc.maps[0];
  }

  /** what: 'map' (contenuto, da salvare), 'select', 'hosts', 'doc' (un'altra mappa o un altro file). */
  on(listener) {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  emit(what) {
    // la revisione cambia con la mappa: chi ha fatto calcoli sulla geometria sa se valgono ancora
    if (what === 'map' || what === 'doc') this.revision++;
    for (const listener of this.listeners) listener(what);
  }

  history(map = this.map) {
    let history = this.histories.get(map.id);
    if (!history) this.histories.set(map.id, (history = new History()));
    return history;
  }

  // ------------------------------------------------------------------ documento

  load(raw) {
    this.doc = normalizeDoc(raw ?? null);
    this.fresh = [];
    this.sel.clear();
    this.histories.clear();
    this.emit('doc');
  }

  clear() {
    this.doc = blankDoc();
    this.sel.clear();
    this.histories.clear();
    this.hosts = [];
    this.groups = [];
    this.states.clear();
    this.snmp.clear();
    this.snmpBusy.clear();
    this.snmpRevision++;
    this.hostsRevision++;
    this.emit('doc');
  }

  json() {
    return JSON.stringify(this.doc);
  }

  switchTo(id) {
    if (!this.doc.maps.some((map) => map.id === id) || this.doc.current === id) return;
    this.doc.current = id;
    this.sel.clear();
    this.emit('doc');
    this.emit('map');
  }

  addMap(name) {
    if (this.readonly) return null;
    const map = blankMap(name || this.freeName(L.T('Mappa')));
    this.doc.maps.push(map);
    this.doc.current = map.id;
    this.sel.clear();
    this.emit('doc');
    this.emit('map');
    return map;
  }

  duplicateMap() {
    if (this.readonly) return null;
    const copy = normalizeMap({ ...JSON.parse(JSON.stringify(this.map)), id: uid('m'), name: this.freeName(L.T`${this.map.name} (copia)`) });
    this.doc.maps.push(copy);
    this.doc.current = copy.id;
    this.sel.clear();
    this.emit('doc');
    this.emit('map');
    return copy;
  }

  renameMap(name) {
    const clean = String(name ?? '').trim().slice(0, 60);
    if (this.readonly || !clean || clean === this.map.name) return;
    this.begin();
    this.map.name = clean;
    this.emit('doc');
    this.emit('map');
  }

  removeMap() {
    if (this.readonly) return;
    const index = this.doc.maps.indexOf(this.map);
    this.histories.delete(this.map.id);
    this.doc.maps.splice(index, 1);
    if (this.doc.maps.length === 0) this.doc.maps.push(blankMap());
    this.doc.current = this.doc.maps[Math.min(index, this.doc.maps.length - 1)].id;
    this.sel.clear();
    this.emit('doc');
    this.emit('map');
  }

  freeName(base) {
    const names = new Set(this.doc.maps.map((map) => map.name));
    if (!names.has(base)) return base;
    for (let i = 2; ; i++) if (!names.has(`${base} ${i}`)) return `${base} ${i}`;
  }

  // ------------------------------------------------------------------ cronologia

  /** La foto prima di una modifica. Falso se la mappa e' in sola lettura. */
  begin(key) {
    if (this.readonly) return false;
    this.history().push(() => photoOf(this.map), key);
    return true;
  }

  /** Il gesto e' finito: il prossimo cambiamento e' un passo nuovo di Annulla. */
  cut() {
    this.history().cut();
  }

  get canUndo() {
    return !this.readonly && this.history().undo.length > 0;
  }

  get canRedo() {
    return !this.readonly && this.history().redo.length > 0;
  }

  undo() {
    const history = this.history();
    if (this.readonly || history.undo.length === 0) return false;
    history.redo.push(photoOf(this.map));
    this.restore(history.undo.pop());
    history.cut();
    history.trim();
    return true;
  }

  redo() {
    const history = this.history();
    if (this.readonly || history.redo.length === 0) return false;
    history.undo.push(photoOf(this.map));
    this.restore(history.redo.pop());
    history.cut();
    return true;
  }

  restore(photo) {
    const saved = JSON.parse(photo);
    const map = this.map;
    const again = normalizeMap({ ...saved, id: map.id, view: map.view });
    map.name = again.name;
    map.nodes = again.nodes;
    map.links = again.links;
    map.zones = again.zones;
    map.vlans = again.vlans;
    map.people = again.people;
    map.orient = again.orient;
    for (const id of [...this.sel]) if (!this.find(id)) this.sel.delete(id);
    this.emit('doc');
    this.emit('map');
    this.emit('select');
  }

  // ------------------------------------------------------------------ VLAN della mappa

  /**
   * Crea o ritocca una VLAN della scheda VLAN. from: il numero che aveva (null se e' nuova); se
   * cambia, cavi e zone che la portavano passano al numero nuovo. Torna la VLAN salvata, o null
   * (numero non valido o gia' usato da un'altra VLAN creata).
   */
  saveVlan(vlan, from = null, key) {
    const clean = normalizeVlan(vlan);
    if (!clean) return null;
    const list = this.map.vlans ?? [];
    if (clean.id !== from && list.some((one) => one.id === clean.id)) return null;
    const before = list.find((one) => one.id === (from ?? clean.id));
    if (before && from === clean.id && before.name === clean.name && before.tone === clean.tone && before.cidr === clean.cidr) return before;
    if (!this.begin(key)) return null;
    const renumber = from != null && from !== clean.id;
    this.map.vlans = normalizeVlans([...list.filter((one) => one.id !== from && one.id !== clean.id), clean]);
    if (renumber) {
      for (const link of this.map.links) if (link.vlan) link.vlan = replaceVlan(link.vlan, from, clean.id);
      for (const zone of this.map.zones) if (zone.vlan) zone.vlan = replaceVlan(zone.vlan, from, clean.id);
    }
    this.emit('map');
    return this.map.vlans.find((one) => one.id === clean.id) ?? null;
  }

  /** Toglie una VLAN dall'elenco; everywhere: anche dai cavi e dalle zone che la portano. */
  removeVlan(id, everywhere = false) {
    if (!this.begin()) return;
    this.map.vlans = (this.map.vlans ?? []).filter((one) => one.id !== id);
    if (everywhere) {
      for (const link of this.map.links) if (link.vlan) link.vlan = replaceVlan(link.vlan, id);
      for (const zone of this.map.zones) if (zone.vlan) zone.vlan = replaceVlan(zone.vlan, id);
    }
    this.cut();
    this.emit('map');
  }

  // ------------------------------------------------------------------ persone della mappa

  /** La persona col nome dato (maiuscole o minuscole non contano), o null. */
  personNamed(name) {
    const wanted = String(name ?? '').trim().toLowerCase();
    return (this.map.people ?? []).find((person) => person.name.toLowerCase() === wanted) ?? null;
  }

  /** Una persona nuova; se il nome c'e' gia' torna quella. Null senza nome o in sola lettura. */
  addPerson(name, key) {
    const clean = String(name ?? '').trim().slice(0, 40);
    if (!clean) return null;
    const known = this.personNamed(clean);
    if (known) return known;
    if (!this.begin(key)) return null;
    const id = uid('p');
    this.map.people = normalizePeople([...(this.map.people ?? []), { id, name: clean }]);
    this.emit('map');
    return this.map.people.find((person) => person.id === id) ?? null;
  }

  /** Un nome nuovo a una persona (non vuoto, non gia' di un'altra). */
  renamePerson(id, name, key) {
    const clean = String(name ?? '').trim().slice(0, 40);
    const person = (this.map.people ?? []).find((one) => one.id === id);
    if (!person || !clean || person.name === clean) return false;
    const other = this.personNamed(clean);
    if (other && other.id !== id) return false;
    if (!this.begin(key)) return false;
    person.name = clean;
    this.emit('map');
    return true;
  }

  /** Toglie una persona: i suoi apparati restano, di nessuno. */
  removePerson(id) {
    if (!(this.map.people ?? []).some((one) => one.id === id) || !this.begin()) return;
    this.map.people = this.map.people.filter((one) => one.id !== id);
    for (const node of this.map.nodes) if (node.owner === id) node.owner = '';
    this.cut();
    this.emit('map');
  }

  // ------------------------------------------------------------------ cercare

  find(id) {
    const map = this.map;
    return map.nodes.find((n) => n.id === id) ?? map.links.find((l) => l.id === id) ?? map.zones.find((z) => z.id === id) ?? null;
  }

  typeOf(id) {
    const map = this.map;
    if (map.nodes.some((n) => n.id === id)) return 'node';
    if (map.links.some((l) => l.id === id)) return 'link';
    if (map.zones.some((z) => z.id === id)) return 'zone';
    return null;
  }

  node(id) {
    return this.map.nodes.find((n) => n.id === id) ?? null;
  }

  selected(type) {
    return [...this.sel].filter((id) => this.typeOf(id) === type).map((id) => this.find(id));
  }

  // ------------------------------------------------------------------ selezione

  select(ids, add = false) {
    if (!add) this.sel.clear();
    for (const id of ids) if (this.find(id)) this.sel.add(id);
    this.cut();
    this.emit('select');
  }

  toggle(id) {
    if (this.sel.has(id)) this.sel.delete(id);
    else if (this.find(id)) this.sel.add(id);
    this.emit('select');
  }

  deselect() {
    if (this.sel.size === 0) return;
    this.sel.clear();
    this.emit('select');
  }

  selectAll() {
    this.select(this.map.nodes.map((n) => n.id));
  }

  // ------------------------------------------------------------------ modificare

  /** Un apparato nuovo, col suo angolo in alto a sinistra a (x, y). */
  addNode(kind, x, y, extra = {}) {
    if (!this.begin()) return null;
    const node = normalizeNode({ kind, name: extra.name ?? this.freeNodeName(KIND[kind]?.label ?? L.T('Apparato')), ...extra, id: uid('n'), x: snap(x), y: snap(y) });
    this.map.nodes.push(node);
    this.fresh.push(node.id);
    this.emit('map');
    return node;
  }

  freeNodeName(base) {
    const names = new Set(this.map.nodes.map((n) => n.name));
    if (!names.has(base)) return base;
    for (let i = 2; ; i++) if (!names.has(`${base} ${i}`)) return `${base} ${i}`;
  }

  /** Il tipo di un cavo nuovo fra due apparati: un access point va in Wi-Fi, Internet in WAN, il resto in rame. */
  kindBetween(from, to) {
    // un virtualizzatore e le sue VM o i suoi container: un collegamento virtuale
    const guests = ['vm', 'container'];
    if ((from.kind === 'hypervisor' && guests.includes(to.kind)) || (to.kind === 'hypervisor' && guests.includes(from.kind))) return 'virt';
    const wireless = (from.kind === 'ap') !== (to.kind === 'ap') && [from, to].some((n) => ['laptop', 'phone', 'iot', 'camera', 'printer'].includes(n.kind));
    const wan = [from.kind, to.kind].includes('internet');
    return wireless ? 'wifi' : wan ? 'wan' : 'eth';
  }

  /**
   * Le proposte SNMP in un passo solo di Annulla: cavi nuovi ([{ a, b, extra }]), modifiche a
   * cavi e apparati ([{ id, patch }]) e VLAN nuove per la mappa ([{ id, name }], solo i numeri
   * che non ci sono). Torna i cavi aggiunti.
   */
  applyAll({ links = [], patches = [], vlans = [] } = {}) {
    const fresh = links.filter(({ a, b }) => a !== b && this.node(a) && this.node(b));
    const edits = patches.filter(({ id, patch }) => this.find(id) && patch && typeof patch === 'object');
    const known = new Set((this.map.vlans ?? []).map((vlan) => vlan.id));
    const newVlans = vlans.map((vlan) => normalizeVlan(vlan)).filter((vlan) => vlan && !known.has(vlan.id));
    if ((fresh.length === 0 && edits.length === 0 && newVlans.length === 0) || !this.begin()) return [];
    if (newVlans.length) this.map.vlans = normalizeVlans([...(this.map.vlans ?? []), ...newVlans]);
    const added = fresh.map(({ a, b, extra = {} }) => normalizeLink({ kind: this.kindBetween(this.node(a), this.node(b)), ...extra, id: uid('l'), a, b }));
    this.map.links.push(...added);
    for (const { id, patch } of edits) {
      const item = this.find(id);
      const type = this.typeOf(id);
      const next = type === 'node' ? normalizeNode({ ...item, ...patch }) : type === 'link' ? normalizeLink({ ...item, ...patch }) : null;
      if (!next) continue;
      for (const field of Object.keys(patch)) item[field] = next[field];
    }
    this.cut();
    this.emit('map');
    return added;
  }

  /**
   * L'esplorazione SNMP in un passo solo di Annulla (explore.js): apparati nuovi ([{ ref, needs,
   * anchor, data }] in ordine; chi pende (needs) da uno che non c'e' resta fuori), cavi fra id
   * della mappa e ref dei nuovi ([{ a, b, extra }], mai due fra gli stessi apparati), modifiche
   * ([{ id, patch }]) e VLAN nuove. place(map, [{ node, anchor }]) mette gli apparati nuovi prima
   * che la mappa si ridisegni. Torna { nodes, links, refs } o null se non c'era niente da fare.
   */
  applyExplore({ nodes = [], links = [], patches = [], vlans = [] } = {}, place = null) {
    // prima si decide cosa entra: niente da fare, niente passo di Annulla
    const going = [];
    const planned = new Set();
    for (const one of nodes) {
      if (!one?.ref || !one.data || (one.needs && !planned.has(one.needs) && !this.node(one.needs))) continue;
      planned.add(one.ref);
      going.push(one);
    }
    const there = (ref) => planned.has(ref) || !!this.node(ref);
    const cables = links.filter(({ a, b }) => a && b && a !== b && there(a) && there(b));
    const edits = patches.filter(({ id, patch }) => this.find(id) && patch && typeof patch === 'object');
    const known = new Set((this.map.vlans ?? []).map((vlan) => vlan.id));
    const newVlans = vlans.map((vlan) => normalizeVlan(vlan)).filter((vlan) => vlan && !known.has(vlan.id));
    if (going.length + cables.length + edits.length + newVlans.length === 0 || !this.begin()) return null;

    const ids = new Map();
    const resolve = (ref) => (ids.has(ref) ? ids.get(ref) : this.node(ref) ? ref : null);
    const added = [];
    for (const one of going) {
      const base = String(one.data.name ?? '').trim() || KIND[one.data.kind]?.label || L.T('Apparato');
      const node = normalizeNode({ ...one.data, name: this.freeNodeName(base), id: uid('n'), x: 0, y: 0 });
      this.map.nodes.push(node);
      ids.set(one.ref, node.id);
      added.push({ node, anchor: one.anchor });
    }
    const pairs = new Set(this.map.links.map((link) => [link.a, link.b].sort().join('|')));
    const addedLinks = [];
    for (const { a, b, extra = {} } of cables) {
      const ra = resolve(a);
      const rb = resolve(b);
      const key = [ra, rb].sort().join('|');
      if (!ra || !rb || ra === rb || pairs.has(key)) continue;
      pairs.add(key);
      const link = normalizeLink({ kind: this.kindBetween(this.node(ra), this.node(rb)), ...extra, id: uid('l'), a: ra, b: rb });
      this.map.links.push(link);
      addedLinks.push(link);
    }
    for (const { id, patch } of edits) {
      const item = this.find(id);
      const type = this.typeOf(id);
      const next = type === 'node' ? normalizeNode({ ...item, ...patch }) : type === 'link' ? normalizeLink({ ...item, ...patch }) : null;
      if (!next) continue;
      for (const field of Object.keys(patch)) item[field] = next[field];
    }
    if (newVlans.length) this.map.vlans = normalizeVlans([...(this.map.vlans ?? []), ...newVlans]);
    place?.(this.map, added.map(({ node, anchor }) => ({ node, anchor: anchor ? resolve(anchor) : null })));
    this.cut();
    this.emit('map');
    return { nodes: added.map(({ node }) => node), links: addedLinks, refs: going.map((one) => one.ref) };
  }

  // ------------------------------------------------------------------ SNMP

  /** Una lettura SNMP arrivata dall'app (gia' ripulita) per un indirizzo. */
  setSnmp(host, report) {
    const key = hostKey(host);
    if (!key) return;
    // una lettura senza il traffico (l'esplorazione non aspetta il secondo campione): resta quello
    // della lettura di prima, finche' la prossima non lo rimisura
    const before = this.snmp.get(key);
    if (report?.ok && !report.window && before?.ok && before.window && before.address === report.address) {
      const rates = new Map(before.interfaces.map((one) => [one.index, one]));
      report = {
        ...report,
        window: before.window,
        interfaces: report.interfaces.map((one) => (rates.has(one.index) ? { ...one, inBps: rates.get(one.index).inBps, outBps: rates.get(one.index).outBps } : one)),
      };
    }
    // la storia breve di processore e memoria (le ultime letture), per le linee della sezione
    // «Salute»: resta finche' la pagina e' aperta; una lettura andata male non la cancella
    const now = Date.now();
    const kept = before?.address === report?.address ? before?.trail ?? [] : [];
    const health = report?.ok ? report.health : null;
    const trail = !report?.ok ? kept
      : health && (health.cpu != null || health.memory != null) ? [...kept.slice(1 - SNMP_TRAIL), { at: now, cpu: health.cpu, memory: health.memory }] : [];
    this.snmp.set(key, { ...report, seenAt: now, trail });
    this.snmpBusy.delete(key);
    this.snmpRevision++;
    this.emit('snmp');
  }

  /**
   * Gli accessi delle Impostazioni per il menu della scheda: [{ name, kind, version, label }], uno
   * per nome (kind: 'snmp', 'unifi' o 'mikrotik'; version, solo per SNMP: '1', '2c', '3' o '3+2c').
   * defaults, se c'e': l'SNMP predefinito ({ version, v3 }). Le credenziali non arrivano mai alla pagina.
   */
  setAccess(list, defaults) {
    const seen = new Set();
    const text = (value, max) => (typeof value === 'string' ? value.replace(/[\u0000-\u001f\u007f]/g, ' ').slice(0, max).trim() : '');
    this.access = (Array.isArray(list) ? list : []).slice(0, 64).map((one) => {
      const kind = ['unifi', 'mikrotik'].includes(one?.kind) ? one.kind : 'snmp';
      return { name: text(one?.name, 60), kind, version: kind === 'snmp' ? snmpVersion(one?.version) : '', label: text(one?.label, 120) };
    }).filter((one) => {
      const key = one.name.toLowerCase();
      // il @ in testa e' degli accessi gia' pronti (@v1, @v2c, @v3): nelle Impostazioni non ci sono
      if (!one.name || one.name.startsWith('@') || seen.has(key)) return false;
      seen.add(key);
      return true;
    });
    if (defaults !== undefined) this.setSnmpDefault(defaults);
    this.emit('access');
  }

  /** L'SNMP predefinito delle Impostazioni, come lo vede la scheda: la versione e se c'e' un utente v3. */
  setSnmpDefault(defaults) {
    this.snmpDefault = { version: snmpVersion(defaults?.version), v3: defaults?.v3 === true };
    this.emit('access');
  }

  /**
   * Un accesso rinominato nelle Impostazioni: gli apparati di tutte le mappe della nota che lo
   * usavano prendono il nome nuovo (un passo di Annulla per ogni mappa toccata). Quanti ne cambia.
   */
  renameAccess(from, to) {
    const old = String(from ?? '').trim().toLowerCase();
    const next = String(to ?? '').trim().slice(0, 60);
    if (this.readonly || !old || !next || old.startsWith('@') || next.startsWith('@')) return 0;
    let count = 0;
    for (const map of this.doc.maps) {
      const using = map.nodes.filter((node) => String(node.access ?? '').trim().toLowerCase() === old && node.access !== next);
      if (!using.length) continue;
      const history = this.history(map);
      history.cut();
      history.push(photoOf(map), 'access-rename');
      history.cut();
      for (const node of using) node.access = next;
      count += using.length;
    }
    if (count) this.emit('map');
    return count;
  }

  /**
   * L'accesso scelto sulla scheda di un apparato: uno delle Impostazioni, se c'e' ancora, o uno di
   * quelli gia' pronti (@v1, @v2c, @v3: l'SNMP predefinito con quella versione, builtIn).
   */
  accessOf(node) {
    const name = String(node?.access ?? '').trim().toLowerCase();
    if (!name) return null;
    const version = BUILT_IN_ACCESS[name];
    if (version) return { name, kind: 'snmp', version, label: '', builtIn: true };
    return this.access.find((one) => one.name.toLowerCase() === name) ?? null;
  }

  /** La lettura SNMP di un apparato (per indirizzo), se l'interruttore e' acceso. */
  snmpOf(node) {
    const key = node?.snmp ? hostKey(node.host) : '';
    return key ? this.snmp.get(key) ?? null : null;
  }

  /** La lettura di un apparato e' stata chiesta e non e' ancora tornata. */
  snmpWaiting(node, lost) {
    const at = this.snmpBusy.get(hostKey(node?.host));
    return !!at && Date.now() - at < lost;
  }

  /** Un cavo fra due apparati: il tipo dipende da chi collega (un access point va in Wi-Fi). */
  addLink(a, b, extra = {}) {
    const from = this.node(a);
    const to = this.node(b);
    if (!from || !to || a === b || !this.begin()) return null;
    const link = normalizeLink({ kind: this.kindBetween(from, to), ...extra, id: uid('l'), a, b });
    this.map.links.push(link);
    this.emit('map');
    return link;
  }

  /** Piu' cavi in un colpo (un passo solo di Annulla): [{ a, b, extra }]. */
  addLinks(list) {
    const fresh = list.filter(({ a, b }) => a !== b && this.node(a) && this.node(b));
    if (fresh.length === 0 || !this.begin()) return [];
    const links = fresh.map(({ a, b, extra = {} }) => normalizeLink({ kind: this.kindBetween(this.node(a), this.node(b)), ...extra, id: uid('l'), a, b }));
    this.map.links.push(...links);
    this.emit('map');
    return links;
  }

  addZone(rect, extra = {}) {
    if (!this.begin()) return null;
    const used = new Set(this.map.zones.map((z) => z.tone));
    const tone = ['Blue', 'Teal', 'Purple', 'Green', 'Yellow', 'Pink', 'Gray', 'Red'].find((t) => !used.has(t)) ?? 'Blue';
    const zone = normalizeZone({ name: L.T`Zona ${this.map.zones.length + 1}`, tone, ...extra, id: uid('z'), x: snap(rect.x), y: snap(rect.y), w: snap(rect.w), h: snap(rect.h) });
    // le zone stanno sotto: le piu' grandi in fondo, cosi' una zona dentro l'altra resta cliccabile
    this.map.zones.push(zone);
    this.map.zones.sort((p, q) => q.w * q.h - p.w * p.h);
    this.emit('map');
    return zone;
  }

  /** Una zona attorno agli apparati selezionati, con un po' d'aria. */
  zoneAround(ids) {
    const box = boundsOf(this.map, new Set(ids));
    if (!box) return null;
    const pad = 32;
    return this.addZone({ x: box.x - pad, y: box.y - pad - 24, w: box.w + pad * 2, h: box.h + pad * 2 + 24 });
  }

  update(id, patch, key) {
    const item = this.find(id);
    if (!item) return;
    const changed = Object.entries(patch).some(([field, value]) => item[field] !== value);
    if (!changed || !this.begin(key ?? `${id}:${Object.keys(patch).join(',')}`)) return;
    const type = this.typeOf(id);
    const next = type === 'node' ? normalizeNode({ ...item, ...patch }) : type === 'link' ? normalizeLink({ ...item, ...patch }) : normalizeZone({ ...item, ...patch });
    for (const field of Object.keys(patch)) item[field] = next[field];
    // la velocita' scelta a mano su un cavo automatico: da adesso e' quella, le letture non la toccano
    if (type === 'link' && 'speed' in patch) delete item.auto;
    if (type === 'zone') this.map.zones.sort((p, q) => q.w * q.h - p.w * p.h);
    this.emit('map');
  }

  /**
   * Le velocita' dei cavi automatici come le dicono le letture ([{ id, speed }]), senza un passo
   * di Annulla: non le ha scritte nessuno, seguono la porta. Solo i cavi ancora automatici; anche
   * in vista (chi chiama controlla che la mappa si possa scrivere). Vero se e' cambiato qualcosa.
   */
  followSpeeds(list) {
    let changed = false;
    for (const { id, speed } of list) {
      const link = this.map.links.find((one) => one.id === id);
      if (!link?.auto || !SPEEDS.includes(speed) || !speed || link.speed === speed) continue;
      link.speed = speed;
      changed = true;
    }
    if (changed) this.emit('map');
    return changed;
  }

  /** Sposta apparati e zone (in coordinate del mondo), gia' fotografati da chi trascina. */
  /**
   * I cavi fissati a mano (un lato, o il percorso) che toccano gli apparati in partenza, con i
   * lati che si guardano adesso: serve a letGo per capire quando la mano non vale piu'.
   */
  held(moving) {
    const zero = zeroBased(this.map);
    return this.map.links
      .filter((link) => (link.sa || link.sb || link.points?.length) && (moving.has(link.a) || moving.has(link.b)))
      .map((link) => ({ id: link.id, was: openSides(this.map, link, zero), sa: link.sa, sb: link.sb, points: link.points, gone: false }));
  }

  /**
   * Un apparato portato dall'altra parte (a destra invece che a sinistra, sopra invece che
   * sotto): i cavi fissati a mano per com'era prima tornano liberi e passano sul lato giusto.
   * Riportandolo dov'era, nello stesso gesto, riprendono il lato e il percorso di prima.
   */
  letGo(held) {
    const zero = held.length ? zeroBased(this.map) : null;
    for (const one of held) {
      const link = this.find(one.id);
      if (!link) continue;
      const turned = openSides(this.map, link, zero) !== one.was;
      if (turned) Object.assign(link, { sa: '', sb: '', points: [] });
      else if (one.gone) Object.assign(link, { sa: one.sa, sb: one.sb, points: one.points });
      one.gone = turned;
    }
  }

  moveTo(positions, held = this.held(positions)) {
    for (const [id, { x, y }] of positions) {
      const item = this.find(id);
      if (item) {
        item.x = Math.round(x);
        item.y = Math.round(y);
      }
    }
    this.letGo(held);
    this.emit('map');
  }

  nudge(dx, dy) {
    const ids = [...this.sel].filter((id) => ['node', 'zone'].includes(this.typeOf(id)));
    if (ids.length === 0 || !this.begin('nudge')) return;
    const moving = new Set(ids);
    for (const zone of this.selected('zone')) for (const node of membersOf(this.map, zone)) moving.add(node.id);
    const held = this.held(moving);
    for (const id of moving) {
      const item = this.find(id);
      item.x += dx;
      item.y += dy;
    }
    // un cavo disegnato a mano coi due capi che si spostano si sposta tutto
    for (const link of this.map.links) {
      if (link.points?.length && moving.has(link.a) && moving.has(link.b)) link.points = link.points.map((pt) => ({ x: pt.x + dx, y: pt.y + dy }));
    }
    this.letGo(held);
    this.emit('map');
  }

  remove(ids = [...this.sel]) {
    const gone = new Set(ids);
    if (gone.size === 0 || !this.begin()) return 0;
    const map = this.map;
    const before = map.nodes.length + map.links.length + map.zones.length;
    map.nodes = map.nodes.filter((n) => !gone.has(n.id));
    const alive = new Set(map.nodes.map((n) => n.id));
    map.links = map.links.filter((l) => !gone.has(l.id) && alive.has(l.a) && alive.has(l.b));
    map.zones = map.zones.filter((z) => !gone.has(z.id));
    for (const id of gone) this.sel.delete(id);
    this.emit('map');
    this.emit('select');
    return before - (map.nodes.length + map.links.length + map.zones.length);
  }

  swapEnds(id) {
    const link = this.map.links.find((l) => l.id === id);
    if (!link || !this.begin()) return;
    [link.a, link.b, link.pa, link.pb, link.sa, link.sb] = [link.b, link.a, link.pb, link.pa, link.sb, link.sa];
    this.emit('map');
  }

  // ------------------------------------------------------------------ copiare e incollare

  /** Quello che e' selezionato, pronto per gli appunti (con i cavi fra gli apparati scelti). */
  fragment(ids = [...this.sel]) {
    const set = new Set(ids);
    const map = this.map;
    for (const zone of map.zones) if (set.has(zone.id)) for (const node of membersOf(map, zone)) set.add(node.id);
    const nodes = map.nodes.filter((n) => set.has(n.id));
    const kept = new Set(nodes.map((n) => n.id));
    const links = map.links.filter((l) => kept.has(l.a) && kept.has(l.b));
    const zones = map.zones.filter((z) => set.has(z.id));
    if (nodes.length + zones.length === 0) return null;
    return { ducknoteMap: 1, nodes, links, zones };
  }

  /** Incolla un pezzo di mappa spostato di (dx, dy), con identificativi nuovi; lo seleziona. */
  paste(fragment, dx, dy) {
    if (!fragment || !this.begin()) return [];
    const ids = new Map();
    const fresh = (old, prefix) => {
      const id = uid(prefix);
      ids.set(old, id);
      return id;
    };
    const added = [];
    for (const raw of fragment.nodes ?? []) {
      const node = normalizeNode({ ...raw, id: fresh(raw.id, 'n'), x: (raw.x ?? 0) + dx, y: (raw.y ?? 0) + dy });
      this.map.nodes.push(node);
      added.push(node.id);
    }
    for (const raw of fragment.links ?? []) {
      if (!ids.has(raw.a) || !ids.has(raw.b)) continue;
      const points = (raw.points ?? []).map((pt) => ({ x: pt.x + dx, y: pt.y + dy }));
      this.map.links.push(normalizeLink({ ...raw, points, id: uid('l'), a: ids.get(raw.a), b: ids.get(raw.b) }));
    }
    for (const raw of fragment.zones ?? []) {
      const zone = normalizeZone({ ...raw, id: fresh(raw.id, 'z'), x: (raw.x ?? 0) + dx, y: (raw.y ?? 0) + dy });
      this.map.zones.push(zone);
      added.push(zone.id);
    }
    this.map.zones.sort((p, q) => q.w * q.h - p.w * p.h);
    this.sel = new Set(added);
    this.emit('map');
    this.emit('select');
    return added;
  }

  // ------------------------------------------------------------------ host della rete

  /**
   * list: [{ key, ip, name, ..., groups: [id] }]; groups: [{ id, name, monitor }], i gruppi di
   * scansione della nota (senza "nota", che c'e' sempre). Senza groups restano quelli di prima.
   */
  setHosts(list, groups) {
    this.hosts = Array.isArray(list) ? list.filter((h) => h && typeof h === 'object' && (h.key || h.ip)) : [];
    if (Array.isArray(groups)) {
      this.groups = groups.filter((g) => g && typeof g.id === 'string' && g.id && g.id !== 'nota')
        .map((g) => ({ id: g.id, name: String(g.name ?? '') || L.T('Gruppo'), monitor: !!g.monitor }));
    }
    this.states.clear();
    for (const host of this.hosts) {
      for (const name of [host.key, host.ip, host.name]) {
        const key = hostKey(name);
        if (key && !this.states.has(key)) this.states.set(key, host);
      }
    }
    this.hostsRevision++;
    this.emit('hosts');
  }

  /** L'host della scansione che corrisponde all'apparato (per indirizzo o per nome). */
  hostOf(node) {
    const key = hostKey(node?.host);
    return key ? this.states.get(key) ?? null : null;
  }

  /** up, down, wait (da verificare), unknown (mai provato), none (senza indirizzo). */
  stateOf(node) {
    if (!node?.host) return 'none';
    const host = this.hostOf(node);
    return host ? host.state ?? 'unknown' : 'unknown';
  }

  /** Gli host gia' sulla mappa aperta, per chiave. */
  placedHosts() {
    const placed = new Map();
    for (const node of this.map.nodes) {
      const key = hostKey(node.host);
      if (!key) continue;
      placed.set(key, node);
      const host = this.states.get(key);
      for (const other of [host?.key, host?.ip, host?.name]) if (other) placed.set(hostKey(other), node);
    }
    return placed;
  }

  /** Un apparato dalla scansione: tipo, nome, indirizzo, MAC e marca sono gia' quelli trovati. */
  nodeFromHost(host, x, y) {
    return this.addNode(kindFromScan(host), x, y, {
      name: this.freeNodeName(nameFromScan(host) || L.T('Host')),
      host: host.key || host.ip,
      mac: host.mac ?? '',
      model: host.vendor ?? '',
    });
  }

  /**
   * Tutti gli host trovati e non ancora sulla mappa, in un colpo: ognuno nella zona della sua
   * sottorete se c'e', altrimenti in righe sotto quello che c'e' gia'. Un passo solo di Annulla.
   */
  addHosts(hosts, origin) {
    const placed = this.placedHosts();
    const fresh = hosts.filter((host) => !placed.has(hostKey(host.key || host.ip)));
    if (fresh.length === 0 || !this.begin()) return [];
    const added = [];
    const map = this.map;
    const box = boundsOf(map);
    const columns = Math.max(3, Math.min(8, Math.ceil(Math.sqrt(fresh.length * 1.6))));
    let free = 0;
    const slots = new Map();
    for (const host of fresh) {
      const ip = isIpv4(host.ip) ? host.ip : isIpv4(host.key) ? host.key : '';
      const zone = ip ? map.zones.find((z) => z.cidr && inCidr(ip, z.cidr)) : null;
      let x;
      let y;
      if (zone) {
        const used = slots.get(zone.id) ?? membersOf(map, zone).length;
        slots.set(zone.id, used + 1);
        const perRow = Math.max(1, Math.floor((zone.w - 32) / (NODE_W + 24)));
        x = zone.x + 16 + (used % perRow) * (NODE_W + 24);
        y = zone.y + 48 + Math.floor(used / perRow) * (NODE_H + 28);
      } else {
        const left = box ? box.x : origin.x;
        const top = box ? box.y + box.h + 64 : origin.y;
        x = left + (free % columns) * (NODE_W + 32);
        y = top + Math.floor(free / columns) * (NODE_H + 40);
        free++;
      }
      const node = normalizeNode({
        kind: kindFromScan(host),
        name: nameFromScan(host) || L.T('Host'),
        host: host.key || host.ip,
        mac: host.mac ?? '',
        model: host.vendor ?? '',
        id: uid('n'),
        x: snap(x),
        y: snap(y),
      });
      map.nodes.push(node);
      added.push(node.id);
    }
    this.sel = new Set(added);
    this.fresh.push(...added);
    this.emit('map');
    this.emit('select');
    return added;
  }
}

export function snap(value, step = GRID) {
  return Math.round(value / step) * step;
}

export { centerOf, membersOf, boundsOf };
