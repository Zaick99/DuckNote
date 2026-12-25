// I grafici nella nota del Mac: lo stesso testo (ChartSpec.cs) e la stessa impaginazione
// (ChartLayout.cs) della versione C#, qui in JavaScript perche' il riquadro si ridisegna da solo
// quando si trascina la misura. Si tengono uguali: stessi numeri, stessi segni. Le serie hanno i
// colori dei grafici (--chart-s1..s6, --chart-other in editor.css, chiaro e scuro), i testi
// quelli del testo; col mouse sopra una barra, un punto o una fetta compare il suo valore.

import { L } from './words.js';

const PAD = 12;
const MOST_COLUMN = 24;
const MOST_BAR = 20;
const MOST_SLICES = 6;
const HUES = ['Blue', 'Orange', 'Pink', 'Yellow', 'Purple', 'Green'];
const NAMES = ['blu', 'arancio', 'rosa', 'giallo', 'viola', 'verde'];

// ------------------------------------------------------------------ il testo del grafico

function shapeOf(word) {
  switch (word.trim().toLowerCase()) {
    case 'linea': case 'linee': case 'line': case 'lines': return 'line';
    case 'torta': case 'pie': return 'pie';
    case 'barre orizzontali': case 'orizzontali': case 'barre orizzontale': case 'horizontal bars': return 'hbars';
    case 'area': case 'aree': return 'area';
    case 'ciambella': case 'anello': case 'donut': case 'doughnut': return 'donut';
    default: return 'bars';
  }
}

function hueOf(name) {
  const wanted = String(name ?? '').trim().toLowerCase();
  const i = HUES.findIndex((hue, k) => hue.toLowerCase() === wanted || NAMES[k] === wanted);
  return i >= 0 ? HUES[i] : null;
}

export function readChart(text) {
  const spec = { shape: 'bars', title: '', unit: '', color: 'Blue', values: true, points: [] };
  for (const raw of String(text ?? '').replace(/\r\n?/g, '\n').split('\n')) {
    const line = raw.trim();
    if (!line) continue;
    const colon = line.indexOf(':');
    const field = colon > 0 ? line.slice(0, colon).trim().toLowerCase() : '';
    const rest = colon > 0 ? line.slice(colon + 1).trim() : '';
    if (field === 'tipo' || field === 'type') { spec.shape = shapeOf(rest); continue; }
    if (field === 'titolo' || field === 'title') { spec.title = rest; continue; }
    if (['unita', 'unità', 'unit'].includes(field)) { spec.unit = rest.slice(0, 16); continue; }
    if (field === 'colore' || field === 'color' || field === 'colour') { spec.color = hueOf(rest) ?? spec.color; continue; }
    if (field === 'valori' || field === 'values') { spec.values = !rest.toLowerCase().startsWith('n'); continue; }
    const gap = line.lastIndexOf(' ');
    const value = gap > 0 ? Number(line.slice(gap + 1).replace(',', '.')) : NaN;
    if (gap > 0 && Number.isFinite(value)) spec.points.push({ label: line.slice(0, gap).trim(), value });
  }
  return spec;
}

// ------------------------------------------------------------------ numeri

/** Come si usa nella lingua scelta (1.234,5 o 1,234.5), al massimo due decimali, poi l'unita'. */
export function format(value, unit, compact = false) {
  let shown = value;
  let suffix = '';
  if (compact && Math.abs(value) >= 1_000_000) { shown = value / 1_000_000; suffix = 'M'; }
  else if (compact && Math.abs(value) >= 10_000) { shown = value / 1_000; suffix = 'k'; }
  let rounded = Math.round(Math.abs(shown) * 100) / 100 * Math.sign(shown);
  if (Object.is(rounded, -0) || rounded === 0) rounded = 0;
  const digits = Math.abs(rounded).toFixed(2).replace(/\.?0+$/, '');
  const [whole0, fraction = ''] = digits.split('.');
  let whole = whole0;
  for (let i = whole.length - 3; i > 0; i -= 3) whole = `${whole.slice(0, i)}${L.thousands}${whole.slice(i)}`;
  const number = `${rounded < 0 ? '-' : ''}${whole}${fraction ? `${L.comma}${fraction}` : ''}${suffix}`;
  const measure = String(unit ?? '').trim();
  return !measure ? number : measure === '%' ? `${number}%` : `${number} ${measure}`;
}

