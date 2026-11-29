// Dove passano i cavi: ad angolo retto, da lato a lato delle schede. Come i collegamenti di
// draw.io, un capo e' libero (esce dal lato rivolto verso l'altro apparato, e cambia lato se
// gli apparati si spostano) o fissato a un lato scelto a mano, dove resta. Su uno switch
// (router, firewall) con le porte il cavo esce dalla colonna della sua porta; sugli altri
// apparati i cavi dello stesso lato si dividono il lato in ordine, perche' non si incrocino
// appena usciti. Il gomito gira a meta' strada, o dove non attraversa altre schede e non corre
// sopra a un altro cavo; due lati che non si guardano si raggiungono girando attorno.

import { rectOf, bodyOf, portCell, portOf, zeroBased, physical, SIDES } from './model.js';

/** Quanto stanno lontani dagli angoli i capi distribuiti su un lato. */
const EDGE_PAD = 14;
/** L'aria che un cavo lascia attorno alle schede che non sono le sue. */
const AIR = 8;
/** Il passo delle corsie provate per il gomito. */
const LANE = 8;
/** Due cavi paralleli a meno di cosi' si confondono. */
const CLOSE = 5;
/** Quanto costa, nella scelta del gomito, attraversare una scheda, incrociare un cavo, correre sopra a un altro. */
const COST_BOX = 10;
const COST_CROSS = 4;
const COST_BUSY = 9;

/** Il tratto di aria che un cavo tiene dritto uscendo da una porta, quando se ne sposta il primo tratto. */
const STUB = 16;

/** Toglie i punti doppi e quelli in mezzo a due tratti allineati. */
export function simplify(points) {
  const out = [];
  for (const p of points) {
    const last = out[out.length - 1];
    if (last && Math.abs(last.x - p.x) < 0.5 && Math.abs(last.y - p.y) < 0.5) continue;
    out.push({ x: p.x, y: p.y });
    while (out.length >= 3) {
      const [a, b, c] = out.slice(-3);
      const straight = (Math.abs(a.x - b.x) < 0.5 && Math.abs(b.x - c.x) < 0.5) || (Math.abs(a.y - b.y) < 0.5 && Math.abs(b.y - c.y) < 0.5);
      if (!straight) break;
      out.splice(out.length - 2, 1);
    }
  }
  return out;
}

/** Verso dove si esce da un lato della scheda. */
const OUTWARD = { top: { x: 0, y: -1 }, bottom: { x: 0, y: 1 }, left: { x: -1, y: 0 }, right: { x: 1, y: 0 } };

/** Quanto un punto sta fuori dal lato di un capo (negativo: dietro la porta, dentro la scheda). */
const outside = (pt, end, side) => {
  const out = OUTWARD[side];
  return out ? (pt.x - end.x) * out.x + (pt.y - end.y) * out.y : Infinity;
};

/**
 * I punti disegnati a mano che si possono ancora usare: quelli rimasti dietro una porta (davanti
 * alla scheda c'era il tratto, poi l'apparato si e' spostato) si lasciano, perche' il cavo
 * dovrebbe attraversare la scheda per raggiungerli. Se non ne resta nessuno, il cavo va col
 * percorso automatico finche' non lo si ridisegna.
 */
export function usable(points, pa, sideA, pb, sideB) {
  let from = 0;
  let to = points.length;
  while (from < to && outside(points[from], pa, sideA) < 4) from++;
  while (to > from && outside(points[to - 1], pb, sideB) < 4) to--;
  return points.slice(from, to);
}

/**
 * Una spezzata ad angolo retto che passa dai punti dati: dove due punti non sono allineati si
 * aggiunge il gomito. Si esce dal primo capo e si entra nell'ultimo di traverso al loro lato.
 */
