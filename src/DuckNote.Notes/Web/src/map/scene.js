// Il disegno della mappa in SVG: zone sotto, cavi in mezzo, apparati sopra. Le testate delle
// zone (nome, rete, VLAN) stanno sopra ai cavi, come le etichette: un cavo che entra nella zona
// ci passa sotto. Ogni oggetto del modello ha il suo elemento, creato una volta e poi solo
// aggiornato (render si chiama spesso: a ogni fotogramma di un trascinamento).

import { vpnOf, brandColor, badgeMarkup, badgePoint } from './vpn.js';
import { PLATFORM, OS, OS_KINDS, brandMarkup } from './brands.js';
import { ui as uiIcons } from '../common/icons.js';
import { s, attr, text, toggleClass, fit, measure, shown } from '../common/dom.js';
import {
  KIND, MIN_ZOOM, MAX_ZOOM, FREE_TONES, TAB_H, TAB_RAISE, PAD_X, CONTENT_TOP, ICON, TEXT_W, BAY_KINDS,
  carriesVlan, parseVlans, sizeOf, panelOf, panelBox, boundsOf, bodyOf, zeroBased, portOf, portCell, physical,
} from './model.js';
import { visibility } from './fold.js';
import { warningsOf, markOf } from './warnings.js';
import { under } from './layout.js';
import { trafficOf, bytesText, liveJacks, diskProblems, diskOtherProblems, levelOf } from './snmp.js';
import { vendorOf, vendorMarkup, withoutVendor, logoSize, LOGO_GAP } from './vendors.js';
import { kinds as kindIcons } from '../common/icons.js';
import { cableRoutes, blend } from './geometry.js';
import { tween, stop, Curves, still } from '../common/motion.js';
import { L } from '../common/words.js';

export const FONT = '-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif';
export const MONO = '"SF Mono", ui-monospace, Menlo, "Cascadia Mono", Consolas, monospace';
export const ZONE_FONT = `700 13px ${FONT}`;
export const ZONE_SUB_FONT = `11px ${MONO}`;
const NAME_FONT = `700 14px ${FONT}`;
const ROLE_FONT = `12px ${FONT}`;
const STATUS_FONT = `700 11px ${FONT}`;
const MODEL_FONT = `700 13px ${FONT}`;
const ADDRESS_FONT = `11px ${MONO}`;
const FIGURE_FONT = `12px ${FONT}`;
const FIGURE_BOLD = `700 12px ${FONT}`;
const CAPTION_FONT = `8.5px ${FONT}`;
const CLOUD_FONT = `700 17px ${FONT}`;

// Il disegno di Vantage (github.com/levi-xy/vantage, licenza MIT), rifatto in SVG: le parti
// fisiche delle prese hanno gli stessi colori nei due temi (un'apertura scura, i contatti d'oro).
const OPENING = '#12161c';
const GOLD = '#c9a227';

/** Le parole dello stato nella linguetta, come in Vantage: UP verde, DOWN rosso. */
export const STATUS = { up: 'UP', down: 'DOWN' };

/** Il colore di un tono nella tavolozza della mappa (quella degli apparati di Vantage). */
export const toneVar = (tone) => `var(--vt-tone-${tone})`;

const esc = (value) => String(value).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const r1 = (value) => Math.round(value * 10) / 10;

/** Il colore di un apparato: quello del suo tipo. */
/**
 * Il colore di un apparato e' quello della sua icona nella libreria (la tavolozza dell'app, non
 * quella delle zone): il firewall rosa-rosso, il router blu, lo switch verde acqua. Il colore
 * pieno per l'icona e la riga in alto, il tenue per la tessera, quello di mezzo per il bordo.
 */
const kindTone = (node) => (KIND[node.kind] ?? KIND.other).tone;
export const colorOf = (node) => `var(--c-${kindTone(node)})`;
export const softOf = (node) => `var(--t-${kindTone(node)}-soft)`;
export const edgeOf = (node) => `var(--t-${kindTone(node)}-border)`;

/**
 * La linguetta di un apparato, a cavallo del bordo di sopra: il nome, "· posto" e lo stato.
 * Torna i testi gia' tagliati e la larghezza.
 */
export function tabOf(node, state) {
  const size = sizeOf(node);
  const status = STATUS[state] ?? '';
  const statusW = status ? Math.ceil(measure(status, STATUS_FONT)) : 0;
  const room = Math.max(48, size.w - 2 * PAD_X - 20 - (status ? statusW + 6 : 0));
  const name = fit(node.name || KIND[node.kind]?.label || L.T('Apparato'), NAME_FONT, room);
  const nameW = Math.ceil(measure(name, NAME_FONT));
  const left = room - nameW - 6;
  const role = node.place && left > 24 ? fit(`· ${node.place}`, ROLE_FONT, left) : '';
  const roleW = role ? Math.ceil(measure(role, ROLE_FONT)) : 0;
  return { name, nameW, role, roleW, status, statusW, width: 10 + nameW + (role ? 6 + roleW : 0) + (status ? 6 + statusW : 0) + 10 };
}

/**
 * Le righe della scheda: il modello (o il tipo), l'indirizzo, e la riga dei valori come quella
 * di Vantage ("Risposta 0.6 ms · Sistema Linux"), coi valori nel colore dell'apparato.
 * figure: [{ label, value }] oppure { text, tone } quando c'e' solo da dire lo stato.
 */
export function cardLines(node, host, state, used, storage = null, power = null, vendor = null) {
  const panel = panelOf(node);
  // il logo della marca sta prima del modello: il modello ha quel che resta della riga
  const logo = vendor ? logoSize(vendor).w + LOGO_GAP : 0;
  const room = (panel ? TEXT_W : sizeOf(node).w - PAD_X) - PAD_X - ICON - 10;
  const kind = KIND[node.kind]?.label ?? L.T('Apparato');
  const platform = node.kind === 'hypervisor' ? PLATFORM[node.platform] : null;
  const bays = BAY_KINDS.has(node.kind) ? node.bays || 0 : 0;
  const plain = bays ? `${kind} · ${bays} ${bays === 1 ? L.T('alloggiamento') : L.T('alloggiamenti')}` : panel && node.ports ? `${kind} · ${node.ports} ${node.ports === 1 ? L.T('porta') : L.T('porte')}` : kind;
  // la marca la dice il logo: «Cisco Catalyst 9200» si scrive «Catalyst 9200», «Ubiquiti Inc.» il tipo
  const model = vendor ? withoutVendor(node.model, vendor) : node.model;
  const title = fit(model || (platform && platform.id !== 'other' ? platform.label : '') || plain, MODEL_FONT, room - logo);
  // un UPS dice quanto regge: potenza e autonomia scritte, o quello che dice la sua lettura
  const nominal = node.kind === 'ups' ? [node.va ? { label: '', value: `${node.va} VA` } : null, node.runtime ? { label: '', value: L.T`${node.runtime} min di autonomia` } : null].filter(Boolean) : [];
  const live = node.kind === 'ups' && power ? [
    power.minutes != null ? { label: L.T('Autonomia'), value: L.T`${power.minutes} min` } : null,
    power.load != null ? { label: L.T('Carico'), value: `${power.load}%` } : null,
  ].filter(Boolean) : [];
  const address = node.host ? fit(node.host, ADDRESS_FONT, room) : '';
  const full = sizeOf(node).w - 2 * PAD_X - (panel ? sizeOf(node).w - PAD_X - TEXT_W : 0);
  let figure;
  if (state === 'down') figure = { text: L.T('Non risponde'), tone: 'var(--vt-crit-text)' };
  else if (state === 'wait') figure = { text: L.T('Da verificare'), tone: 'var(--vt-warn)' };
  else if (state === 'unknown') figure = { text: L.T('Mai controllato'), tone: 'var(--vt-muted)' };
  else if (state === 'none') figure = nominal.length ? fitPairs(nominal, Math.max(60, full)) : { text: node.place || L.T('Senza indirizzo: non si controlla'), tone: 'var(--vt-muted)' };
  else if (node.kind === 'ups' && power?.onBattery) {
    // a batteria: lo si dice prima di tutto, coi minuti che restano
    const low = (power.charge != null && power.charge < 20) || power.battery === 'low' || power.battery === 'depleted';
    figure = { text: L.T`A batteria${power.minutes != null ? L.T` · ${power.minutes} min` : ''}${power.charge != null ? ` · ${power.charge}%` : ''}`, tone: low ? 'var(--vt-crit-text)' : 'var(--vt-warn)' };
  } else {
    let pairs = live.length ? [...live] : [...nominal];
    // autonomia e carico di un UPS si leggono tutti e due: se per esteso non stanno, in breve
    if (live.length === 2 && !fits(live, Math.max(60, full))) {
      const minutes = power.minutes;
      const load = power.load;
      pairs = [
        [{ label: '', value: L.T`${minutes} min` }, { label: L.T('Carico'), value: `${load}%` }],
        [{ label: '', value: `${minutes}′` }, { label: L.T('Carico'), value: `${load}%` }],
        [{ label: '', value: `${minutes}′` }, { label: '', value: `${load}%` }],
      ].find((compact) => fits(compact, Math.max(60, full))) ?? live;
    }
    // un NAS letto: quanti dischi ci sono (e quanti guasti) e quanto spazio resta
    const disks = bays && storage?.disks?.length ? storage.disks.filter((disk) => disk.state !== 'empty') : null;
    // (i guasti li dicono gli avvisi, col segno rosso sulla scheda)
    if (disks) pairs.push({ label: L.T('Dischi'), value: `${disks.length}/${bays}` });
    const free = bays && storage?.volumes?.length ? storage.volumes.reduce((sum, volume) => sum + volume.free, 0) : 0;
    if (free > 0) pairs.push({ label: L.T('Libero'), value: bytesText(free) });
    if (panel && used && (node.ports || node.sfp)) pairs.push({ label: L.T('Porte'), value: `${used.size}/${(node.ports || 0) + (node.sfp || 0)}` });
    // le porte aperte verso Internet contano piu' della risposta: vengono prima
    if (node.exposed && node.expose && node.kind !== 'internet') pairs.push({ label: L.T('Esposto'), value: node.expose });
    if (host?.rtt) pairs.push({ label: L.T('Risposta'), value: host.rtt });
    if (host?.os) pairs.push({ label: L.T('Sistema'), value: host.os });
    if (pairs.length === 0) pairs.push({ label: L.T('Stato'), value: L.T('risponde') });
    figure = fitPairs(pairs, Math.max(60, full));
  }
  return { title, address, figure, vendor };
}

/** Da dove arriva la corrente di un UPS, detto per esteso. */
export const UPS_SOURCE = {
  line: L.T('dalla rete elettrica'),
  battery: L.T('a batteria'),
  bypass: L.T('in bypass'),
  boost: L.T('dalla rete, alza la tensione'),
  trim: L.T('dalla rete, abbassa la tensione'),
  eco: L.T('dalla rete, in eco'),
  test: L.T('in prova'),
  off: L.T('uscita spenta'),
};

/**
 * La batteria di un UPS sul pannello: il corpo col polo, pieno quanto la carica (verde, gialla
 * sotto il 50%, rossa sotto il 20% o se e' da sostituire), la percentuale; il fulmine quando la
 * corrente arriva dalla rete. A batteria il bordo e' giallo (e pulsa); vuota se non si sa.
 */