function percent(value, total) {
  const share = total <= 0 ? 0 : (value / total) * 100;
  return share > 0 && share < 1 ? '<1%' : `${Math.round(share)}%`;
}

const estimate = (text, size, bold = false) => String(text ?? '').length * size * (bold ? 0.6 : 0.56);

/** Una scala con numeri tondi: il passo che chiude piu' vicino al massimo con 3-5 tacche. */
export function axisOf(max) {
  if (!(max > 0) || !Number.isFinite(max)) return { top: 1, step: 0.25, count: 4 };
  const magnitude = 10 ** Math.floor(Math.log10(max / 4));
  let best = null;
  for (const n of [1, 2, 2.5, 5, 10, 20, 25, 50]) {
    const step = n * magnitude;
    const count = Math.ceil(max / step - 1e-9);
    if (count < 3 || count > 5) continue;
    const top = step * count;
    if (!best || top < best.top - 1e-9 || (Math.abs(top - best.top) < 1e-9 && count < best.count)) best = { top, step, count };
  }
  if (best) return best;
  const step = [1, 2, 2.5, 5, 10].map((n) => n * magnitude).find((s) => s >= (max / 4) * (1 - 1e-9));
  const count = Math.ceil(max / step - 1e-9);
  return { top: step * count, step, count };
}

const keyOf = (hue) => `s${Math.max(0, HUES.indexOf(hue)) + 1}`;
const tip = (point, unit) => `${point.label}: ${format(point.value, unit)}`;
const indexOfMax = (points) => points.reduce((best, p, i) => (p.value > points[best].value ? i : best), 0);

function every(labels, band, size) {
  const widest = Math.min(Math.max(0, ...labels.map((label) => estimate(label, size))), 90);
  return band <= 0 ? 1 : Math.max(1, Math.ceil((Math.min(widest, 46) + 6) / band));
}

function grid(marks, axis, unit, left, right, top, bottom, across) {
  const compact = axis.top >= 10_000;
  for (let k = 1; k <= axis.count; k++) {
    const value = axis.step * k;
    const text = format(value, unit, compact);
    if (across) {
      const x = left + (value / axis.top) * (right - left);
      marks.push({ t: 'rule', x1: x, y1: top, x2: x, y2: bottom, ink: 'grid' });
      marks.push({ t: 'text', x, y: bottom + 10, text, ink: 'tertiary', size: 10.5, bold: false, anchor: 'middle', room: 60 });
    } else {
      const y = bottom - (value / axis.top) * (bottom - top);
      marks.push({ t: 'rule', x1: left, y1: y, x2: right, y2: y, ink: 'grid' });
      marks.push({ t: 'text', x: left - 6, y, text, ink: 'tertiary', size: 10.5, bold: false, anchor: 'end', room: left - PAD });
    }
  }
  if (across) marks.push({ t: 'text', x: left, y: bottom + 10, text: format(0, unit), ink: 'tertiary', size: 10.5, bold: false, anchor: 'middle', room: 40 });
  else marks.push({ t: 'text', x: left - 6, y: bottom, text: format(0, unit), ink: 'tertiary', size: 10.5, bold: false, anchor: 'end', room: left - PAD });
}

function tickRoom(axis, unit) {
  const compact = axis.top >= 10_000;
  let most = 0;
  for (let k = 0; k <= axis.count; k++) most = Math.max(most, estimate(format(axis.step * k, unit, compact), 10.5));
  return most;
}

// ------------------------------------------------------------------ l'impaginazione

export function layoutChart(spec, width, height) {
  const w = Math.max(120, width);
  const h = Math.max(80, height);
  const marks = [];
  let top = PAD;
  if (spec.title) {
    marks.push({ t: 'text', x: PAD, y: PAD + 8, text: spec.title, ink: 'label', size: 13, bold: true, anchor: 'start', room: w - 2 * PAD });
    top += 26;
  }
  const room = { left: PAD, top, right: w - PAD, bottom: h - PAD };
  if (spec.points.length === 0) {
    marks.push({ t: 'text', x: w / 2, y: (room.top + room.bottom) / 2, text: L.T('Nessun valore: aggiungi i dati'), ink: 'tertiary', size: 12, bold: false, anchor: 'middle', room: w - 2 * PAD });
    return { width: w, height: h, marks };
  }
  if (spec.shape === 'hbars') bars(marks, spec, room);
  else if (spec.shape === 'line' || spec.shape === 'area') lines(marks, spec, room);
  else if (spec.shape === 'pie' || spec.shape === 'donut') slices(marks, spec, room);
  else columns(marks, spec, room);
  return { width: w, height: h, marks };
}