export function orthogonal(points, sideA, sideB) {
  const out = [points[0]];
  for (let i = 1; i < points.length; i++) {
    const p = out[out.length - 1];
    const q = points[i];
    if (Math.abs(p.x - q.x) >= 0.5 && Math.abs(p.y - q.y) >= 0.5) {
      let verticalFirst;
      // dal primo capo si esce di traverso al suo lato, nell'ultimo si entra di traverso al suo
      if (i === 1) verticalFirst = vertical(sideA);
      else if (i === points.length - 1) verticalFirst = !vertical(sideB);
      else {
        const before = out[out.length - 2];
        verticalFirst = before ? Math.abs(before.y - p.y) < 0.5 : true;
      }
      out.push(verticalFirst ? { x: p.x, y: q.y } : { x: q.x, y: p.y });
    }
    out.push(q);
  }
  return simplify(out);
}

/**
 * Sposta il tratto i della spezzata (orizzontale: in su o in giu', verticale: a destra o a
 * sinistra) alla quota at, lasciando fermi i due capi: se il tratto tocca un capo, un pezzetto
 * dritto esce ancora dalla porta e il tratto spostato ci si aggancia con un gomito. Con i lati
 * dei capi (sides: { a, b }), un tratto accanto a una porta non si porta dietro la porta: il cavo
 * ne esce sempre di almeno un pezzetto. Torna la spezzata nuova (capi compresi).
 */
export function moveSegment(points, i, at, sides = null) {
  const p = points[i];
  const q = points[i + 1];
  const horizontal = Math.abs(p.y - q.y) < 0.5;
  const segments = points.length - 1;
  if (sides) {
    const axis = horizontal ? 'y' : 'x';
    let low = -Infinity;
    let high = Infinity;
    const keep = (end, side) => {
      const out = OUTWARD[side]?.[axis];
      if (!out) return;
      const limit = end[axis] + out * STUB;
      if (out > 0) low = Math.max(low, limit);
      else high = Math.min(high, limit);
    };
    if (i === 1) keep(points[0], sides.a);
    if (i === segments - 2) keep(points[segments], sides.b);
    at = low > high ? (low + high) / 2 : Math.min(high, Math.max(low, at));
  }
  const set = (pt) => (horizontal ? { x: pt.x, y: at } : { x: at, y: pt.y });
  const along = (from, to, d) => {
    const length = Math.hypot(to.x - from.x, to.y - from.y) || 1;
    const step = Math.min(d, length / 3);
    return { x: from.x + ((to.x - from.x) * step) / length, y: from.y + ((to.y - from.y) * step) / length };
  };
  const out = points.map((pt) => ({ ...pt }));
  const first = i === 0;
  const last = i + 1 === segments;
  if (!first && !last) {
    out[i] = set(p);
    out[i + 1] = set(q);
    return simplify(out);
  }
  const head = first ? along(p, q, STUB) : null;
  const tail = last ? along(q, p, STUB) : null;
  const middle = [first ? set(head) : set(p), last ? set(tail) : set(q)];
  const before = first ? [p, head] : out.slice(0, i);
  const after = last ? [tail, q] : out.slice(i + 2);
  return simplify([...before, ...middle, ...after]);
}

/**
 * Il lato di una scheda rivolto verso l'altra, come un capo libero di draw.io: quello sull'asse
 * dove le due schede sono piu' lontane (a parita', sopra o sotto: le mappe vanno dall'alto in
 * basso). Un capo su una porta esce da sopra o da sotto appena c'e' posto, perche' li' il cavo
 * parte dalla colonna della sua presa. Schede che si toccano o si sovrappongono: decidono i
 * centri, e il cavo si vede lo stesso.
 */
export function nearestSide(r, o, port = false) {
  const gx = Math.max(o.x - (r.x + r.w), r.x - (o.x + o.w));
  const gy = Math.max(o.y - (r.y + r.h), r.y - (o.y + o.h));
  const dx = o.x + o.w / 2 - (r.x + r.w / 2);
  const dy = o.y + o.h / 2 - (r.y + r.h / 2);
  let down;
  if (port && gy >= 24) down = true;
  else if (gx <= 0 && gy <= 0) down = Math.abs(dy) * (r.w + o.w) >= Math.abs(dx) * (r.h + o.h);
  else down = gy >= gx;
  return down ? (dy >= 0 ? 'bottom' : 'top') : (dx >= 0 ? 'right' : 'left');
}

