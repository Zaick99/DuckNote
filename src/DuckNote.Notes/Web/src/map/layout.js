// "Disponi": la rete in piedi, dall'alto in basso (o distesa, da sinistra a destra). Si parte
// dall'apparato piu' "a monte" di ogni gruppo collegato (Internet, poi firewall, router, switch...)
// e si scende lungo i cavi: ogni apparato sta sopra (o a sinistra di) quelli che gli dipendono,
// centrato. Le foglie numerose (i PC di uno switch) vanno in una griglia sotto al loro apparato
// invece che in una riga lunghissima. Gli apparati senza cavi finiscono in una griglia in fondo.

import { sizeOf } from './model.js';

const RANK = {
  internet: 0, firewall: 1, router: 2, switch: 3, ap: 4, hypervisor: 5, server: 5, nas: 5,
  ups: 6, vm: 6, container: 6, pc: 6, laptop: 6, phone: 6, printer: 6, camera: 6, iot: 6, other: 7,
};
const GAP_X = 48;
const GAP_Y = 88;
const LEAF_GAP_Y = 28;
const COMPONENT_GAP = 96;

const rank = (node) => RANK[node.kind] ?? 7;
export const byRank = (a, b) => rank(a) - rank(b) || a.name.localeCompare(b.name, 'it', { numeric: true });

/**
 * L'albero della mappa, lo stesso di Disponi: da ogni apparato "a monte" (Internet, poi firewall,
 * router, switch...) si scende lungo i cavi, in ampiezza. children: chi sta sotto a ogni
 * apparato; parent: sopra a chi sta; order: dall'alto in basso; trees: le radici con dei cavi;
 * loose: gli apparati senza cavi. Serve a Disponi, alle bolle e a "nascondi con quello che ha sotto".
 */
export function forest(map, only = null) {
  const nodes = map.nodes.filter((node) => !only || only.has(node.id));
  const byId = new Map(nodes.map((node) => [node.id, node]));
  const near = new Map(nodes.map((node) => [node.id, []]));
  for (const link of map.links) {
    if (byId.has(link.a) && byId.has(link.b) && link.a !== link.b) {
      near.get(link.a).push(link.b);
      near.get(link.b).push(link.a);
    }
  }

  const seen = new Set();
  const children = new Map();
  const parent = new Map();
  const order = [];
  const trees = [];
  const loose = [];
  const roots = [...nodes].sort((a, b) => byRank(a, b) || near.get(b.id).length - near.get(a.id).length);
  for (const root of roots) {
    if (seen.has(root.id)) continue;
    seen.add(root.id);
    if (near.get(root.id).length === 0) {
      children.set(root.id, []);
      order.push(root.id);
      loose.push(root);
      continue;
    }
    const queue = [root.id];
    while (queue.length) {
      const id = queue.shift();
      order.push(id);
      const kids = near.get(id).filter((other) => !seen.has(other)).map((other) => byId.get(other));
      const unique = [...new Map(kids.map((kid) => [kid.id, kid])).values()].sort(byRank);
      for (const kid of unique) {
        seen.add(kid.id);
        parent.set(kid.id, id);
      }
      children.set(id, unique.map((kid) => kid.id));
      queue.push(...unique.map((kid) => kid.id));
    }
    trees.push(root.id);
  }
  return { byId, children, parent, order, trees, loose };
}

/** Tutti gli apparati sotto a uno (figli, nipoti...), dall'albero di forest(). */
export function under(tree, id) {
  const out = [];
  const stack = [...(tree.children.get(id) ?? [])];
  while (stack.length) {
    const next = stack.pop();
    out.push(next);
    stack.push(...(tree.children.get(next) ?? []));
  }
  return out;
}

/**
 * Le nuove posizioni (angolo in alto a sinistra) degli apparati dati, o di tutti. orient 'down':
 * dall'alto in basso, ogni livello una riga; 'right': da sinistra a destra, ogni livello una
 * colonna (lo stesso disegno con i due assi scambiati, misure delle schede comprese).
 */