function columns(marks, spec, room) {
  const { points, unit } = spec;
  const ink = keyOf(spec.color);
  const max = Math.max(0, ...points.map((p) => p.value));
  const axis = axisOf(max);
  const values = spec.values;
  const left = room.left + (values ? 0 : tickRoom(axis, unit) + 6);
  const right = room.right;
  const bottom = room.bottom - 18;
  const top = room.top + (values ? 16 : 6);
  const scale = values ? Math.max(max, 1e-9) : axis.top;
  if (!values) grid(marks, axis, unit, left, right, top, bottom, false);
  marks.push({ t: 'rule', x1: left, y1: bottom, x2: right, y2: bottom, ink: 'axis' });
  const band = (right - left) / points.length;
  const thick = Math.min(MOST_COLUMN, band * 0.62);
  const step = every(points.map((p) => p.label), band, 11);
  const all = band >= Math.max(...points.map((p) => estimate(format(p.value, unit), 11))) + 4;
  const highest = indexOfMax(points);
  points.forEach((p, i) => {
    const tall = (Math.max(0, p.value) / scale) * (bottom - top);
    const x = left + band * i + (band - thick) / 2;
    marks.push({ t: 'bar', x, y: bottom - tall, w: thick, h: tall, ink, end: 'top', tip: tip(p, unit) });
    if (values && (all || i === highest)) marks.push({ t: 'text', x: x + thick / 2, y: bottom - tall - 9, text: format(p.value, unit), ink: 'secondary', size: 11, bold: false, anchor: 'middle', room: Math.max(band, 36) });
    if (i % step === 0) marks.push({ t: 'text', x: x + thick / 2, y: bottom + 10, text: p.label, ink: 'secondary', size: 11, bold: false, anchor: 'middle', room: band * step - 4 });
  });
}

function bars(marks, spec, room) {
  const { points, unit } = spec;
  const ink = keyOf(spec.color);
  const max = Math.max(0, ...points.map((p) => p.value));
  const axis = axisOf(max);
  const values = spec.values;
  const labels = Math.min(Math.max(Math.max(...points.map((p) => estimate(p.label, 11.5))) + 12, 40), (room.right - room.left) * 0.4);
  const tail = values ? Math.max(...points.map((p) => estimate(format(p.value, unit), 11))) + 10 : 8;
  const left = room.left + labels;
  const right = Math.max(left + 20, room.right - tail);
  const top = room.top + 2;
  const bottom = room.bottom - (values ? 0 : 18);
  const scale = values ? Math.max(max, 1e-9) : axis.top;
  if (!values) grid(marks, axis, unit, left, right, top, bottom, true);
  marks.push({ t: 'rule', x1: left, y1: top, x2: left, y2: bottom, ink: 'axis' });
  const band = (bottom - top) / points.length;
  const thick = Math.min(MOST_BAR, band * 0.62);
  const step = band >= 14 ? 1 : Math.ceil(14 / Math.max(band, 0.1));
  points.forEach((p, i) => {
    const y = top + band * i + (band - thick) / 2;
    const length = (Math.max(0, p.value) / scale) * (right - left);
    marks.push({ t: 'bar', x: left, y, w: length, h: thick, ink, end: 'right', tip: tip(p, unit) });
    if (i % step === 0) {
      marks.push({ t: 'text', x: left - 8, y: y + thick / 2, text: p.label, ink: 'secondary', size: 11.5, bold: false, anchor: 'end', room: labels - 14 });
      if (values) marks.push({ t: 'text', x: left + length + 6, y: y + thick / 2, text: format(p.value, unit), ink: 'secondary', size: 11, bold: false, anchor: 'start', room: tail });
    }
  });
}