const OPPOSITE = { top: 'bottom', bottom: 'top', left: 'right', right: 'left' };

/** I due lati si guardano: opposti, e l'altro capo sta davanti al primo. */
const facing = (pa, sideA, pb, sideB) => OPPOSITE[sideA] === sideB && outside(pb, pa, sideA) > 0;

/** Un tratto ad angolo retto passa dentro un rettangolo (il bordo non conta). */
function cuts(p, q, r) {
  return Math.min(p.x, q.x) < r.x + r.w - 0.5 && Math.max(p.x, q.x) > r.x + 0.5
    && Math.min(p.y, q.y) < r.y + r.h - 0.5 && Math.max(p.y, q.y) > r.y + 0.5;
}

/**
 * La strada fra due lati che non si guardano (fissati a mano, o schede di traverso): si esce di
 * un pezzetto da ciascun lato e si prende la spezzata piu' corta, con meno gomiti, che non
 * rientra nelle due schede, girando loro attorno se serve. Come i connettori ortogonali di draw.io.
 * ra e rb sono i corpi; wa e wb le schede intere, linguetta compresa, che il cavo evita anche
 * lei (tranne nel tratto che esce dalla sua scheda).
 */
export function detour(pa, sideA, pb, sideB, ra, rb, wa = ra, wb = rb) {
  const reach = 22;
  const step = (p, side) => ({ x: p.x + OUTWARD[side].x * reach, y: p.y + OUTWARD[side].y * reach });
  const s = step(pa, sideA);
  const t = step(pb, sideB);
  const xs = [s.x, t.x, (s.x + t.x) / 2, Math.min(wa.x, wb.x) - reach, Math.max(wa.x + wa.w, wb.x + wb.w) + reach];
  const ys = [s.y, t.y, (s.y + t.y) / 2, Math.min(wa.y, wb.y) - reach, Math.max(wa.y + wa.h, wb.y + wb.h) + reach];
  const middles = [[{ x: s.x, y: t.y }], [{ x: t.x, y: s.y }]];
  for (const y of ys) middles.push([{ x: s.x, y }, { x: t.x, y }]);
  for (const x of xs) middles.push([{ x, y: s.y }, { x, y: t.y }]);
  let best = null;
  for (const middle of middles) {
    const points = simplify([pa, s, ...middle, t, pb]);
    let cost = (points.length - 2) * 30;
    for (let i = 1; i < points.length; i++) {
      const p = points[i - 1];
      const q = points[i];
      cost += Math.abs(q.x - p.x) + Math.abs(q.y - p.y);
      if (cuts(p, q, ra) || cuts(p, q, rb)) cost += 100000;
      // sopra la linguetta o l'intestazione di una scheda: meglio di no
      if ((i > 1 && cuts(p, q, wa)) || (i < points.length - 1 && cuts(p, q, wb))) cost += 2000;
    }
    if (!best || cost < best.cost) best = { points, cost };
  }
  return best.points;
}

const vertical = (side) => side === 'top' || side === 'bottom';

/** Il punto di un lato del corpo della scheda alla posizione data (x per sopra/sotto, y per i fianchi). */
function onSide(body, side, at) {
  switch (side) {
    case 'top': return { x: at, y: body.y };
    case 'bottom': return { x: at, y: body.y + body.h };
    case 'left': return { x: body.x, y: at };
    default: return { x: body.x + body.w, y: at };
  }
}