export function arrange(map, only = null, orient = 'down') {
  const tree = forest(map, only);
  const { byId, children } = tree;
  if (byId.size < 2) return null;
  const across = orient === 'right';
  const measure = across
    ? (node) => {
      const size = sizeOf(node);
      return { w: size.h, h: size.w };
    }
    : sizeOf;

  const positions = new Map();
  let x = 0;
  let bottom = 0;
  for (const root of tree.trees) {
    const part = block(root, children, byId, measure);
    part.place(x, 0, positions);
    x += part.w + COMPONENT_GAP;
    bottom = Math.max(bottom, part.h);
  }
  if (tree.loose.length) {
    const grid = gridBlock(tree.loose.sort(byRank).map((node) => node.id), byId, measure);
    const width = Math.max(x - COMPONENT_GAP, grid.w);
    grid.place(tree.trees.length ? (width - grid.w) / 2 : 0, tree.trees.length ? bottom + GAP_Y * 1.5 : 0, positions);
  }
  if (!across) return positions;
  const turned = new Map();
  for (const [id, p] of positions) turned.set(id, { x: p.y, y: p.x });
  return turned;
}

/**
 * Le posizioni degli apparati sotto a root lungo un albero dato (children: id → [id]), relative
 * all'angolo in alto a sinistra di root e senza root: per mettere gli apparati nuovi sotto a
 * quello da cui pendono senza toccare gli altri. orient come arrange.
 */
export function layoutUnder(root, children, byId, orient = 'down') {
  const across = orient === 'right';
  const measure = across
    ? (node) => {
      const size = sizeOf(node);
      return { w: size.h, h: size.w };
    }
    : sizeOf;
  const positions = new Map();
  block(root, children, byId, measure).place(0, 0, positions);
  const origin = positions.get(root);
  const out = new Map();
  for (const [id, p] of positions) {
    if (id === root) continue;
    const dx = p.x - origin.x;
    const dy = p.y - origin.y;
    out.set(id, across ? { x: dy, y: dx } : { x: dx, y: dy });
  }
  return out;
}

/** Il blocco di un apparato e di tutto quello che gli sta sotto: misura e posa. */
function block(id, children, byId, measure) {
  const kids = children.get(id) ?? [];
  const size = measure(byId.get(id));
  if (kids.length === 0) {
    return { w: size.w, h: size.h, place: (x, y, out) => out.set(id, { x, y }) };
  }
  const branches = kids.filter((kid) => (children.get(kid) ?? []).length > 0).map((kid) => block(kid, children, byId, measure));
  const leaves = kids.filter((kid) => (children.get(kid) ?? []).length === 0);
  const parts = [...branches];
  if (leaves.length > 4) parts.push(gridBlock(leaves, byId, measure));
  else for (const leaf of leaves) parts.push(block(leaf, children, byId, measure));

  const inner = parts.reduce((sum, part) => sum + part.w, 0) + GAP_X * (parts.length - 1);
  const w = Math.max(size.w, inner);
  const h = size.h + GAP_Y + Math.max(...parts.map((part) => part.h));
  return {
    w,
    h,
    place: (x, y, out) => {
      out.set(id, { x: x + (w - size.w) / 2, y });
      let cx = x + (w - inner) / 2;
      for (const part of parts) {
        part.place(cx, y + size.h + GAP_Y, out);
        cx += part.w + GAP_X;
      }
    },
  };
}

/** Una griglia di apparati (le foglie di uno switch, gli apparati senza cavi): caselle grandi quanto la scheda piu' grande. */
function gridBlock(ids, byId, measure) {
  const columns = Math.max(1, Math.min(6, Math.ceil(Math.sqrt(ids.length * 1.5))));
  const rows = Math.ceil(ids.length / columns);
  const sizes = ids.map((id) => measure(byId.get(id)));
  const cellW = Math.max(...sizes.map((size) => size.w));
  const cellH = Math.max(...sizes.map((size) => size.h));
  const w = columns * cellW + (columns - 1) * (GAP_X / 2);
  const h = rows * cellH + (rows - 1) * LEAF_GAP_Y;
  return {
    w,
    h,
    place: (x, y, out) => {
      ids.forEach((id, index) => {
        const column = index % columns;
        const row = Math.floor(index / columns);
        out.set(id, { x: x + column * (cellW + GAP_X / 2), y: y + row * (cellH + LEAF_GAP_Y) });
      });
    },
  };
}