function batteryMarkup(battery, power) {
  const { w, h, nub } = battery;
  const charge = power?.charge ?? null;
  const bad = !!power && (power.replace || power.battery === 'fault' || power.battery === 'depleted' || power.battery === 'absent');
  const low = charge != null && (charge < 20 || power.battery === 'low');
  const tone = bad || low ? 'var(--vt-crit)' : charge != null && charge < 50 ? 'var(--vt-warn)' : 'var(--vt-ok)';
  const edge = bad ? 'var(--vt-crit)' : power?.onBattery ? 'var(--vt-warn)' : 'var(--vt-port-off)';
  const state = !power ? 'unknown' : power.onBattery ? 'discharging' : bad ? 'bad' : 'line';
  const parts = [
    `<rect class="dm-battery-body" x="0.6" y="0.6" width="${r1(w - 1.2)}" height="${r1(h - 1.2)}" rx="4.5" fill="var(--vt-chip)" stroke="${edge}" stroke-width="1.3"${power ? '' : ' stroke-dasharray="3 2"'}/>`,
    `<rect x="${r1(w + 0.4)}" y="${r1(h / 2 - 4.5)}" width="${r1(nub - 0.4)}" height="9" rx="1.5" fill="${edge}"/>`,
  ];
  if (charge != null && charge > 0) {
    const room = w - 6;
    parts.push(`<rect class="dm-battery-fill" x="3" y="3" width="${r1(Math.max(2.5, (room * Math.min(100, charge)) / 100))}" height="${r1(h - 6)}" rx="2.5" fill="${tone}" fill-opacity="0.9"/>`);
  }
  parts.push(`<text x="${r1(w / 2)}" y="${r1(h / 2 + 4)}" text-anchor="middle" font-size="11" font-weight="800" fill="${power ? 'var(--vt-ink)' : 'var(--vt-muted)'}" stroke="var(--vt-chip)" stroke-width="3" stroke-linejoin="round" paint-order="stroke">${charge != null ? `${Math.round(charge)}%` : '–'}</text>`);
  // la rete c'e': il fulmine sull'angolo (giallo se passa dal bypass)
  if (power && ['line', 'boost', 'trim', 'eco', 'bypass'].includes(power.source)) {
    parts.push(`<g class="dm-battery-mains" transform="translate(${r1(w - 1)} 1)"><circle r="6.5" fill="var(--vt-panel)" stroke="var(--vt-line)" stroke-width="1"/>`
      + `<path d="M0.9 -4.6 L-3 0.7 H-0.3 L-1 4.6 L3 -0.9 H0.3 Z" fill="${power.source === 'bypass' ? 'var(--vt-warn)' : 'var(--vt-ok)'}"/></g>`);
  }
  const said = power ? [
    charge != null ? L.T`Batteria ${Math.round(charge)}%` : L.T('Batteria'),
    power.minutes != null ? L.T`${power.minutes} min di autonomia` : '',
    power.load != null ? L.T`carico ${power.load}%` : '',
    UPS_SOURCE[power.source] ?? '',
    power.replace ? L.T('da sostituire') : power.battery === 'fault' ? L.T('guasta') : power.battery === 'absent' ? L.T('manca') : '',
  ].filter(Boolean).join(' · ') : L.T('Batteria: la dice la lettura SNMP dell\'UPS');
  return `<g class="dm-battery ${state}" transform="translate(${r1(battery.x)} ${r1(battery.y)})"><title>${esc(said)}</title>${parts.join('')}</g>`;
}

/** L'UPS letto: la sua batteria, la corrente, il carico (snmp.js normalizeReport); null se non c'e'. */
export function powerOf(store, node) {
  if (node?.kind !== 'ups') return null;
  const report = store.snmpOf?.(node);
  return report?.ok && report.ups ? report.ups : null;
}

/** Lo stato di un disco detto per esteso. */
const DISK_SAID = { ok: L.T('funziona'), warning: L.T('da controllare'), failed: L.T('guasto'), empty: L.T('vuoto') };

/**
 * Un alloggiamento del pannello di un NAS, come una presa: il cassetto, coi graffi della maniglia
 * se c'e' un disco, e due spie. La prima e' lo stato che dice il NAS (verde, gialla, rossa; spenta
 * se non si sa), la seconda i problemi (diskProblems: rossa per un guasto o settori danneggiati
 * nuovi, gialla per uno da guardare; spenta se non ce ne sono). known: la lettura dice i dischi,
 * quindi uno che manca e' un alloggiamento vuoto (tratteggiato). titles: il titolo SVG, per
 * l'esportazione (sulla mappa c'e' il riquadro col mouse sopra, porttip.js).
 */
function bayMarkup(bay, disk, known, titles = false) {
  const state = disk ? disk.state : known ? 'empty' : '';
  const full = !known || (disk && disk.state !== 'empty');
  const problems = disk ? diskProblems(disk) : [];
  const level = levelOf(problems);
  const led = state === 'ok' ? 'var(--vt-ok)' : state === 'warning' ? 'var(--vt-warn)' : state === 'failed' ? 'var(--vt-crit)' : 'var(--vt-port-off)';
  const alert = level === 'crit' ? 'var(--vt-crit)' : level === 'warn' ? 'var(--vt-warn)' : 'var(--vt-port-off)';
  const parts = [`<rect x="0.6" y="0.6" width="${r1(bay.w - 1.2)}" height="${r1(bay.h - 1.2)}" rx="2.5" fill="${full ? 'var(--vt-chip)' : 'none'}" stroke="${state === 'failed' || level === 'crit' ? 'var(--vt-crit)' : 'var(--vt-port-off)'}" stroke-width="1.2"${full ? '' : ' stroke-dasharray="2.5 2"'}/>`];
  if (full) for (let i = 0; i < 3; i++) parts.push(`<rect x="3.5" y="${r1(bay.h * 0.5 + i * 3)}" width="${r1(bay.w - 7)}" height="1" rx="0.5" fill="var(--vt-port-off)"/>`);
  if (full) {
    parts.push(`<circle class="dm-bay-led" cx="${r1(bay.w / 2 - 3)}" cy="5.5" r="1.7" fill="${led}"/>`);
    parts.push(`<circle class="dm-bay-alert" cx="${r1(bay.w / 2 + 3)}" cy="5.5" r="1.7" fill="${alert}"/>`);
  }
  const what = disk ? [disk.model || disk.name, disk.bytes ? bytesText(disk.bytes) : '', disk.celsius ? `${disk.celsius} °C` : '', disk.detail || DISK_SAID[disk.state], ...diskOtherProblems(problems).map((one) => one.text)].filter(Boolean).join(' · ') : known ? L.T('vuoto') : L.T('disco');
  const classes = ['dm-bay', state, level ? `issue-${level}` : ''].filter(Boolean).join(' ');
  return `<g class="${classes}" data-bay="${bay.n}" transform="translate(${r1(bay.x)} ${r1(bay.y)})">${titles ? `<title>${esc(L.T`Alloggiamento ${bay.n}: ${what}`)}</title>` : ''}`
    + `<rect width="${r1(bay.w)}" height="${r1(bay.h)}" fill="transparent"/>${parts.join('')}</g>`;
}

/** I dischi e i volumi di un NAS (o di un server) con gli alloggiamenti, dalla sua lettura; null se non c'e'. */
export function storageOf(store, node) {
  if (!BAY_KINDS.has(node?.kind) || !node.bays) return null;
  const report = store.snmpOf?.(node);
  return report?.ok && (report.disks?.length || report.volumes?.length) ? { disks: report.disks ?? [], volumes: report.volumes ?? [] } : null;
}

/** Le coppie "nome valore" della riga dei valori finche' ci stanno (l'ultima tagliata). */
/** Tutte le coppie stanno nello spazio, per intero. */
function fits(pairs, room) {
  let used = 0;
  pairs.forEach((pair, index) => {
    used += (index ? measure(' · ', FIGURE_FONT) : 0) + measure(pair.label ? `${pair.label} ` : '', FIGURE_FONT) + measure(pair.value, FIGURE_BOLD);
  });
  return used <= room;
}

function fitPairs(pairs, room) {
  const out = [];
  let used = 0;
  for (const pair of pairs) {
    const sep = out.length ? measure(' · ', FIGURE_FONT) : 0;
    const label = pair.label ? `${pair.label} ` : '';
    const width = sep + measure(label, FIGURE_FONT) + measure(pair.value, FIGURE_BOLD);
    if (used + width > room) {
      const rest = room - used - sep - measure(label, FIGURE_FONT);
      if (rest > 24) out.push({ label, value: fit(pair.value, FIGURE_BOLD, rest) });
      break;
    }
    out.push({ label, value: pair.value });
    used += width;
  }
  return out;
}

/** La nuvola di Vantage (viewBox 210 x 110), stirata sulla misura data. */
const CLOUD = 'M50 102 C24 102 8 88 8 70 C8 54 20 44 36 42 C38 22 58 8 82 8 C100 8 114 16 122 28 C128 24 136 22 144 22 C164 22 178 36 180 52 C194 54 202 66 202 78 C202 92 190 102 174 102 Z';

/** Il colore di ogni VLAN: quello della zona che la porta, oppure uno fisso dal suo numero. */
export function vlanTones(map) {
  const tones = new Map();
  // il colore scelto nella scheda VLAN, poi quello della zona che la porta
  for (const vlan of map.vlans ?? []) if (vlan.tone) tones.set(vlan.id, vlan.tone);
  for (const zone of map.zones) {
    for (const id of parseVlans(zone.vlan).ids) if (!tones.has(id)) tones.set(id, zone.tone);
  }
  return tones;
}

export const vlanTone = (tones, id) => tones.get(id) ?? FREE_TONES[id % FREE_TONES.length];

/** Lo spessore del cavo dalla velocita', come in Vantage: 100M sottile, 10G e oltre spesso. */
const WIDTH = { '10M': 1, '100M': 1, '1G': 1.5, '2.5G': 2.5, '5G': 3, '10G': 4, '25G': 5, '40G': 6, '100G': 7 };
export const strokeOf = (link) => WIDTH[link.speed] ?? 1.5;

/**
 * Il colore di ogni tipo di cavo, lo stesso dei pulsanti "Tipo" della scheda e della legenda
 * (variabili CSS --k-*, in map.css, con la variante scura): rame color rame, fibra verde acqua,
 * Wi-Fi viola, VPN blu, WAN giallo.
 */
export const kindColor = (kind) => `var(--k-${CABLE_KINDS.includes(kind) ? kind : 'eth'})`;
export const CABLE_KINDS = ['eth', 'fiber', 'wifi', 'vpn', 'wan', 'virt'];

/** Il tratto: pieno, punteggiato (via Internet: VPN e WAN), tratteggiato (Wi-Fi), a pallini (un servizio VPN). */
export const DASH = { solid: null, dotted: '1.5 4', dashed: '7 5', down: '6 5', brand: '0.01 6', virt: '3 3' };

/**
 * La piattaforma di un collegamento virtuale: quella del virtualizzatore a un capo (Proxmox,
 * VMware, Docker...), che da' al collegamento il suo colore e il suo logo. Senza, nessuna.
 */
export function virtOf(link, a, b) {
  if (link?.kind !== 'virt') return null;
  const host = a?.kind === 'hypervisor' ? a : b?.kind === 'hypervisor' ? b : null;
  const platform = host ? PLATFORM[host.platform] : null;
  return platform && platform.id !== 'other' ? platform : null;
}

/** Lo spessore del disegno: quello della velocita'; i pallini di un servizio VPN almeno 3, che il colore si veda. */
export const widthOf = (link, wire) => (wire.brand ? Math.max(3, strokeOf(link)) : strokeOf(link));

/** I capi del tratto: tondi per i punti e i pallini, dritti per il resto. */
export const capOf = (wire) => (wire.style === 'dotted' || wire.style === 'brand' ? 'round' : 'butt');

/**
 * Come si disegna un cavo: nel colore del suo tipo (rame, fibra, Wi-Fi, VPN, WAN), rosso
 * tratteggiato se un capo e' giu'. Un trunk (piu' VLAN) ha una seconda linea chiara sotto. style:
 * il tratto; dash: il tratto in numeri; color: il colore (variabile CSS).
 */
export function wireOf(link, stateA, stateB, tones, a = null, b = null) {
  const down = stateA === 'down' || stateB === 'down';
  const up = !down && (stateA === 'up' || stateB === 'up');
  const vlans = parseVlans(link.vlan);
  const trunk = vlans.all || vlans.ids.size > 1;
  const access = !trunk && vlans.ids.size === 1;
  const tone = access ? vlanTone(tones, [...vlans.ids][0]) : null;
  // il colore e' quello del tipo di cavo (rosso tratteggiato solo se un capo e' giu'); un
  // collegamento VPN che nomina il suo servizio ha il colore del logo. Le VLAN stanno sulle porte.
  const brand = vpnOf(link) ?? virtOf(link, a, b);
  const style = brand ? 'brand' : link.kind === 'vpn' || link.kind === 'wan' ? 'dotted' : link.kind === 'wifi' ? 'dashed' : link.kind === 'virt' ? 'virt' : 'solid';
  const color = down ? 'var(--vt-crit)' : brand ? brandColor(brand) : kindColor(link.kind);
  return { down, up, trunk: trunk && !brand, access: access && !brand, tone: brand ? null : tone, style, dash: down ? DASH.down : DASH[style], color, brand, kind: link.kind };
}

/** Il testo della velocita' accanto al cavo (per il Wi-Fi senza velocita', "Wi-Fi"). */
/**
 * La scritta del cavo: la velocita' (un aggregato dice quanti cavi: «2 × 10G»); un Wi-Fi dice la
 * rete e la banda («IOT · 5 GHz»), se le sa.
 */