/** Le caselle della mappa con le schede: per sapere in fretta cosa c'e' vicino a un segmento. */
class Boxes {
  constructor(rects) {
    this.cell = 160;
    this.cells = new Map();
    for (const rect of rects) {
      const r = { ...rect, x: rect.x - AIR, y: rect.y - AIR, w: rect.w + AIR * 2, h: rect.h + AIR * 2 };
      for (let x = Math.floor(r.x / this.cell); x <= Math.floor((r.x + r.w) / this.cell); x++) {
        for (let y = Math.floor(r.y / this.cell); y <= Math.floor((r.y + r.h) / this.cell); y++) {
          const key = x * 1_000_003 + y;
          if (!this.cells.has(key)) this.cells.set(key, []);
          this.cells.get(key).push(r);
        }
      }
    }
  }

  /** Quante schede (non quelle dei due capi) attraversa il segmento dritto da p a q. */
  crossings(p, q, skip) {
    const x0 = Math.min(p.x, q.x);
    const x1 = Math.max(p.x, q.x);
    const y0 = Math.min(p.y, q.y);
    const y1 = Math.max(p.y, q.y);
    const seen = new Set();
    let count = 0;
    for (let x = Math.floor(x0 / this.cell); x <= Math.floor(x1 / this.cell); x++) {
      for (let y = Math.floor(y0 / this.cell); y <= Math.floor(y1 / this.cell); y++) {
        for (const r of this.cells.get(x * 1_000_003 + y) ?? []) {
          if (seen.has(r) || skip.has(r.id)) continue;
          seen.add(r);
          if (x1 > r.x && x0 < r.x + r.w && y1 > r.y && y0 < r.y + r.h) count++;
        }
      }
    }
    return count;
  }
}

/**
 * I tratti gia' tracciati: per non mettere due gomiti uno sopra l'altro e per contare quanti
 * cavi incrocia una strada nuova. Con piu' cavi che escono dallo stesso lato (uno switch e i
 * suoi PC) vince cosi' la forma a L annidate: chi va piu' lontano gira piu' vicino all'apparato.
 */
class Lanes {
  constructor() {
    this.across = [];
    this.along = [];
    this.segments = [];
  }

  /** Quanti tratti gia' tracciati incrocia la spezzata (non contano i capi che si toccano). */
  crossings(points) {
    let count = 0;
    for (let i = 1; i < points.length; i++) {
      const p = points[i - 1];
      const q = points[i];
      const horizontal = Math.abs(p.y - q.y) < 0.5;
      for (const seg of this.segments) {
        if (seg.horizontal === horizontal) continue;
        const [h, v] = horizontal ? [{ p, q }, seg] : [seg, { p, q }];
        const y = h.p.y;
        const x = v.p.x;
        const inH = x > Math.min(h.p.x, h.q.x) + 0.5 && x < Math.max(h.p.x, h.q.x) - 0.5;
        const inV = y > Math.min(v.p.y, v.q.y) + 0.5 && y < Math.max(v.p.y, v.q.y) - 0.5;
        if (inH && inV) count++;
      }
    }
    return count;
  }

  trace(points) {
    for (let i = 1; i < points.length; i++) {
      const p = points[i - 1];
      const q = points[i];
      this.segments.push({ p, q, horizontal: Math.abs(p.y - q.y) < 0.5 });
    }
  }

  /** Il tratto orizzontale a quota y fra x0 e x1 (o verticale a x fra y0 e y1) corre sopra a un altro? */
  busy(horizontal, at, from, to) {
    const list = horizontal ? this.across : this.along;
    const lo = Math.min(from, to);
    const hi = Math.max(from, to);
    return list.some((lane) => Math.abs(lane.at - at) < CLOSE && Math.min(hi, lane.hi) - Math.max(lo, lane.lo) > 2);
  }

  add(horizontal, at, from, to) {
    (horizontal ? this.across : this.along).push({ at, lo: Math.min(from, to), hi: Math.max(from, to) });
  }
}