function lines(marks, spec, room) {
  const { points, unit } = spec;
  const ink = keyOf(spec.color);
  const max = Math.max(0, ...points.map((p) => p.value));
  const axis = axisOf(max);
  const left = room.left + tickRoom(axis, unit) + 6;
  const right = room.right - 4;
  const top = room.top + 16;
  const bottom = room.bottom - 18;
  grid(marks, axis, unit, left, right, top, bottom, false);
  marks.push({ t: 'rule', x1: left, y1: bottom, x2: right, y2: bottom, ink: 'axis' });
  const count = points.length;
  const inner = right - left - 16;
  const places = points.map((p, i) => ({
    x: count === 1 ? (left + right) / 2 : left + 8 + (inner * i) / (count - 1),
    y: bottom - (Math.max(0, p.value) / axis.top) * (bottom - top),
  }));
  if (spec.shape === 'area' && count > 1) marks.push({ t: 'area', points: places, floor: bottom, ink, opacity: 0.14 });
  if (count > 1) marks.push({ t: 'line', points: places, ink, width: 2 });
  places.forEach((at, i) => {
    if (count <= 24 || i === count - 1) marks.push({ t: 'dot', x: at.x, y: at.y, r: 4, ink, tip: tip(points[i], unit) });
  });
  if (spec.values) {
    for (const i of [...new Set([count - 1, indexOfMax(points)])]) {
      marks.push({ t: 'text', x: places[i].x, y: places[i].y - 13, text: format(points[i].value, unit), ink: 'label', size: 11, bold: i === count - 1, anchor: 'middle', room: 90 });
    }
  }
  const band = count === 1 ? right - left : inner / (count - 1);
  const step = every(points.map((p) => p.label), band, 11);
  for (let i = 0; i < count; i += step) {
    marks.push({ t: 'text', x: places[i].x, y: bottom + 10, text: points[i].label, ink: 'secondary', size: 11, bold: false, anchor: 'middle', room: Math.max(24, band * step - 4) });
  }
}

/** Le fette: le positive in ordine; oltre sei, le cinque piu' grandi e il resto in "Altro". */
export function parts(points) {
  const positive = points.filter((p) => p.value > 0);
  if (positive.length <= MOST_SLICES) return positive.map((p, i) => ({ label: p.label, value: p.value, ink: `s${i + 1}` }));
  const biggest = [...positive].sort((a, b) => b.value - a.value).slice(0, MOST_SLICES - 1);
  const rest = positive.filter((p) => !biggest.includes(p)).reduce((sum, p) => sum + p.value, 0);
  return [...biggest.map((p, i) => ({ label: p.label, value: p.value, ink: `s${i + 1}` })), { label: L.T('Altro'), value: rest, ink: 'other' }];
}