export const speedText = (link) => {
  if (link.kind === 'wifi') {
    const named = [link.ssid, link.band ? `${link.band} GHz` : ''].filter(Boolean).join(' · ');
    return named || link.speed || 'Wi-Fi';
  }
  if ((link.lag ?? 1) > 1) return link.speed ? `${link.lag} × ${link.speed}` : L.T`${link.lag} cavi`;
  return link.speed || '';
};

/** I capi dei cavi fuori vista (dentro una bolla, nascosti): niente percorso, ma le loro prese restano accese. */
function hiddenEntries(map, shownLinks) {
  const nodes = new Map(map.nodes.map((node) => [node.id, node]));
  const zero = zeroBased(map);
  const out = [];
  for (const link of map.links) {
    if (shownLinks.has(link.id)) continue;
    const a = nodes.get(link.a);
    const b = nodes.get(link.b);
    if (!a || !b) continue;
    const ends = {};
    for (const [end, node, label] of [['a', a, link.pa], ['b', b, link.pb]]) {
      const named = physical(link) ? portOf(node, label, zero.get(node.id)) : null;
      const cell = named ? portCell(node, named.n, named.kind) : null;
      ends[end] = { port: cell ? { number: named.n, kind: named.kind, key: cell.key, cell } : null };
    }
    out.push({ link, a, b, route: { ends } });
  }
  return out;
}

/** Il punto dell'etichetta della velocita': un po' prima del capo di arrivo, accanto alla linea. */
export function tagPoint(points) {
  const end = points[points.length - 1];
  const prev = points[points.length - 2];
  const dx = Math.sign(end.x - prev.x);
  const dy = Math.sign(end.y - prev.y);
  return dy !== 0
    ? { x: end.x + 6, y: end.y - dy * 22 + 4, anchor: 'start' }
    : { x: end.x - dx * 26, y: end.y - 6, anchor: 'middle' };
}

/**
 * Il punto del traffico di un cavo: a meta' strada lungo il percorso, sopra un tratto orizzontale
 * o a destra di uno verticale (la velocita' sta in fondo, vicino all'arrivo).
 */
export function midPoint(points) {
  const lengths = [];
  let total = 0;
  for (let i = 0; i < points.length - 1; i++) {
    const length = Math.hypot(points[i + 1].x - points[i].x, points[i + 1].y - points[i].y);
    lengths.push(length);
    total += length;
  }
  let half = total / 2;
  for (let i = 0; i < lengths.length; i++) {
    if (half <= lengths[i] || i === lengths.length - 1) {
      const p = points[i];
      const q = points[i + 1];
      const t = lengths[i] ? Math.min(1, half / lengths[i]) : 0;
      const x = p.x + (q.x - p.x) * t;
      const y = p.y + (q.y - p.y) * t;
      return Math.abs(p.y - q.y) < 0.5 ? { x, y: y - 7, anchor: 'middle' } : { x: x + 7, y: y + 4, anchor: 'start' };
    }
    half -= lengths[i];
  }
  return { x: points[0].x, y: points[0].y - 7, anchor: 'middle' };
}

const pathOf = (points) => points.map((point, index) => `${index ? 'L' : 'M'}${point.x.toFixed(1)} ${point.y.toFixed(1)}`).join(' ');

export function zoneLabel(zone) {
  const parts = [];
  if (zone.cidr) parts.push(zone.cidr);
  if (zone.vlan) parts.push(`VLAN ${zone.vlan}`);
  return parts.join(' · ');
}

/** La linguetta di una zona: nome e rete, tagliati perche' stiano nella zona, e la sua larghezza. */
export function zoneHead(zone) {
  const name = fit(zone.name || L.T('Zona'), ZONE_FONT, Math.max(40, zone.w - 70));
  const nameWidth = Math.ceil(measure(name, ZONE_FONT));
  const label = zoneLabel(zone);
  const sub = label ? fit(label, ZONE_SUB_FONT, Math.max(0, zone.w - nameWidth - 84)) : '';
  const subWidth = sub && sub !== '…' ? Math.ceil(measure(sub, ZONE_SUB_FONT)) + 8 : 0;
  return { name, nameWidth, sub: subWidth ? sub : '', subWidth, width: 10 + nameWidth + subWidth + 10 };
}

/** Dove sta la linguetta di una zona (a cavallo del suo bordo di sopra), in coordinate della mappa. */
export const zoneHeadRect = (zone) => ({ x: zone.x + PAD_X, y: zone.y - TAB_RAISE, w: zoneHead(zone).width, h: TAB_H });

/**
 * I cavi da disegnare: la strada di ognuno (ad angolo retto, dalla presa della porta quando la
 * nomina), come disegnarlo e la velocita' da scriverci accanto. Lo usano lo schermo e
 * l'esportazione. kept: dove tenere le strade da un giro all'altro; con lo stesso nome (la mappa
 * non e' cambiata) e le stesse linguette non si ricercano: a ogni controllo cambiano solo gli
 * stati, cioe' i colori.
 */
export function linkLayout(map, quick = false, stateOf = () => 'none', kept = null, name = '') {
  const nodes = new Map(map.nodes.map((n) => [n.id, n]));
  const tabs = new Map(map.nodes.map((node) => [node.id, PAD_X + tabOf(node, stateOf(node)).width]));
  const key = kept ? `${name}|${[...tabs.values()].join()}` : '';
  const routes = kept && kept.key === key ? kept.routes : cableRoutes(map, { quick, tabEnd: (node) => tabs.get(node.id) });
  if (kept) Object.assign(kept, { key, routes });
  const tones = vlanTones(map);
  const entries = [];
  for (const link of map.links) {
    const a = nodes.get(link.a);
    const b = nodes.get(link.b);
    if (!a || !b) continue;
    const route = routes.get(link.id) ?? null;
    const points = route?.points ?? null;
    const speed = speedText(link);
    const wire = wireOf(link, stateOf(a), stateOf(b), tones, a, b);
    entries.push({
      link,
      a,
      b,
      route,
      points,
      wire,
      speed,
      tag: points && speed ? tagPoint(points) : null,
      // il logo del servizio VPN, sul tratto che entra nell'apparato d'arrivo
      badge: points && wire.brand ? badgePoint(points) : null,
      title: cableTitle(link, a, b),
    });
  }
  return entries;
}

/** Il cavo in una riga, per il cartellino che compare col mouse sopra. */
function cableTitle(link, a, b) {
  const end = (node, port) => `${node.name || L.T('apparato')}${port ? ` ${port}` : ''}`;
  const parts = [`${end(a, link.pa)} → ${end(b, link.pb)}`];
  const brand = vpnOf(link);
  if (brand) parts.push(brand.label);
  if (link.speed) parts.push(link.speed);
  if (link.vlan) parts.push(`VLAN ${link.vlan}`);
  return parts.join(' · ');
}

/**
 * Le porte usate di ogni apparato, presa per presa ('rj45:12', 'cage:1'): il cavo, le VLAN
 * (una sola: non taggata, il trattino alto; piu' d'una: taggate, i trattini bassi), il nome di
 * chi c'e' dall'altra parte (la didascalia), lo stato del collegamento (il LED).
 */
export function usedPorts(entries, stateOf = () => 'none', tones = new Map()) {
  const used = new Map();
  for (const entry of entries) {
    for (const [end, node, other] of [['a', entry.a, entry.b], ['b', entry.b, entry.a]]) {
      const port = entry.route?.ends[end].port;
      if (!port) continue;
      if (!used.has(node.id)) used.set(node.id, new Map());
      const label = end === 'a' ? entry.link.pa : entry.link.pb;
      const vlans = parseVlans(entry.link.vlan);
      const ids = [...vlans.ids].sort((x, y) => x - y);
      const mine = stateOf(node);
      const theirs = stateOf(other);
      const link = mine === 'down' || theirs === 'down' ? 'down' : mine === 'up' || theirs === 'up' ? 'up' : 'off';
      used.get(node.id).set(port.key, {
        untagged: ids.length === 1 && !vlans.all ? vlanTone(tones, ids[0]) : null,
        tagged: ids.length > 1 ? ids.slice(0, 4).map((id) => vlanTone(tones, id)) : vlans.all ? ['Gray'] : [],
        caption: other.name || KIND[other.kind]?.label || '',
        link,
        // per il riquadro della porta col mouse sopra
        label,
        other: other.name || KIND[other.kind]?.label || '',
        otherKind: other.kind,
        otherPort: end === 'a' ? entry.link.pb : entry.link.pa,
        speed: entry.link.speed,
        // la velocita' di un cavo automatico la dice la porta, non chi l'ha scritta
        auto: entry.link.auto === true,
        vlans: { untagged: ids.length === 1 && !vlans.all ? ids[0] : null, tagged: ids.length > 1 ? ids : [], all: vlans.all },
        // il cavo in una riga; title aggiunge lo stato dei due capi (quando la porta non e' letta via SNMP)
        about: `${label} → ${other.name || L.T('apparato')}${entry.link.speed ? ` · ${entry.link.speed}` : ''}${entry.link.vlan ? ` · VLAN ${entry.link.vlan}` : ''}`,
        title: `${label} → ${other.name || L.T('apparato')}${entry.link.speed ? ` · ${entry.link.speed}` : ''}${entry.link.vlan ? ` · VLAN ${entry.link.vlan}` : ''}${link === 'up' ? ' · UP' : link === 'down' ? ' · DOWN' : ''}`,
      });
    }
  }
  return used;
}

// ------------------------------------------------------------------ la scheda

/** La linguetta: un rettangolo con gli angoli di sopra arrotondati; i lati scendono fino al bordo del corpo. */
function tabPaths(width) {
  const x0 = PAD_X + 0.5;
  const x1 = PAD_X + width - 0.5;
  const r = 7;
  const fill = `M${x0} ${TAB_H} V${r} Q${x0} 0.5 ${x0 + r} 0.5 H${x1 - r} Q${x1} 0.5 ${x1} ${r} V${TAB_H} Z`;
  const edge = `M${x0} ${TAB_RAISE + 1} V${r} Q${x0} 0.5 ${x0 + r} 0.5 H${x1 - r} Q${x1} 0.5 ${x1} ${r} V${TAB_RAISE + 1}`;
  return { fill, edge };
}

/** Il bordo colorato di sopra del corpo (3 px, segue gli angoli arrotondati). */
function topBar(w, r) {
  const y = TAB_RAISE + 1.5;
  return `M1.5 ${y + r - 1.5} Q1.5 ${y} ${r} ${y} H${w - r} Q${w - 1.5} ${y} ${w - 1.5} ${y + r - 1.5}`;
}

/**
 * Una presa: RJ45 (apertura, contatti, LED) o gabbia SFP, nella sua cella, come in Vantage. live:
 * lo stato letto via SNMP (snmp.js liveJacks), se c'e'. Il primo LED e' il collegamento: verde
 * acceso; rosso spento con un cavo sulla mappa; grigio spento senza cavo, disattivato o senza
 * modulo. Il secondo dice i guai (snmp.js portProblems) e lampeggia: rosso con errori nuovi, PoE
 * in errore o Spanning Tree rotto; arancione in half duplex, lenta (una porta Gigabit ferma a 100
 * Mbit/s), con tanti pacchetti scartati o caduta e tornata dalla lettura di prima. Una porta
 * disattivata da chi gestisce l'apparato e' sbiadita e barrata. Senza lettura il LED viene dallo
 * stato (ping) dei due apparati del cavo.
 */