/** I tratti di una spezzata, con direzione e normale: le etichette ci si appoggiano. */
export function segmentsOf(points) {
  const out = [];
  for (let i = 1; i < points.length; i++) {
    const p = points[i - 1];
    const q = points[i];
    const dx = q.x - p.x;
    const dy = q.y - p.y;
    const length = Math.hypot(dx, dy);
    if (length < 0.5) continue;
    const ux = dx / length;
    const uy = dy / length;
    out.push({ p, q, ux, uy, nx: -uy, ny: ux, length, mid: { x: (p.x + q.x) / 2, y: (p.y + q.y) / 2 } });
  }
  return out;
}

/**
 * Le strade di tutti i cavi della mappa. tabEnd(node): fin dove arriva la linguetta (i cavi
 * dall'alto entrano a destra di lei). quick: durante un trascinamento i gomiti stanno a meta'
 * strada, senza cercare posto. Torna, per cavo, { points, segs, ends } (null solo se manca un
 * capo): ends.a e ends.b dicono lato, se e' fissato a mano (fixed), punto e porta di ciascun capo.
 */
export function cableRoutes(map, { tabEnd = () => 0, quick = false } = {}) {
  const nodes = new Map(map.nodes.map((node) => [node.id, node]));
  const bodies = new Map(map.nodes.map((node) => [node.id, bodyOf(node)]));
  const routes = new Map();
  const pending = [];
  const buckets = new Map();
  const zero = zeroBased(map);

  // i lati e, dove c'e' la porta giusta, il punto; gli altri capi aspettano il loro turno
  for (const link of map.links) {
    const a = nodes.get(link.a);
    const b = nodes.get(link.b);
    if (!a || !b || a === b) {
      routes.set(link.id, null);
      continue;
    }
    const entry = { link, a, b, ends: {} };
    for (const [end, node, other, label, chosen] of [['a', a, b, link.pa, link.sa], ['b', b, a, link.pb, link.sb]]) {
      const named = physical(link) ? portOf(node, label, zero.get(node.id)) : null;
      const cell = named ? portCell(node, named.n, named.kind) : null;
      // il lato fissato a mano resta; un capo libero va sul lato rivolto all'altro apparato
      const fixed = SIDES.includes(chosen);
      const side = fixed ? chosen : nearestSide(bodies.get(node.id), bodies.get(other.id), !!cell);
      const info = { node, side, fixed, point: null, port: null, anchored: false };
      entry.ends[end] = info;
      // la porta si accende comunque sul pannello; il cavo ci si attacca se esce da sopra o da sotto
      if (cell) info.port = { number: named.n, kind: named.kind, key: cell.key, cell };
      if (cell && vertical(info.side)) {
        info.point = onSide(bodies.get(node.id), info.side, node.x + cell.ax);
        info.anchored = true;
        continue;
      }
      const key = `${node.id}:${info.side}`;
      if (!buckets.has(key)) buckets.set(key, []);
      const o = rectOf(other);
      buckets.get(key).push({ info, toward: vertical(info.side) ? o.x + o.w / 2 : o.y + o.h / 2 });
    }
    pending.push(entry);
  }

  // i capi senza porta si dividono il loro lato, in ordine di dove va l'altro capo
  for (const [key, list] of buckets) {
    const node = nodes.get(key.slice(0, key.lastIndexOf(':')));
    const side = key.slice(key.lastIndexOf(':') + 1);
    const body = bodies.get(node.id);
    list.sort((p, q) => p.toward - q.toward);
    let from;
    let to;
    if (vertical(side)) {
      from = body.x + EDGE_PAD;
      to = body.x + body.w - EDGE_PAD;
      // dall'alto si entra a destra della linguetta, se c'e' posto
      const tab = side === 'top' ? node.x + tabEnd(node) + 10 : from;
      if (to - tab >= 24) from = Math.max(from, tab);
    } else {
      from = body.y + 12;
      to = body.y + body.h - 12;
    }
    const middle = vertical(side) ? body.x + body.w / 2 : body.y + body.h / 2;
    list.forEach((item, index) => {
      const at = list.length === 1
        ? Math.min(to, Math.max(from, middle))
        : from + ((index + 1) * (to - from)) / (list.length + 1);
      item.info.point = onSide(body, side, at);
    });
  }

  // le strade: dritte se i capi sono allineati, altrimenti con un gomito dove c'e' posto
  const boxes = quick ? null : new Boxes(map.nodes.map((node) => ({ ...rectOf(node), id: node.id })));
  const lanes = new Lanes();
  for (const entry of pending) {
    const { a, b, ends } = entry;
    const pa = ends.a.point;
    const pb = ends.b.point;
    const skip = new Set([a.id, b.id]);
    const down = vertical(ends.a.side);
    let points;
    const drawn = entry.link.points?.length ? usable(entry.link.points, pa, ends.a.side, pb, ends.b.side) : [];
    if (drawn.length) {
      // disegnato a mano: i suoi punti, ad angolo retto, attaccati ai capi dove sono adesso
      points = orthogonal([pa, ...drawn, pb], ends.a.side, ends.b.side);
      entry.manual = true;
    } else if (!facing(pa, ends.a.side, pb, ends.b.side)) {
      // lati che non si guardano: si gira attorno alle schede
      points = detour(pa, ends.a.side, pb, ends.b.side, bodies.get(a.id), bodies.get(b.id), rectOf(a), rectOf(b));
    } else if (down ? Math.abs(pa.x - pb.x) < 0.5 : Math.abs(pa.y - pb.y) < 0.5) {
      points = [pa, pb];
    } else {
      const start = down ? pa.y : pa.x;
      const end = down ? pb.y : pb.x;
      const middle = Math.round((start + end) / 2);
      const lo = Math.min(start, end) + 10;
      const hi = Math.max(start, end) - 10;
      const tries = [middle];
      if (!quick) {
        for (let d = LANE; d <= Math.max(0, (hi - lo) / 2); d += LANE) tries.push(middle - d, middle + d);
      }
      const bend = (at) => (down
        ? [pa, { x: pa.x, y: at }, { x: pb.x, y: at }, pb]
        : [pa, { x: at, y: pa.y }, { x: at, y: pb.y }, pb]);
      let best = null;
      for (const at of tries) {
        if (tries.length > 1 && (at < lo || at > hi)) continue;
        const candidate = bend(at);
        let cost = 0;
        if (boxes) {
          for (let i = 1; i < candidate.length; i++) cost += boxes.crossings(candidate[i - 1], candidate[i], skip) * COST_BOX;
          cost += lanes.crossings(candidate) * COST_CROSS;
        }
        if (lanes.busy(down, at, down ? pa.x : pa.y, down ? pb.x : pb.y)) cost += COST_BUSY;
        cost += Math.abs(at - middle) / 200;
        if (!best || cost < best.cost) best = { at, points: candidate, cost };
        if (cost < 0.05) break;
      }
      points = best.points;
      lanes.add(down, best.at, down ? pa.x : pa.y, down ? pb.x : pb.y);
    }
    if (boxes) lanes.trace(points);
    const segs = segmentsOf(points);
    if (segs.length === 0) {
      routes.set(entry.link.id, null);
      continue;
    }
    routes.set(entry.link.id, { points, segs, ends, manual: !!entry.manual });
  }
  return routes;
}

/** Distanza di un punto da un segmento (per capire se un clic e' su un cavo). */
export function distanceToSegment(point, p, q) {
  const dx = q.x - p.x;
  const dy = q.y - p.y;
  const length = dx * dx + dy * dy;
  const t = length ? Math.max(0, Math.min(1, ((point.x - p.x) * dx + (point.y - p.y) * dy) / length)) : 0;
  return Math.hypot(point.x - (p.x + t * dx), point.y - (p.y + t * dy));
}

export const intersects = (a, b) => a.x < b.x + b.w && a.x + a.w > b.x && a.y < b.y + b.h && a.y + a.h > b.y;

export function normalizeRect(x0, y0, x1, y1) {
  return { x: Math.min(x0, x1), y: Math.min(y0, y1), w: Math.abs(x1 - x0), h: Math.abs(y1 - y0) };
}
