// L'esportazione: la mappa in SVG (colori scritti per esteso, cosi' la leggono anche i
// programmi che non capiscono le variabili CSS), in PNG (lo stesso SVG disegnato su una tela, a
// doppia risoluzione), come diagramma di draw.io da modificare, in JSON e gli inventari in CSV
// (li scrive la finestra, col punto e virgola). Immagini e diagrammi mostrano tutta la mappa con
// le bolle aperte, senza gli apparati nascosti.

import { KIND, CABLE, boundsOf, zoneOf, sizeOf } from './model.js';
import {
  FONT, MONO, DEFS, widthOf, capOf, zoneHead, zoneHeadRect, linkLayout, usedPorts, cardMarkup, vlanTones, toneVar, storageOf, powerOf,
  wireOf, speedText, colorOf,
} from './scene.js';
import { badgeMarkup, vpnOf } from './vpn.js';
import { vendorOf } from './vendors.js';
import { warningsOf, markOf } from './warnings.js';
import { liveJacks } from './snmp.js';
import { L } from '../common/words.js';

const esc = (value) => String(value ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

/**
 * I colori del disegno sono variabili CSS (quelle della mappa, --vt-*): nel file esportato
 * diventano i colori di adesso, cosi' lo leggono anche i programmi che non le capiscono.
 */
function resolveColours(markup) {
  const source = document.querySelector('.dm-canvas') ?? document.documentElement;
  const style = getComputedStyle(source);
  const cache = new Map();
  const value = (name) => {
    if (!cache.has(name)) cache.set(name, style.getPropertyValue(`--${name}`).trim() || '#888888');
    return cache.get(name);
  };
  // una variabile puo' rimandare a un'altra: si risolve finche' ne restano
  let out = markup;
  for (let pass = 0; pass < 3 && out.includes('var(--'); pass++) out = out.replace(/var\(--([\w-]+)\)/g, (_, name) => value(name));
  return out;
}

/** La mappa come SVG a se', col nome in testa: lo stesso disegno dello schermo, coi colori per esteso. */
export function mapSvg(map, store, { title = true } = {}) {
  const box = boundsOf(map) ?? { x: 0, y: 0, w: 400, h: 200 };
  const pad = 40;
  const head = title ? 46 : 0;
  const x0 = box.x - pad;
  const y0 = box.y - pad - head;
  const width = Math.ceil(box.w + pad * 2);
  const height = Math.ceil(box.h + pad * 2 + head);
  const stateOf = (node) => store.stateOf(node);
  const out = [];
  out.push(`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="${x0} ${y0} ${width} ${height}" font-family="${esc(FONT)}">`);
  out.push(DEFS);
  out.push(`<rect x="${x0}" y="${y0}" width="${width}" height="${height}" fill="var(--vt-canvas)"/>`);
  if (title) {
    const date = new Date().toLocaleDateString(L.locale, { day: 'numeric', month: 'long', year: 'numeric' });
    out.push(`<text x="${x0 + pad}" y="${y0 + 34}" font-size="17" font-weight="700" fill="var(--vt-ink)">${esc(map.name)}</text>`);
    out.push(`<text x="${x0 + width - pad}" y="${y0 + 34}" font-size="11" text-anchor="end" fill="var(--vt-muted)">DuckNote · ${esc(date)}</text>`);
  }

  for (const zone of map.zones) {
    const tone = toneVar(zone.tone);
    out.push(`<g transform="translate(${zone.x} ${zone.y})">`
      + `<rect width="${zone.w}" height="${zone.h}" rx="10" fill="${tone}" fill-opacity="0.07" stroke="${tone}" stroke-opacity="0.45"/>`
      + `<path d="M1.5 11 Q1.5 1.5 11 1.5 H${zone.w - 11} Q${zone.w - 1.5} 1.5 ${zone.w - 1.5} 11" fill="none" stroke="${tone}" stroke-width="3"/>`
      + '</g>');
  }

  // prima tutti i cavi, poi le testate delle zone e le velocita': nessun cavo ci passa sopra
  const layout = linkLayout(map, false, stateOf);
  const ports = usedPorts(layout, stateOf, vlanTones(map));
  const tags = [];
  for (const { link, points, wire, speed, tag, badge, title: about } of layout) {
    if (!points) continue;
    const d = points.map((point, index) => `${index ? 'L' : 'M'}${point.x.toFixed(1)} ${point.y.toFixed(1)}`).join(' ');
    const width = widthOf(link, wire);
    const dash = wire.dash ? ` stroke-dasharray="${wire.dash}"` : '';
    out.push(`<g><title>${esc(about)}</title>`
      + (wire.trunk && !wire.down ? `<path d="${d}" fill="none" stroke="${wire.color}" stroke-opacity="0.28" stroke-width="${width + 4}" stroke-linejoin="round"${dash}/>` : '')
      + `<path d="${d}" fill="none" stroke="${wire.color}" stroke-width="${width}" stroke-linejoin="round" stroke-linecap="${capOf(wire)}"${dash}/></g>`);
    if (badge) tags.push(`<g>${badgeMarkup(wire.brand, badge.x, badge.y, wire.down)}</g>`);
    if (tag && speed) {
      tags.push(`<text x="${tag.x.toFixed(1)}" y="${tag.y.toFixed(1)}" text-anchor="${tag.anchor}" font-size="11" fill="${wire.down ? 'var(--vt-crit-text)' : 'var(--vt-muted)'}" stroke="var(--vt-canvas)" stroke-width="3" paint-order="stroke" stroke-linejoin="round">${esc(speed)}</text>`);
    }
  }
  for (const zone of map.zones) {
    const headText = zoneHead(zone);
    const rect = zoneHeadRect(zone);
    out.push(`<g transform="translate(${rect.x - 14} ${rect.y})">`
      + `<path d="M14.5 ${22} V7 Q14.5 0.5 21.5 0.5 H${14 + headText.width - 7.5} Q${14 + headText.width - 0.5} 0.5 ${14 + headText.width - 0.5} 7 V${22} Z" fill="var(--vt-panel)"/>`
      + `<path d="M14.5 16 V7 Q14.5 0.5 21.5 0.5 H${14 + headText.width - 7.5} Q${14 + headText.width - 0.5} 0.5 ${14 + headText.width - 0.5} 7 V16" fill="none" stroke="var(--vt-line)"/>`
      + `<text x="24" y="15.5" font-size="13" font-weight="700" fill="var(--vt-ink)">${esc(headText.name)}</text>`
      + (headText.sub ? `<text x="${24 + headText.nameWidth + 8}" y="15.5" font-size="11" font-family="${esc(MONO)}" fill="var(--vt-muted)">${esc(headText.sub)}</text>` : '')
      + '</g>');
  }
  out.push(...tags);

  // gli avvisi come sulla mappa: il segno giallo o rosso, i motivi col mouse sopra
  const warned = mapWarnings(map, store);
  for (const node of map.nodes) {
    const state = store.stateOf(node);
    // le prese lette via SNMP come sulla mappa: accese, spente, disattivate, con errori
    const report = node.snmp ? store.snmpOf?.(node) : null;
    const live = report?.ok ? liveJacks(report, node, ports.get(node.id) ?? null) : null;
    out.push(`<g transform="translate(${node.x} ${node.y})">${cardMarkup(node, state, store.hostOf(node), ports.get(node.id) ?? null, { titles: true, warn: markOf(warned.get(node.id)), storage: storageOf(store, node), power: powerOf(store, node), vendor: vendorOf(node, store.hostOf(node), store.snmpOf?.(node)), live })}</g>`);
  }
  out.push('</svg>');
  return { svg: resolveColours(out.join('')), width, height };
}

/** Lo stesso disegno in PNG, base64 (fino a 16 milioni di pixel: le tele piu' grandi WebKit le rifiuta). */
export async function mapPng(map, store) {
  const { svg, width, height } = mapSvg(map, store);
  const scale = Math.max(0.25, Math.min(2, Math.sqrt(16_000_000 / (width * height))));
  const image = new Image();
  image.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`;
  await image.decode();
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(width * scale));
  canvas.height = Math.max(1, Math.round(height * scale));
  canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
  return canvas.toDataURL('image/png').slice('data:image/png;base64,'.length);
}

const STATE_TEXT = { up: L.T('attivo'), down: L.T('spento'), wait: L.T('da verificare'), unknown: L.T('mai controllato'), none: '' };

/** L'inventario degli apparati, una riga per apparato. */
export function devicesTable(map, store) {
  const header = [L.T('Nome'), L.T('Tipo'), L.T('Indirizzo'), L.T('Stato'), 'MAC', L.T('Marca e modello'), L.T('Seriale'), L.T('Firmware'), L.T('Posizione'), L.T('Zona'), L.T('Di chi'), L.T('Porte'), L.T('Cavi'), L.T('Avvisi'), L.T('Note')];
  const owners = new Map((map.people ?? []).map((person) => [person.id, person.name]));
  const warned = mapWarnings(map, store);
  const links = new Map(map.nodes.map((n) => [n.id, 0]));
  for (const link of map.links) {
    links.set(link.a, (links.get(link.a) ?? 0) + 1);
    links.set(link.b, (links.get(link.b) ?? 0) + 1);
  }
  const rows = [...map.nodes]
    .sort((a, b) => a.name.localeCompare(b.name, 'it', { numeric: true }))
    .map((node) => [
      node.name,
      KIND[node.kind]?.label ?? '',
      node.host,
      STATE_TEXT[store.stateOf(node)] ?? '',
      node.mac,
      node.model,
      node.serial ?? '',
      node.firmware ?? '',
      node.place,
      zoneOf(map, node)?.name ?? '',
      owners.get(node.owner) ?? '',
      node.ports ? String(node.ports) : '',
      String(links.get(node.id) ?? 0),
      (warned.get(node.id) ?? []).filter((one) => !one.muted).map((one) => one.title).join('; '),
      node.notes,
    ]);
  return { header, rows };
}

/** Gli avvisi della mappa da esportare (gli ignorati restano fuori dal segno e dalla tabella). */
function mapWarnings(map, store) {
  return warningsOf(map, { hostOf: (node) => store.hostOf(node), stateOf: (node) => store.stateOf(node), hosts: store.hosts ?? [], reportOf: (node) => store.snmpOf?.(node) ?? null });
}

/** L'elenco dei cavi: da dove a dove, su che porte, che tipo, che velocita', che VLAN. */
export function linksTable(map) {
  const header = [L.T('Da'), L.T('Porta'), L.In('cavo', 'A'), L.T('Porta'), L.T('Tipo'), L.T('Velocità'), 'VLAN', L.T('Note')];
  const nodes = new Map(map.nodes.map((n) => [n.id, n]));
  const rows = map.links
    .map((link) => [nodes.get(link.a)?.name ?? '', link.pa, nodes.get(link.b)?.name ?? '', link.pb, [CABLE[link.kind]?.label ?? '', vpnOf(link)?.label].filter(Boolean).join(' · '), link.speed, link.vlan, link.notes])
    .sort((a, b) => a[0].localeCompare(b[0], 'it', { numeric: true }) || a[2].localeCompare(b[2], 'it', { numeric: true }));
  return { header, rows };
}

/** La mappa senza gli apparati nascosti (hidden: i loro id) e senza i cavi che li toccano. */
export function withoutHidden(map, hidden) {
  if (!hidden || hidden.size === 0) return map;
  const nodes = map.nodes.filter((node) => !hidden.has(node.id));
  const ids = new Set(nodes.map((node) => node.id));
  return { ...map, nodes, links: map.links.filter((link) => ids.has(link.a) && ids.has(link.b)) };
}

/** Un colore del disegno (una variabile CSS) per esteso, come lo vuole draw.io: #rrggbb. */
function hexOf(colour) {
  const value = resolveColours(colour).trim();
  if (/^#[0-9a-f]{6}$/i.test(value)) return value;
  if (/^#[0-9a-f]{3}$/i.test(value)) return `#${[...value.slice(1)].map((c) => c + c).join('')}`;
  const rgb = /^rgba?\(\s*(\d+)[,\s]+(\d+)[,\s]+(\d+)/i.exec(value);
  if (rgb) return `#${rgb.slice(1, 4).map((n) => Number(n).toString(16).padStart(2, '0')).join('')}`;
  return '#888888';
}

/**
 * La mappa come diagramma di draw.io (diagrams.net), da aprire e modificare: le zone come
 * rettangoli dietro, ogni apparato dove sta sulla mappa col nome e, sotto, l'indirizzo, Internet
 * come nuvola, i cavi con le porte e la velocita' («Gi1/0/1 ↔ eth0 | 1G»).
 */
export function mapDrawio(map, store, { hidden = null } = {}) {
  const shown = withoutHidden(map, hidden);
  const stateOf = (node) => store.stateOf(node);
  const tones = vlanTones(shown);
  const xml = (value) => esc(value).replace(/\n/g, '&#xa;');
  const cells = ['<mxCell id="0"/>', '<mxCell id="1" parent="0"/>'];
  for (const zone of shown.zones) {
    const tone = hexOf(toneVar(zone.tone));
    const label = [zone.name, [zone.cidr, zone.vlan ? `VLAN ${zone.vlan}` : ''].filter(Boolean).join(' · ')].filter(Boolean).join('\n');
    cells.push(`<mxCell id="z-${esc(zone.id)}" value="${xml(label)}" style="rounded=1;arcSize=3;whiteSpace=wrap;html=0;fillColor=${tone};opacity=12;strokeColor=${tone};verticalAlign=top;align=left;spacingLeft=10;spacingTop=6;fontStyle=1;fontColor=#1d1d1f;" vertex="1" parent="1">`
      + `<mxGeometry x="${zone.x}" y="${zone.y}" width="${zone.w}" height="${zone.h}" as="geometry"/></mxCell>`);
  }
  const nodes = new Map(shown.nodes.map((node) => [node.id, node]));
  for (const link of shown.links) {
    const a = nodes.get(link.a);
    const b = nodes.get(link.b);
    if (!a || !b) continue;
    const wire = wireOf(link, stateOf(a), stateOf(b), tones, a, b);
    const ports = link.pa && link.pb ? `${link.pa} ↔ ${link.pb}` : link.pa || link.pb;
    const label = [ports, speedText(link)].filter(Boolean).join(' | ');
    const dash = wire.dash ? `dashed=1;dashPattern=${wire.dash.replace(/\s+/g, ' ')};` : '';
    cells.push(`<mxCell id="l-${esc(link.id)}" value="${xml(label)}" style="endArrow=none;startArrow=none;html=0;rounded=0;edgeStyle=orthogonalEdgeStyle;strokeColor=${hexOf(wire.color)};strokeWidth=${widthOf(link, wire)};${dash}fontSize=10;labelBackgroundColor=#ffffff;" edge="1" parent="1" source="n-${esc(a.id)}" target="n-${esc(b.id)}">`
      + '<mxGeometry relative="1" as="geometry"/></mxCell>');
  }
  for (const node of shown.nodes) {
    const size = sizeOf(node);
    const label = [node.name || KIND[node.kind]?.label || L.T('Apparato'), node.host].filter(Boolean).join('\n');
    const tone = hexOf(colorOf(node));
    const down = stateOf(node) === 'down';
    const style = node.kind === 'internet'
      ? `ellipse;shape=cloud;whiteSpace=wrap;html=0;fillColor=#ffffff;strokeColor=${down ? '#d70015' : tone};strokeWidth=2;fontStyle=1;`
      : `rounded=1;arcSize=8;whiteSpace=wrap;html=0;fillColor=#ffffff;strokeColor=${down ? '#d70015' : tone};strokeWidth=2;fontColor=#1d1d1f;${node.host ? '' : 'dashed=1;'}`;
    cells.push(`<mxCell id="n-${esc(node.id)}" value="${xml(label)}" style="${style}" vertex="1" parent="1">`
      + `<mxGeometry x="${node.x}" y="${node.y}" width="${size.w}" height="${size.h}" as="geometry"/></mxCell>`);
  }
  return '<?xml version="1.0" encoding="UTF-8"?>\n'
    + `<mxfile host="DuckNote" type="device"><diagram id="${esc(map.id)}" name="${esc(map.name)}">`
    + '<mxGraphModel grid="1" gridSize="8" guides="1" tooltips="1" connect="1" arrows="0" fold="1" page="0" pageScale="1" math="0" shadow="0">'
    + `<root>${cells.join('')}</root></mxGraphModel></diagram></mxfile>\n`;
}

/**
 * I dati della mappa in JSON: apparati (posizioni comprese), cavi, zone, VLAN e verso. E' lo
 * stesso formato degli appunti della mappa: incollato in una mappa, la rifa'.
 */
export function mapJson(map) {
  const { name, orient, nodes, links, zones, vlans } = map;
  return `${JSON.stringify({ ducknoteMap: 1, name, orient, exported: new Date().toISOString(), nodes, links, zones, vlans }, null, 2)}\n`;
}

/** Un nome di file dal nome della mappa. */
export function fileName(map, suffix, extension) {
  const base = (map.name || L.T('Mappa')).replace(/[\\/:*?"<>|\u0000-\u001f]+/g, ' ').replace(/\s+/g, ' ').trim() || L.T('Mappa');
  return `${base}${suffix ? ` - ${suffix}` : ''}.${extension}`;
}