function jackMarkup(jack, used, flags, titles = false, live = null) {
  const state = live?.state ?? '';
  const disabled = state === 'disabled';
  const stroke = disabled ? 'var(--vt-port-off)' : used ? (used.untagged ? toneVar(used.untagged) : 'var(--vt-muted)') : state === 'up' ? 'var(--vt-muted)' : 'var(--vt-port-off)';
  const down = state ? state === 'down' && !!used : used?.link === 'down';
  const linkLed = state
    ? (state === 'up' ? 'var(--vt-ok)' : down ? 'var(--vt-crit)' : 'var(--vt-port-off)')
    : used?.link === 'up' ? 'var(--vt-ok)' : used?.link === 'down' ? 'var(--vt-crit)' : 'var(--vt-port-off)';
  // la seconda spia: rossa per un guaio, arancione per una cosa da guardare; lampeggiano (map.css)
  const alertLed = live?.alert === 'crit' ? 'var(--vt-crit)' : live?.alert === 'warn' ? 'var(--vt-port-warn)' : 'var(--vt-port-off)';
  const alertClass = live?.alert ? `dm-jack-alert ${live.alert}` : 'dm-jack-alert';
  const parts = [];
  if (flags.numbers) {
    parts.push(`<text x="${r1(jack.w / 2)}" y="${r1(jack.numberY + 8.5)}" text-anchor="middle" font-size="9" fill="var(--vt-muted)">${jack.n}</text>`);
  }
  const [vw, vh] = jack.kind === 'cage' ? [34, 18] : [26, 22];
  const sx = jack.jackW / vw;
  const sy = jack.jackH / vh;
  const turn = jack.flip ? ` transform="rotate(180 ${vw / 2} ${vh / 2})"` : '';
  let inner;
  if (jack.kind === 'cage') {
    inner = `<rect x="4" y="5" width="${vw - 8}" height="8" fill="${OPENING}"/><rect x="4" y="2.5" width="${vw - 8}" height="1.2" fill="var(--vt-port-off)"/>`
      + `<circle class="dm-jack-led" cx="${vw - 3.5}" cy="${vh - 3}" r="1.3" fill="${linkLed}"/><circle class="${alertClass}" cx="3.5" cy="${vh - 3}" r="1.3" fill="${alertLed}"/>`;
  } else {
    const pins = Array.from({ length: 8 }, (_, i) => `<rect x="${r1(6.6 + i * 1.65)}" y="4.6" width="0.9" height="3" fill="${GOLD}"/>`).join('');
    inner = `<path d="M5 4 H21 V14 H17 V18 H9 V14 H5 Z" fill="${OPENING}"/>${pins}`
      + `<rect class="dm-jack-led" x="2" y="17" width="3.5" height="2.2" rx=".5" fill="${linkLed}"/><rect class="${alertClass}" x="20.5" y="17" width="3.5" height="2.2" rx=".5" fill="${alertLed}"/>`;
  }
  // disattivata: sbiadita, col bordo tratteggiato e una barra sopra
  parts.push(`<g transform="translate(${r1(jack.jackX)} ${r1(jack.jackY)}) scale(${r1(sx * 1000) / 1000} ${r1(sy * 1000) / 1000})"${disabled ? ' opacity="0.55"' : ''}>`
    + `<rect x="0.75" y="0.75" width="${vw - 1.5}" height="${vh - 1.5}" rx="2" fill="var(--vt-chip)" stroke="${stroke}" stroke-width="1.5"${disabled ? ' stroke-dasharray="2.5 2"' : ''}/>`
    + `<g${turn}>${inner}</g>`
    + (disabled ? `<path class="dm-jack-bar" d="M3 ${vh - 3} L${vw - 3} 3" stroke="var(--vt-muted)" stroke-width="1.6" stroke-linecap="round"/>` : '')
    + '</g>');
  if (used) {
    const bars = [...(used.untagged ? [{ tone: used.untagged, h: 7 }] : []), ...used.tagged.map((tone) => ({ tone, h: 4 }))];
    const total = bars.length * 4 + Math.max(0, bars.length - 1);
    let bx = jack.w / 2 - total / 2;
    for (const bar of bars) {
      parts.push(`<rect x="${r1(bx)}" y="${r1(jack.barsY + 8 - bar.h)}" width="4" height="${bar.h}" fill="${toneVar(bar.tone)}"/>`);
      bx += 5;
    }
    if (flags.captions && used.caption) {
      parts.push(`<text x="${r1(jack.w / 2)}" y="${r1(jack.captionY + 8.5)}" text-anchor="middle" font-size="8.5" fill="var(--vt-muted)">${esc(fit(used.caption, CAPTION_FONT, jack.w))}</text>`);
    }
  }
  const head = `${jack.kind === 'cage' ? 'SFP' : L.T('Porta')} ${jack.n}`;
  const title = used
    ? `${head}: ${live?.text ? `${used.about} · ${live.text}` : used.title}`
    : `${head}: ${live?.text ? L.T`libera sulla mappa · ${live.text}` : L.T('libera')}`;
  const classes = ['dm-jack', used ? 'used' : '', down ? 'down' : '', state ? `st-${state}` : '', live?.errors ? 'errors' : '', live?.half ? 'half' : '', live?.level ? `issue-${live.level}` : ''].filter(Boolean).join(' ');
  return `<g class="${classes}" data-port="${jack.n}" data-kind="${jack.kind}" transform="translate(${r1(jack.x)} ${r1(jack.y)})">${titles ? `<title>${esc(title)}</title>` : ''}`
    + `<rect width="${r1(jack.w)}" height="${r1(jack.h)}" fill="transparent"/>${parts.join('')}</g>`;
}

/**
 * Il disegno di un apparato in coordinate sue: la scheda di Vantage (linguetta, bordo colorato,
 * icona, modello, indirizzo, riga dei valori, pannello frontale) o la nuvola per Internet. I
 * colori sono variabili CSS: l'esportazione li sostituisce coi colori veri.
 */
export function cardMarkup(node, state, host, ports, { titles = false, warn = null, storage = null, power = null, vendor = null, live = null } = {}) {
  const size = sizeOf(node);
  const { w, h } = size;
  const down = state === 'down';
  const linked = !!node.host;
  const color = colorOf(node);
  const icon = kindIcons[node.kind] ?? kindIcons.other;

  if (node.kind === 'internet') {
    const name = fit(node.name || L.T('Internet'), CLOUD_FONT, w * 0.6);
    const sub = fit([node.isp, node.host].filter(Boolean).join(' · '), `11px ${FONT}`, w * 0.62);
    const speed = node.down || node.up ? `↓ ${node.down ? `${node.down}` : '?'}  ↑ ${node.up ? `${node.up}` : '?'} Mbit/s` : '';
    const lines = [sub, speed].filter(Boolean);
    const nameY = r1(h * 0.5 + 4 - lines.length * 7);
    const sx = r1((w / 210) * 1000) / 1000;
    const sy = r1((h / 110) * 1000) / 1000;
    return `<path class="dm-node-ring" d="${CLOUD}" transform="translate(-6 -5) scale(${r1(((w + 12) / 210) * 1000) / 1000} ${r1(((h + 10) / 110) * 1000) / 1000})" fill="none" stroke="transparent" stroke-width="3" vector-effect="non-scaling-stroke"/>`
      // il contorno nel colore di Internet (rosso se la linea non risponde, tratteggiato senza indirizzo)
      + `<path class="dm-node-card dm-node-cloud" d="${CLOUD}" transform="scale(${sx} ${sy})" fill="var(--vt-panel)" stroke="${down ? 'var(--vt-crit)' : color}" stroke-width="1.8" vector-effect="non-scaling-stroke"${linked ? '' : ' stroke-dasharray="5 4"'}/>`
      + `<text class="dm-node-title" x="${w / 2}" y="${nameY}" text-anchor="middle" font-size="17" font-weight="700" fill="${down ? 'var(--vt-crit-text)' : 'var(--vt-ink)'}">${esc(name)}</text>`
      + (sub ? `<text class="dm-node-ip" x="${w / 2}" y="${r1(nameY + 16)}" text-anchor="middle" font-size="11" fill="var(--vt-muted)">${esc(sub)}</text>` : '')
      + (speed ? `<text class="dm-node-speed" x="${w / 2}" y="${r1(nameY + (sub ? 31 : 16))}" text-anchor="middle" font-size="11" font-weight="700" fill="var(--vt-ink)">${esc(speed)}</text>` : '');
  }

  const box = panelBox(node);
  const radius = box ? 8 : 10;
  const tab = tabOf(node, state);
  const lines = cardLines(node, host, state, ports, storage, power, vendor);
  const paths = tabPaths(tab.width);
  const top = TAB_RAISE + CONTENT_TOP;
  const textX = PAD_X + ICON + 10;
  const out = [
    `<rect class="dm-node-ring" x="-4" y="${TAB_RAISE - 4}" width="${w + 8}" height="${h - TAB_RAISE + 8}" rx="${radius + 4}" fill="none" stroke="transparent" stroke-width="3"/>`,
    // il blocco nel colore del suo tipo (rosso solo se e' giu'); tratteggiato se non ha un indirizzo
    `<rect class="dm-node-card" x="0.5" y="${TAB_RAISE + 0.5}" width="${w - 1}" height="${h - TAB_RAISE - 1}" rx="${radius}" fill="${box ? 'url(#dm-face)' : 'var(--vt-panel)'}" stroke="${down ? 'var(--vt-crit)' : edgeOf(node)}" stroke-width="1.2"${linked ? '' : ' stroke-dasharray="5 4"'}/>`,
    `<path class="dm-node-bar" d="${topBar(w, radius)}" fill="none" stroke="${down ? 'var(--vt-crit)' : color}" stroke-width="3"/>`,
    `<path class="dm-node-tab" d="${paths.fill}" fill="${box ? 'var(--vt-chip)' : 'var(--vt-panel)'}"/>`,
    `<path class="dm-node-tab-edge" d="${paths.edge}" fill="none" stroke="${down ? 'var(--vt-crit)' : edgeOf(node)}" stroke-width="1.2"/>`,
    `<text class="dm-node-tabname" x="${PAD_X + 10}" y="15.5" font-size="14" font-weight="700" fill="${down ? 'var(--vt-crit-text)' : 'var(--vt-ink)'}">${esc(tab.name)}`
      + (tab.role ? `<tspan dx="6" font-size="12" font-weight="400" fill="var(--vt-muted)">${esc(tab.role)}</tspan>` : '')
      + (tab.status ? `<tspan class="dm-node-status" dx="6" font-size="11" font-weight="700" fill="${down ? 'var(--vt-crit-text)' : 'var(--vt-ok-text)'}">${tab.status}</tspan>` : '')
      + '</text>',
    // la tessera e l'icona come nella libreria, con o senza indirizzo
    `<rect class="dm-node-tile" x="${PAD_X}" y="${top}" width="${ICON}" height="${ICON}" rx="8" fill="${softOf(node)}"/>`,
  ];
  // un virtualizzatore con la sua piattaforma mostra il logo di lei (Proxmox, VMware, Docker...)
  const platform = node.kind === 'hypervisor' ? PLATFORM[node.platform] : null;
  if (platform) out.push(`<g class="dm-node-logo">${brandMarkup(platform, PAD_X + 6, top + 6, ICON - 12)}</g>`);
  else out.push(`<path class="dm-node-icon" transform="translate(${PAD_X + 5} ${top + 5})" d="${icon}" fill="none" stroke="${color}" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>`);
  // il sistema operativo: un distintivo col suo logo sull'angolo della tessera
  const os = OS_KINDS.has(node.kind) ? OS[node.os] : null;
  if (os) {
    const cx = PAD_X + ICON - 2;
    const cy = top + ICON - 2;
    out.push(`<g class="dm-node-os"><title>${esc(os.label)}</title><circle cx="${cx}" cy="${cy}" r="9.5" fill="var(--vt-panel)" stroke="var(--vt-line)" stroke-width="1"/>${brandMarkup(os, cx - 6.5, cy - 6.5, 13)}</g>`);
  }
  // esposto su Internet: un globo arancio sull'angolo in alto della tessera; le porte e
  // l'indirizzo pubblico nel suggerimento
  if (node.exposed) out.push(exposedMarkup(node, PAD_X + ICON - 2, top + 2));
  // i segni sul bordo di sopra, a destra: gli avvisi (giallo o rosso) e la nota (si leggono col mouse sopra)
  out.push(marksMarkup(node, w, warn));
  const second = lines.address;
  const firstY = second ? top + 14 : top + 21;
  // la marca: il suo logo prima del modello
  const logo = lines.vendor ? logoSize(lines.vendor).w + LOGO_GAP : 0;
  if (lines.vendor) out.push(vendorMarkup(lines.vendor, textX, firstY));
  out.push(`<text class="dm-node-title" x="${r1(textX + logo)}" y="${firstY}" font-size="13" font-weight="700" fill="${down ? 'var(--vt-crit-text)' : 'var(--vt-ink)'}">${esc(lines.title)}</text>`);
  if (second) out.push(`<text class="dm-node-ip" x="${textX}" y="${firstY + 16}" font-size="11" font-family="${esc(MONO)}" fill="var(--vt-out)">${esc(second)}</text>`);
  const figureY = top + ICON + 10 + 12;
  if (Array.isArray(lines.figure)) {
    const spans = lines.figure.map((pair, i) => `${i ? '<tspan fill="var(--vt-muted)"> · </tspan>' : ''}<tspan fill="var(--vt-muted)">${esc(pair.label)}</tspan><tspan font-weight="700" fill="${color}">${esc(pair.value)}</tspan>`).join('');
    out.push(`<text class="dm-node-info" x="${PAD_X}" y="${figureY}" font-size="12">${spans}</text>`);
  } else if (lines.figure?.text) {
    out.push(`<text class="dm-node-info" x="${PAD_X}" y="${figureY}" font-size="12" fill="${lines.figure.tone}">${esc(fit(lines.figure.text, FIGURE_FONT, (box ? TEXT_W : w) - 2 * PAD_X))}</text>`);
  }
  if (box) {
    out.push(`<rect class="dm-panel" x="${box.x + 0.5}" y="${box.y + 0.5}" width="${box.w - 1}" height="${box.h - 1}" rx="6" fill="var(--vt-inset)" stroke="var(--vt-line)" stroke-width="1"/>`);
    out.push(`<g class="dm-jacks" transform="translate(${box.ox} ${box.oy})">${box.panel.jacks.map((jack) => jackMarkup(jack, ports?.get(jack.key), box.panel.flags, titles, live?.get(jack.key) ?? null)).join('')}</g>`);
    if (box.panel.bays.length) {
      const known = !!storage?.disks?.length;
      const disks = new Map((storage?.disks ?? []).map((disk) => [disk.slot, disk]));
      out.push(`<g class="dm-bays" transform="translate(${box.ox} ${box.oy})">${box.panel.bays.map((bay) => bayMarkup(bay, disks.get(bay.n) ?? null, known, titles)).join('')}</g>`);
    }
    if (box.panel.battery) out.push(`<g transform="translate(${box.ox} ${box.oy})">${batteryMarkup(box.panel.battery, power)}</g>`);
  }
  return out.join('');
}