function slices(marks, spec, room) {
  const list = parts(spec.points);
  const total = list.reduce((sum, p) => sum + p.value, 0);
  if (total <= 0) {
    marks.push({ t: 'text', x: (room.left + room.right) / 2, y: (room.top + room.bottom) / 2, text: L.T('Valori a zero: niente da dividere'), ink: 'tertiary', size: 12, bold: false, anchor: 'middle', room: room.right - room.left });
    return;
  }
  const donut = spec.shape === 'donut';
  const wide = room.right - room.left;
  const tall = room.bottom - room.top;
  const numbers = list.map((p) => (spec.values ? `${format(p.value, spec.unit)} · ${percent(p.value, total)}` : percent(p.value, total)));
  const numberRoom = Math.max(...numbers.map((t) => estimate(t, 11.5))) + 4;
  const nameRoom = Math.min(Math.max(...list.map((p) => estimate(p.label, 11.5))) + 8, 160);
  const legend = 16 + nameRoom + 10 + numberRoom;
  const row = 20;
  const side = wide - legend - 18 >= Math.min(tall, 90);
  let diameter; let cx; let cy; let x0; let y0;
  if (side) {
    diameter = Math.max(40, Math.min(tall, wide - legend - 18));
    cx = room.left + diameter / 2;
    cy = room.top + tall / 2;
    x0 = room.left + diameter + 18;
    y0 = cy - ((list.length - 1) * row) / 2;
  } else {
    diameter = Math.max(40, Math.min(wide, tall - list.length * row - 8));
    cx = room.left + wide / 2;
    cy = room.top + diameter / 2;
    x0 = room.left + Math.max(0, (wide - legend) / 2);
    y0 = room.top + diameter + 8 + row / 2;
  }
  const radius = diameter / 2;
  const hole = donut ? radius * 0.62 : 0;
  let start = 0;
  for (const p of list) {
    const sweep = (p.value / total) * Math.PI * 2;
    marks.push({ t: 'slice', x: cx, y: cy, r: radius, inner: hole, start, sweep, ink: p.ink, tip: `${p.label}: ${format(p.value, spec.unit)} (${percent(p.value, total)})` });
    start += sweep;
  }
  if (donut && hole >= 22) {
    const size = Math.min(Math.max(hole / 2.6, 12), 20);
    marks.push({ t: 'text', x: cx, y: cy - 6, text: format(total, spec.unit), ink: 'label', size, bold: true, anchor: 'middle', room: hole * 2 - 10 });
    marks.push({ t: 'text', x: cx, y: cy + size / 2 + 5, text: L.T('Totale'), ink: 'tertiary', size: 10.5, bold: false, anchor: 'middle', room: hole * 2 - 10 });
  }
  const right = x0 + legend;
  list.forEach((p, i) => {
    const y = y0 + i * row;
    marks.push({ t: 'swatch', x: x0, y: y - 5, size: 10, ink: p.ink });
    marks.push({ t: 'text', x: x0 + 16, y, text: p.label, ink: 'secondary', size: 11.5, bold: false, anchor: 'start', room: nameRoom });
    marks.push({ t: 'text', x: right, y, text: numbers[i], ink: 'label', size: 11.5, bold: false, anchor: 'end', room: numberRoom });
  });
}

// ------------------------------------------------------------------ l'SVG

const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const n = (v) => (Math.round(v * 10) / 10).toString();
const fill = (ink) => `var(--chart-${ink})`;

let measurer = null;
/** La larghezza vera di un testo nel carattere della nota: per accorciarlo coi puntini. */
function width(text, size, bold) {
  measurer ??= document.createElement('canvas').getContext('2d');
  const family = getComputedStyle(document.documentElement).getPropertyValue('--font-text').trim() || 'system-ui, sans-serif';
  measurer.font = `${bold ? 600 : 400} ${size}px ${family}`;
  return measurer.measureText(text).width;
}

function fit(text, room, size, bold) {
  if (width(text, size, bold) <= room) return text;
  let shown = text;
  while (shown.length > 1 && width(`${shown}…`, size, bold) > room) shown = shown.slice(0, -1);
  return `${shown}…`;
}

const on = (x, y, r, a) => [x + r * Math.sin(a), y - r * Math.cos(a)];

function barPath(m) {
  const { x, y, w, h } = m;
  if (m.end === 'top') {
    const r = Math.min(4, h, w / 2);
    return `M${n(x)},${n(y + h)} V${n(y + r)} A${n(r)},${n(r)} 0 0 1 ${n(x + r)},${n(y)} H${n(x + w - r)} A${n(r)},${n(r)} 0 0 1 ${n(x + w)},${n(y + r)} V${n(y + h)} Z`;
  }
  const r = Math.min(4, w, h / 2);
  return `M${n(x)},${n(y)} H${n(x + w - r)} A${n(r)},${n(r)} 0 0 1 ${n(x + w)},${n(y + r)} V${n(y + h - r)} A${n(r)},${n(r)} 0 0 1 ${n(x + w - r)},${n(y + h)} H${n(x)} Z`;
}

function slicePath(m) {
  if (m.sweep >= Math.PI * 2 - 1e-4) {
    const ring = (r) => `M${n(m.x)},${n(m.y - r)} A${n(r)},${n(r)} 0 1 1 ${n(m.x - 0.01)},${n(m.y - r)} Z`;
    return m.inner > 0 ? `${ring(m.r)} ${ring(m.inner)}` : ring(m.r);
  }
  const large = m.sweep > Math.PI ? 1 : 0;
  const [ox1, oy1] = on(m.x, m.y, m.r, m.start);
  const [ox2, oy2] = on(m.x, m.y, m.r, m.start + m.sweep);
  if (m.inner > 0) {
    const [ix1, iy1] = on(m.x, m.y, m.inner, m.start);
    const [ix2, iy2] = on(m.x, m.y, m.inner, m.start + m.sweep);
    return `M${n(ix1)},${n(iy1)} L${n(ox1)},${n(oy1)} A${n(m.r)},${n(m.r)} 0 ${large} 1 ${n(ox2)},${n(oy2)} L${n(ix2)},${n(iy2)} A${n(m.inner)},${n(m.inner)} 0 ${large} 0 ${n(ix1)},${n(iy1)} Z`;
  }
  return `M${n(m.x)},${n(m.y)} L${n(ox1)},${n(oy1)} A${n(m.r)},${n(m.r)} 0 ${large} 1 ${n(ox2)},${n(oy2)} Z`;
}