/** I segni sul bordo di sopra della scheda, da destra: gli avvisi e la nota, che si leggono col mouse sopra. */
function marksMarkup(node, w, warn) {
  const out = [];
  let x = w - 18;
  if (warn) {
    out.push(warnMarkup(warn, x, TAB_RAISE, 9.5));
    x -= 22;
  }
  if (node.notes) {
    const note = node.notes.length > 280 ? `${node.notes.slice(0, 279)}…` : node.notes;
    out.push(`<g class="dm-node-note" transform="translate(${x} ${TAB_RAISE})"><title>${esc(note)}</title>`
      + '<circle r="9" fill="var(--vt-panel)" stroke="var(--vt-line)" stroke-width="1"/>'
      + `<path transform="translate(-5.5 -5.5) scale(0.6875)" d="${uiIcons.note}" fill="none" stroke="var(--vt-muted)" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></g>`);
    x -= 22;
  }
  return out.join('');
}

/** Il segno degli avvisi: un tondo giallo o rosso col punto esclamativo, o quanti sono se piu' d'uno. */
export function warnMarkup(warn, x, y, r) {
  const said = warn.count === 1 ? warn.text : L.T`${warn.count} avvisi:\n${warn.text}`;
  return `<g class="dm-node-warn ${warn.level}" transform="translate(${r1(x)} ${r1(y)})"><title>${esc(said)}</title>`
    + `<circle r="${r}" fill="${warn.level === 'red' ? 'var(--vt-crit)' : 'var(--vt-warn)'}" stroke="var(--vt-panel)" stroke-width="1.5"/>`
    + `<text y="${r1(r * 0.42)}" text-anchor="middle" font-size="${r1(r * 1.25)}" font-weight="800" fill="${warn.level === 'red' ? 'var(--vt-crit-on)' : 'var(--vt-warn-on)'}">${warn.count === 1 ? '!' : warn.count > 9 ? '9+' : warn.count}</text></g>`;
}

/**
 * La bolla di un apparato compresso: quanti apparati ha sotto, quanti attivi e quanti spenti, e
 * il tratto che la lega a lui. Un clic la riapre. warn: il segno degli avvisi di chi sta dentro.
 */
export function bubbleMarkup(bubble, orient = 'down', warn = null) {
  const { node, x, y, w, h, count, up, down } = bubble;
  const size = sizeOf(node);
  const from = orient === 'right' ? { x: node.x + size.w, y: node.y + size.h / 2 } : { x: node.x + size.w / 2, y: node.y + size.h };
  const to = orient === 'right' ? { x, y: y + h / 2 } : { x: x + w / 2, y };
  const label = count === 1 ? L.T('1 apparato') : L.T`${count} apparati`;
  const states = [
    up ? `<tspan fill="var(--vt-ok-text)">${up === 1 ? L.T('1 attivo') : L.T`${up} attivi`}</tspan>` : '',
    down ? `<tspan fill="var(--vt-crit-text)">${down === 1 ? L.T('1 spento') : L.T`${down} spenti`}</tspan>` : '',
  ].filter(Boolean).join('<tspan fill="var(--vt-muted)"> · </tspan>');
  const tx = x + 16;
  return L.T`<title>Apri: ${esc(label)} sotto ${esc(node.name || L.T('questo apparato'))}</title>`
    + `<path class="dm-bubble-wire" d="M${r1(from.x)} ${r1(from.y)} L${r1(to.x)} ${r1(to.y)}" fill="none" stroke="var(--vt-line)" stroke-width="1.5" stroke-dasharray="4 3"/>`
    + `<rect class="dm-bubble-body" x="${x}" y="${y}" width="${w}" height="${h}" rx="${h / 2}" fill="var(--vt-panel)" stroke="var(--vt-line)" stroke-width="1.2"/>`
    + `<text x="${tx}" y="${states ? y + 17 : y + h / 2 + 4.5}" font-size="12.5" font-weight="700" fill="var(--vt-ink)">${esc(label)}</text>`
    + (states ? `<text x="${tx}" y="${y + 31}" font-size="10.5">${states}</text>` : '')
    + `<g class="dm-bubble-open" transform="translate(${x + w - 22} ${y + h / 2})"><circle r="9" fill="var(--vt-chip)"/><path d="M-4 0 H4 M0 -4 V4" stroke="var(--vt-ink)" stroke-width="1.6" stroke-linecap="round"/></g>`
    + (warn ? warnMarkup(warn, x + w - 6, y + 2, 7.5) : '');
}

/** Il segno di un apparato esposto su Internet: il globo bianco su un cerchio arancio. */
export function exposedMarkup(node, cx, cy, r = 8.5) {
  const said = [L.T('Esposto su Internet'), node.expose ? L.T`porte ${node.expose}` : '', node.url].filter(Boolean).join(' · ');
  const k = r1(((r * 1.3) / 16) * 1000) / 1000;
  return `<g class="dm-node-exposed"><title>${esc(said)}</title>`
    + `<circle cx="${cx}" cy="${cy}" r="${r}" fill="var(--c-Orange)" stroke="var(--vt-panel)" stroke-width="1.5"/>`
    + `<path transform="translate(${r1(cx - 8 * k)} ${r1(cy - 8 * k)}) scale(${k})" d="${uiIcons.network}" fill="none" stroke="#fff" stroke-width="${r1((1.1 / k) * 100) / 100}" stroke-linecap="round" stroke-linejoin="round"/></g>`;
}

/** I pallini da cui si tira un cavo, a meta' di ogni lato del corpo. */
export function handlesMarkup(node) {
  const size = sizeOf(node);
  const top = node.kind === 'internet' ? 8 : TAB_RAISE;
  const bottom = node.kind === 'internet' ? size.h - 8 : size.h;
  const middle = (top + bottom) / 2;
  return [['t', size.w / 2, top], ['r', size.w, middle], ['b', size.w / 2, bottom], ['l', 0, middle]]
    .map(([side, x, y]) => `<circle class="dm-handle" data-part="handle" data-side="${side}" cx="${x}" cy="${y}" r="5"/>`).join('');
}

/** Il gradiente delle placche (switch, router, firewall): come le placche metalliche di Vantage. */
export const DEFS = '<defs><linearGradient id="dm-face" x1="0" y1="0" x2="0" y2="1">'
  + '<stop offset="0" stop-color="var(--vt-chip)"/><stop offset="0.55" stop-color="var(--vt-panel)"/><stop offset="1" stop-color="var(--vt-inset)"/>'
  + '</linearGradient></defs>';

const toneVars = (tone) => `--tone: var(--c-${tone}); --tone-soft: var(--t-${tone}-soft); --tone-border: var(--t-${tone}-border); --tone-zone: var(--t-${tone}-zone)`;

export class Scene {
  constructor(host, store) {
    this.host = host;
    this.store = store;
    this.view = { x: 0, y: 0, k: 1 };
    this.filter = { text: '', vlan: null, person: null };
    this.els = { nodes: new Map(), links: new Map(), labels: new Map(), zones: new Map(), heads: new Map(), bubbles: new Map() };
    // cosa si vede (fold.js): chi e' compresso lo dice main (le scelte di chi guarda); i nascosti
    // si vedono, sbiaditi, solo quando si chiede
    this.folds = null;
    this.showHidden = false;
    this.seen = null;
    this.frame = 0;
    // durante un trascinamento le etichette si sistemano alla buona, a fine gesto per bene
    this.quick = false;
    /** Come sono tesi i cavi sullo schermo (string): da li' passano alla strada nuova. */
    this.strung = new Map();
    this.listeners = new Set();
    this.pulse = new Set();
    // i cavi nuovi si tracciano da un capo all'altro, ma solo sulla mappa gia' aperta (non
    // all'apertura, non passando a un'altra mappa): drawnFor e' la mappa dell'ultimo disegno
    this.drawnFor = null;
    // lo stato di ogni apparato all'ultimo disegno: un cambio vero (acceso <-> spento) accende
    // per un attimo un anello del colore nuovo
    this.states = new Map();
    this.statesFor = null;
    this.flashing = new Map();

    this.svg = s('svg', { class: 'dm-svg', role: 'img', 'aria-label': L.T('Mappa della rete'), 'font-family': FONT });
    this.svg.innerHTML = DEFS;
    this.world = s('g', { class: 'dm-world' });
    this.layers = {
      zones: s('g', { class: 'dm-zones' }),
      links: s('g', { class: 'dm-links' }),
      heads: s('g', { class: 'dm-heads' }),
      labels: s('g', { class: 'dm-labels' }),
      bends: s('g', { class: 'dm-bends' }),
      nodes: s('g', { class: 'dm-nodes' }),
      bubbles: s('g', { class: 'dm-bubbles' }),
      over: s('g', { class: 'dm-over' }),
    };
    this.world.append(this.layers.zones, this.layers.links, this.layers.heads, this.layers.labels, this.layers.nodes, this.layers.bubbles, this.layers.bends, this.layers.over);
    this.svg.append(this.world);
    host.append(this.svg);
  }

  // ------------------------------------------------------------------ vista

  get size() {
    const rect = this.host.getBoundingClientRect();
    return { w: rect.width, h: rect.height, left: rect.left, top: rect.top };
  }

  /** Da coordinate dello schermo (clientX/Y) a coordinate della mappa. */
  toWorld(clientX, clientY) {
    const { left, top } = this.size;
    return { x: (clientX - left - this.view.x) / this.view.k, y: (clientY - top - this.view.y) / this.view.k };
  }

  toScreen(x, y) {
    const { left, top } = this.size;
    return { x: left + this.view.x + x * this.view.k, y: top + this.view.y + y * this.view.k };
  }

  setView(x, y, k) {
    this.view = { x, y, k: Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, k)) };
    this.applyView();
  }

  applyView() {
    const { x, y, k } = this.view;
    attr(this.world, 'transform', `translate(${x.toFixed(2)} ${y.toFixed(2)}) scale(${k.toFixed(4)})`);
    // la griglia di puntini segue la mappa; da lontano i puntini si diradano
    const step = 16 * k * (k < 0.5 ? 4 : 1);
    this.host.style.backgroundSize = `${step}px ${step}px`;
    this.host.style.backgroundPosition = `${x}px ${y}px`;
    toggleClass(this.svg, 'lod-far', k < 0.5);
    toggleClass(this.svg, 'lod-tiny', k < 0.3);
    // le maniglie dei tratti restano della stessa misura sullo schermo a ogni zoom
    this.layers.bends.style.setProperty('--inv', (1 / k).toFixed(4));
    this.renderBends();
    for (const listener of this.listeners) listener(this.view);
  }

  onView(listener) {
    this.listeners.add(listener);
  }

  /** Zoom attorno a un punto dello schermo. */
  zoomAt(clientX, clientY, factor) {
    const { left, top } = this.size;
    const k = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, this.view.k * factor));
    const px = clientX - left;
    const py = clientY - top;
    const x = px - (px - this.view.x) * (k / this.view.k);
    const y = py - (py - this.view.y) * (k / this.view.k);
    this.setView(x, y, k);
  }

  /** La vista che va a (x, y, k) in 420 ms, come uno scroll guidato. */
  animateTo(x, y, k, ms = 420) {
    const from = { ...this.view };
    tween(this, 'view', 0, 1, ms, (t) => {
      // lo zoom si interpola in scala logaritmica: il movimento sembra uniforme
      const kt = Math.exp(Math.log(from.k) + (Math.log(k) - Math.log(from.k)) * t);
      this.setView(from.x + (x - from.x) * t, from.y + (y - from.y) * t, kt);
    }, null, Curves.quintOut);
  }

  /** Inquadra il riquadro dato (in coordinate della mappa), con un margine. */
  /** right: pixel a destra occupati da altro (i riquadri della vista): la mappa sta nel resto. */
  frameRect(rect, { animate = true, maxZoom = 1.15, pad = 56, right = 0 } = {}) {
    const { w, h } = this.size;
    if (!rect || w < 10 || h < 10) return;
    const room = w - right > 420 ? right : 0;
    const k = Math.min(maxZoom, Math.max(MIN_ZOOM, Math.min((w - room - pad * 2) / Math.max(rect.w, 1), (h - pad * 2) / Math.max(rect.h, 1))));
    const x = (w - room) / 2 - (rect.x + rect.w / 2) * k;
    const y = h / 2 - (rect.y + rect.h / 2) * k;
    if (animate) this.animateTo(x, y, k);
    else this.setView(x, y, k);
  }

  /** Porta un punto della mappa al centro, senza cambiare zoom. */
  centerOn(point, animate = true) {
    const { w, h } = this.size;
    const k = this.view.k;
    const x = w / 2 - point.x * k;
    const y = h / 2 - point.y * k;
    if (animate) this.animateTo(x, y, k);
    else this.setView(x, y, k);
  }

  /** Il centro dello schermo in coordinate della mappa. */
  middle() {
    const { w, h, left, top } = this.size;
    return this.toWorld(left + w / 2, top + h / 2);
  }

  // ------------------------------------------------------------------ disegno

  invalidate() {
    if (this.frame) return;
    this.frame = requestAnimationFrame(() => {
      this.frame = 0;
      this.render();
    });
  }

  render() {
    const map = this.store.map;
    const seen = this.visible();
    const lit = this.litSet(map);
    this.renderZones(map, lit);
    this.renderLinks(seen.shown, lit, map);
    this.renderNodes(seen.shown, lit);
    this.renderBubbles(seen.bubbles, map.orient);
  }

  /**
   * Cosa si vede adesso (fold.js): la mappa senza chi sta nelle bolle e senza i nascosti, le
   * bolle, i nascosti mostrati sbiaditi. Si rifa' solo quando cambia la mappa, lo stato degli host,
   * una bolla o la scelta di vedere i nascosti.
   */
  visible() {
    const map = this.store.map;
    const key = `${this.store.revision}:${this.store.hostsRevision ?? 0}:${map.id}:${this.folds?.version ?? 0}:${this.showHidden ? 1 : 0}`;
    if (this.seen?.key !== key) {
      const folds = this.folds ?? { isFolded: () => false };
      this.seen = { key, ...visibility(map, folds, { showHidden: this.showHidden, stateOf: (node) => this.store.stateOf(node) }) };
    }
    return this.seen;
  }

  /**
   * Gli avvisi delle schede (warnings.js), apparato per apparato: si rifanno quando cambia la
   * mappa, lo stato degli host o il giorno (i certificati scadono anche a mappa ferma).
   */
  warnings() {
    const map = this.store.map;
    const today = new Date();
    const key = `${this.store.revision}:${this.store.hostsRevision ?? 0}:${this.store.snmpRevision ?? 0}:${map.id}:${today.toDateString()}`;
    if (this.warned?.key !== key) {
      this.warned = {
        key,
        byNode: warningsOf(map, {
          hostOf: (node) => this.store.hostOf(node),
          stateOf: (node) => this.store.stateOf(node),
          hosts: this.store.hosts,
          today,
          tree: this.visible().tree,
          reportOf: (node) => this.store.snmpOf?.(node) ?? null,
        }),
      };
    }
    return this.warned.byNode;
  }

  /**
   * Il traffico dei cavi (snmp.js), cavo per cavo: si rifa' quando cambia la mappa, gli host o
   * arriva una lettura SNMP.
   */
  traffic() {
    const map = this.store.map;
    const key = `${this.store.revision}:${this.store.hostsRevision ?? 0}:${this.store.snmpRevision ?? 0}:${map.id}`;
    if (this.trafficked?.key !== key) {
      this.trafficked = {
        key,
        byLink: trafficOf(map, {
          reportOf: (node) => this.store.snmpOf?.(node) ?? null,
          hostOf: (node) => this.store.hostOf(node),
          tree: this.visible().tree,
        }),
      };
    }
    return this.trafficked.byLink;
  }

  /** L'apparato e' sulla mappa adesso (non dentro una bolla, non nascosto)? */
  isShown(id) {
    return this.visible().ids.has(id);
  }

  /** Le bolle degli apparati compressi: un clic le riapre (interact.js). */
  renderBubbles(bubbles, orient) {
    const keep = new Set();
    for (const bubble of bubbles) {
      keep.add(bubble.id);
      let g = this.els.bubbles.get(bubble.id);
      if (!g) {
        g = s('g', { class: 'dm-bubble', 'data-type': 'bubble', 'data-id': bubble.id });
        this.els.bubbles.set(bubble.id, g);
        this.layers.bubbles.append(g);
      }
      // gli avvisi di chi sta nella bolla, tutti insieme
      const warned = this.warnings();
      const inside = under(this.visible().tree, bubble.id).filter((id) => !this.visible().hidden.has(id) || this.showHidden);
      const warn = markOf(inside.flatMap((id) => warned.get(id) ?? []));
      const sig = JSON.stringify([bubble.x, bubble.y, bubble.count, bubble.up, bubble.down, bubble.node.x, bubble.node.y, bubble.node.name, orient, warn]);
      if (g.dataset.sig === sig) continue;
      g.dataset.sig = sig;
      g.innerHTML = bubbleMarkup(bubble, orient, warn);
    }
    this.prune(this.els.bubbles, keep);
  }

  /** Quello che la ricerca, il filtro VLAN o una persona lasciano acceso; null = tutto. */
  litSet(map) {
    const q = this.filter.text.trim().toLowerCase();
    const vlan = this.filter.vlan;
    const person = this.filter.person;
    if (!q && vlan == null && !person) return null;
    const lit = new Set();
    const owners = new Map((map.people ?? []).map((one) => [one.id, one.name]));
    if (q) {
      for (const node of map.nodes) {
        const hay = `${node.name} ${node.host} ${node.mac} ${node.model} ${node.place} ${node.notes} ${KIND[node.kind]?.label ?? ''} ${owners.get(node.owner) ?? ''}`.toLowerCase();
        if (hay.includes(q)) lit.add(node.id);
      }
      for (const zone of map.zones) {
        if (`${zone.name} ${zone.cidr} ${zone.vlan}`.toLowerCase().includes(q)) lit.add(zone.id);
      }
      for (const link of map.links) {
        if (`${link.pa} ${link.pb} ${link.vlan} ${link.notes}`.toLowerCase().includes(q) || (lit.has(link.a) && lit.has(link.b))) lit.add(link.id);
      }
    }
    if (vlan != null) {
      const byVlan = new Set();
      for (const link of map.links) {
        if (carriesVlan(link.vlan, vlan)) {
          byVlan.add(link.id);
          byVlan.add(link.a);
          byVlan.add(link.b);
        }
      }
      for (const zone of map.zones) if (parseVlans(zone.vlan).ids.has(vlan)) byVlan.add(zone.id);
      if (q) {
        for (const id of [...lit]) if (!byVlan.has(id)) lit.delete(id);
      } else {
        for (const id of byVlan) lit.add(id);
      }
    }
    if (person) {
      // gli apparati della persona e i cavi fra loro
      const mine = new Set(map.nodes.filter((node) => node.owner === person).map((node) => node.id));
      for (const link of map.links) if (mine.has(link.a) && mine.has(link.b)) mine.add(link.id);
      if (q || vlan != null) {
        for (const id of [...lit]) if (!mine.has(id)) lit.delete(id);
      } else {
        for (const id of mine) lit.add(id);
      }
    }
    return lit;
  }

  renderZones(map, lit) {
    const keep = new Set();
    const layer = this.layers.zones;
    map.zones.forEach((zone, index) => {
      keep.add(zone.id);
      let g = this.els.zones.get(zone.id);
      if (!g) {
        g = this.zoneElement(zone);
        this.els.zones.set(zone.id, g);
        const top = this.zoneHeadElement(zone);
        this.els.heads.set(zone.id, top);
        this.layers.heads.append(top);
      }
      if (layer.children[index] !== g) layer.insertBefore(g, layer.children[index] ?? null);
      const top = this.els.heads.get(zone.id);
      if (this.layers.heads.children[index] !== top) this.layers.heads.insertBefore(top, this.layers.heads.children[index] ?? null);
      this.updateZone(g, zone, lit);
    });
    this.prune(this.els.zones, keep);
    this.prune(this.els.heads, keep);
  }

  zoneElement(zone) {
    const g = s('g', { class: 'dm-zone', 'data-type': 'zone', 'data-id': zone.id });
    g.innerHTML = `<rect class="dm-zone-box" rx="10"/><path class="dm-zone-bar" fill="none" stroke-width="3"/><rect class="dm-zone-edge" rx="10"/>`
      + `<g class="dm-grips">${['nw', 'ne', 'se', 'sw'].map((c) => `<rect class="dm-grip" data-part="grip" data-corner="${c}" width="10" height="10" rx="3"/>`).join('')}</g>`;
    return g;
  }

  /**
   * La linguetta della zona, come quelle delle schede (a cavallo del bordo di sopra), nello
   * strato sopra ai cavi: stesso tipo e stesso id della zona.
   */
  zoneHeadElement(zone) {
    const g = s('g', { class: 'dm-zone dm-zone-top', 'data-type': 'zone', 'data-id': zone.id });
    g.innerHTML = `<g class="dm-zone-head" data-part="head"><path class="dm-zone-chip"/><path class="dm-zone-chip-edge" fill="none"/>`
      + `<text class="dm-zone-name" x="${PAD_X + 10}" y="15.5"></text><text class="dm-zone-sub" y="15.5"></text></g>`;
    return g;
  }

  updateZone(g, zone, lit) {
    const sel = this.store.sel.has(zone.id);
    const top = this.els.heads.get(zone.id);
    for (const el of [g, top]) {
      if (!el) continue;
      attr(el, 'transform', `translate(${zone.x} ${zone.y})`);
      attr(el, 'style', `${toneVars(zone.tone)}; --zone: var(--vt-tone-${zone.tone})`);
      toggleClass(el, 'selected', sel);
      toggleClass(el, 'dim', lit && !lit.has(zone.id));
    }
    for (const rect of g.querySelectorAll('.dm-zone-box, .dm-zone-edge')) {
      attr(rect, 'width', zone.w);
      attr(rect, 'height', zone.h);
    }
    attr(g.querySelector('.dm-zone-bar'), 'd', `M1.5 11 Q1.5 1.5 11 1.5 H${zone.w - 11} Q${zone.w - 1.5} 1.5 ${zone.w - 1.5} 11`);
    const head = zoneHead(zone);
    const paths = tabPaths(head.width);
    attr(top, 'transform', `translate(${zone.x} ${zone.y - TAB_RAISE})`);
    attr(top.querySelector('.dm-zone-chip'), 'd', paths.fill);
    attr(top.querySelector('.dm-zone-chip-edge'), 'd', paths.edge);
    text(top.querySelector('.dm-zone-name'), head.name);
    const subEl = top.querySelector('.dm-zone-sub');
    text(subEl, head.sub);
    attr(subEl, 'x', PAD_X + 10 + head.nameWidth + 8);
    const grips = g.querySelectorAll('.dm-grip');
    const at = { nw: [-5, -5], ne: [zone.w - 5, -5], se: [zone.w - 5, zone.h - 5], sw: [-5, zone.h - 5] };
    for (const grip of grips) {
      const [x, y] = at[grip.dataset.corner];
      attr(grip, 'x', x);
      attr(grip, 'y', y);
    }
  }

  renderLinks(map, lit, full = map) {
    const keep = new Set();
    // strade ed etichette si ricalcolano solo se la mappa e' cambiata (non per una selezione)
    const revision = `${this.seen?.key ?? this.store.revision}:${this.store.hostsRevision ?? 0}:${map.id}:${this.quick ? 'q' : ''}`;
    if (this.layout?.revision !== revision) {
      const stateOf = (node) => this.store.stateOf(node);
      const drawing = `${this.store.revision}:${map.id}:${this.folds?.version ?? 0}:${this.showHidden ? 1 : 0}:${this.quick ? 'q' : ''}`;
      const entries = linkLayout(map, this.quick, stateOf, this.paths ??= {}, drawing);
      // le prese dei cavi che stanno in una bolla (o nascosti) restano accese sul pannello
      const hidden = full === map ? [] : hiddenEntries(full, new Set(map.links.map((link) => link.id)));
      this.layout = { revision, entries, ports: usedPorts([...entries, ...hidden], stateOf, vlanTones(full)) };
    }
    const traffic = this.traffic();
    const animate = this.drawnFor === map.id && !still();
    let drawn = 0;
    if (this.drawnFor !== map.id) this.strung.clear();
    for (const entry of this.layout.entries) {
      const { link } = entry;
      keep.add(link.id);
      const swung = this.string(entry, animate);
      let line = this.els.links.get(link.id);
      const fresh = !line;
      if (!line) {
        line = s('g', { class: 'dm-link', 'data-type': 'link', 'data-id': link.id });
        line.innerHTML = '<title></title><path class="dm-link-halo" fill="none" stroke-linejoin="round"/><path class="dm-link-under" fill="none" stroke-linejoin="round"/>'
          + '<path class="dm-link-line" fill="none" stroke-linejoin="round"/><path class="dm-link-hit" fill="none" stroke-linejoin="round"/>';
        this.els.links.set(link.id, line);
        this.layers.links.append(line);
      }
      // la velocita' in uno strato suo, sopra a tutti i cavi: nessuna linea ci passa sopra
      let tags = this.els.labels.get(link.id);
      if (!tags) {
        tags = s('g', { class: 'dm-link-labels', 'data-type': 'link', 'data-id': link.id });
        tags.innerHTML = '<text class="dm-link-speed" font-size="11" stroke-width="3" paint-order="stroke" stroke-linejoin="round"></text><g class="dm-link-badge"></g>'
          + '<text class="dm-link-traffic" font-size="10.5" font-weight="600" stroke-width="3.5" paint-order="stroke" stroke-linejoin="round"></text>';
        this.els.labels.set(link.id, tags);
        this.layers.labels.append(tags);
      }
      this.updateLink(line, tags, entry, lit, traffic.get(link.id) ?? null);
      if (fresh && animate && drawn++ < 30) this.draw(line, tags);
      else if (swung) this.swing(link.id, line, tags);
    }
    for (const id of this.strung.keys()) if (!keep.has(id)) this.strung.delete(id);
    this.drawnFor = map.id;
    this.prune(this.els.links, keep);
    this.prune(this.els.labels, keep);
    this.renderBends();
  }

  /**
   * Com'e' teso un cavo adesso: i punti, il lato e il posto dei suoi capi. Vero se ha appena
   * cambiato lato o posto, o ha rifatto il gomito a gesto finito, con gli apparati quasi fermi:
   * allora passa dalla strada di prima alla nuova invece di saltarci (swing).
   */
  string(entry, animate) {
    const { link, a, b, points, route } = entry;
    const before = this.strung.get(link.id);
    if (!points || !route) {
      if (before) stop(before, 'swing');
      this.strung.delete(link.id);
      return false;
    }
    const spot = ({ side, rank }) => `${side}${rank ?? ''}`;
    const look = `${this.quick ? 'q' : ''}${spot(route.ends.a)}>${spot(route.ends.b)}`;
    const now = before ?? { from: null, t: 1 };
    const near = (node, at) => Math.abs(node.x - at.x) < 80 && Math.abs(node.y - at.y) < 80;
    const swung = !!before && animate && before.look !== look && near(a, before.a) && near(b, before.b)
      && (before.points.length !== points.length || before.points.some((p, i) => Math.hypot(p.x - points[i].x, p.y - points[i].y) > 10));
    if (swung) now.from = this.tense(before);
    Object.assign(now, { look, points, a: { x: a.x, y: a.y }, b: { x: b.x, y: b.y } });
    if (swung) now.t = 0;
    this.strung.set(link.id, now);
    return swung;
  }

  /** I punti da disegnare: quelli veri, o a meta' fra la strada di prima e la nuova. */
  tense(cable) {
    return cable.t < 1 && cable.from ? blend(cable.from, cable.points, cable.t) : cable.points;
  }

  /** Il cavo che ha cambiato lato ci va in un attimo; la velocita' e il logo ricompaiono all'arrivo. */
  swing(id, line, tags) {
    const cable = this.strung.get(id);
    tween(cable, 'swing', 0, 1, 240, (t) => {
      cable.t = t;
      const d = pathOf(this.tense(cable));
      for (const path of line.querySelectorAll('path')) attr(path, 'd', d);
    }, () => { cable.from = null; }, Curves.cubicOut);
    tags.animate?.([{ opacity: 0 }, { opacity: 0, offset: 0.5 }, { opacity: 1 }], { duration: 320, easing: 'ease-out' });
  }

  /**
   * Le maniglie del cavo scelto (in modifica), come su draw.io: una a meta' di ogni tratto. Si
   * trascinano per spostare il tratto; il percorso diventa "a mano" e si salva nel cavo.
   */
  renderBends() {
    const layer = this.layers.bends;
    const chosen = this.store.sel.size === 1 && !this.store.readonly ? [...this.store.sel][0] : null;
    const entry = chosen ? this.layout?.entries.find((one) => one.link.id === chosen) : null;
    if (!entry?.points || entry.points.length < 2) {
      if (layer.childElementCount) layer.replaceChildren();
      layer.dataset.look = '';
      return;
    }
    const k = this.view.k;
    const look = `${chosen}:${k.toFixed(2)}:${entry.points.map((p) => `${p.x.toFixed(0)},${p.y.toFixed(0)}`).join(' ')}:${entry.route?.ends?.a?.fixed ? 1 : 0}${entry.route?.ends?.b?.fixed ? 1 : 0}`;
    if (layer.dataset.look === look) return;
    layer.dataset.look = look;
    layer.replaceChildren();
    for (let i = 0; i < entry.points.length - 1; i++) {
      const p = entry.points[i];
      const q = entry.points[i + 1];
      // un tratto troppo corto sullo schermo non ha maniglia: coprirebbe le porte
      if (Math.hypot(q.x - p.x, q.y - p.y) * k < 26) continue;
      const horizontal = Math.abs(p.y - q.y) < 0.5;
      const handle = s('g', {
        class: `dm-bend ${horizontal ? 'h' : 'v'}`,
        'data-type': 'bend',
        'data-id': chosen,
        'data-part': String(i),
        transform: `translate(${((p.x + q.x) / 2).toFixed(1)} ${((p.y + q.y) / 2).toFixed(1)})`,
      });
      handle.innerHTML = L.T`<title>${horizontal ? L.T('Trascina in su o in giu\'') : L.T('Trascina a destra o a sinistra')} per spostare il tratto</title>`
        + '<g class="dm-bend-shape"><rect x="-8" y="-8" width="16" height="16" rx="4" class="dm-bend-hit"/><rect x="-4.5" y="-4.5" width="9" height="9" rx="2.5" class="dm-bend-dot"/></g>';
      layer.append(handle);
    }
    // i due capi, come su draw.io: pieni se fissati a un lato, vuoti se liberi (lato piu' vicino)
    for (const end of ['a', 'b']) {
      const info = entry.route?.ends?.[end];
      if (!info?.point) continue;
      const handle = s('g', {
        class: `dm-end${info.fixed ? ' fixed' : ''}`,
        'data-type': 'end',
        'data-id': chosen,
        'data-part': end,
        transform: `translate(${info.point.x.toFixed(1)} ${info.point.y.toFixed(1)})`,
      });
      handle.innerHTML = L.T`<title>${info.fixed ? L.T('Capo fissato a questo lato') : L.T('Capo libero: va sul lato rivolto all\'altro apparato')}. Trascinalo su una porta, sul bordo di un apparato (si fissa a quel lato) o nel mezzo (torna libero)</title>`
        + '<g class="dm-end-shape"><circle r="9" class="dm-end-hit"/><circle r="4.8" class="dm-end-dot"/></g>';
      layer.append(handle);
    }
  }

  updateLink(line, tags, entry, lit, traffic = null) {
    const { link, points, wire, title } = entry;
    const sel = this.store.sel.has(link.id);
    const dim = lit && !lit.has(link.id);
    attr(line, 'class', `dm-link k-${link.kind} w-${wire.style}${wire.down ? ' down' : ''}${wire.up ? ' up' : ''}${wire.trunk ? ' trunk' : ''}${sel ? ' selected' : ''}${dim ? ' dim' : ''}`);
    attr(tags, 'class', `dm-link-labels${sel ? ' selected' : ''}${dim ? ' dim' : ''}`);
    if (!points) {
      shown(line, false);
      shown(tags, false);
      return;
    }
    shown(line, true);
    const cable = this.strung.get(link.id);
    const d = pathOf(cable ? this.tense(cable) : points);
    const width = widthOf(link, wire);
    const [titleEl, halo, under, main, hit] = line.children;
    text(titleEl, traffic ? `${title}\n${traffic.title}` : title);
    for (const path of [halo, under, main, hit]) attr(path, 'd', d);
    // scelto: un alone blu largo sotto; trunk: una seconda linea piu' larga sotto, nella tinta
    // del cavo ma tenue (il colore del tipo resta quello che si vede)
    attr(halo, 'stroke', sel ? 'var(--vt-in)' : 'none');
    attr(halo, 'stroke-width', width + 6);
    attr(halo, 'stroke-opacity', 0.35);
    attr(under, 'stroke', wire.trunk && !wire.down ? wire.color : 'none');
    attr(under, 'stroke-width', width + 4);
    attr(under, 'stroke-opacity', 0.28);
    attr(under, 'stroke-dasharray', wire.dash);
    attr(main, 'stroke', wire.color);
    attr(main, 'stroke-width', width);
    attr(main, 'stroke-dasharray', wire.dash);
    attr(main, 'stroke-linecap', capOf(wire));
    line.dataset.vpn = wire.brand?.id ?? '';
    attr(hit, 'stroke', 'transparent');
    attr(hit, 'stroke-width', Math.max(14, width + 8));
    const [tag, badge, flow] = tags.children;
    shown(tags, !!(entry.tag && entry.speed) || !!entry.badge || !!traffic);
    // il traffico letto via SNMP, a meta' cavo: giallo e rosso quando la porta e' quasi piena
    if (traffic && !wire.down) {
      const at = midPoint(points);
      shown(flow, true);
      attr(flow, 'x', at.x.toFixed(1));
      attr(flow, 'y', at.y.toFixed(1));
      attr(flow, 'text-anchor', at.anchor);
      attr(flow, 'class', `dm-link-traffic${traffic.level ? ` ${traffic.level}` : ''}`);
      attr(flow, 'fill', traffic.level === 'red' ? 'var(--vt-crit-text)' : traffic.level === 'yellow' ? 'var(--vt-warn-text)' : 'var(--vt-flow)');
      attr(flow, 'stroke', 'var(--vt-canvas)');
      text(flow, traffic.text);
    } else {
      shown(flow, false);
    }
    if (entry.tag && entry.speed) {
      shown(tag, true);
      attr(tag, 'x', entry.tag.x.toFixed(1));
      attr(tag, 'y', entry.tag.y.toFixed(1));
      attr(tag, 'text-anchor', entry.tag.anchor);
      attr(tag, 'fill', wire.down ? 'var(--vt-crit-text)' : 'var(--vt-muted)');
      attr(tag, 'stroke', 'var(--vt-canvas)');
      text(tag, entry.speed);
    } else {
      shown(tag, false);
    }
    // il logo si ridisegna solo se cambia il servizio, il punto o lo stato
    const look = entry.badge ? `${wire.brand.id}:${entry.badge.x.toFixed(1)}:${entry.badge.y.toFixed(1)}:${wire.down ? 1 : 0}` : '';
    if (badge.dataset.look !== look) {
      badge.dataset.look = look;
      badge.innerHTML = entry.badge ? badgeMarkup(wire.brand, entry.badge.x, entry.badge.y, wire.down) : '';
    }
  }

  /** Un cavo appena nato: la linea si traccia dal primo capo all'altro, le etichette arrivano dopo. */
  draw(line, tags) {
    const path = line.querySelector('.dm-link-line');
    let length = 0;
    try {
      length = path?.getTotalLength?.() ?? 0;
    } catch {
      length = 0;
    }
    if (!length || length > 8000 || typeof path.animate !== 'function') return;
    const dash = `${length} ${length}`;
    path.animate([{ strokeDasharray: dash, strokeDashoffset: length }, { strokeDasharray: dash, strokeDashoffset: 0 }],
      { duration: Math.round(Math.min(560, 240 + length / 3)), easing: 'cubic-bezier(0.2, 0.8, 0.2, 1)' });
    line.querySelector('.dm-link-under')?.animate([{ opacity: 0 }, { opacity: 0, offset: 0.5 }, { opacity: 1 }], { duration: 480 });
    tags?.animate([{ opacity: 0 }, { opacity: 0, offset: 0.6 }, { opacity: 1 }], { duration: 560, easing: 'ease-out' });
  }

  renderNodes(map, lit) {
    const keep = new Set();
    if (this.statesFor !== map.id) {
      this.states.clear();
      this.flashing.clear();
      this.statesFor = map.id;
    }
    const layer = this.layers.nodes;
    map.nodes.forEach((node, index) => {
      keep.add(node.id);
      let g = this.els.nodes.get(node.id);
      if (!g) {
        g = this.nodeElement(node);
        this.els.nodes.set(node.id, g);
        if (this.pulse.has(node.id)) this.pop(g, node);
      }
      if (layer.children[index] !== g) layer.insertBefore(g, layer.children[index] ?? null);
      this.updateNode(g, node, lit);
    });
    this.pulse.clear();
    this.prune(this.els.nodes, keep);
  }

  nodeElement(node) {
    const g = s('g', { class: 'dm-node', 'data-type': 'node', 'data-id': node.id });
    g.innerHTML = '<g class="dm-node-body"></g><g class="dm-handles"></g>';
    return g;
  }

  /**
   * La scheda di un apparato: si rifa' il suo disegno solo se cambia quello che mostra (nome,
   * stato, righe, porte, misura); selezione, ricerca e stato restano classi sul gruppo.
   */
  updateNode(g, node, lit) {
    const sel = this.store.sel.has(node.id);
    const state = this.store.stateOf(node);
    const kind = KIND[node.kind] ?? KIND.other;
    attr(g, 'transform', `translate(${node.x} ${node.y})`);
    const ghost = this.seen?.ghost?.has(node.id);
    // un cambio vero di stato (non il primo controllo): l'anello del colore nuovo, per un attimo
    const before = this.states.get(node.id);
    this.states.set(node.id, state);
    if (before && before !== state && (before === 'up' || before === 'down' || before === 'wait') && (state === 'up' || state === 'down') && !still()) {
      this.flashing.set(node.id, { tone: state, until: Date.now() + 2400 });
    }
    const flash = this.flashing.get(node.id);
    const flashing = flash && flash.until > Date.now() ? ` flash-${flash.tone}` : '';
    if (flash && !flashing) this.flashing.delete(node.id);
    attr(g, 'class', `dm-node k-${node.kind} st-${state}${sel ? ' selected' : ''}${lit && !lit.has(node.id) ? ' dim' : ''}${ghost ? ' ghost' : ''}${this.hover === node.id ? ' target' : ''}${flashing}`);
    attr(g, 'style', toneVars(kind.tone));
    const ports = this.layout?.ports?.get(node.id) ?? null;
    const host = this.store.hostOf(node);
    const warn = markOf(this.warnings().get(node.id));
    const storage = storageOf(this.store, node);
    const power = powerOf(this.store, node);
    const vendor = vendorOf(node, host, this.store.snmpOf?.(node));
    // le prese lette via SNMP: accese, spente, disattivate, con errori
    const live = this.liveOf(node);
    const sig = JSON.stringify([node.kind, node.name, node.model, node.host, node.place, node.ports, node.sfp, node.bays, state, host?.rtt ?? '', host?.os ?? '', vendor?.id ?? '',
      node.platform, node.os, node.down, node.up, node.isp, node.va, node.runtime, node.exposed, node.expose, node.url, node.notes, warn,
      ports ? [...ports].map(([key, p]) => `${key}:${p.untagged}:${p.tagged}:${p.link}:${p.caption}:${p.title}`) : null,
      storage ? [storage.disks.map((d) => `${d.slot}:${d.state}:${d.model}:${d.bytes}:${d.celsius}:${d.detail}:${d.health}:${d.badSectors}:${d.newBadSectors}:${d.life}:${d.newRetries}`), storage.volumes.map((v) => v.free)] : null,
      power ? [power.charge, power.minutes, power.load, power.source, power.battery, power.replace, power.onBattery] : null,
      live.size ? [...live].map(([key, one]) => `${key}:${one.state}:${one.errors ?? ''}:${one.half}:${one.level}:${one.alert}:${one.text}`) : null]);
    if (g.dataset.sig === sig) return;
    g.dataset.sig = sig;
    g.firstChild.innerHTML = cardMarkup(node, state, host, ports, { warn, storage, power, vendor, live });
    g.lastChild.innerHTML = handlesMarkup(node);
  }

  /**
   * Le prese di un apparato lette via SNMP (snmp.js liveJacks): Map('rj45:5' -> { iface, state,
   * errors, half, text }); vuota senza lettura. I cavi della mappa dicono la porta anche senza
   * il pannello della lettura.
   */
  liveOf(node) {
    const report = node?.snmp ? this.store.snmpOf?.(node) : null;
    if (!report?.ok) return new Map();
    return liveJacks(report, node, this.layout?.ports?.get(node.id) ?? null);
  }

  /** Un apparato appena arrivato si posa con un piccolo rimbalzo. */
  pop(g, node) {
    const body = g.querySelector('.dm-node-body');
    const size = sizeOf(node ?? this.store.node(g.dataset.id));
    tween(g, 'pop', 0.86, 1, 300, (v) => {
      body.setAttribute('transform', `translate(${size.w / 2} ${size.h / 2}) scale(${v}) translate(${-size.w / 2} ${-size.h / 2})`);
      g.style.opacity = String(Math.min(1, 0.35 + (v - 0.86) / 0.14));
    }, () => {
      body.removeAttribute('transform');
      g.style.opacity = '';
    }, Curves.backOut(0.35));
  }

  /**
   * La mappa che arriva (aperta, o un'altra mappa della nota): le zone affiorano, gli apparati
   * scendono in onda dall'alto in basso (e un poco da sinistra a destra), i cavi e le loro
   * etichette arrivano dietro ai loro due apparati. Poco piu' di mezzo secondo in tutto; con
   * "riduci movimento" la mappa c'e' e basta.
   */
  enter() {
    // la mappa arriva: i suoi cavi non sono «nuovi» e gli stati si ricominciano a guardare
    this.drawnFor = null;
    this.statesFor = null;
    this.settle();
    const map = this.store.map;
    const box = boundsOf(map);
    if (still() || !box) return;
    this.render();
    const items = [];
    const delays = new Map();
    const fade = (el, delay, ms) => {
      if (el) items.push({ el, delay, ms, node: null });
    };
    for (const zone of map.zones) {
      fade(this.els.zones.get(zone.id), 0, 260);
      fade(this.els.heads.get(zone.id), 60, 260);
    }
    for (const node of map.nodes) {
      const g = this.els.nodes.get(node.id);
      if (!g) continue;
      const delay = 40 + ((node.y - box.y) / Math.max(1, box.h)) * 300 + ((node.x - box.x) / Math.max(1, box.w)) * 90;
      delays.set(node.id, delay);
      items.push({ el: g.firstChild, delay, ms: 380, node, size: sizeOf(node) });
    }
    for (const link of map.links) {
      const delay = Math.max(delays.get(link.a) ?? 0, delays.get(link.b) ?? 0) + 140;
      fade(this.els.links.get(link.id), delay, 300);
      fade(this.els.labels.get(link.id), delay + 90, 260);
    }
    const bounce = Curves.backOut(0.5);
    const paint = (item, t) => {
      const shown = Curves.cubicOut(t);
      item.el.style.opacity = String(shown);
      if (!item.node) return;
      const { w, h } = item.size;
      const scale = 0.92 + 0.08 * bounce(t);
      const drop = (1 - shown) * -12;
      item.el.setAttribute('transform', `translate(${w / 2} ${h / 2 + drop}) scale(${scale.toFixed(4)}) translate(${-w / 2} ${-h / 2})`);
    };
    for (const item of items) paint(item, 0);
    const start = performance.now();
    const tick = (now) => {
      let busy = false;
      for (const item of items) {
        const t = Math.min(1, Math.max(0, (now - start - item.delay) / item.ms));
        if (t < 1) busy = true;
        paint(item, t);
      }
      if (busy) this.entering = { frame: requestAnimationFrame(tick), items };
      else this.settle();
    };
    this.entering = { frame: requestAnimationFrame(tick), items };
  }

  /** L'onda dell'apertura finisce subito: tutto al suo posto. */
  settle() {
    if (!this.entering) return;
    cancelAnimationFrame(this.entering.frame);
    for (const item of this.entering.items) {
      item.el.style.opacity = '';
      if (item.node) item.el.removeAttribute('transform');
    }
    this.entering = null;
  }

  prune(els, keep) {
    for (const [id, el] of els) {
      if (!keep.has(id)) {
        el.remove();
        els.delete(id);
      }
    }
  }

  forget() {
    this.settle();
    this.layout = null;
    // tutto da rifare (un'altra mappa, la stessa riaperta): niente e' «nuovo» ne' «cambiato»
    this.drawnFor = null;
    this.statesFor = null;
    for (const els of Object.values(this.els)) {
      for (const el of els.values()) el.remove();
      els.clear();
    }
    this.layers.over.replaceChildren();
  }

  // ------------------------------------------------------------------ sopra la mappa

  /**
   * Il rettangolo della selezione col trascinamento (in coordinate della mappa); look 'zone':
   * la zona che lo strumento Zona sta disegnando.
   */
  marquee(rect, look = '') {
    let el = this.layers.over.querySelector('.dm-marquee');
    if (!rect) {
      el?.remove();
      return;
    }
    if (!el) {
      el = s('rect', { class: 'dm-marquee', rx: 4 });
      this.layers.over.append(el);
    }
    attr(el, 'class', look === 'zone' ? 'dm-marquee dm-marquee-zone' : 'dm-marquee');
    attr(el, 'rx', look === 'zone' ? 12 : 4);
    attr(el, 'x', rect.x);
    attr(el, 'y', rect.y);
    attr(el, 'width', rect.w);
    attr(el, 'height', rect.h);
    attr(el, 'stroke-width', (1 / this.view.k).toFixed(3));
  }

  /** Il cavo che si sta tirando: dal bordo dell'apparato fino al puntatore. */
  wire(from, to) {
    let el = this.layers.over.querySelector('.dm-wire');
    if (!from) {
      el?.remove();
      return;
    }
    if (!el) {
      el = s('path', { class: 'dm-wire' });
      this.layers.over.append(el);
    }
    attr(el, 'd', `M${from.x} ${from.y} L${to.x} ${to.y}`);
  }

  /** Le guide di allineamento mentre si trascina (linee verticali e orizzontali). */
  guides(lines) {
    const over = this.layers.over;
    for (const old of over.querySelectorAll('.dm-guide')) old.remove();
    for (const line of lines ?? []) {
      over.append(s('line', { class: 'dm-guide', x1: line.x1, y1: line.y1, x2: line.x2, y2: line.y2, 'stroke-width': (1 / this.view.k).toFixed(3) }));
    }
  }

  /**
   * Il lato a cui si fisserebbe il capo che si sta tirando, come i punti di aggancio di draw.io:
   * una barra lungo quel lato della scheda. Senza lato (nel mezzo) nessuna barra: il capo resta
   * libero e va sul lato rivolto all'altro apparato.
   */
  side(id, side = null) {
    let el = this.layers.over.querySelector('.dm-side');
    const node = id && side ? this.store.node(id) : null;
    if (!node) {
      el?.remove();
      return;
    }
    const body = bodyOf(node);
    const inset = Math.min(10, body.w / 6, body.h / 6);
    const ends = {
      top: [body.x + inset, body.y, body.x + body.w - inset, body.y],
      bottom: [body.x + inset, body.y + body.h, body.x + body.w - inset, body.y + body.h],
      left: [body.x, body.y + inset, body.x, body.y + body.h - inset],
      right: [body.x + body.w, body.y + inset, body.x + body.w, body.y + body.h - inset],
    }[side];
    if (!el) {
      el = s('line', { class: 'dm-side' });
      this.layers.over.append(el);
    }
    attr(el, 'x1', ends[0]);
    attr(el, 'y1', ends[1]);
    attr(el, 'x2', ends[2]);
    attr(el, 'y2', ends[3]);
    attr(el, 'stroke-width', (4 / this.view.k).toFixed(2));
  }

  /** L'apparato sotto il puntatore mentre si tira un cavo. */
  setTarget(id) {
    if (this.hover === id) return;
    this.hover = id;
    this.invalidate();
  }

  elementOf(id) {
    return this.els.nodes.get(id) ?? this.els.links.get(id) ?? this.els.zones.get(id) ?? null;
  }
}