const titleOf = (text) => (text ? `<title>${esc(text)}</title>` : '');

export function chartSvg(text, width0, height0) {
  const spec = readChart(text);
  const { width: w, height: h, marks } = layoutChart(spec, width0, height0);
  const out = [];
  for (const m of marks) {
    switch (m.t) {
      case 'rule': {
        const flat = Math.abs(m.y1 - m.y2) < 0.5;
        const [x1, x2] = flat ? [m.x1, m.x2] : [Math.round(m.x1) + 0.5, Math.round(m.x2) + 0.5];
        const [y1, y2] = flat ? [Math.round(m.y1) + 0.5, Math.round(m.y2) + 0.5] : [m.y1, m.y2];
        out.push(`<line x1="${n(x1)}" y1="${n(y1)}" x2="${n(x2)}" y2="${n(y2)}" class="dn-chart-${m.ink}"/>`);
        break;
      }
      case 'bar':
        if (m.w > 0.2 && m.h > 0.2) out.push(`<path d="${barPath(m)}" fill="${fill(m.ink)}" class="dn-chart-mark">${titleOf(m.tip)}</path>`);
        break;
      case 'area': {
        const pts = [...m.points, { x: m.points[m.points.length - 1].x, y: m.floor }, { x: m.points[0].x, y: m.floor }];
        out.push(`<path d="M${pts.map((p) => `${n(p.x)},${n(p.y)}`).join(' L')} Z" fill="${fill(m.ink)}" fill-opacity="${m.opacity}"/>`);
        break;
      }
      case 'line':
        out.push(`<polyline points="${m.points.map((p) => `${n(p.x)},${n(p.y)}`).join(' ')}" fill="none" stroke="${fill(m.ink)}" stroke-width="${m.width}" stroke-linejoin="round" stroke-linecap="round"/>`);
        break;
      case 'dot':
        out.push(`<g class="dn-chart-mark">${titleOf(m.tip)}<circle cx="${n(m.x)}" cy="${n(m.y)}" r="${m.r + 2}" class="dn-chart-ring"/><circle cx="${n(m.x)}" cy="${n(m.y)}" r="${m.r}" fill="${fill(m.ink)}"/><circle cx="${n(m.x)}" cy="${n(m.y)}" r="12" fill="transparent"/></g>`);
        break;
      case 'slice':
        if (m.sweep > 0) out.push(`<path d="${slicePath(m)}" fill="${fill(m.ink)}" fill-rule="evenodd" class="dn-chart-slice dn-chart-mark">${titleOf(m.tip)}</path>`);
        break;
      case 'swatch':
        out.push(`<rect x="${n(m.x)}" y="${n(m.y)}" width="${m.size}" height="${m.size}" rx="2.5" fill="${fill(m.ink)}"/>`);
        break;
      case 'text': {
        if (!m.text || m.room <= 4) break;
        const shown = fit(m.text, m.room, m.size, m.bold);
        out.push(`<text x="${n(m.x)}" y="${n(m.y)}" text-anchor="${m.anchor}" dominant-baseline="central" font-size="${m.size}"${m.bold ? ' font-weight="600"' : ''} class="dn-chart-${m.ink}">${shown !== m.text ? `<title>${esc(m.text)}</title>` : ''}${esc(shown)}</text>`);
        break;
      }
      default:
        break;
    }
  }
  return `<svg xmlns="http://www.w3.org/2000/svg" class="dn-chart" viewBox="0 0 ${n(w)} ${n(h)}" width="${n(w)}" height="${n(h)}">${out.join('')}</svg>`;
}
